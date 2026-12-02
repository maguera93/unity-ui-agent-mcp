"""TextMeshPro fields and the import_font tool: arguments reach the bridge in camelCase."""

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


def test_create_ui_element_sends_tmp_text_fields(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"path": "Canvas/Title"})

    asyncio.run(
        server.create_ui_element(
            type="text", name="Title", text="Hola", font_size=48, font_style="bold-and-italic",
            alignment="middle-center", text_color="#FFFFFFFF", text_engine="tmp",
        )
    )

    command, params = _sent(fake_bridge)
    assert command == "create_ui_element"
    assert params == {
        "type": "text", "name": "Title", "text": "Hola", "fontSize": 48,
        "fontStyle": "bold-and-italic", "alignment": "middle-center",
        "textColor": "#FFFFFFFF", "textEngine": "tmp",
    }


def test_create_ui_element_omits_unset_text_engine(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"path": "Canvas/Title"})

    asyncio.run(server.create_ui_element(type="text", text="Hola"))

    _, params = _sent(fake_bridge)
    assert "textEngine" not in params


def test_build_ui_tree_sends_text_engine_on_nodes(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"paths": []})
    root = server.UiNode.model_validate(
        {"type": "panel", "children": [{"type": "text", "text": "Hola", "font_size": 24, "text_engine": "legacy"}]}
    )

    asyncio.run(server.build_ui_tree(root=root))

    _, params = _sent(fake_bridge)
    child = params["root"]["children"][0]
    assert child == {"type": "text", "text": "Hola", "fontSize": 24, "textEngine": "legacy", "children": []}


def test_ui_node_rejects_unknown_text_engine() -> None:
    with pytest.raises(pydantic.ValidationError):
        server.UiNode.model_validate({"type": "text", "text_engine": "unity"})


def test_import_font_sends_path_and_flags(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(
        lambda command, params: {"font": "Assets/Fonts/Inter.ttf", "tmpFontAsset": "Assets/Fonts/Inter SDF.asset"}
    )

    result = asyncio.run(server.import_font(path="Assets/Fonts/Inter.ttf"))

    assert _sent(fake_bridge) == (
        "import_font",
        {"path": "Assets/Fonts/Inter.ttf", "tmpFontAsset": True, "replace": False},
    )
    assert result["tmpFontAsset"] == "Assets/Fonts/Inter SDF.asset"


def test_import_font_can_skip_tmp_asset_and_replace(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"font": "Assets/Fonts/Inter.otf", "tmpFontAsset": None})

    asyncio.run(server.import_font(path="Assets/Fonts/Inter.otf", tmp_font_asset=False, replace=True))

    assert _sent(fake_bridge) == (
        "import_font",
        {"path": "Assets/Fonts/Inter.otf", "tmpFontAsset": False, "replace": True},
    )


def test_create_ui_element_sends_the_font_path(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"path": "Canvas/Title"})

    asyncio.run(server.create_ui_element(type="text", text="Hola", font="Assets/Fonts/Inter SDF.asset"))

    _, params = _sent(fake_bridge)
    assert params["font"] == "Assets/Fonts/Inter SDF.asset"


def test_update_ui_element_sends_the_font_path(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"path": "Canvas/Title"})

    asyncio.run(server.update_ui_element(path="Canvas/Title", font="Assets/Fonts/Inter.ttf"))

    assert _sent(fake_bridge) == ("update_ui_element", {"path": "Canvas/Title", "font": "Assets/Fonts/Inter.ttf"})


def test_build_ui_tree_sends_font_on_nodes(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"paths": []})
    root = server.UiNode.model_validate({"type": "panel", "children": [{"type": "text", "text": "Hola", "font": "Assets/Fonts/Inter.ttf"}]})

    asyncio.run(server.build_ui_tree(root=root))

    _, params = _sent(fake_bridge)
    assert params["root"]["children"][0]["font"] == "Assets/Fonts/Inter.ttf"


def test_font_is_left_out_when_unset(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"path": "Canvas/Title"})

    asyncio.run(server.create_ui_element(type="text", text="Hola"))

    _, params = _sent(fake_bridge)
    assert "font" not in params
