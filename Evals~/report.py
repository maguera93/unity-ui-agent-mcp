#!/usr/bin/env python3
"""Informe de una ejecucion de run_eval.py: metricas por caso y agregadas.

Lee <carpeta>/summary.json (format_version 2) y genera:
  - Markdown (por defecto a stdout o --md <fichero>)
  - JSON (--json <fichero>), con las mismas cifras para comparar ejecuciones

Metricas por caso: SSIM medido (la nota oficial), SSIM declarado por el agente,
rondas, duracion, llamadas a tools, tokens, numero de turnos y exito frente al umbral.

Criterios:
  - Un caso con success null (dry-run) es "no evaluado": no entra en ningun agregado ni
    cuenta como fallo.
  - "exito" = ssim medido >= umbral (por defecto el de summary.json, 0.95).
  - Los agregados de SSIM, rondas, tiempo, tools y tokens usan solo casos evaluados.

Uso (desde la raiz del repo):
    python Evals~/report.py <carpeta-de-run>
    python Evals~/report.py <carpeta-de-run> --md informe.md --json informe.json
    python Evals~/report.py <carpeta-de-run> --threshold 0.95
"""

from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path
from typing import Any

SUPPORTED_FORMAT_VERSION = 2
DEFAULT_THRESHOLD = 0.95
BASELINE_VERSION = 1
# Metricas por caso que entran en la linea base y en la comparacion.
CASE_METRICS = ("ssim", "rounds", "duration_s", "tool_calls", "tokens_total")
# Agregados planos (clave -> origen) que entran en la linea base y en la comparacion.
AGG_KEYS = ("success_rate", "ssim_mean", "rounds_mean", "duration_s_mean", "tool_calls_mean", "tokens_total_mean")


class ReportError(Exception):
    """La entrada no es una ejecucion de run_eval.py valida."""


def load_summary(path: Path) -> dict[str, Any]:
    """Acepta la carpeta de la ejecucion o directamente su summary.json."""
    summary_file = path / "summary.json" if path.is_dir() else path
    if not summary_file.is_file():
        raise ReportError(f"no existe {summary_file}")
    try:
        data = json.loads(summary_file.read_text(encoding="utf-8"))
    except json.JSONDecodeError as exc:
        raise ReportError(f"{summary_file} no es JSON valido ({exc})") from exc
    if not isinstance(data, dict):
        raise ReportError(f"{summary_file} debe contener un objeto JSON")
    version = data.get("format_version")
    if version != SUPPORTED_FORMAT_VERSION:
        raise ReportError(
            f"format_version {version!r} no soportado (se espera {SUPPORTED_FORMAT_VERSION}); "
            "regenera la ejecucion con run_eval.py actual"
        )
    if not isinstance(data.get("cases"), list):
        raise ReportError(f"{summary_file} no tiene la lista 'cases'")
    return data


def _num(value: Any) -> float | None:
    if isinstance(value, bool) or not isinstance(value, (int, float)):
        return None
    return float(value)


def case_row(case: dict[str, Any], threshold: float) -> dict[str, Any]:
    """Fila de metricas de un caso. Sin ssim ni exito si el caso no fue evaluado."""
    evaluated = case.get("success") is not None
    tokens = case.get("tokens") or {}
    ssim = _num(case.get("ssim"))
    row: dict[str, Any] = {
        "id": case.get("id"),
        "evaluated": evaluated,
        "success_runner": case.get("success"),
        "ssim": ssim,
        "ssim_reported": _num(case.get("ssim_reported")),
        "passed": None,  # se fija abajo, solo para casos evaluados
        "rounds": _num(case.get("rounds")),
        "duration_s": _num(case.get("duration_s")),
        "tool_calls": _num(case.get("tool_calls")),
        "tokens_total": _num(tokens.get("total")),
        "tokens_input": _num(tokens.get("input")),
        "tokens_output": _num(tokens.get("output")),
        "num_turns": _num(case.get("num_turns")),
        "exit_code": case.get("exit_code"),
        "timed_out": bool(case.get("timed_out")),
        "errors": len(case.get("errors") or []),
    }
    if not evaluated:
        # Los ceros del dry-run son marcadores, no medidas: no se muestran.
        for key in ("duration_s", "tool_calls", "tokens_total", "tokens_input", "tokens_output", "num_turns"):
            row[key] = None
        row["status"] = "no evaluado"
    else:
        # Mismo criterio que run_eval.py: exito = SSIM >= umbral, sin timeout y con exit_code 0.
        row["passed"] = bool(ssim is not None and ssim >= threshold
                             and not row["timed_out"] and row["exit_code"] == 0)
        if row["timed_out"]:
            row["status"] = "timeout"
        elif row["exit_code"] != 0:
            row["status"] = "error de salida"
        elif ssim is None:
            row["status"] = "sin SSIM"
        else:
            row["status"] = "ok" if row["passed"] else "bajo umbral"
    return row


def _stats(values: list[float]) -> dict[str, float | int | None]:
    if not values:
        return {"n": 0, "sum": None, "mean": None, "min": None, "max": None}
    return {
        "n": len(values),
        "sum": round(sum(values), 6),
        "mean": round(sum(values) / len(values), 6),
        "min": round(min(values), 6),
        "max": round(max(values), 6),
    }


def aggregate(rows: list[dict[str, Any]]) -> dict[str, Any]:
    """Agregados sobre los casos evaluados."""
    ev = [r for r in rows if r["evaluated"]]
    with_ssim = [r for r in ev if r["ssim"] is not None]
    # El denominador es todo caso evaluado: un caso sin SSIM cuenta como fallo, no desaparece.
    passed = [r for r in ev if r["passed"]]

    def col(key: str, source: list[dict[str, Any]]) -> list[float]:
        return [r[key] for r in source if r[key] is not None]

    return {
        "cases_total": len(rows),
        "cases_evaluated": len(ev),
        "cases_not_evaluated": len(rows) - len(ev),
        "cases_passed": len(passed),
        "cases_failed": len(ev) - len(passed),
        "success_rate": round(len(passed) / len(ev), 6) if ev else None,
        "ssim": _stats(col("ssim", with_ssim)),
        "ssim_reported": _stats(col("ssim_reported", ev)),
        "rounds": _stats(col("rounds", ev)),
        "duration_s": _stats(col("duration_s", ev)),
        "tool_calls": _stats(col("tool_calls", ev)),
        "tokens_total": _stats(col("tokens_total", ev)),
        "tokens_input": _stats(col("tokens_input", ev)),
        "tokens_output": _stats(col("tokens_output", ev)),
        "num_turns": _stats(col("num_turns", ev)),
    }


def build_report(
    summary: dict[str, Any],
    threshold: float | None = None,
    baseline: dict[str, Any] | None = None,
) -> dict[str, Any]:
    thr = float(threshold) if threshold is not None else float(summary.get("similarity_threshold", DEFAULT_THRESHOLD))
    rows = [case_row(c, thr) for c in summary["cases"]]
    report: dict[str, Any] = {
        "report_version": 1,
        "source": {
            "format_version": summary.get("format_version"),
            "dry_run": bool(summary.get("dry_run")),
            "started_at": summary.get("started_at"),
            "finished_at": summary.get("finished_at"),
            "max_rounds": summary.get("max_rounds"),
        },
        "threshold": thr,
        "cases": rows,
        "aggregate": aggregate(rows),
    }
    if baseline is not None:
        report["comparison"] = compare(report, baseline)
    return report


# ----------------------------------------------------------- Linea base

def agg_flat(agg: dict[str, Any]) -> dict[str, float | None]:
    """Agregados en forma plana: success_rate y medias de cada metrica."""
    return {
        "success_rate": agg["success_rate"],
        "ssim_mean": agg["ssim"]["mean"],
        "rounds_mean": agg["rounds"]["mean"],
        "duration_s_mean": agg["duration_s"]["mean"],
        "tool_calls_mean": agg["tool_calls"]["mean"],
        "tokens_total_mean": agg["tokens_total"]["mean"],
    }


def make_baseline(report: dict[str, Any], provisional: bool = False) -> dict[str, Any]:
    """Linea base a partir de un informe. Es provisional si la ejecucion es dry-run o si se pide."""
    cases = {
        r["id"]: {**{m: r[m] for m in CASE_METRICS}, "passed": r["passed"]}
        for r in report["cases"]
    }
    return {
        "baseline_version": BASELINE_VERSION,
        "provisional": bool(provisional or report["source"]["dry_run"]),
        "threshold": report["threshold"],
        "source": {
            "format_version": report["source"]["format_version"],
            "dry_run": report["source"]["dry_run"],
            "started_at": report["source"]["started_at"],
        },
        "cases": cases,
        "aggregate": agg_flat(report["aggregate"]),
    }


def load_baseline(path: Path) -> dict[str, Any]:
    try:
        data = json.loads(path.read_text(encoding="utf-8"))
    except (OSError, json.JSONDecodeError) as exc:
        raise ReportError(f"linea base {path} no se puede leer ({exc})") from exc
    if not isinstance(data, dict) or data.get("baseline_version") != BASELINE_VERSION:
        raise ReportError(f"linea base {path}: baseline_version no soportado (se espera {BASELINE_VERSION})")
    if not isinstance(data.get("cases"), dict) or not isinstance(data.get("aggregate"), dict):
        raise ReportError(f"linea base {path}: faltan 'cases' o 'aggregate'")
    return data


def _delta(current: float | None, base: float | None) -> float | None:
    if current is None or base is None:
        return None
    return round(current - base, 6)


def compare(report: dict[str, Any], baseline: dict[str, Any]) -> dict[str, Any]:
    """Deltas (actual - linea base) por caso y en agregados. None si falta un lado."""
    base_cases = baseline["cases"]
    current_ids = {r["id"] for r in report["cases"]}
    cases = []
    for r in report["cases"]:
        b = base_cases.get(r["id"])
        if b is None:
            cases.append({"id": r["id"], "in_baseline": False})
            continue
        cases.append({
            "id": r["id"],
            "in_baseline": True,
            "current": {m: r[m] for m in CASE_METRICS},
            "baseline": {m: b.get(m) for m in CASE_METRICS},
            "delta": {m: _delta(r[m], b.get(m)) for m in CASE_METRICS},
            "passed_before": b.get("passed"),
            "passed_now": r["passed"],
        })
    cur_agg = agg_flat(report["aggregate"])
    base_agg = baseline["aggregate"]
    return {
        "provisional": baseline["provisional"],
        "baseline_threshold": baseline.get("threshold"),
        "cases": cases,
        "cases_only_in_baseline": sorted(k for k in base_cases if k not in current_ids),
        "aggregate": {
            k: {"current": cur_agg[k], "baseline": base_agg.get(k), "delta": _delta(cur_agg[k], base_agg.get(k))}
            for k in AGG_KEYS
        },
    }


# ----------------------------------------------------------------- Markdown

def _fmt(value: Any, digits: int = 3) -> str:
    if value is None:
        return "-"
    if isinstance(value, bool):
        return "si" if value else "no"
    if isinstance(value, float):
        return f"{value:.{digits}f}"
    return str(value)


def to_markdown(report: dict[str, Any]) -> str:
    src = report["source"]
    agg = report["aggregate"]
    lines: list[str] = []
    lines.append("# Informe de evaluacion")
    lines.append("")
    mode = "dry-run (sin ejecutar agente, no evaluado)" if src["dry_run"] else "ejecucion real"
    lines.append(f"- Modo: {mode}")
    lines.append(f"- Inicio: {src['started_at'] or '-'}  Fin: {src['finished_at'] or '-'}")
    lines.append(f"- Umbral de exito (SSIM): {report['threshold']:.2f}  Rondas maximas: {src['max_rounds']}")
    lines.append(f"- Casos: {agg['cases_total']} total, {agg['cases_evaluated']} evaluados, "
                 f"{agg['cases_not_evaluated']} no evaluados")
    lines.append("")
    lines.append("## Por caso")
    lines.append("")
    lines.append("| Caso | Estado | SSIM | SSIM declarado | Rondas | Tiempo (s) | Tools | Tokens | Turnos | Errores |")
    lines.append("|---|---|---:|---:|---:|---:|---:|---:|---:|---:|")
    for r in report["cases"]:
        lines.append(
            f"| {r['id']} | {r['status']} | {_fmt(r['ssim'], 4)} | {_fmt(r['ssim_reported'], 4)} | "
            f"{_fmt(r['rounds'], 0)} | {_fmt(r['duration_s'], 1)} | {_fmt(r['tool_calls'], 0)} | "
            f"{_fmt(r['tokens_total'], 0)} | {_fmt(r['num_turns'], 0)} | {r['errors']} |"
        )
    lines.append("")
    lines.append("## Agregados (solo casos evaluados)")
    lines.append("")
    if agg["cases_evaluated"] == 0:
        lines.append("Ningun caso evaluado: no hay metricas que agregar.")
    else:
        rate = agg["success_rate"]
        lines.append(f"- Exito: {agg['cases_passed']}/{agg['cases_evaluated']} casos evaluados "
                     f"(tasa {_fmt(rate * 100 if rate is not None else None, 1)} %; "
                     f"los casos sin SSIM o con timeout cuentan como fallo)")
        lines.append("")
        lines.append("| Metrica | Media | Minimo | Maximo | Total | Casos |")
        lines.append("|---|---:|---:|---:|---:|---:|")
        labels = [
            ("ssim", "SSIM medido", 4), ("ssim_reported", "SSIM declarado", 4), ("rounds", "Rondas", 2),
            ("duration_s", "Tiempo (s)", 1), ("tool_calls", "Llamadas a tools", 1),
            ("tokens_total", "Tokens", 0), ("tokens_input", "Tokens entrada", 0),
            ("tokens_output", "Tokens salida", 0), ("num_turns", "Turnos", 1),
        ]
        for key, label, digits in labels:
            s = agg[key]
            lines.append(f"| {label} | {_fmt(s['mean'], digits)} | {_fmt(s['min'], digits)} | "
                         f"{_fmt(s['max'], digits)} | {_fmt(s['sum'], digits)} | {s['n']} |")
    if "comparison" in report:
        lines.extend(_comparison_markdown(report["comparison"]))
    lines.append("")
    return "\n".join(lines)


def _signed(value: float | None, digits: int = 3) -> str:
    return "-" if value is None else f"{value:+.{digits}f}"


def _comparison_markdown(cmp: dict[str, Any]) -> list[str]:
    lines = ["", "## Frente a la linea base", ""]
    if cmp["provisional"]:
        lines.append("> **Linea base PROVISIONAL**: los deltas son orientativos, no una referencia medida.")
        lines.append("")
    lines.append("| Caso | SSIM base | SSIM | Delta SSIM | Delta rondas | Delta tiempo (s) | Delta tools | Delta tokens |")
    lines.append("|---|---:|---:|---:|---:|---:|---:|---:|")
    for c in cmp["cases"]:
        if not c["in_baseline"]:
            lines.append(f"| {c['id']} | sin linea base | | | | | | |")
            continue
        d = c["delta"]
        lines.append(
            f"| {c['id']} | {_fmt(c['baseline']['ssim'], 4)} | {_fmt(c['current']['ssim'], 4)} | "
            f"{_signed(d['ssim'], 4)} | {_signed(d['rounds'], 0)} | {_signed(d['duration_s'], 1)} | "
            f"{_signed(d['tool_calls'], 0)} | {_signed(d['tokens_total'], 0)} |"
        )
    if cmp["cases_only_in_baseline"]:
        lines.append("")
        lines.append("Casos en la linea base y ausentes en este informe: " + ", ".join(cmp["cases_only_in_baseline"]))
    lines.append("")
    lines.append("| Agregado | Actual | Linea base | Delta |")
    lines.append("|---|---:|---:|---:|")
    for k, v in cmp["aggregate"].items():
        lines.append(f"| {k} | {_fmt(v['current'], 4)} | {_fmt(v['baseline'], 4)} | {_signed(v['delta'], 4)} |")
    return lines


# --------------------------------------------------------------------- CLI

def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("run", type=Path, help="carpeta de salida de run_eval.py (o su summary.json)")
    parser.add_argument("--threshold", type=float, default=None,
                        help="umbral de SSIM para contar exito (por defecto el de summary.json)")
    parser.add_argument("--md", type=Path, default=None, help="escribe el Markdown en este fichero")
    parser.add_argument("--json", type=Path, default=None, help="escribe el JSON en este fichero")
    parser.add_argument("--baseline", type=Path, default=None,
                        help="linea base (baseline.json) contra la que mostrar deltas")
    parser.add_argument("--write-baseline", type=Path, default=None,
                        help="escribe esta ejecucion como linea base (provisional si es dry-run)")
    parser.add_argument("--provisional", action="store_true",
                        help="marca la linea base escrita como provisional aunque la ejecucion sea real")
    args = parser.parse_args(argv)

    try:
        summary = load_summary(args.run)
        baseline = load_baseline(args.baseline) if args.baseline else None
    except ReportError as exc:
        print(f"ERROR {exc}", file=sys.stderr)
        return 1

    report = build_report(summary, args.threshold, baseline)
    if args.write_baseline:
        base = make_baseline(report, provisional=args.provisional)
        args.write_baseline.write_text(json.dumps(base, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
        print(f"Linea base escrita en {args.write_baseline} (provisional={base['provisional']})", file=sys.stderr)
    markdown = to_markdown(report)
    if args.md:
        args.md.write_text(markdown, encoding="utf-8")
    else:
        sys.stdout.write(markdown)
    if args.json:
        args.json.write_text(json.dumps(report, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    return 0


if __name__ == "__main__":
    sys.exit(main())
