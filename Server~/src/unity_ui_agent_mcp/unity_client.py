"""HTTP client for the Unity Editor bridge (Editor/UiAgentBridge.cs)."""

from __future__ import annotations

import asyncio
import json
import os
import time
import urllib.error
import urllib.request
from typing import Any

DEFAULT_PORT = 6400

# Unity stops the bridge during every domain reload (script compilation, entering Play Mode).
# Retrying for a short while hides that from the agent.
RETRY_SECONDS = 20.0
RETRY_INTERVAL = 0.5
REQUEST_TIMEOUT = 40.0

_RELOAD_HINT = "bridge stopped"


class UnityError(Exception):
    """Raised when Unity is unreachable or a command fails inside the Editor."""


class UnityClient:
    def __init__(self, port: int | None = None, host: str = "127.0.0.1") -> None:
        port = port or int(os.environ.get("UNITY_UI_AGENT_PORT", DEFAULT_PORT))
        self.base_url = f"http://{host}:{port}"

    async def call(self, command: str, params: dict[str, Any] | None = None) -> Any:
        """Run a command in the Editor and return its result, retrying while Unity reloads."""
        return await asyncio.to_thread(self._call_with_retry, command, params or {})

    def _call_with_retry(self, command: str, params: dict[str, Any]) -> Any:
        deadline = time.monotonic() + RETRY_SECONDS
        last_error = ""

        while True:
            try:
                response = self._post(command, params)
            except (urllib.error.URLError, ConnectionError, TimeoutError) as exc:
                last_error = (
                    f"Cannot reach the Unity Editor at {self.base_url} ({exc}). "
                    "Check that Unity is open with the Unity UI Agent package installed "
                    "(Window > UI Agent (MCP) shows the status)."
                )
            else:
                if response.get("ok"):
                    return response.get("result")

                error = str(response.get("error", "Unknown error"))
                if _RELOAD_HINT not in error.lower():
                    raise UnityError(error)
                last_error = error

            if time.monotonic() >= deadline:
                raise UnityError(last_error)
            time.sleep(RETRY_INTERVAL)

    def _post(self, command: str, params: dict[str, Any]) -> dict[str, Any]:
        body = json.dumps({"command": command, "params": params}).encode("utf-8")
        request = urllib.request.Request(
            f"{self.base_url}/command",
            data=body,
            headers={"Content-Type": "application/json"},
            method="POST",
        )
        with urllib.request.urlopen(request, timeout=REQUEST_TIMEOUT) as response:
            return json.loads(response.read().decode("utf-8"))
