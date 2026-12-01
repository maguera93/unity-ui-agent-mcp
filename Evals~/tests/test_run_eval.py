"""Tests de Evals~/run_eval.py: dry-run, parseo de la salida de claude y comando (sin lanzar claude).

Ejecutar desde la raiz del repo:

    python -m pytest "Evals~/tests" -q
"""

from __future__ import annotations

import json
import subprocess
import sys
from pathlib import Path

import pytest

EVALS = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(EVALS))

import run_eval as re_  # noqa: E402

CASES_DIR = EVALS / "cases"

# Salida de ejemplo de `claude -p --output-format json` (forma abreviada; sin lanzar claude).
CLAUDE_OK = json.dumps(
    {
        "type": "result",
        "subtype": "success",
        "is_error": False,
        "duration_ms": 123456,
        "num_turns": 7,
        "result": "He construido la UI y la he comparado.\n"
        '{"ssim": 0.97, "rounds": 2, "success": true}',
        "usage": {
            "input_tokens": 10,
            "output_tokens": 20,
            "cache_creation_input_tokens": 5,
            "cache_read_input_tokens": 100,
        },
    }
)


def tiny_case(tmp_path: Path, cid: str = "case-t") -> re_.Case:
    """Caso sintetico en tmp_path (no toca Evals~/cases)."""
    case_dir = tmp_path / "cases" / cid
    case_dir.mkdir(parents=True)
    (case_dir / "mockup.png").write_bytes(b"\x89PNG\r\n\x1a\n")
    return re_.Case(id=cid, mockup=(case_dir / "mockup.png").resolve(), width=1080, height=1920, notes="nota")


def real_case_count() -> int:
    return sum(1 for d in CASES_DIR.iterdir() if d.is_dir() and (d / "case.json").is_file())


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
    code = re_.main(["--dry-run", "--out", str(out)])
    assert code == 0

    summary = json.loads((out / "summary.json").read_text(encoding="utf-8"))
    assert summary["dry_run"] is True
    assert summary["format_version"] == re_.FORMAT_VERSION
    assert len(summary["cases"]) == real_case_count()
    assert summary["summary"]["total"] == real_case_count()
    assert summary["summary"]["not_evaluated"] == real_case_count()
    assert summary["summary"]["succeeded"] == 0
    for case in summary["cases"]:
        assert case["dry_run"] is True and case["success"] is None and case["mode"] == "dry-run"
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
    agent = re_.ClaudeAgent("claude", "uv", 60, None)
    monkeypatch.setattr(re_.subprocess, "run", lambda *a, **k: subprocess.CompletedProcess(a, 0, CLAUDE_OK, ""))
    real = agent.run(case, tmp_path)
    assert set(fake) == set(real)
    assert set(re_.summarize([fake])) == set(re_.summarize([real]))


def test_parse_claude_output_extracts_metrics(tmp_path, monkeypatch):
    case = tiny_case(tmp_path)
    monkeypatch.setattr(re_.subprocess, "run", lambda *a, **k: subprocess.CompletedProcess(a, 0, CLAUDE_OK, ""))
    result = re_.ClaudeAgent("claude", "uv", 60, None).run(case, tmp_path)

    assert result["success"] is True
    assert result["ssim"] == 0.97
    assert result["rounds"] == 2
    assert result["num_turns"] == 7
    assert result["exit_code"] == 0
    assert result["tokens"] == {"input": 10, "output": 20, "cache_read": 100, "cache_creation": 5, "total": 135}
    assert result["tool_calls"] is None  # --output-format json no trae la conversacion
    assert result["errors"] == []
    assert (tmp_path / f"{case.id}.claude.json").read_text(encoding="utf-8") == CLAUDE_OK


def test_is_error_marks_case_failed(tmp_path, monkeypatch):
    case = tiny_case(tmp_path)
    bad = json.loads(CLAUDE_OK)
    bad["is_error"] = True
    monkeypatch.setattr(re_.subprocess, "run", lambda *a, **k: subprocess.CompletedProcess(a, 0, json.dumps(bad), ""))
    result = re_.ClaudeAgent("claude", "uv", 60, None).run(case, tmp_path)
    assert result["success"] is False
    assert any("is_error" in e for e in result["errors"])


def test_nonzero_exit_marks_case_failed(tmp_path, monkeypatch):
    case = tiny_case(tmp_path)
    monkeypatch.setattr(re_.subprocess, "run", lambda *a, **k: subprocess.CompletedProcess(a, 1, "", "boom"))
    result = re_.ClaudeAgent("claude", "uv", 60, None).run(case, tmp_path)
    assert result["success"] is False
    assert result["exit_code"] == 1
    assert any("boom" in e for e in result["errors"])


def test_non_json_output_is_recorded_as_error(tmp_path, monkeypatch):
    case = tiny_case(tmp_path)
    monkeypatch.setattr(re_.subprocess, "run", lambda *a, **k: subprocess.CompletedProcess(a, 0, "no json", ""))
    result = re_.ClaudeAgent("claude", "uv", 60, None).run(case, tmp_path)
    assert result["success"] is False
    assert result["tokens"] is None
    assert any("no es JSON" in e for e in result["errors"])


def test_timeout_marks_case_failed(tmp_path, monkeypatch):
    case = tiny_case(tmp_path)

    def fake_run(*args, **kwargs):
        raise subprocess.TimeoutExpired(cmd=args[0], timeout=kwargs["timeout"], output=b"parcial", stderr=b"")

    monkeypatch.setattr(re_.subprocess, "run", fake_run)
    result = re_.ClaudeAgent("claude", "uv", 5, None).run(case, tmp_path)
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


def test_command_uses_mcp_config_json_output_and_prompt(tmp_path):
    case = tiny_case(tmp_path)
    agent = re_.ClaudeAgent("C:/bin/claude.cmd", "C:/bin/uv.exe", 60, "modelo-x")
    config = tmp_path / "cfg.json"
    cmd = agent.command(case, config)

    assert cmd[0] == "C:/bin/claude.cmd"
    assert cmd[1] == "-p"
    prompt = cmd[2]
    assert str(case.mockup) in prompt
    assert "1080x1920" in prompt
    for tool in ("set_target_design", "build_ui_tree", "compare_to_target"):
        assert tool in prompt
    assert cmd[cmd.index("--output-format") + 1] == "json"
    assert cmd[cmd.index("--mcp-config") + 1] == str(config)
    assert "--strict-mcp-config" in cmd
    assert cmd[cmd.index("--allowedTools") + 1] == f"mcp__{re_.MCP_SERVER_NAME}"
    assert cmd[cmd.index("--model") + 1] == "modelo-x"


def test_mcp_config_starts_server_from_server_dir():
    config = re_.ClaudeAgent("claude", "uv", 60, None).mcp_config()
    server = config["mcpServers"][re_.MCP_SERVER_NAME]
    assert server["command"] == "uv"
    assert server["args"][:3] == ["run", "--directory", str(re_.SERVER_DIR)]
    assert server["args"][-1] == re_.MCP_SERVER_SCRIPT
    assert re_.SERVER_DIR.name == "Server~"


def test_parse_agent_report_uses_last_json_line():
    text = 'primero {"ssim": 0.5, "rounds": 1, "success": false}\nfin\n{"ssim": 0.96, "rounds": 3, "success": true}'
    assert re_.parse_agent_report(text) == {"ssim": 0.96, "rounds": 3, "success": True}


def test_parse_agent_report_missing_line_gives_nulls():
    assert re_.parse_agent_report("sin json") == {"ssim": None, "rounds": None, "success": None}
    assert re_.parse_agent_report(None) == {"ssim": None, "rounds": None, "success": None}


def test_count_tool_calls_when_messages_present():
    data = {
        "messages": [
            {"role": "assistant", "content": [{"type": "tool_use", "name": "a"}, {"type": "text"}]},
            {"role": "user", "content": [{"type": "tool_result"}]},
            {"role": "assistant", "content": [{"type": "tool_use", "name": "b"}]},
        ]
    }
    assert re_.count_tool_calls(data) == 2
    assert re_.count_tool_calls({"result": "x"}) is None


def test_summarize_totals():
    results = [
        {"success": True, "duration_s": 2.0, "tokens": {"total": 10}, "tool_calls": 3},
        {"success": False, "duration_s": 1.0, "tokens": None, "tool_calls": None},
        {"success": None, "duration_s": 0.0, "tokens": None, "tool_calls": None},
    ]
    s = re_.summarize(results)
    assert s == {
        "total": 3,
        "succeeded": 1,
        "failed": 1,
        "not_evaluated": 1,
        "duration_s": 3.0,
        "tokens_total": 10,
        "tool_calls_total": 3,
    }


def test_real_mode_exit_code_reflects_failures(tmp_path, monkeypatch):
    case = tiny_case(tmp_path)

    class FailingAgent:
        def run(self, c, out_dir):
            result = re_.empty_case_result(c, "real")
            result["success"] = False
            return result

    assert re_.run([case], FailingAgent(), tmp_path / "out", dry_run=False) == 1
    assert re_.run([case], FailingAgent(), tmp_path / "out2", dry_run=True) == 0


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
    import http.server
    import threading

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
