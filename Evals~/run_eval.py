#!/usr/bin/env python3
"""Runner de la evaluacion: reproduce cada mockup de Evals~/cases con el agente y guarda metricas.

Modo real (por defecto): por cada caso lanza `claude -p` con el servidor MCP de Server~/ configurado
(`--mcp-config`) y un prompt que pide reproducir el mockup con set_target_design, build_ui_tree y
compare_to_target en bucle. Requiere Unity abierto con el proyecto de Evals~/UnityProject y el bridge
en 127.0.0.1:6400. Consume tokens: lo lanza una persona.

Modo --dry-run: recorre los casos con un agente falso, sin Unity ni claude. Produce la misma
estructura JSON que el modo real, con "dry_run": true y "success": null (no evaluado).

Salida (carpeta --out, por defecto Evals~/runs/<fecha-UTC>, ignorada por git):
  summary.json      resumen y lista de casos (lo lee report.py)
  <id>.json         resultado de cada caso
  <id>.claude.json  salida cruda de `claude -p` (solo modo real)
  <id>.mcp.json     configuracion MCP usada por el caso (solo modo real)

Codigos de salida: 0 si todos los casos evaluados tienen success true (o es dry-run),
1 si algun caso falla o no se ha podido evaluar, 2 por error de uso o de entorno.

Uso (desde la raiz del repo):
    python Evals~/run_eval.py --dry-run
    python Evals~/run_eval.py --cases case-01-login-movil --out Evals~/runs/prueba
    python Evals~/run_eval.py --claude-bin claude --uv-bin uv --timeout 900
"""

from __future__ import annotations

import argparse
import json
import os
import shutil
import subprocess
import sys
import time
import urllib.error
import urllib.request
from dataclasses import dataclass
from datetime import datetime, timezone
from pathlib import Path
from typing import Any, Callable

FORMAT_VERSION = 1
HERE = Path(__file__).resolve().parent
DEFAULT_CASES = HERE / "cases"
DEFAULT_RUNS = HERE / "runs"
SERVER_DIR = HERE.parent / "Server~"
MCP_SERVER_NAME = "unity-ui-agent"
MCP_SERVER_SCRIPT = "unity-ui-agent-mcp"

# Mismos criterios de parada que Server~/src/unity_ui_agent_mcp/server.py.
SIMILARITY_THRESHOLD = 0.95
MAX_ROUNDS = 8
DEFAULT_TIMEOUT = 900  # segundos por caso

# Bridge HTTP del Editor (Editor/UiAgentBridge.cs). El reinicio usa solo get_hierarchy y delete_object:
# el bridge no tiene comando para abrir o crear escenas.
BRIDGE_HOST = "127.0.0.1"
DEFAULT_BRIDGE_PORT = 6400
KEEP_ROOTS = ("Main Camera",)  # lo que ya trae la escena de evaluacion; el resto se borra antes de cada caso
BRIDGE_TIMEOUT = 40.0


@dataclass(frozen=True)
class Case:
    id: str
    mockup: Path
    width: int
    height: int
    notes: str


def load_cases(cases_dir: Path, only: list[str] | None = None) -> list[Case]:
    """Lee case.json de cada carpeta de cases_dir. only filtra por id y falla si un id no existe."""
    cases: list[Case] = []
    for case_dir in sorted(p for p in cases_dir.iterdir() if p.is_dir()):
        case_file = case_dir / "case.json"
        if not case_file.is_file():
            continue
        data = json.loads(case_file.read_text(encoding="utf-8"))
        resolution = data.get("resolution") or {}
        mockup = case_dir / str(data.get("mockup", "mockup.png"))
        if not mockup.is_file():
            raise ValueError(f"{data.get('id', case_dir.name)}: falta el mockup {mockup}")
        cases.append(
            Case(
                id=str(data.get("id", case_dir.name)),
                mockup=mockup.resolve(),
                width=int(resolution["width"]),
                height=int(resolution["height"]),
                notes=str(data.get("notes", "")),
            )
        )
    if only:
        known = {c.id for c in cases}
        unknown = [cid for cid in only if cid not in known]
        if unknown:
            raise ValueError(f"casos desconocidos: {', '.join(unknown)} (disponibles: {', '.join(sorted(known))})")
        cases = [c for c in cases if c.id in only]
    return cases


def build_prompt(case: Case) -> str:
    """Prompt del agente para un caso. Pide una ultima linea JSON con el resultado."""
    return (
        "Reproduce en la escena abierta de Unity el diseno de referencia de este caso.\n"
        f"Caso: {case.id}\n"
        f"Mockup (ruta absoluta): {case.mockup}\n"
        f"Resolucion: {case.width}x{case.height}\n"
        f"Notas: {case.notes}\n\n"
        "La escena empieza solo con la camara principal: no hay UI previa que aprovechar.\n\n"
        "Pasos:\n"
        f"1. Llama a set_target_design con la ruta absoluta del mockup.\n"
        "2. Revisa get_hierarchy y construye la UI completa con build_ui_tree, en un solo arbol, con anclajes y layout groups.\n"
        f"3. Llama a compare_to_target con la misma ruta. Si ssim < {SIMILARITY_THRESHOLD}, corrige con update_ui_element, "
        "create_ui_element o delete_object y vuelve a comparar.\n"
        f"4. Para cuando ssim >= {SIMILARITY_THRESHOLD} o tras {MAX_ROUNDS} rondas de correccion. No sigas mas alla.\n\n"
        "Al final responde con una ultima linea JSON exacta, sin texto despues:\n"
        '{"ssim": <ultimo ssim o null>, "rounds": <rondas de correccion>, "success": <true o false>}\n'
    )


def parse_claude_output(text: str) -> dict[str, Any]:
    """Parsea la salida de `claude -p --output-format json` (un objeto JSON).

    Campos usados: result (texto final), is_error, num_turns, duration_ms, usage
    (input_tokens, output_tokens, cache_creation_input_tokens, cache_read_input_tokens).
    Lanza ValueError si el texto no es un objeto JSON.
    """
    try:
        data = json.loads(text)
    except json.JSONDecodeError as exc:
        raise ValueError(f"la salida de claude no es JSON ({exc})") from exc
    if not isinstance(data, dict):
        raise ValueError("la salida de claude debe ser un objeto JSON")
    return data


def parse_agent_report(result_text: str | None) -> dict[str, Any]:
    """Busca la ultima linea JSON con 'ssim' en el texto final del agente.

    Devuelve ssim, rounds y success (None cuando falta o no es valido).
    """
    report: dict[str, Any] = {"ssim": None, "rounds": None, "success": None}
    if not result_text:
        return report
    for line in reversed(result_text.strip().splitlines()):
        line = line.strip()
        if not (line.startswith("{") and line.endswith("}")):
            continue
        try:
            candidate = json.loads(line)
        except json.JSONDecodeError:
            continue
        if isinstance(candidate, dict) and "ssim" in candidate:
            ssim = candidate.get("ssim")
            report["ssim"] = float(ssim) if isinstance(ssim, (int, float)) else None
            rounds = candidate.get("rounds")
            report["rounds"] = int(rounds) if isinstance(rounds, int) else None
            success = candidate.get("success")
            report["success"] = success if isinstance(success, bool) else None
            break
    return report


def count_tool_calls(data: dict[str, Any]) -> int | None:
    """Cuenta bloques tool_use si la salida trae la conversacion (lista 'messages').

    Con --output-format json la salida normal no la trae: devuelve None (no medido).
    """
    messages = data.get("messages")
    if not isinstance(messages, list):
        return None
    count = 0
    for message in messages:
        content = message.get("content") if isinstance(message, dict) else None
        if isinstance(content, list):
            count += sum(1 for block in content if isinstance(block, dict) and block.get("type") == "tool_use")
    return count


def extract_tokens(usage: Any) -> dict[str, int] | None:
    """Tokens de la salida de claude. None si no hay bloque usage."""
    if not isinstance(usage, dict):
        return None
    tokens = {
        "input": int(usage.get("input_tokens") or 0),
        "output": int(usage.get("output_tokens") or 0),
        "cache_read": int(usage.get("cache_read_input_tokens") or 0),
        "cache_creation": int(usage.get("cache_creation_input_tokens") or 0),
    }
    tokens["total"] = sum(tokens.values())
    return tokens


def empty_case_result(case: Case, mode: str) -> dict[str, Any]:
    """Estructura de resultado por caso; todos los campos siempre presentes."""
    return {
        "id": case.id,
        "mode": mode,
        "dry_run": mode == "dry-run",
        "success": None,
        "ssim": None,
        "rounds": None,
        "duration_s": 0.0,
        "tool_calls": None,
        "tokens": None,
        "num_turns": None,
        "exit_code": None,
        "timed_out": False,
        "errors": [],
        "agent_result": None,
        "scene_reset": None,  # dict de reset_scene en modo real; None en dry-run
    }


class BridgeError(Exception):
    """El bridge respondio con error o no se pudo hablar con el."""


def bridge_post(command: str, params: dict[str, Any], base_url: str, timeout: float = BRIDGE_TIMEOUT) -> Any:
    """Envia un comando al bridge del Editor y devuelve su resultado. Mismo protocolo que Server~/unity_client.py."""
    body = json.dumps({"command": command, "params": params}).encode("utf-8")
    request = urllib.request.Request(
        f"{base_url}/command", data=body, headers={"Content-Type": "application/json"}, method="POST"
    )
    try:
        with urllib.request.urlopen(request, timeout=timeout) as response:
            payload = json.loads(response.read().decode("utf-8"))
    except (urllib.error.URLError, OSError, ValueError) as exc:
        raise BridgeError(f"no hay respuesta del bridge en {base_url} ({exc})") from exc
    if not payload.get("ok"):
        raise BridgeError(str(payload.get("error", "error desconocido del bridge")))
    return payload.get("result")


def _root_paths(post: Callable[[str, dict[str, Any]], Any]) -> list[str]:
    """Rutas de los GameObjects raiz de la escena abierta."""
    hierarchy = post("get_hierarchy", {"maxDepth": 0, "includeInactive": True}) or {}
    if hierarchy.get("editingPrefab"):
        raise BridgeError("hay un prefab abierto en Prefab Mode: sal de el antes de evaluar")
    if hierarchy.get("truncated"):
        raise BridgeError("la jerarquia esta truncada: no se puede comprobar que la escena quede vacia")
    return [node["path"] for node in hierarchy.get("nodes", [])]


def reset_scene(post: Callable[[str, dict[str, Any]], Any], keep: tuple[str, ...] = KEEP_ROOTS) -> dict[str, Any]:
    """Borra los GameObjects raiz que no estan en keep y comprueba que la escena queda solo con keep.

    Devuelve {ok, removed, remaining, error}. Si ok es False, el caso no debe ejecutarse.
    """
    report: dict[str, Any] = {"ok": False, "removed": [], "remaining": [], "error": None}
    try:
        for path in _root_paths(post):
            if path not in keep:
                post("delete_object", {"path": path})
                report["removed"].append(path)
        report["remaining"] = _root_paths(post)
    except (BridgeError, KeyError, TypeError) as exc:
        report["error"] = str(exc)
        return report

    extra = [path for path in report["remaining"] if path not in keep]
    if extra:
        report["error"] = f"la escena no queda vacia tras el reinicio; sobran: {', '.join(extra)}"
    else:
        report["ok"] = True
    return report


class FakeAgent:
    """Agente falso del --dry-run: no toca Unity ni llama a claude."""

    def run(self, case: Case, out_dir: Path) -> dict[str, Any]:
        result = empty_case_result(case, "dry-run")
        result["exit_code"] = 0
        result["tool_calls"] = 0
        result["tokens"] = {"input": 0, "output": 0, "cache_read": 0, "cache_creation": 0, "total": 0}
        result["num_turns"] = 0
        result["errors"] = ["dry-run: no se ejecuto el agente ni Unity"]
        return result


class ClaudeAgent:
    """Lanza `claude -p` por caso con el servidor MCP de Server~/ como unica fuente de tools."""

    def __init__(self, claude_bin: str, uv_bin: str, timeout: float, model: str | None) -> None:
        self.claude_bin = claude_bin
        self.uv_bin = uv_bin
        self.timeout = timeout
        self.model = model

    def mcp_config(self) -> dict[str, Any]:
        return {
            "mcpServers": {
                MCP_SERVER_NAME: {
                    "command": self.uv_bin,
                    "args": ["run", "--directory", str(SERVER_DIR), MCP_SERVER_SCRIPT],
                }
            }
        }

    def command(self, case: Case, config_path: Path) -> list[str]:
        cmd = [
            self.claude_bin,
            "-p",
            build_prompt(case),
            "--output-format",
            "json",
            "--mcp-config",
            str(config_path),
            "--strict-mcp-config",
            "--allowedTools",
            f"mcp__{MCP_SERVER_NAME}",
        ]
        if self.model:
            cmd += ["--model", self.model]
        return cmd

    def run(self, case: Case, out_dir: Path) -> dict[str, Any]:
        result = empty_case_result(case, "real")
        config_path = out_dir / f"{case.id}.mcp.json"
        config_path.write_text(json.dumps(self.mcp_config(), indent=2), encoding="utf-8")
        cmd = self.command(case, config_path)

        started = time.monotonic()
        try:
            proc = subprocess.run(
                cmd,
                capture_output=True,
                text=True,
                encoding="utf-8",
                errors="replace",
                timeout=self.timeout,
                check=False,
            )
            stdout, stderr = proc.stdout or "", proc.stderr or ""
            result["exit_code"] = proc.returncode
        except subprocess.TimeoutExpired as exc:
            result["timed_out"] = True
            stdout = (exc.stdout or b"").decode("utf-8", "replace") if isinstance(exc.stdout, bytes) else (exc.stdout or "")
            stderr = (exc.stderr or b"").decode("utf-8", "replace") if isinstance(exc.stderr, bytes) else (exc.stderr or "")
            result["errors"].append(f"timeout: claude no termino en {self.timeout:.0f} s")
        except OSError as exc:
            result["errors"].append(f"no se pudo lanzar claude: {exc}")
            result["success"] = False
            result["duration_s"] = round(time.monotonic() - started, 3)
            return result
        result["duration_s"] = round(time.monotonic() - started, 3)

        (out_dir / f"{case.id}.claude.json").write_text(stdout, encoding="utf-8")
        if stderr.strip():
            result["errors"].append(f"stderr: {stderr.strip()[-2000:]}")

        try:
            data = parse_claude_output(stdout) if stdout.strip() else None
        except ValueError as exc:
            result["errors"].append(str(exc))
            data = None
        if data is not None:
            result["num_turns"] = data.get("num_turns")
            result["tokens"] = extract_tokens(data.get("usage"))
            result["tool_calls"] = count_tool_calls(data)
            result["agent_result"] = data.get("result")
            if data.get("is_error"):
                result["errors"].append(f"claude devolvio is_error: {str(data.get('result'))[:500]}")
            report = parse_agent_report(data.get("result") if isinstance(data.get("result"), str) else None)
            result["ssim"] = report["ssim"]
            result["rounds"] = report["rounds"]
            if report["success"] is None:
                result["errors"].append("el agente no dejo la linea JSON final: success no determinado")
            result["success"] = bool(report["success"]) and not data.get("is_error") and not result["timed_out"]
        else:
            result["success"] = False
        if result["timed_out"] or result["exit_code"] not in (0, None):
            result["success"] = False
        return result


def write_json(path: Path, payload: Any) -> None:
    path.write_text(json.dumps(payload, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")


def summarize(results: list[dict[str, Any]]) -> dict[str, Any]:
    tokens_total = sum(r["tokens"]["total"] for r in results if r.get("tokens"))
    tool_values = [r["tool_calls"] for r in results if r.get("tool_calls") is not None]
    return {
        "total": len(results),
        "succeeded": sum(1 for r in results if r["success"] is True),
        "failed": sum(1 for r in results if r["success"] is False),
        "not_evaluated": sum(1 for r in results if r["success"] is None),
        "duration_s": round(sum(r["duration_s"] for r in results), 3),
        "tokens_total": tokens_total,
        "tool_calls_total": sum(tool_values) if tool_values else None,
    }


def run(
    cases: list[Case],
    agent: Any,
    out_dir: Path,
    dry_run: bool,
    reset: Callable[[Case], dict[str, Any]] | None = None,
) -> int:
    """Ejecuta los casos en orden. reset(case) se llama antes de cada caso; si falla, el caso no se ejecuta."""
    out_dir.mkdir(parents=True, exist_ok=True)
    started_at = datetime.now(timezone.utc).isoformat(timespec="seconds")
    results: list[dict[str, Any]] = []
    for case in cases:
        print(f"[{case.id}] ...", flush=True)
        scene_reset = reset(case) if reset is not None else None
        if scene_reset is not None and not scene_reset["ok"]:
            result = empty_case_result(case, "dry-run" if dry_run else "real")
            result["success"] = False
            result["errors"].append(f"reinicio de escena fallido, caso no ejecutado: {scene_reset['error']}")
        else:
            result = agent.run(case, out_dir)
        result["scene_reset"] = scene_reset
        results.append(result)
        write_json(out_dir / f"{case.id}.json", result)
        print(f"[{case.id}] success={result['success']} ssim={result['ssim']} rounds={result['rounds']} "
              f"duration_s={result['duration_s']}", flush=True)

    summary = {
        "format_version": FORMAT_VERSION,
        "dry_run": dry_run,
        "started_at": started_at,
        "finished_at": datetime.now(timezone.utc).isoformat(timespec="seconds"),
        "similarity_threshold": SIMILARITY_THRESHOLD,
        "max_rounds": MAX_ROUNDS,
        "summary": summarize(results),
        "cases": results,
    }
    write_json(out_dir / "summary.json", summary)
    print(f"Resumen en {out_dir / 'summary.json'}", flush=True)

    if dry_run:
        return 0
    return 0 if all(r["success"] is True for r in results) else 1


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(description=__doc__.split("\n\n")[0], formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--dry-run", action="store_true", help="recorre los casos con un agente falso (sin Unity ni claude)")
    parser.add_argument("--cases", help="ids separados por comas; omitir para todos los casos")
    parser.add_argument("--cases-dir", type=Path, default=DEFAULT_CASES, help="carpeta con <id>/case.json")
    parser.add_argument("--out", type=Path, help="carpeta de salida (por defecto Evals~/runs/<fecha-UTC>)")
    parser.add_argument("--claude-bin", default="claude", help="ejecutable de Claude Code")
    parser.add_argument("--uv-bin", default="uv", help="ejecutable de uv para arrancar el servidor MCP")
    parser.add_argument("--timeout", type=float, default=DEFAULT_TIMEOUT, help="segundos maximos por caso")
    parser.add_argument("--model", help="modelo para claude (por defecto el de la cuenta)")
    parser.add_argument(
        "--bridge-port",
        type=int,
        help=f"puerto del bridge del Editor (por defecto $UNITY_UI_AGENT_PORT o {DEFAULT_BRIDGE_PORT})",
    )
    return parser


def main(argv: list[str] | None = None) -> int:
    args = build_parser().parse_args(argv)
    only = [c.strip() for c in args.cases.split(",") if c.strip()] if args.cases else None
    try:
        cases = load_cases(args.cases_dir, only)
    except (OSError, ValueError, KeyError) as exc:
        print(f"error: {exc}", file=sys.stderr)
        return 2
    if not cases:
        print("error: no hay casos que ejecutar", file=sys.stderr)
        return 2

    out_dir = args.out or DEFAULT_RUNS / datetime.now(timezone.utc).strftime("%Y%m%dT%H%M%SZ")
    if args.dry_run:
        agent: Any = FakeAgent()
    else:
        # which resuelve .cmd/.exe en Windows (claude suele instalarse como claude.cmd).
        claude_path = shutil.which(args.claude_bin)
        uv_path = shutil.which(args.uv_bin)
        if claude_path is None:
            print(f"error: no encuentro '{args.claude_bin}' en el PATH (usa --claude-bin)", file=sys.stderr)
            return 2
        if uv_path is None:
            print(f"error: no encuentro '{args.uv_bin}' en el PATH (usa --uv-bin)", file=sys.stderr)
            return 2
        agent = ClaudeAgent(claude_path, uv_path, args.timeout, args.model)

    reset_hook: Callable[[Case], dict[str, Any]] | None = None
    if not args.dry_run:
        port = args.bridge_port or int(os.environ.get("UNITY_UI_AGENT_PORT", DEFAULT_BRIDGE_PORT))
        base_url = f"http://{BRIDGE_HOST}:{port}"

        def reset_hook(case: Case) -> dict[str, Any]:  # noqa: F811 - se llama antes de cada caso
            return reset_scene(lambda command, params: bridge_post(command, params, base_url))

    return run(cases, agent, out_dir, dry_run=args.dry_run, reset=reset_hook)


if __name__ == "__main__":
    sys.exit(main())
