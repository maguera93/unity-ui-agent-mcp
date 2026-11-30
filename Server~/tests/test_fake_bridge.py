"""The fake bridge answers like the Editor and records what the client sent."""

from __future__ import annotations

import asyncio
from typing import Any

import pytest

from unity_ui_agent_mcp.unity_client import UnityClient, UnityError

from .conftest import FakeBridge, FakeBridgeError


def test_returns_programmed_result(fake_bridge: FakeBridge, unity_client: UnityClient) -> None:
    fake_bridge.respond_with(lambda command, params: {"echo": command, "params": params})

    result = asyncio.run(unity_client.call("get_hierarchy", {"depth": 2}))

    assert result == {"echo": "get_hierarchy", "params": {"depth": 2}}
    assert fake_bridge.requests == [("get_hierarchy", {"depth": 2})]


def test_error_from_handler_becomes_unity_error(
    fake_bridge: FakeBridge, unity_client: UnityClient
) -> None:
    def handler(command: str, params: dict[str, Any]) -> None:
        raise FakeBridgeError("object not found: Canvas/Missing")

    fake_bridge.respond_with(handler)

    with pytest.raises(UnityError, match="object not found"):
        asyncio.run(unity_client.call("update_ui_element", {"path": "Canvas/Missing"}))
