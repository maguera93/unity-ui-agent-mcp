"""Tests de Evals~/report.py. Ejecutar desde la raiz del repo:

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


def make_case(cid: str, **over) -> dict:
    base = {
        "id": cid,
        "mode": "real",
        "dry_run": False,
        "success": True,
        "ssim": 0.97,
        "ssim_reported": 0.96,
        "rounds": 3,
        "duration_s": 60.0,
        "tool_calls": 12,
        "tool_calls_by_name": {"set_target_design": 1},
        "tokens": {"input": 100, "output": 50, "cache_read": 10, "cache_creation": 5, "total": 165},
        "num_turns": 8,
        "exit_code": 0,
        "timed_out": False,
        "errors": [],
        "agent_result": None,
        "scene_reset": None,
    }
    base.update(over)
    return base


def dry_case(cid: str) -> dict:
    return make_case(cid, mode="dry-run", dry_run=True, success=None, ssim=None, ssim_reported=None,
                     rounds=None, duration_s=0.0, tool_calls=0, num_turns=0,
                     tokens={"input": 0, "output": 0, "cache_read": 0, "cache_creation": 0, "total": 0},
                     errors=["dry-run: no se ejecuto el agente ni Unity"])


def make_summary(cases: list[dict], dry_run: bool = False, threshold: float = 0.95) -> dict:
    return {
        "format_version": 2,
        "dry_run": dry_run,
        "started_at": "2026-12-01T10:00:00+00:00",
        "finished_at": "2026-12-01T11:00:00+00:00",
        "similarity_threshold": threshold,
        "max_rounds": 8,
        "summary": {},
        "cases": cases,
    }


def write_run(tmp_path: Path, summary: dict) -> Path:
    run = tmp_path / "run"
    run.mkdir()
    (run / "summary.json").write_text(json.dumps(summary), encoding="utf-8")
    return run


# --- entrada ----------------------------------------------------------------

def test_load_summary_from_directory_and_file(tmp_path):
    run = write_run(tmp_path, make_summary([make_case("a")]))
    assert rp.load_summary(run)["cases"][0]["id"] == "a"
    assert rp.load_summary(run / "summary.json")["format_version"] == 2


def test_load_summary_rejects_other_format_version(tmp_path):
    summary = make_summary([make_case("a")])
    summary["format_version"] = 1
    run = write_run(tmp_path, summary)
    with pytest.raises(rp.ReportError, match="format_version"):
        rp.load_summary(run)


def test_load_summary_missing_file(tmp_path):
    with pytest.raises(rp.ReportError, match="no existe"):
        rp.load_summary(tmp_path / "vacio")


def test_load_summary_invalid_json(tmp_path):
    run = tmp_path / "run"
    run.mkdir()
    (run / "summary.json").write_text("{roto", encoding="utf-8")
    with pytest.raises(rp.ReportError, match="no es JSON"):
        rp.load_summary(run)


def test_load_summary_without_cases(tmp_path):
    summary = make_summary([])
    del summary["cases"]
    with pytest.raises(rp.ReportError, match="cases"):
        rp.load_summary(write_run(tmp_path, summary))


# --- casos ------------------------------------------------------------------

def test_dry_run_cases_are_not_evaluated_not_failures():
    rows = [rp.case_row(dry_case("d"), 0.95)]
    assert rows[0]["status"] == "no evaluado"
    assert rows[0]["passed"] is None
    agg = rp.aggregate(rows)
    assert agg["cases_evaluated"] == 0
    assert agg["cases_failed"] == 0
    assert agg["cases_not_evaluated"] == 1
    assert agg["success_rate"] is None
    assert agg["ssim"]["n"] == 0 and agg["ssim"]["mean"] is None


def test_unevaluated_row_hides_placeholder_metrics():
    row = rp.case_row(dry_case("d"), 0.95)
    assert row["tool_calls"] is None and row["tokens_total"] is None and row["duration_s"] is None


def test_dry_run_metrics_do_not_leak_into_aggregates():
    # Los 0 de tokens/tools de un dry-run no deben bajar las medias.
    summary = make_summary([dry_case("d1"), make_case("r1", ssim=0.98, tool_calls=10)])
    report = rp.build_report(summary)
    agg = report["aggregate"]
    assert agg["tool_calls"]["n"] == 1
    assert agg["tool_calls"]["mean"] == 10
    assert agg["tokens_total"]["mean"] == 165


def test_threshold_pass_and_fail():
    ok = rp.case_row(make_case("ok", ssim=0.95), 0.95)
    bad = rp.case_row(make_case("bad", ssim=0.9499, success=False), 0.95)
    assert ok["passed"] is True and ok["status"] == "ok"
    assert bad["passed"] is False and bad["status"] == "bajo umbral"


def test_success_without_ssim_is_flagged():
    row = rp.case_row(make_case("x", ssim=None), 0.95)
    assert row["status"] == "sin SSIM"
    assert row["passed"] is False  # evaluado sin SSIM = fallo


def test_evaluated_case_without_ssim_counts_as_failure_in_rate():
    # Si el agente cae en casos sin SSIM, la tasa no debe subir.
    cases = [make_case("ok", ssim=0.96)]
    cases += [make_case(f"caida-{i}", ssim=None, success=False, exit_code=1, timed_out=False)
              for i in range(3)]
    agg = rp.build_report(make_summary(cases))["aggregate"]
    assert agg["cases_evaluated"] == 4
    assert agg["cases_passed"] == 1
    assert agg["cases_failed"] == 3
    assert agg["success_rate"] == 0.25


def test_only_unevaluated_cases_give_no_rate():
    agg = rp.build_report(make_summary([dry_case("d1"), dry_case("d2")], dry_run=True))["aggregate"]
    assert agg["success_rate"] is None
    assert agg["cases_failed"] == 0


def test_timeout_with_high_ssim_does_not_pass():
    row = rp.case_row(make_case("t", ssim=0.96, success=False, timed_out=True), 0.95)
    assert row["passed"] is False
    assert row["status"] == "timeout"
    agg = rp.build_report(make_summary([make_case("t", ssim=0.96, success=False, timed_out=True)]))["aggregate"]
    assert agg["cases_passed"] == 0
    assert agg["success_rate"] == 0.0


def test_nonzero_exit_with_high_ssim_does_not_pass():
    row = rp.case_row(make_case("e", ssim=0.97, success=False, exit_code=2), 0.95)
    assert row["passed"] is False
    assert row["status"] == "error de salida"


def test_missing_tokens_are_none_not_zero():
    row = rp.case_row(make_case("x", tokens=None), 0.95)
    assert row["tokens_total"] is None


def test_bool_is_not_a_number():
    row = rp.case_row(make_case("x", rounds=True), 0.95)
    assert row["rounds"] is None


# --- agregados --------------------------------------------------------------

def test_aggregate_values_on_evaluated_cases():
    cases = [
        make_case("a", ssim=0.96, rounds=2, duration_s=30.0, tool_calls=10,
                  tokens={"input": 1, "output": 1, "cache_read": 0, "cache_creation": 0, "total": 100}),
        make_case("b", ssim=0.90, success=False, rounds=8, duration_s=90.0, tool_calls=20,
                  tokens={"input": 2, "output": 2, "cache_read": 0, "cache_creation": 0, "total": 300}),
    ]
    agg = rp.build_report(make_summary(cases))["aggregate"]
    assert agg["cases_evaluated"] == 2
    assert agg["cases_passed"] == 1 and agg["cases_failed"] == 1
    assert agg["success_rate"] == 0.5
    assert agg["ssim"]["min"] == 0.9 and agg["ssim"]["max"] == 0.96
    assert agg["ssim"]["mean"] == pytest.approx(0.93)
    assert agg["rounds"]["mean"] == 5
    assert agg["duration_s"]["sum"] == 120.0
    assert agg["tool_calls"]["sum"] == 30
    assert agg["tokens_total"]["sum"] == 400


def test_threshold_override_changes_success_rate():
    cases = [make_case("a", ssim=0.96), make_case("b", ssim=0.90, success=False)]
    assert rp.build_report(make_summary(cases), threshold=0.85)["aggregate"]["success_rate"] == 1.0
    assert rp.build_report(make_summary(cases))["threshold"] == 0.95


def test_threshold_defaults_to_summary_value():
    report = rp.build_report(make_summary([make_case("a")], threshold=0.9))
    assert report["threshold"] == 0.9


# --- markdown y CLI ---------------------------------------------------------

def test_markdown_lists_every_case_and_marks_dry_run(tmp_path):
    summary = make_summary([dry_case("d1"), make_case("r1")], dry_run=True)
    md = rp.to_markdown(rp.build_report(summary))
    assert "| d1 | no evaluado |" in md
    assert "| r1 | ok |" in md
    assert "dry-run" in md
    assert "Ningun caso evaluado" not in md


def test_markdown_all_dry_run_says_nothing_to_aggregate():
    md = rp.to_markdown(rp.build_report(make_summary([dry_case("d1")], dry_run=True)))
    assert "Ningun caso evaluado" in md


def test_cli_writes_md_and_json(tmp_path, capsys):
    run = write_run(tmp_path, make_summary([make_case("a"), dry_case("d")]))
    md, js = tmp_path / "r.md", tmp_path / "r.json"
    assert rp.main([str(run), "--md", str(md), "--json", str(js)]) == 0
    assert md.read_text(encoding="utf-8").startswith("# Informe de evaluacion")
    data = json.loads(js.read_text(encoding="utf-8"))
    assert data["aggregate"]["cases_total"] == 2
    assert data["aggregate"]["cases_not_evaluated"] == 1
    assert capsys.readouterr().out == ""


def test_cli_prints_markdown_to_stdout(tmp_path, capsys):
    run = write_run(tmp_path, make_summary([make_case("a")]))
    assert rp.main([str(run)]) == 0
    assert "| a | ok |" in capsys.readouterr().out


def test_cli_error_exit_code(tmp_path, capsys):
    summary = make_summary([make_case("a")])
    summary["format_version"] = 1
    assert rp.main([str(write_run(tmp_path, summary))]) == 1
    assert "ERROR" in capsys.readouterr().err


def test_report_is_deterministic(tmp_path):
    run = write_run(tmp_path, make_summary([make_case("a"), make_case("b", ssim=0.5, success=False)]))
    first = rp.to_markdown(rp.build_report(rp.load_summary(run)))
    second = rp.to_markdown(rp.build_report(rp.load_summary(run)))
    assert first == second
