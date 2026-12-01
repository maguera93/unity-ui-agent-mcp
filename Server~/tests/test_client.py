"""UnityClient retry rules: retry only what certainly never reached the Editor."""

from __future__ import annotations

import asyncio
import socket
import time

import pytest

from unity_ui_agent_mcp import unity_client as uc
from unity_ui_agent_mcp.unity_client import UnityClient, UnityError

from .conftest import FakeBridge, FakeBridgeError


@pytest.fixture(autouse=True)
def fast_retries(monkeypatch: pytest.MonkeyPatch) -> None:
    """Keep the retry loop quick so the tests stay fast."""
    monkeypatch.setattr(uc, "RETRY_INTERVAL", 0.01)
    monkeypatch.setattr(uc, "RETRY_SECONDS", 0.5)


def test_success_returns_result(fake_bridge: FakeBridge, unity_client: UnityClient) -> None:
    fake_bridge.respond_with(lambda command, params: {"count": 3})

    result = asyncio.run(unity_client.call("get_hierarchy", {"depth": 1}))

    assert result == {"count": 3}
    assert fake_bridge.requests == [("get_hierarchy", {"depth": 1})]


def test_editor_error_is_raised_without_retry(
    fake_bridge: FakeBridge, unity_client: UnityClient
) -> None:
    def handler(command: str, params: dict) -> None:
        raise FakeBridgeError("object not found: Canvas/Missing")

    fake_bridge.respond_with(handler)

    with pytest.raises(UnityError, match="object not found"):
        asyncio.run(unity_client.call("update_ui_element", {"path": "Canvas/Missing"}))
    assert len(fake_bridge.requests) == 1


def test_bridge_stopped_during_reload_is_retried(
    fake_bridge: FakeBridge, unity_client: UnityClient
) -> None:
    calls = {"n": 0}

    def handler(command: str, params: dict) -> str:
        calls["n"] += 1
        if calls["n"] <= 2:
            raise FakeBridgeError("The bridge stopped while the domain reloads")
        return "done"

    fake_bridge.respond_with(handler)

    result = asyncio.run(unity_client.call("create_ui_element", {"type": "panel"}))

    assert result == "done"
    assert len(fake_bridge.requests) == 3


def test_refused_connection_is_retried_then_reported() -> None:
    # Bind and close a socket so nothing listens on this port: connections are refused.
    probe = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    probe.bind(("127.0.0.1", 0))
    port = probe.getsockname()[1]
    probe.close()

    client = UnityClient(port=port, host="127.0.0.1")
    started = time.monotonic()

    with pytest.raises(UnityError, match="Cannot reach the Unity Editor"):
        asyncio.run(client.call("unity_status"))
    # It kept retrying for the whole window instead of failing on the first refusal.
    assert time.monotonic() - started >= uc.RETRY_SECONDS * 0.8


def test_timeout_after_send_is_not_retried(
    fake_bridge: FakeBridge, unity_client: UnityClient, monkeypatch: pytest.MonkeyPatch
) -> None:
    monkeypatch.setattr(uc, "REQUEST_TIMEOUT", 0.2)

    def slow(command: str, params: dict) -> None:
        time.sleep(1.0)

    fake_bridge.respond_with(slow)

    with pytest.raises(UnityError, match="may or may not have been applied"):
        asyncio.run(unity_client.call("delete_object", {"path": "Canvas/Panel"}))
    # The request reached the bridge exactly once: a retry could have applied it twice.
    assert len(fake_bridge.requests) == 1
