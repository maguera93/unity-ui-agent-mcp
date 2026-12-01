"""Tests de Evals~/validate_cases.py. Ejecutar desde la raiz del repo:

    python -m pytest "Evals~/tests" -q
"""

from __future__ import annotations

import json
import struct
import sys
import zlib
from pathlib import Path

import pytest

EVALS = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(EVALS))

import validate_cases as vc  # noqa: E402


def make_png(path: Path, width: int, height: int) -> None:
    """PNG minimo valido (1 pixel de relleno) con la resolucion pedida en IHDR."""
    sig = b"\x89PNG\r\n\x1a\n"

    def chunk(tag: bytes, body: bytes) -> bytes:
        return struct.pack(">I", len(body)) + tag + body + struct.pack(">I", zlib.crc32(tag + body) & 0xFFFFFFFF)

    ihdr = struct.pack(">IIBBBBB", width, height, 8, 2, 0, 0, 0)
    raw = b"\x00" + b"\x00\x00\x00" * width  # una fila de filtros + pixeles negros
    data = b"".join(raw for _ in range(height))
    path.write_bytes(sig + chunk(b"IHDR", ihdr) + chunk(b"IDAT", zlib.compress(data)) + chunk(b"IEND", b""))


def valid_case(root: Path, cid: str = "case-x", w: int = 4, h: int = 3) -> Path:
    d = root / cid
    d.mkdir(parents=True)
    make_png(d / "mockup.png", w, h)
    data = {
        "id": cid,
        "mockup": "mockup.png",
        "resolution": {"width": w, "height": h},
        "notes": "nota",
        "origin": {"type": "generado", "source": "script"},
        "license": "MIT",
    }
    (d / "case.json").write_text(json.dumps(data), encoding="utf-8")
    return d


def set_field(case_dir: Path, key: str, value) -> None:
    f = case_dir / "case.json"
    data = json.loads(f.read_text(encoding="utf-8"))
    if value is ...:
        data.pop(key, None)
    else:
        data[key] = value
    f.write_text(json.dumps(data), encoding="utf-8")


# --- casos reales -----------------------------------------------------------

def test_real_cases_are_valid():
    assert vc.validate(vc.DEFAULT_CASES) == []


def test_cli_exit_zero_on_real_cases(capsys):
    assert vc.main(["--cases-dir", str(vc.DEFAULT_CASES)]) == 0
    assert "OK: 10 casos validos" in capsys.readouterr().out


# --- casos sinteticos -------------------------------------------------------

def test_valid_synthetic_case_passes(tmp_path):
    valid_case(tmp_path)
    assert vc.validate(tmp_path) == []


def test_missing_case_json(tmp_path):
    d = valid_case(tmp_path)
    (d / "case.json").unlink()
    errors = vc.validate(tmp_path)
    assert any("falta case.json" in e for e in errors)


def test_invalid_json(tmp_path):
    d = valid_case(tmp_path)
    (d / "case.json").write_text("{no json", encoding="utf-8")
    errors = vc.validate(tmp_path)
    assert any("no es JSON valido" in e for e in errors)


@pytest.mark.parametrize("field", ["id", "resolution", "notes", "origin", "license"])
def test_missing_required_field(tmp_path, field):
    d = valid_case(tmp_path)
    set_field(d, field, ...)
    errors = vc.validate(tmp_path)
    assert any(f"falta el campo obligatorio '{field}'" in e for e in errors)


def test_empty_notes_counts_as_missing(tmp_path):
    d = valid_case(tmp_path)
    set_field(d, "notes", "")
    assert any("'notes'" in e for e in vc.validate(tmp_path))


def test_id_must_match_folder(tmp_path):
    d = valid_case(tmp_path)
    set_field(d, "id", "otro-id")
    assert any("no coincide con el nombre de la carpeta" in e for e in vc.validate(tmp_path))


def test_duplicate_id_is_error(tmp_path):
    valid_case(tmp_path, "case-a")
    d2 = valid_case(tmp_path, "case-b")
    set_field(d2, "id", "case-a")
    assert any("duplicado" in e for e in vc.validate(tmp_path))


def test_png_size_mismatch(tmp_path):
    d = valid_case(tmp_path, w=4, h=3)
    set_field(d, "resolution", {"width": 5, "height": 3})
    errors = vc.validate(tmp_path)
    assert any("mide 4x3 pero la ficha dice 5x3" in e for e in errors)


def test_missing_mockup_png(tmp_path):
    d = valid_case(tmp_path)
    (d / "mockup.png").unlink()
    assert any("no existe el mockup" in e for e in vc.validate(tmp_path))


def test_mockup_not_png(tmp_path):
    d = valid_case(tmp_path)
    (d / "mockup.png").write_bytes(b"esto no es un png, es texto de relleno")
    assert any("no es un PNG valido" in e or "no se puede leer" in e for e in vc.validate(tmp_path))


@pytest.mark.parametrize("res", [{"width": 0, "height": 3}, {"width": "4", "height": 3},
                                 {"width": True, "height": 3}, {"width": 4}, "4x3"])
def test_bad_resolution(tmp_path, res):
    d = valid_case(tmp_path)
    set_field(d, "resolution", res)
    assert any("resolution" in e for e in vc.validate(tmp_path))


def test_origin_needs_type_and_source(tmp_path):
    d = valid_case(tmp_path)
    set_field(d, "origin", {"type": "generado"})
    assert any("'origin.source'" in e for e in vc.validate(tmp_path))


def test_empty_license_is_error(tmp_path):
    d = valid_case(tmp_path)
    set_field(d, "license", "   ")
    assert any("'license'" in e for e in vc.validate(tmp_path))


def test_missing_cases_dir(tmp_path):
    assert vc.validate(tmp_path / "no-existe") != []


def test_cli_exit_one_on_errors(tmp_path, capsys):
    d = valid_case(tmp_path)
    set_field(d, "notes", ...)
    assert vc.main(["--cases-dir", str(tmp_path)]) == 1
    assert "ERROR" in capsys.readouterr().err


def test_png_size_reads_header_only(tmp_path):
    p = tmp_path / "x.png"
    make_png(p, 1536, 2048)
    assert vc.png_size(p) == (1536, 2048)
