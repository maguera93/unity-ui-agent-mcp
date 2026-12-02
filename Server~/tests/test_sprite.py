"""import_sprite: the PNG path, pixels per unit and optional nine-slice borders reach the bridge."""

from __future__ import annotations

import asyncio

import pydantic
import pytest

from unity_ui_agent_mcp import server
from unity_ui_agent_mcp.unity_client import UnityClient

from .conftest import FakeBridge


@pytest.fixture(autouse=True)
def bridge_client(monkeypatch: pytest.MonkeyPatch, unity_client: UnityClient) -> UnityClient:
    monkeypatch.setattr(server, "unity", unity_client)
    return unity_client


def test_import_sprite_sends_path_and_default_pixels_per_unit(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"sprite": "Assets/UI/panel.png", "sliced": False})

    result = asyncio.run(server.import_sprite(path="Assets/UI/panel.png"))

    assert fake_bridge.requests == [("import_sprite", {"path": "Assets/UI/panel.png", "pixelsPerUnit": 100})]
    assert result["sliced"] is False


def test_import_sprite_sends_border_as_four_numbers(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"sprite": "Assets/UI/button.png", "sliced": True})

    asyncio.run(server.import_sprite(path="Assets/UI/button.png", border=[16, 16, 16, 24], pixels_per_unit=64))

    assert fake_bridge.requests == [
        ("import_sprite", {"path": "Assets/UI/button.png", "pixelsPerUnit": 64, "border": [16, 16, 16, 24]})
    ]


def test_import_sprite_returns_bridge_shape_unchanged(fake_bridge: FakeBridge) -> None:
    reply = {"sprite": "Assets/UI/a.png", "border": [1, 2, 3, 4], "sliced": True, "pixelsPerUnit": 100, "width": 64, "height": 64}
    fake_bridge.respond_with(lambda command, params: reply)

    assert asyncio.run(server.import_sprite(path="Assets/UI/a.png", border=[1, 2, 3, 4])) == reply


def test_border_type_requires_exactly_four_values() -> None:
    adapter = pydantic.TypeAdapter(server.Vec4)
    assert adapter.validate_python([1, 2, 3, 4]) == [1.0, 2.0, 3.0, 4.0]
    with pytest.raises(pydantic.ValidationError):
        adapter.validate_python([1, 2, 3])
