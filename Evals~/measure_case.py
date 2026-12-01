#!/usr/bin/env python3
"""Mide el SSIM de la UI que hay en Unity frente a un mockup, con el mismo criterio que compare_to_target.

Lo usa run_eval.py al terminar cada caso, para que la nota no dependa de lo que declare el agente.
Pide una captura al bridge (capture_game_view, 127.0.0.1:<port>), alinea el mockup al tamano de la
captura con align_reference y calcula ssim_unit y pixel_diff de Server~/src/unity_ui_agent_mcp/compare.py.

Se lanza con el entorno de Server~ (numpy, scikit-image, Pillow):
    uv run --directory Server~ python Evals~/measure_case.py --mockup <ruta> --port 6400

Imprime una linea JSON en stdout y sale con 0; si falla, imprime {"error": "..."} y sale con 1.
Con --from-png <ruta> mide una captura ya guardada, sin bridge (lo usan los tests).
"""

from __future__ import annotations

import argparse
import base64
import json
import sys
import urllib.error
import urllib.request
from pathlib import Path
from typing import Any

HERE = Path(__file__).resolve().parent
SERVER_SRC = HERE.parent / "Server~" / "src"
if str(SERVER_SRC) not in sys.path:  # permite ejecutarlo tambien fuera del entorno de uv
    sys.path.insert(0, str(SERVER_SRC))

from unity_ui_agent_mcp.compare import align_reference, pixel_diff, ssim_unit  # noqa: E402

MEASURE_FORMAT_VERSION = 1
BRIDGE_HOST = "127.0.0.1"
CAPTURE_TIMEOUT = 60.0


class MeasureError(Exception):
    """No se pudo medir: bridge caido, captura invalida o imagen no comparable."""


def bridge_capture(port: int, timeout: float = CAPTURE_TIMEOUT) -> dict[str, Any]:
    """Pide capture_game_view al bridge y devuelve su resultado (pngBase64, width, height, file...)."""
    body = json.dumps({"command": "capture_game_view", "params": {}}).encode("utf-8")
    request = urllib.request.Request(
        f"http://{BRIDGE_HOST}:{port}/command",
        data=body,
        headers={"Content-Type": "application/json"},
        method="POST",
    )
    try:
        with urllib.request.urlopen(request, timeout=timeout) as response:
            payload = json.loads(response.read().decode("utf-8"))
    except (urllib.error.URLError, OSError, ValueError) as exc:
        raise MeasureError(f"no hay respuesta del bridge en el puerto {port} ({exc})") from exc
    if not payload.get("ok"):
        raise MeasureError(f"el bridge no pudo capturar: {payload.get('error')}")
    return payload["result"]


def measure(mockup: bytes, rendered: bytes) -> dict[str, Any]:
    """SSIM y diferencia de pixel entre el mockup y la captura, igual que compare_to_target."""
    try:
        aligned = align_reference(mockup, rendered)
        ssim = ssim_unit(aligned, rendered)
        diff = pixel_diff(aligned, rendered)
    except ValueError as exc:
        raise MeasureError(str(exc)) from exc
    return {
        "format_version": MEASURE_FORMAT_VERSION,
        "ssim": ssim,
        "pixel_diff": max(0.0, min(1.0, diff)),
        "threshold": 0.95,
    }


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(description="Mide el SSIM de la UI en Unity frente a un mockup.")
    parser.add_argument("--mockup", required=True, type=Path, help="ruta absoluta del mockup (PNG o JPG)")
    parser.add_argument("--port", type=int, default=6400, help="puerto del bridge del Editor")
    parser.add_argument("--capture-out", type=Path, help="guarda la captura medida en este PNG")
    parser.add_argument("--from-png", type=Path, help="mide esta captura en vez de pedirla al bridge")
    return parser


def run(args: argparse.Namespace) -> dict[str, Any]:
    try:
        mockup = args.mockup.read_bytes()
    except OSError as exc:
        raise MeasureError(f"no puedo leer el mockup {args.mockup}: {exc}") from exc

    if args.from_png is not None:
        rendered = args.from_png.read_bytes()
        capture_info: dict[str, Any] = {"file": str(args.from_png)}
    else:
        capture = bridge_capture(args.port)
        try:
            rendered = base64.b64decode(capture["pngBase64"])
        except (KeyError, TypeError, ValueError) as exc:
            raise MeasureError(f"la captura del bridge no trae pngBase64 valido ({exc})") from exc
        capture_info = {"file": capture.get("file"), "width": capture.get("width"), "height": capture.get("height")}

    if args.capture_out is not None:
        args.capture_out.parent.mkdir(parents=True, exist_ok=True)
        args.capture_out.write_bytes(rendered)

    result = measure(mockup, rendered)
    result.update(capture_info)
    return result


def main(argv: list[str] | None = None) -> int:
    args = build_parser().parse_args(argv)
    try:
        result = run(args)
    except MeasureError as exc:
        print(json.dumps({"error": str(exc)}, ensure_ascii=False))
        return 1
    print(json.dumps(result, ensure_ascii=False))
    return 0


if __name__ == "__main__":
    sys.exit(main())
