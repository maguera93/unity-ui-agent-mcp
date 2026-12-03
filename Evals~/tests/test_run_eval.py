"""Tests de Evals~/run_eval.py y Evals~/measure_case.py. Sin lanzar claude ni Unity.

Ejecutar desde la raiz del repo:

    python -m pytest "Evals~/tests" -q
"""

from __future__ import annotations

import http.server
import io
import json
import subprocess
import sys
import threading
from pathlib import Path

import pytest

EVALS = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(EVALS))

import run_eval as re_  # noqa: E402

CASES_DIR = EVALS / "cases"

# Salida de ejemplo de `claude -p --output-format stream-json --verbose` (una linea por evento).
# tu3 aparece dos veces (mismo id): solo debe contarse una vez.
CLAUDE_STREAM = "\n".join(
    json.dumps(event)
    for event in [
        {"type": "system", "subtype": "init", "tools": ["Read", "mcp__unity-ui-agent__set_target_design"]},
        {"type": "assistant", "message": {"id": "m1", "content": [
            {"type": "text", "text": "Miro el mockup"},
            {"type": "tool_use", "id": "tu1", "name": "Read", "input": {"file_path": "x.png"}},
        ]}},
        {"type": "user", "message": {"content": [{"type": "tool_result", "tool_use_id": "tu1"}]}},
        {"type": "assistant", "message": {"id": "m2", "content": [
            {"type": "tool_use", "id": "tu2", "name": "mcp__unity-ui-agent__set_target_design", "input": {}},
        ]}},
        {"type": "assistant", "message": {"id": "m3", "content": [
            {"type": "tool_use", "id": "tu3", "name": "mcp__unity-ui-agent__compare_to_target", "input": {}},
        ]}},
        {"type": "assistant", "message": {"id": "m3", "content": [
            {"type": "tool_use", "id": "tu3", "name": "mcp__unity-ui-agent__compare_to_target", "input": {}},
        ]}},
        {
            "type": "result",
            "subtype": "success",
            "is_error": False,
            "duration_ms": 123456,
            "num_turns": 7,
            "result": 'He construido la UI y la he comparado.\n{"ssim": 0.97, "rounds": 2, "success": true}',
            "usage": {
                "input_tokens": 10,
                "output_tokens": 20,
                "cache_creation_input_tokens": 5,
                "cache_read_input_tokens": 100,
            },
        },
    ]
) + "\n"


def fake_measure(ssim: float | None, error: str | None = None):
    """Medidor simulado: sustituye a measure_case.py en los tests del runner."""

    def measure(case, out_dir):
        if error is not None:
            return {"ssim": None, "error": error}
        return {"ssim": ssim, "pixel_diff": 0.01}

    return measure


def tiny_case(tmp_path: Path, cid: str = "case-t") -> re_.Case:
    """Caso sintetico en tmp_path (no toca Evals~/cases)."""
    case_dir = tmp_path / "cases" / cid
    case_dir.mkdir(parents=True)
    (case_dir / "mockup.png").write_bytes(b"\x89PNG\r\n\x1a\n")
    return re_.Case(id=cid, mockup=(case_dir / "mockup.png").resolve(), width=1080, height=1920, notes="nota")


def real_case_count() -> int:
    return sum(1 for d in CASES_DIR.iterdir() if d.is_dir() and (d / "case.json").is_file())


def stub_claude(monkeypatch, stdout: str, returncode: int = 0, stderr: str = ""):
    monkeypatch.setattr(
        re_.subprocess, "run", lambda *a, **k: subprocess.CompletedProcess(a, returncode, stdout, stderr)
    )


# --- casos y dry-run -------------------------------------------------------------------------

def test_load_cases_reads_all_real_cases():
    cases = re_.load_cases(CASES_DIR)
    assert len(cases) == real_case_count() > 0
    for case in cases:
        assert case.mockup.is_file()
        assert case.width > 0 and case.height > 0


def test_load_cases_filters_and_rejects_unknown_ids():
    cases = re_.load_cases(CASES_DIR, ["case-01-login-movil"])
    assert [c.id for c in cases] == ["case-01-login-movil"]
    with pytest.raises(ValueError, match="desconocidos"):
        re_.load_cases(CASES_DIR, ["no-existe"])


def test_dry_run_covers_every_case_and_writes_summary(tmp_path):
    out = tmp_path / "dry"
    assert re_.main(["--dry-run", "--out", str(out)]) == 0

    summary = json.loads((out / "summary.json").read_text(encoding="utf-8"))
    assert summary["dry_run"] is True
    assert summary["format_version"] == re_.FORMAT_VERSION == 2
    assert len(summary["cases"]) == real_case_count()
    assert summary["summary"]["total"] == real_case_count()
    assert summary["summary"]["not_evaluated"] == real_case_count()
    assert summary["summary"]["succeeded"] == 0
    for case in summary["cases"]:
        assert case["dry_run"] is True and case["success"] is None and case["mode"] == "dry-run"
        assert case["ssim"] is None and case["ssim_reported"] is None
        assert (out / f"{case['id']}.json").is_file()


def test_dry_run_with_case_filter(tmp_path):
    out = tmp_path / "one"
    assert re_.main(["--dry-run", "--cases", "case-02-ajustes-escritorio", "--out", str(out)]) == 0
    summary = json.loads((out / "summary.json").read_text(encoding="utf-8"))
    assert [c["id"] for c in summary["cases"]] == ["case-02-ajustes-escritorio"]


def test_unknown_case_is_usage_error(tmp_path, capsys):
    assert re_.main(["--dry-run", "--cases", "nope", "--out", str(tmp_path / "x")]) == 2
    assert "desconocidos" in capsys.readouterr().err


def test_real_and_dry_run_share_the_same_structure(tmp_path, monkeypatch):
    case = tiny_case(tmp_path)
    fake = re_.FakeAgent().run(case, tmp_path)
    stub_claude(monkeypatch, CLAUDE_STREAM)
    real = re_.ClaudeAgent("claude", "uv", 60, None, measure=fake_measure(0.96)).run(case, tmp_path)
    assert set(fake) == set(real)
    assert set(re_.summarize([fake])) == set(re_.summarize([real]))


# --- stream-json ----------------------------------------------------------------------------

def test_parse_claude_stream_counts_tool_uses_once_per_id():
    parsed = re_.parse_claude_stream(CLAUDE_STREAM)
    assert parsed["found_result"] is True
    assert parsed["is_error"] is False
    assert parsed["tool_calls"] == 3
    assert parsed["tool_calls_by_name"] == {
        "Read": 1,
        "mcp__unity-ui-agent__compare_to_target": 1,
        "mcp__unity-ui-agent__set_target_design": 1,
    }
    assert parsed["num_turns"] == 7
    assert parsed["duration_ms"] == 123456
    assert parsed["usage"]["output_tokens"] == 20
    assert "ssim" in parsed["result"]
    assert parsed["malformed_lines"] == 0


def test_parse_claude_stream_without_result_event_is_error():
    parsed = re_.parse_claude_stream('{"type": "assistant", "message": {"content": []}}\nbasura\n')
    assert parsed["found_result"] is False
    assert parsed["is_error"] is True
    assert parsed["malformed_lines"] == 1
    assert parsed["tool_calls"] == 0


def test_parse_claude_stream_empty_output():
    parsed = re_.parse_claude_stream("")
    assert parsed["found_result"] is False and parsed["tool_calls"] == 0


# --- ClaudeAgent con claude simulado --------------------------------------------------------

def test_success_needs_measured_ssim_above_threshold(tmp_path, monkeypatch):
    case = tiny_case(tmp_path)
    stub_claude(monkeypatch, CLAUDE_STREAM)
    result = re_.ClaudeAgent("claude", "uv", 60, None, measure=fake_measure(0.96)).run(case, tmp_path)

    assert result["success"] is True
    assert result["ssim"] == 0.96  # medido por el runner
    assert result["ssim_reported"] == 0.97  # declarado por el agente
    assert result["rounds"] == 2
    assert result["num_turns"] == 7
    assert result["exit_code"] == 0
    assert result["tool_calls"] == 3
    assert result["tool_calls_by_name"]["Read"] == 1
    assert result["tokens"] == {"input": 10, "output": 20, "cache_read": 100, "cache_creation": 5, "total": 135}
    assert result["errors"] == []
    assert (tmp_path / f"{case.id}.claude.jsonl").read_text(encoding="utf-8") == CLAUDE_STREAM


def test_agent_claim_alone_does_not_pass(tmp_path, monkeypatch):
    """El agente declara ssim 0.97, pero la medicion da 0.80: el caso falla."""
    case = tiny_case(tmp_path)
    stub_claude(monkeypatch, CLAUDE_STREAM)
    result = re_.ClaudeAgent("claude", "uv", 60, None, measure=fake_measure(0.80)).run(case, tmp_path)
    assert result["success"] is False
    assert result["ssim_reported"] == 0.97


def test_measure_error_marks_case_failed(tmp_path, monkeypatch):
    case = tiny_case(tmp_path)
    stub_claude(monkeypatch, CLAUDE_STREAM)
    result = re_.ClaudeAgent("claude", "uv", 60, None, measure=fake_measure(None, "bridge caido")).run(case, tmp_path)
    assert result["success"] is False
    assert result["ssim"] is None
    assert any("bridge caido" in e for e in result["errors"])


def test_is_error_marks_case_failed(tmp_path, monkeypatch):
    case = tiny_case(tmp_path)
    stub_claude(monkeypatch, CLAUDE_STREAM.replace('"is_error": false', '"is_error": true'))
    result = re_.ClaudeAgent("claude", "uv", 60, None, measure=fake_measure(0.99)).run(case, tmp_path)
    assert result["success"] is False
    assert any("is_error" in e for e in result["errors"])


def test_nonzero_exit_marks_case_failed(tmp_path, monkeypatch):
    case = tiny_case(tmp_path)
    stub_claude(monkeypatch, "", returncode=1, stderr="boom")
    result = re_.ClaudeAgent("claude", "uv", 60, None, measure=fake_measure(0.99)).run(case, tmp_path)
    assert result["success"] is False
    assert result["exit_code"] == 1
    assert any("boom" in e for e in result["errors"])


def test_no_final_event_is_recorded_as_error(tmp_path, monkeypatch):
    case = tiny_case(tmp_path)
    stub_claude(monkeypatch, "no json")
    result = re_.ClaudeAgent("claude", "uv", 60, None, measure=fake_measure(0.99)).run(case, tmp_path)
    assert result["success"] is False
    assert result["tokens"] is None
    assert any("evento final" in e for e in result["errors"])


def test_timeout_marks_case_failed(tmp_path, monkeypatch):
    case = tiny_case(tmp_path)

    def fake_run(*args, **kwargs):
        raise subprocess.TimeoutExpired(cmd=args[0], timeout=kwargs["timeout"], output=b"parcial", stderr=b"")

    monkeypatch.setattr(re_.subprocess, "run", fake_run)
    result = re_.ClaudeAgent("claude", "uv", 5, None, measure=fake_measure(0.99)).run(case, tmp_path)
    assert result["timed_out"] is True
    assert result["success"] is False
    assert any("timeout" in e for e in result["errors"])


def test_missing_binary_is_recorded_not_raised(tmp_path, monkeypatch):
    case = tiny_case(tmp_path)

    def fake_run(*args, **kwargs):
        raise FileNotFoundError("claude")

    monkeypatch.setattr(re_.subprocess, "run", fake_run)
    result = re_.ClaudeAgent("claude", "uv", 5, None).run(case, tmp_path)
    assert result["success"] is False
    assert any("no se pudo lanzar" in e for e in result["errors"])


def test_command_uses_stream_json_verbose_mcp_and_read(tmp_path):
    case = tiny_case(tmp_path)
    agent = re_.ClaudeAgent("C:/bin/claude.cmd", "C:/bin/uv.exe", 60, "modelo-x")
    config = tmp_path / "cfg.json"
    cmd = agent.command(case, config)

    assert cmd[0] == "C:/bin/claude.cmd"
    assert cmd[1] == "-p"
    prompt = cmd[2]
    assert str(case.mockup) in prompt
    assert "1080x1920" in prompt
    assert "Read" in prompt  # paso 0: mirar el mockup
    for tool in ("set_target_design", "build_ui_tree", "compare_to_target"):
        assert tool in prompt
    assert cmd[cmd.index("--output-format") + 1] == "stream-json"
    assert "--verbose" in cmd
    assert cmd[cmd.index("--mcp-config") + 1] == str(config)
    assert "--strict-mcp-config" in cmd
    assert cmd[cmd.index("--model") + 1] == "modelo-x"
    allowed = cmd.index("--allowedTools")
    assert cmd[allowed + 1] == f"mcp__{re_.MCP_SERVER_NAME}"
    assert cmd[allowed + 2] == "Read"
    # Read es la unica tool integrada: sin Glob, Grep ni Bash el agente no explora el repo.
    assert cmd[cmd.index("--tools") + 1] == "Read"


def test_prompt_names_the_mockup_font():
    prompt = re_.build_prompt(re_.Case(id="c", mockup=Path("C:/m.png"), width=10, height=20, notes=""))
    assert re_.EVAL_FONT in prompt
    font = re_.HERE / "UnityProject" / re_.EVAL_FONT
    assert font.is_file()
    assert font.with_name(font.name + ".meta").is_file()


def test_prompt_uses_the_given_mockup_copy(tmp_path):
    case = tiny_case(tmp_path)
    copy = tmp_path / "work" / "mockup.png"
    prompt = re_.build_prompt(case, copy)
    assert str(copy) in prompt
    assert str(case.mockup) not in prompt


def test_real_run_works_in_a_temp_folder_with_only_the_mockup(tmp_path, monkeypatch):
    case = tiny_case(tmp_path)
    seen = {}

    def fake_run(cmd, **kwargs):
        workdir = Path(kwargs["cwd"])
        seen["workdir"] = workdir
        seen["files"] = sorted(p.name for p in workdir.iterdir())
        seen["prompt"] = cmd[2]
        return subprocess.CompletedProcess(cmd, 0, "", "")

    monkeypatch.setattr(re_.subprocess, "run", fake_run)
    out = tmp_path / "out"
    out.mkdir()
    re_.ClaudeAgent("claude", "uv", 60, None).run(case, out)

    workdir = seen["workdir"]
    assert re_.HERE not in workdir.parents and re_.HERE.parent not in workdir.parents
    assert seen["files"] == ["mockup.png"]
    assert str(workdir / "mockup.png") in seen["prompt"]
    assert not workdir.exists()  # se borra al terminar


def test_clean_assets_removes_only_untracked_files_and_empty_folders(tmp_path):
    assets = tmp_path / "Assets"
    (assets / "Fonts").mkdir(parents=True)
    tracked = [assets / "Fonts.meta", assets / "Fonts" / "a.ttf", assets / "Fonts" / "a.ttf.meta"]
    for p in tracked:
        p.write_text("x")
    (assets / "Fonts" / "tri.png").write_text("x")
    (assets / "Fonts" / "tri.png.meta").write_text("x")
    (assets / "Sprites" / "Sub").mkdir(parents=True)
    (assets / "Sprites" / "Sub" / "s.png").write_text("x")
    (assets / "Sprites.meta").write_text("x")

    removed = re_.clean_assets({p.resolve() for p in tracked}, assets)

    assert all(p.is_file() for p in tracked)
    assert not (assets / "Fonts" / "tri.png").exists()
    assert not (assets / "Sprites").exists() and not (assets / "Sprites.meta").exists()
    assert "Fonts/tri.png" in removed and "Sprites/Sub/" in removed and "Sprites/" in removed


def test_tracked_assets_lists_the_committed_eval_assets():
    tracked = re_.tracked_assets()
    assert tracked is not None
    font = (re_.HERE / "UnityProject" / re_.EVAL_FONT).resolve()
    assert font in tracked
    assert (re_.EVAL_ASSETS / "Scenes" / "Eval.unity").resolve() in tracked


def test_mcp_config_starts_server_from_server_dir():
    config = re_.ClaudeAgent("claude", "uv", 60, None).mcp_config()
    server = config["mcpServers"][re_.MCP_SERVER_NAME]
    assert server["command"] == "uv"
    assert server["args"][:3] == ["run", "--directory", str(re_.SERVER_DIR)]
    assert server["args"][-1] == re_.MCP_SERVER_SCRIPT
    assert re_.SERVER_DIR.name == "Server~"


def test_measure_hook_command_runs_measure_case_with_server_env(tmp_path, monkeypatch):
    case = tiny_case(tmp_path)
    seen: dict = {}

    def fake_run(cmd, **kwargs):
        seen["cmd"] = cmd
        return subprocess.CompletedProcess(cmd, 0, '{"ssim": 0.99, "pixel_diff": 0.0}\n', "")

    monkeypatch.setattr(re_.subprocess, "run", fake_run)
    measured = re_.make_measure_hook("uv", 6400)(case, tmp_path)
    cmd = seen["cmd"]
    assert cmd[:4] == ["uv", "run", "--directory", str(re_.SERVER_DIR)]
    assert cmd[4] == "python" and cmd[5] == str(re_.MEASURE_SCRIPT)
    assert cmd[cmd.index("--port") + 1] == "6400"
    assert cmd[cmd.index("--mockup") + 1] == str(case.mockup)
    assert measured == {"ssim": 0.99, "pixel_diff": 0.0}


def test_measure_hook_reports_script_errors(tmp_path, monkeypatch):
    case = tiny_case(tmp_path)
    monkeypatch.setattr(
        re_.subprocess,
        "run",
        lambda cmd, **k: subprocess.CompletedProcess(cmd, 1, '{"error": "no hay respuesta del bridge"}\n', ""),
    )
    measured = re_.make_measure_hook("uv", 6400)(case, tmp_path)
    assert measured["ssim"] is None
    assert "no hay respuesta" in measured["error"]


# --- resumen y codigos de salida ------------------------------------------------------------

def test_summarize_totals():
    results = [
        {"success": True, "duration_s": 2.0, "tokens": {"total": 10}, "tool_calls": 3},
        {"success": False, "duration_s": 1.0, "tokens": None, "tool_calls": None},
        {"success": None, "duration_s": 0.0, "tokens": None, "tool_calls": None},
    ]
    assert re_.summarize(results) == {
        "total": 3,
        "succeeded": 1,
        "failed": 1,
        "not_evaluated": 1,
        "duration_s": 3.0,
        "tokens_total": 10,
        "tool_calls_total": 3,
    }


def test_real_mode_exit_code_reflects_failures(tmp_path):
    case = tiny_case(tmp_path)

    class FailingAgent:
        def run(self, c, out_dir):
            result = re_.empty_case_result(c, "real")
            result["success"] = False
            return result

    assert re_.run([case], FailingAgent(), tmp_path / "out", dry_run=False) == 1
    assert re_.run([case], FailingAgent(), tmp_path / "out2", dry_run=True) == 0


def test_parse_agent_report_uses_last_json_line():
    text = 'primero {"ssim": 0.5, "rounds": 1, "success": false}\nfin\n{"ssim": 0.96, "rounds": 3, "success": true}'
    assert re_.parse_agent_report(text) == {"ssim": 0.96, "rounds": 3, "success": True}


def test_parse_agent_report_missing_line_gives_nulls():
    assert re_.parse_agent_report("sin json") == {"ssim": None, "rounds": None, "success": None}
    assert re_.parse_agent_report(None) == {"ssim": None, "rounds": None, "success": None}


# --- reinicio de escena ---------------------------------------------------------------------

class FakeBridge:
    """Escena en memoria con el mismo formato de get_hierarchy/delete_object del bridge."""

    def __init__(self, roots: list[str], undeletable: tuple[str, ...] = (), prefab: bool = False) -> None:
        self.roots = list(roots)
        self.undeletable = undeletable
        self.prefab = prefab
        self.calls: list[tuple[str, dict]] = []

    def __call__(self, command: str, params: dict) -> object:
        self.calls.append((command, params))
        if command == "get_hierarchy":
            return {
                "editingPrefab": self.prefab,
                "truncated": False,
                "nodes": [{"name": r, "path": r, "active": True, "components": [], "children": []} for r in self.roots],
            }
        if command == "delete_object":
            path = params["path"]
            if path in self.undeletable:
                return {"deleted": False}
            self.roots.remove(path)
            return {"deleted": path}
        raise AssertionError(f"comando inesperado: {command}")


def test_reset_scene_removes_everything_but_main_camera():
    bridge = FakeBridge(["Main Camera", "Canvas", "EventSystem", "Canvas (2)"])
    report = re_.reset_scene(bridge)
    assert report["ok"] is True
    assert report["removed"] == ["Canvas", "EventSystem", "Canvas (2)"]
    assert report["remaining"] == ["Main Camera"]
    assert report["error"] is None
    assert bridge.roots == ["Main Camera"]


def test_reset_scene_reports_objects_that_survive():
    bridge = FakeBridge(["Main Camera", "Canvas", "Protegido"], undeletable=("Protegido",))
    report = re_.reset_scene(bridge)
    assert report["ok"] is False
    assert "Protegido" in report["error"]


def test_reset_scene_refuses_open_prefab():
    bridge = FakeBridge(["Main Camera", "Canvas"], prefab=True)
    report = re_.reset_scene(bridge)
    assert report["ok"] is False
    assert "Prefab" in report["error"]
    assert bridge.roots == ["Main Camera", "Canvas"]  # no toca nada


def test_reset_scene_already_clean_does_nothing():
    bridge = FakeBridge(["Main Camera"])
    report = re_.reset_scene(bridge)
    assert report["ok"] is True and report["removed"] == []
    assert [c for c, _ in bridge.calls] == ["get_hierarchy", "get_hierarchy"]


def test_run_resets_before_each_case_and_records_it(tmp_path):
    cases = [tiny_case(tmp_path, "case-a"), tiny_case(tmp_path, "case-b")]
    events: list[str] = []

    class SpyAgent:
        def run(self, case, out_dir):
            events.append(f"agent:{case.id}")
            result = re_.empty_case_result(case, "real")
            result["success"] = True
            return result

    def reset(case):
        events.append(f"reset:{case.id}")
        return {"ok": True, "removed": [], "remaining": ["Main Camera"], "error": None}

    assert re_.run(cases, SpyAgent(), tmp_path / "out", dry_run=False, reset=reset) == 0
    assert events == ["reset:case-a", "agent:case-a", "reset:case-b", "agent:case-b"]
    summary = json.loads((tmp_path / "out" / "summary.json").read_text(encoding="utf-8"))
    assert summary["cases"][0]["scene_reset"]["ok"] is True


def test_failed_reset_skips_the_agent(tmp_path):
    case = tiny_case(tmp_path, "case-r")
    calls: list[str] = []

    class SpyAgent:
        def run(self, case, out_dir):
            calls.append(case.id)
            return re_.empty_case_result(case, "real")

    def reset(case):
        return {"ok": False, "removed": [], "remaining": ["Canvas"], "error": "sobra Canvas"}

    assert re_.run([case], SpyAgent(), tmp_path / "out", dry_run=False, reset=reset) == 1
    assert calls == []
    summary = json.loads((tmp_path / "out" / "summary.json").read_text(encoding="utf-8"))
    result = summary["cases"][0]
    assert result["success"] is False
    assert any("sobra Canvas" in e for e in result["errors"])
    assert result["scene_reset"]["ok"] is False


def test_bridge_post_talks_the_bridge_protocol():
    seen: dict = {}

    class Handler(http.server.BaseHTTPRequestHandler):
        def do_POST(self):  # noqa: N802 - nombre fijado por http.server
            body = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
            seen.update(body)
            reply = {"ok": True, "result": {"nodes": [], "editingPrefab": False}}
            if body["command"] == "x_fail":
                reply = {"ok": False, "error": "bridge stopped"}
            data = json.dumps(reply).encode("utf-8")
            self.send_response(200)
            self.send_header("Content-Type", "application/json")
            self.send_header("Content-Length", str(len(data)))
            self.end_headers()
            self.wfile.write(data)

        def log_message(self, *args):  # silencia el log del servidor de prueba
            pass

    server = http.server.HTTPServer(("127.0.0.1", 0), Handler)
    threading.Thread(target=server.serve_forever, daemon=True).start()
    try:
        base = f"http://127.0.0.1:{server.server_address[1]}"
        assert re_.bridge_post("get_hierarchy", {"maxDepth": 0}, base) == {"nodes": [], "editingPrefab": False}
        assert seen == {"command": "get_hierarchy", "params": {"maxDepth": 0}}
        with pytest.raises(re_.BridgeError, match="bridge stopped"):
            re_.bridge_post("x_fail", {}, base)
    finally:
        server.shutdown()
        server.server_close()


def test_bridge_post_without_editor_is_bridge_error():
    with pytest.raises(re_.BridgeError):
        re_.bridge_post("ping", {}, "http://127.0.0.1:9", timeout=2)


# --- medidor de SSIM (measure_case.py) ------------------------------------------------------

from PIL import Image  # noqa: E402

import measure_case as mc  # noqa: E402


def png_bytes(color, size=(64, 48), pattern: bool = False) -> bytes:
    image = Image.new("RGB", size, color)
    if pattern:
        for x in range(0, size[0], 8):
            for y in range(size[1]):
                image.putpixel((x, y), (255, 255, 255))
    buffer = io.BytesIO()
    image.save(buffer, format="PNG")
    return buffer.getvalue()


def test_measure_identical_images_give_ssim_one():
    data = png_bytes((30, 120, 200), pattern=True)
    result = mc.measure(data, data)
    assert result["ssim"] == pytest.approx(1.0)
    assert result["pixel_diff"] == 0.0


def test_measure_different_images_give_lower_ssim():
    result = mc.measure(png_bytes((0, 0, 0), pattern=True), png_bytes((255, 255, 255), pattern=False))
    assert 0.0 <= result["ssim"] < 0.95


def test_measure_scales_mockup_to_capture_size():
    # Mockup mas grande que la captura: se reescala al tamano de la captura (si no, measure lanza error).
    mockup = png_bytes((30, 120, 200), size=(128, 96))
    capture = png_bytes((30, 120, 200), size=(64, 48))
    assert mc.measure(mockup, capture)["ssim"] == pytest.approx(1.0)


def test_measure_main_from_png_prints_json(tmp_path, capsys):
    mockup = tmp_path / "mockup.png"
    capture = tmp_path / "capture.png"
    mockup.write_bytes(png_bytes((30, 120, 200), pattern=True))
    capture.write_bytes(mockup.read_bytes())
    assert mc.main(["--mockup", str(mockup), "--from-png", str(capture)]) == 0
    data = json.loads(capsys.readouterr().out.strip().splitlines()[-1])
    assert data["ssim"] == pytest.approx(1.0)


def test_measure_main_reads_bridge_capture_and_saves_it(tmp_path, capsys):
    import base64

    mockup_bytes = png_bytes((10, 200, 10), pattern=True)
    rendered_bytes = mockup_bytes
    mockup = tmp_path / "mockup.png"
    mockup.write_bytes(mockup_bytes)

    class Handler(http.server.BaseHTTPRequestHandler):
        def do_POST(self):  # noqa: N802
            body = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
            assert body["command"] == "capture_game_view"
            reply = {
                "ok": True,
                "result": {
                    "pngBase64": base64.b64encode(rendered_bytes).decode("ascii"),
                    "width": 64,
                    "height": 48,
                    "file": "capture.png",
                },
            }
            data = json.dumps(reply).encode("utf-8")
            self.send_response(200)
            self.send_header("Content-Type", "application/json")
            self.send_header("Content-Length", str(len(data)))
            self.end_headers()
            self.wfile.write(data)

        def log_message(self, *args):
            pass

    server = http.server.HTTPServer(("127.0.0.1", 0), Handler)
    threading.Thread(target=server.serve_forever, daemon=True).start()
    try:
        out_png = tmp_path / "final.png"
        code = mc.main(
            ["--mockup", str(mockup), "--port", str(server.server_address[1]), "--capture-out", str(out_png)]
        )
    finally:
        server.shutdown()
        server.server_close()
    assert code == 0
    assert out_png.read_bytes() == rendered_bytes
    data = json.loads(capsys.readouterr().out.strip().splitlines()[-1])
    assert data["ssim"] == pytest.approx(1.0)
    assert data["file"] == "capture.png"


def test_measure_main_without_bridge_prints_error(tmp_path, capsys):
    mockup = tmp_path / "mockup.png"
    mockup.write_bytes(png_bytes((1, 2, 3)))
    assert mc.main(["--mockup", str(mockup), "--port", "9"]) == 1
    data = json.loads(capsys.readouterr().out.strip().splitlines()[-1])
    assert "bridge" in data["error"]
