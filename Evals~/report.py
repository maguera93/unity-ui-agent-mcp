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
        "passed": (ssim >= threshold) if (evaluated and ssim is not None) else None,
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
    elif row["passed"] is None:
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
    passed = [r for r in with_ssim if r["passed"]]

    def col(key: str, source: list[dict[str, Any]]) -> list[float]:
        return [r[key] for r in source if r[key] is not None]

    return {
        "cases_total": len(rows),
        "cases_evaluated": len(ev),
        "cases_not_evaluated": len(rows) - len(ev),
        "cases_passed": len(passed),
        "cases_failed": len(with_ssim) - len(passed),
        "success_rate": round(len(passed) / len(with_ssim), 6) if with_ssim else None,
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


def build_report(summary: dict[str, Any], threshold: float | None = None) -> dict[str, Any]:
    thr = float(threshold) if threshold is not None else float(summary.get("similarity_threshold", DEFAULT_THRESHOLD))
    rows = [case_row(c, thr) for c in summary["cases"]]
    return {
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
        lines.append(f"- Exito: {agg['cases_passed']}/{agg['cases_passed'] + agg['cases_failed']} con SSIM "
                     f"(tasa {_fmt(rate * 100 if rate is not None else None, 1)} %)")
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
    lines.append("")
    return "\n".join(lines)


# --------------------------------------------------------------------- CLI

def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("run", type=Path, help="carpeta de salida de run_eval.py (o su summary.json)")
    parser.add_argument("--threshold", type=float, default=None,
                        help="umbral de SSIM para contar exito (por defecto el de summary.json)")
    parser.add_argument("--md", type=Path, default=None, help="escribe el Markdown en este fichero")
    parser.add_argument("--json", type=Path, default=None, help="escribe el JSON en este fichero")
    args = parser.parse_args(argv)

    try:
        summary = load_summary(args.run)
    except ReportError as exc:
        print(f"ERROR {exc}", file=sys.stderr)
        return 1

    report = build_report(summary, args.threshold)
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
