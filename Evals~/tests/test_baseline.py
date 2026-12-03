"""Tests de la linea base y la comparacion de Evals~/report.py. Ejecutar desde la raiz del repo:

    python -m pytest "Evals~/tests" -q
"""

from __future__ import annotations

import json
import sys
from pathlib import Path

import pytest

EVALS = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(EVALS))

import report as rp  # noqa: E402
from test_report import dry_case, make_case, make_summary, write_run  # noqa: E402

BASELINE_FILE = EVALS / "baseline.json"


def real_report(cases, threshold=0.95):
    return rp.build_report(make_summary(cases, threshold=threshold))


def test_baseline_from_dry_run_is_provisional(tmp_path):
    report = rp.build_report(make_summary([dry_case("d1")], dry_run=True))
    base = rp.make_baseline(report)
    assert base["provisional"] is True
    assert base["cases"]["d1"]["ssim"] is None
    assert base["cases"]["d1"]["passed"] is None


def test_baseline_from_real_run_is_not_provisional_unless_forced():
    report = real_report([make_case("a")])
    assert rp.make_baseline(report)["provisional"] is False
    assert rp.make_baseline(report, provisional=True)["provisional"] is True


def test_baseline_roundtrip_through_file(tmp_path):
    report = real_report([make_case("a", ssim=0.96)])
    path = tmp_path / "b.json"
    path.write_text(json.dumps(rp.make_baseline(report)), encoding="utf-8")
    loaded = rp.load_baseline(path)
    assert loaded["cases"]["a"]["ssim"] == 0.96
    assert loaded["aggregate"]["success_rate"] == 1.0


def test_load_baseline_rejects_bad_version(tmp_path):
    path = tmp_path / "b.json"
    path.write_text(json.dumps({"baseline_version": 9, "cases": {}, "aggregate": {}}), encoding="utf-8")
    with pytest.raises(rp.ReportError, match="baseline_version"):
        rp.load_baseline(path)


def test_load_baseline_rejects_unreadable(tmp_path):
    path = tmp_path / "b.json"
    path.write_text("{no", encoding="utf-8")
    with pytest.raises(rp.ReportError, match="no se puede leer"):
        rp.load_baseline(path)


def test_compare_deltas_per_case_and_aggregate():
    base_report = real_report([make_case("a", ssim=0.95, rounds=4, duration_s=100.0, tool_calls=10,
                                         tokens={"total": 1000, "input": 1, "output": 1,
                                                 "cache_read": 0, "cache_creation": 0})])
    baseline = rp.make_baseline(base_report)
    current = real_report([make_case("a", ssim=0.97, rounds=3, duration_s=90.0, tool_calls=12,
                                     tokens={"total": 1100, "input": 1, "output": 1,
                                             "cache_read": 0, "cache_creation": 0})])
    cmp = rp.compare(current, baseline)
    c = cmp["cases"][0]
    assert c["in_baseline"] is True
    assert c["delta"]["ssim"] == pytest.approx(0.02)
    assert c["delta"]["rounds"] == -1
    assert c["delta"]["duration_s"] == -10.0
    assert c["delta"]["tool_calls"] == 2
    assert c["delta"]["tokens_total"] == 100
    assert cmp["aggregate"]["ssim_mean"]["delta"] == pytest.approx(0.02)
    assert cmp["aggregate"]["success_rate"]["delta"] == 0.0


def test_case_missing_from_baseline_is_flagged_not_compared():
    baseline = rp.make_baseline(real_report([make_case("a")]))
    cmp = rp.compare(real_report([make_case("a"), make_case("nuevo")]), baseline)
    nuevo = [c for c in cmp["cases"] if c["id"] == "nuevo"][0]
    assert nuevo == {"id": "nuevo", "in_baseline": False}


def test_case_only_in_baseline_is_listed():
    baseline = rp.make_baseline(real_report([make_case("a"), make_case("viejo")]))
    cmp = rp.compare(real_report([make_case("a")]), baseline)
    assert cmp["cases_only_in_baseline"] == ["viejo"]


def test_dry_run_against_real_baseline_gives_no_deltas():
    baseline = rp.make_baseline(real_report([make_case("a")]))
    cmp = rp.compare(rp.build_report(make_summary([dry_case("a")], dry_run=True)), baseline)
    assert cmp["cases"][0]["delta"]["ssim"] is None
    assert cmp["aggregate"]["ssim_mean"]["delta"] is None


def test_markdown_shows_comparison_and_provisional_warning():
    baseline = rp.make_baseline(rp.build_report(make_summary([dry_case("a")], dry_run=True)))
    report = rp.build_report(make_summary([make_case("a")]), baseline=baseline)
    md = rp.to_markdown(report)
    assert "## Frente a la linea base" in md
    assert "PROVISIONAL" in md
    assert "| a |" in md


def test_markdown_without_baseline_has_no_comparison_section():
    assert "linea base" not in rp.to_markdown(real_report([make_case("a")]))


def test_cli_write_then_compare(tmp_path, capsys):
    run = write_run(tmp_path, make_summary([make_case("a", ssim=0.96)]))
    base = tmp_path / "base.json"
    assert rp.main([str(run), "--write-baseline", str(base)]) == 0
    assert json.loads(base.read_text(encoding="utf-8"))["provisional"] is False
    out = tmp_path / "cmp.json"
    assert rp.main([str(run), "--baseline", str(base), "--json", str(out)]) == 0
    data = json.loads(out.read_text(encoding="utf-8"))
    assert data["comparison"]["cases"][0]["delta"]["ssim"] == 0.0


def test_cli_bad_baseline_returns_error(tmp_path, capsys):
    run = write_run(tmp_path, make_summary([make_case("a")]))
    bad = tmp_path / "bad.json"
    bad.write_text("{}", encoding="utf-8")
    assert rp.main([str(run), "--baseline", str(bad)]) == 1
    assert "ERROR" in capsys.readouterr().err


def test_cli_provisional_flag(tmp_path):
    run = write_run(tmp_path, make_summary([make_case("a")]))
    base = tmp_path / "base.json"
    assert rp.main([str(run), "--write-baseline", str(base), "--provisional"]) == 0
    assert json.loads(base.read_text(encoding="utf-8"))["provisional"] is True


def test_committed_baseline_matches_case_folders():
    """La linea base versionada debe cubrir exactamente los casos de Evals~/cases/."""
    assert BASELINE_FILE.is_file(), "falta Evals~/baseline.json"
    base = rp.load_baseline(BASELINE_FILE)
    folders = {p.name for p in (EVALS / "cases").iterdir() if (p / "case.json").is_file()}
    assert set(base["cases"]) == folders
    # Desde 4243d65 la linea base viene de una ejecucion real, no de un dry-run.
    assert base["provisional"] is False
    assert base["source"]["dry_run"] is False
    assert all(c["ssim"] is not None for c in base["cases"].values())
