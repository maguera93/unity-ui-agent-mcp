"""Shared fixtures: a fake Unity Editor bridge on 127.0.0.1 with programmable responses.

The real bridge (Editor/UiAgentBridge.cs) runs inside Unity. Tests must run in CI without
Unity, so they talk to this stand-in over HTTP, exactly like UnityClient does in production.
"""

from __future__ import annotations

import json
import threading
from collections.abc import Callable, Iterator
from dataclasses import dataclass, field
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from typing import Any

import pytest

from unity_ui_agent_mcp.unity_client import UnityClient

# A handler receives (command, params) and returns the bridge's "result" payload,
# or raises FakeBridgeError to answer with {"ok": false, "error": ...}.
Handler = Callable[[str, dict[str, Any]], Any]


class FakeBridgeError(Exception):
    """Raise from a handler to make the fake bridge answer with an error."""


def _default_handler(command: str, params: dict[str, Any]) -> Any:
    return None


@dataclass
class FakeBridge:
    """Records every request and answers with a programmable handler."""

    host: str
    port: int
    handler: Handler = _default_handler
    requests: list[tuple[str, dict[str, Any]]] = field(default_factory=list)

    @property
    def base_url(self) -> str:
        return f"http://{self.host}:{self.port}"

    def client(self) -> UnityClient:
        return UnityClient(port=self.port, host=self.host)

    def respond_with(self, handler: Handler) -> None:
        """Replace the handler used for the following requests."""
        self.handler = handler


class _BridgeRequestHandler(BaseHTTPRequestHandler):
    """Answers POST /command like Editor/UiAgentBridge.cs does."""

    server: _BridgeServer  # type: ignore[assignment]

    def do_POST(self) -> None:  # noqa: N802 (name fixed by BaseHTTPRequestHandler)
        if self.path != "/command":
            self._send({"ok": False, "error": "not found"}, status=404)
            return

        length = int(self.headers.get("Content-Length", "0"))
        payload = json.loads(self.rfile.read(length).decode("utf-8"))
        command = str(payload.get("command", ""))
        params = payload.get("params") or {}

        bridge = self.server.bridge
        bridge.requests.append((command, params))
        try:
            result = bridge.handler(command, params)
        except FakeBridgeError as exc:
            self._send({"ok": False, "error": str(exc)})
        else:
            self._send({"ok": True, "result": result})

    def _send(self, body: dict[str, Any], status: int = 200) -> None:
        data = json.dumps(body).encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def log_message(self, format: str, *args: Any) -> None:  # noqa: A002
        # Keep test output quiet.
        return


class _BridgeServer(ThreadingHTTPServer):
    bridge: FakeBridge


@pytest.fixture
def fake_bridge() -> Iterator[FakeBridge]:
    """A fake bridge on an ephemeral 127.0.0.1 port, stopped after the test."""
    server = _BridgeServer(("127.0.0.1", 0), _BridgeRequestHandler)
    host, port = server.server_address[0], server.server_address[1]
    bridge = FakeBridge(host=str(host), port=int(port))
    server.bridge = bridge

    thread = threading.Thread(target=server.serve_forever, daemon=True)
    thread.start()
    try:
        yield bridge
    finally:
        server.shutdown()
        server.server_close()
        thread.join(timeout=5)


@pytest.fixture
def unity_client(fake_bridge: FakeBridge) -> UnityClient:
    """A UnityClient pointed at the fake bridge."""
    return fake_bridge.client()
