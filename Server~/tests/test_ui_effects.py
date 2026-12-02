"""corner_radius, outline, shadow and preserve_aspect reach the bridge in camelCase; false removes an effect."""

from __future__ import annotations

import asyncio
from typing import Any

import pydantic
import pytest

from unity_ui_agent_mcp import server
from unity_ui_agent_mcp.unity_client import UnityClient

from .conftest import FakeBridge


@pytest.fixture(autouse=True)
def bridge_client(monkeypatch: pytest.MonkeyPatch, unity_client: UnityClient) -> UnityClient:
    monkeypatch.setattr(server, "unity", unity_client)
    return unity_client


def _sent(fake_bridge: FakeBridge) -> tuple[str, dict[str, Any]]:
    assert len(fake_bridge.requests) == 1, fake_bridge.requests
    return fake_bridge.requests[0]


def test_create_sends_corner_radius_and_preserve_aspect(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"path": "Canvas/Card"})

    asyncio.run(server.create_ui_element(type="panel", name="Card", corner_radius=24, preserve_aspect=True))

    _, params = _sent(fake_bridge)
    assert params["cornerRadius"] == 24
    assert params["preserveAspect"] is True


def test_corner_radius_zero_is_kept(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"path": "Canvas/Card"})

    asyncio.run(server.update_ui_element(path="Canvas/Card", corner_radius=0))

    assert _sent(fake_bridge) == ("update_ui_element", {"path": "Canvas/Card", "cornerRadius": 0})


def test_outline_object_is_sent_in_camel_case(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"path": "Canvas/Title"})

    asyncio.run(
        server.update_ui_element(
            path="Canvas/Title",
            outline=server.EffectOptions(color="#000000", distance=[2, -2], use_graphic_alpha=False),
        )
    )

    _, params = _sent(fake_bridge)
    assert params["outline"] == {"color": "#000000", "distance": [2, -2], "useGraphicAlpha": False}


def test_shadow_object_leaves_out_unset_options(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"path": "Canvas/Title"})

    asyncio.run(server.create_ui_element(type="text", text="Hola", shadow=server.EffectOptions(distance=[1, -1])))

    _, params = _sent(fake_bridge)
    assert params["shadow"] == {"distance": [1, -1]}


def test_false_removes_an_effect_and_is_sent_as_false(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"path": "Canvas/Title"})

    asyncio.run(server.update_ui_element(path="Canvas/Title", outline=False, shadow=False))

    _, params = _sent(fake_bridge)
    assert params["outline"] is False
    assert params["shadow"] is False


def test_effects_and_radius_are_left_out_when_unset(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"path": "Canvas/Card"})

    asyncio.run(server.create_ui_element(type="panel"))

    _, params = _sent(fake_bridge)
    for key in ("cornerRadius", "outline", "shadow", "preserveAspect"):
        assert key not in params


def test_build_ui_tree_sends_effects_on_nodes(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"paths": []})
    root = server.UiNode.model_validate(
        {
            "type": "button",
            "corner_radius": 12,
            "outline": {"color": "#FFFFFF", "use_graphic_alpha": True},
            "shadow": False,
            "preserve_aspect": False,
        }
    )

    asyncio.run(server.build_ui_tree(root=root))

    _, params = _sent(fake_bridge)
    assert params["root"]["cornerRadius"] == 12
    assert params["root"]["outline"] == {"color": "#FFFFFF", "useGraphicAlpha": True}
    assert params["root"]["shadow"] is False
    assert params["root"]["preserveAspect"] is False


def test_negative_corner_radius_is_rejected_by_the_schema() -> None:
    with pytest.raises(pydantic.ValidationError):
        server.UiNode.model_validate({"type": "panel", "corner_radius": -1})


def test_effect_rejects_unknown_keys() -> None:
    with pytest.raises(pydantic.ValidationError):
        server.UiNode.model_validate({"type": "text", "outline": {"colour": "#000000"}})
