#!/usr/bin/env python3
"""Valida las fichas de Evals~/cases/<id>/case.json y sus mockups.

Comprueba, por cada caso:
  - case.json existe, es JSON valido y tiene los campos obligatorios.
  - "id" coincide con el nombre de la carpeta y no se repite.
  - "resolution" tiene width y height enteros > 0.
  - el PNG indicado en "mockup" (por defecto mockup.png) existe.
  - el PNG mide exactamente lo que dice la ficha (se lee la cabecera IHDR, sin Pillow).
  - "origin" es un objeto con "type" y "source"; "license" es texto no vacio.

Sale con codigo 0 si todo esta bien y con 1 si hay errores (uno por linea).

Uso (desde la raiz del repo):
    python Evals~/validate_cases.py
    python Evals~/validate_cases.py --cases-dir Evals~/cases
"""

from __future__ import annotations

import argparse
import json
import struct
import sys
from pathlib import Path

REQUIRED = ("id", "resolution", "notes", "origin", "license")
PNG_SIGNATURE = b"\x89PNG\r\n\x1a\n"

HERE = Path(__file__).resolve().parent
DEFAULT_CASES = HERE / "cases"


def png_size(path: Path) -> tuple[int, int]:
    """Devuelve (ancho, alto) leyendo solo la cabecera IHDR del PNG."""
    with path.open("rb") as fh:
        head = fh.read(24)
    if len(head) < 24 or head[:8] != PNG_SIGNATURE or head[12:16] != b"IHDR":
        raise ValueError("no es un PNG valido")
    width, height = struct.unpack(">II", head[16:24])
    return width, height


def _check_case(case_dir: Path, seen_ids: dict[str, Path]) -> list[str]:
    errors: list[str] = []
    name = case_dir.name
    case_file = case_dir / "case.json"
    if not case_file.is_file():
        return [f"{name}: falta case.json"]

    try:
        data = json.loads(case_file.read_text(encoding="utf-8"))
    except (OSError, json.JSONDecodeError) as exc:
        return [f"{name}: case.json no es JSON valido ({exc})"]
    if not isinstance(data, dict):
        return [f"{name}: case.json debe ser un objeto JSON"]

    for field in REQUIRED:
        if field not in data or data[field] in (None, "", [], {}):
            errors.append(f"{name}: falta el campo obligatorio '{field}'")

    case_id = data.get("id")
    if isinstance(case_id, str):
        if case_id != name:
            errors.append(f"{name}: 'id' ({case_id}) no coincide con el nombre de la carpeta")
        if case_id in seen_ids:
            errors.append(f"{name}: 'id' duplicado (ya usado en {seen_ids[case_id].name})")
        else:
            seen_ids[case_id] = case_dir

    notes = data.get("notes")
    if "notes" in data and not isinstance(notes, str):
        errors.append(f"{name}: 'notes' debe ser texto")

    origin = data.get("origin")
    if "origin" in data:
        if not isinstance(origin, dict):
            errors.append(f"{name}: 'origin' debe ser un objeto")
        else:
            for sub in ("type", "source"):
                if not isinstance(origin.get(sub), str) or not origin.get(sub):
                    errors.append(f"{name}: 'origin.{sub}' falta o no es texto")

    license_ = data.get("license")
    if "license" in data and (not isinstance(license_, str) or not license_.strip()):
        errors.append(f"{name}: 'license' debe ser texto no vacio")

    resolution = data.get("resolution")
    res_ok = False
    if "resolution" in data:
        if not isinstance(resolution, dict):
            errors.append(f"{name}: 'resolution' debe ser un objeto con width y height")
        else:
            w, h = resolution.get("width"), resolution.get("height")
            if not (isinstance(w, int) and isinstance(h, int) and not isinstance(w, bool)
                    and not isinstance(h, bool) and w > 0 and h > 0):
                errors.append(f"{name}: 'resolution' necesita width y height enteros > 0")
            else:
                res_ok = True

    mockup_name = data.get("mockup", "mockup.png")
    mockup = case_dir / mockup_name
    if not mockup.is_file():
        errors.append(f"{name}: no existe el mockup '{mockup_name}'")
    elif res_ok:
        try:
            actual = png_size(mockup)
        except (OSError, ValueError) as exc:
            errors.append(f"{name}: {mockup_name} no se puede leer ({exc})")
        else:
            expected = (resolution["width"], resolution["height"])
            if actual != expected:
                errors.append(
                    f"{name}: {mockup_name} mide {actual[0]}x{actual[1]} "
                    f"pero la ficha dice {expected[0]}x{expected[1]}"
                )
    return errors


def validate(cases_dir: Path) -> list[str]:
    """Devuelve la lista de errores (vacia si todo es valido)."""
    if not cases_dir.is_dir():
        return [f"no existe el directorio de casos: {cases_dir}"]
    case_dirs = sorted(p for p in cases_dir.iterdir() if p.is_dir() and not p.name.startswith((".", "_")))
    if not case_dirs:
        return [f"no hay casos en {cases_dir}"]
    seen: dict[str, Path] = {}
    errors: list[str] = []
    for case_dir in case_dirs:
        errors.extend(_check_case(case_dir, seen))
    return errors


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--cases-dir", type=Path, default=DEFAULT_CASES)
    args = parser.parse_args(argv)

    errors = validate(args.cases_dir)
    for line in errors:
        print(f"ERROR {line}", file=sys.stderr)
    if errors:
        print(f"{len(errors)} error(es) en las fichas de casos", file=sys.stderr)
        return 1
    count = sum(1 for p in args.cases_dir.iterdir() if p.is_dir() and not p.name.startswith((".", "_")))
    print(f"OK: {count} casos validos en {args.cases_dir}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
