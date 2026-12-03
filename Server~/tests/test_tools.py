"""MCP tools: arguments reach the bridge as camelCase, unset options are left out, errors surface."""

from __future__ import annotations

import asyncio
import base64
import json
from typing import Any

import pydantic
import pytest
from mcp.server.mcpserver import Image
from mcp.server.mcpserver.exceptions import ToolError

from unity_ui_agent_mcp import server
from unity_ui_agent_mcp.unity_client import UnityClient

from .conftest import FakeBridge, FakeBridgeError


@pytest.fixture(autouse=True)
def bridge_client(
    monkeypatch: pytest.MonkeyPatch, unity_client: UnityClient
) -> UnityClient:
    """Point the tools at the fake bridge instead of the default port."""
    monkeypatch.setattr(server, "unity", unity_client)
    return unity_client


def _sent(fake_bridge: FakeBridge) -> tuple[str, dict[str, Any]]:
    """The single command the tool sent, as (command, params)."""
    assert len(fake_bridge.requests) == 1, fake_bridge.requests
    return fake_bridge.requests[0]


def test_unity_status_pings_the_editor(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"unityVersion": "2021.3.28f1"})

    result = asyncio.run(server.unity_status())

    assert result == {"unityVersion": "2021.3.28f1"}
    assert _sent(fake_bridge) == ("ping", {})


def test_get_hierarchy_maps_snake_case_arguments(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"nodes": []})

    asyncio.run(
        server.get_hierarchy(root="Canvas/MainMenu", max_depth=2, include_inactive=False)
    )

    assert _sent(fake_bridge) == (
        "get_hierarchy",
        {"root": "Canvas/MainMenu", "maxDepth": 2, "includeInactive": False},
    )


def test_create_ui_element_omits_unset_options(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"path": "Canvas/PlayButton"})

    asyncio.run(server.create_ui_element(type="button", name="PlayButton"))

    assert _sent(fake_bridge) == (
        "create_ui_element",
        {"type": "button", "name": "PlayButton"},
    )


def test_create_ui_element_sends_every_option_in_camel_case(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"path": "Canvas/Title"})

    asyncio.run(
        server.create_ui_element(
            type="text",
            name="Title",
            parent="Canvas/MainMenu",
            anchor_preset="top",
            anchored_position=[0.0, -40.0],
            size_delta=[600.0, 120.0],
            anchor_min=[0.0, 1.0],
            anchor_max=[1.0, 1.0],
            pivot=[0.5, 1.0],
            offset_min=[10.0, 10.0],
            offset_max=[-10.0, -10.0],
            color="#FFFFFF",
            sprite="Assets/UI/panel.png",
            text="Main menu",
            font_size=48,
            text_color="#202020",
            alignment="upper-center",
            font_style="bold",
            layout={"type": "vertical", "spacing": 24},
            reference_resolution=[1920.0, 1080.0],
        )
    )

    command, params = _sent(fake_bridge)
    assert command == "create_ui_element"
    assert params == {
        "type": "text",
        "name": "Title",
        "parent": "Canvas/MainMenu",
        "anchorPreset": "top",
        "anchoredPosition": [0.0, -40.0],
        "sizeDelta": [600.0, 120.0],
        "anchorMin": [0.0, 1.0],
        "anchorMax": [1.0, 1.0],
        "pivot": [0.5, 1.0],
        "offsetMin": [10.0, 10.0],
        "offsetMax": [-10.0, -10.0],
        "color": "#FFFFFF",
        "sprite": "Assets/UI/panel.png",
        "text": "Main menu",
        "fontSize": 48,
        "textColor": "#202020",
        "alignment": "upper-center",
        "fontStyle": "bold",
        "layout": {"type": "vertical", "spacing": 24},
        "referenceResolution": [1920.0, 1080.0],
    }


def test_build_ui_tree_sends_nested_children_in_camel_case(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"created": ["Canvas/Panel/Label"]})

    root = server.UiNode(
        type="panel",
        name="Panel",
        anchor_preset="stretch",
        size_delta=[0.0, 0.0],
        children=[
            server.UiNode(type="text", name="Label", text="Hola", font_size=32),
        ],
    )
    asyncio.run(server.build_ui_tree(root=root, parent="Canvas"))

    command, params = _sent(fake_bridge)
    assert command == "build_ui_tree"
    assert params == {
        "root": {
            "type": "panel",
            "name": "Panel",
            "anchorPreset": "stretch",
            "sizeDelta": [0.0, 0.0],
            "children": [
                {"type": "text", "name": "Label", "text": "Hola", "fontSize": 32, "children": []},
            ],
        },
        "parent": "Canvas",
    }


def test_build_ui_tree_leaves_out_unset_parent_and_resolution(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"created": []})

    asyncio.run(server.build_ui_tree(root=server.UiNode(type="empty")))

    _, params = _sent(fake_bridge)
    assert set(params) == {"root"}


def test_update_ui_element_keeps_false_and_zero_values(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"path": "Canvas/Panel"})

    asyncio.run(
        server.update_ui_element(
            path="Canvas/Panel",
            new_name="Panel2",
            active=False,
            sibling_index=0,
            font_size=0,
        )
    )

    assert _sent(fake_bridge) == (
        "update_ui_element",
        {
            "path": "Canvas/Panel",
            "name": "Panel2",
            "active": False,
            "siblingIndex": 0,
            "fontSize": 0,
        },
    )


def test_update_ui_element_maps_new_parent(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"path": "Canvas/Other/Panel"})

    asyncio.run(server.update_ui_element(path="Canvas/Panel", new_parent="Canvas/Other"))

    assert _sent(fake_bridge) == (
        "update_ui_element",
        {"path": "Canvas/Panel", "parent": "Canvas/Other"},
    )


def test_delete_object_sends_the_path(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"deleted": True})

    asyncio.run(server.delete_object(path="Canvas/Old"))

    assert _sent(fake_bridge) == ("delete_object", {"path": "Canvas/Old"})


def _fixed_png_of_size(width: int, height: int, color: tuple[int, int, int]) -> bytes:
    import io

    from PIL import Image

    buffer = io.BytesIO()
    Image.new("RGB", (width, height), color).save(buffer, format="PNG")
    return buffer.getvalue()


def _fixed_png(path, color: tuple[int, int, int]) -> bytes:
    data = _fixed_png_of_size(32, 24, color)
    path.write_bytes(data)
    return data


def test_compare_to_target_scores_identical_capture_as_one(fake_bridge: FakeBridge, tmp_path) -> None:
    mockup = _fixed_png(tmp_path / "mockup.png", (40, 80, 120))
    fake_bridge.respond_with(
        lambda command, params: {
            "width": 32, "height": 24, "file": "Temp/UiAgent/capture.png",
            "pngBase64": base64.b64encode(mockup).decode("ascii"),
        }
    )

    result = asyncio.run(server.compare_to_target(reference_path=str(tmp_path / "mockup.png")))

    assert result["ssim"] == pytest.approx(1.0)
    assert result["pixel_diff"] == pytest.approx(0.0)
    assert _sent(fake_bridge) == ("capture_game_view", {})


def test_compare_to_target_scores_different_capture_lower(fake_bridge: FakeBridge, tmp_path) -> None:
    _fixed_png(tmp_path / "mockup.png", (40, 80, 120))
    other = _fixed_png(tmp_path / "other.png", (250, 10, 10))
    fake_bridge.respond_with(
        lambda command, params: {
            "width": 32, "height": 24, "file": "Temp/UiAgent/capture.png",
            "pngBase64": base64.b64encode(other).decode("ascii"),
        }
    )

    result = asyncio.run(server.compare_to_target(reference_path=str(tmp_path / "mockup.png")))

    assert 0.0 <= result["ssim"] < 1.0
    assert 0.0 < result["pixel_diff"] <= 1.0


def test_compare_to_target_reports_a_too_small_capture_as_tool_error(fake_bridge: FakeBridge, tmp_path) -> None:
    _fixed_png(tmp_path / "mockup.png", (40, 80, 120))
    tiny = _fixed_png_of_size(5, 5, (40, 80, 120))
    fake_bridge.respond_with(
        lambda command, params: {
            "width": 5, "height": 5, "file": "Temp/UiAgent/capture.png",
            "pngBase64": base64.b64encode(tiny).decode("ascii"),
        }
    )

    with pytest.raises(ToolError, match="5x5px.*7x7"):
        asyncio.run(server.compare_to_target(reference_path=str(tmp_path / "mockup.png")))


def test_diff_to_target_returns_regions_and_heatmap(fake_bridge: FakeBridge, tmp_path) -> None:
    _fixed_png(tmp_path / "mockup.png", (40, 80, 120))
    other = _fixed_png(tmp_path / "other.png", (250, 10, 10))
    fake_bridge.respond_with(
        lambda command, params: {
            "width": 32, "height": 24, "file": "Temp/UiAgent/capture.png",
            "pngBase64": base64.b64encode(other).decode("ascii"),
        }
    )

    result = asyncio.run(server.diff_to_target(reference_path=str(tmp_path / "mockup.png")))

    assert _sent(fake_bridge) == ("capture_game_view", {})
    summary = json.loads(result[0])
    assert summary["width"] == 32 and summary["height"] == 24
    assert len(summary["regions"]) == 1
    assert summary["regions"][0]["pixels"] == 32 * 24
    assert isinstance(result[1], Image)
    assert result[1].data[:8] == b"\x89PNG\r\n\x1a\n"


def test_result_keys_are_snake_case_in_comparison_tools(fake_bridge: FakeBridge, tmp_path) -> None:
    _fixed_png(tmp_path / "mockup.png", (40, 80, 120))
    other = _fixed_png(tmp_path / "other.png", (250, 10, 10))
    fake_bridge.respond_with(
        lambda command, params: {
            "width": 32, "height": 24, "file": "Temp/UiAgent/capture.png",
            "pngBase64": base64.b64encode(other).decode("ascii"),
        }
    )
    reference = str(tmp_path / "mockup.png")

    compared = asyncio.run(server.compare_to_target(reference_path=reference))
    diffed = asyncio.run(server.diff_to_target(reference_path=reference))
    summary = json.loads(diffed[0])

    assert set(compared) == {"ssim", "pixel_diff", "width", "height", "file"}
    assert set(summary) == {"width", "height", "file", "regions"}
    region_keys = set(summary["regions"][0])
    assert region_keys == {"x", "y", "width", "height", "pixels", "mean_error", "total_error"}
    for key in set(compared) | region_keys | set(summary):
        assert key == key.lower(), f"result key '{key}' should be snake_case"


def test_compare_to_target_reports_an_unreadable_mockup(fake_bridge: FakeBridge, tmp_path) -> None:
    with pytest.raises(ToolError, match="absolute path"):
        asyncio.run(server.compare_to_target(reference_path=str(tmp_path / "missing.png")))

    assert fake_bridge.requests == []


def test_set_target_design_sends_the_path_and_returns_the_result(fake_bridge: FakeBridge) -> None:
    reply = {"path": "Assets/Design/menu.png", "width": 1920, "height": 1080, "canvasesAdjusted": 2}
    fake_bridge.respond_with(lambda command, params: reply)

    result = asyncio.run(server.set_target_design(path="Assets/Design/menu.png"))

    assert result == reply
    assert _sent(fake_bridge) == ("set_target_design", {"path": "Assets/Design/menu.png"})


def test_capture_game_view_returns_summary_and_png(fake_bridge: FakeBridge) -> None:
    png = b"\x89PNG\r\n\x1a\nfake"
    fake_bridge.respond_with(
        lambda command, params: {
            "pngBase64": base64.b64encode(png).decode("ascii"),
            "width": 1080,
            "height": 1920,
            "sourceWidth": 1080,
            "sourceHeight": 1920,
            "file": "Temp/ui-agent/capture.png",
        }
    )

    result = asyncio.run(server.capture_game_view(background="#202020"))

    assert _sent(fake_bridge) == ("capture_game_view", {"background": "#202020"})
    assert result[0] == "Captured 1080x1920 (source 1080x1920); saved to Temp/ui-agent/capture.png"
    assert isinstance(result[1], Image)
    assert result[1].data == png


def _capture_reply(width: int, height: int, source: tuple[int, int]) -> dict[str, Any]:
    return {
        "pngBase64": base64.b64encode(b"\x89PNG\r\n\x1a\nfake").decode("ascii"),
        "width": width,
        "height": height,
        "sourceWidth": source[0],
        "sourceHeight": source[1],
        "file": "Temp/ui-agent/capture.png",
    }


def test_capture_game_view_sends_max_side_and_region_as_list(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: _capture_reply(512, 256, (1920, 960)))

    result = asyncio.run(server.capture_game_view(max_side=512, region=[10, 20, 300, 150]))

    assert _sent(fake_bridge) == (
        "capture_game_view",
        {"maxSide": 512, "region": [10, 20, 300, 150]},
    )
    assert result[0] == "Captured 512x256 (source 1920x960); saved to Temp/ui-agent/capture.png"


def test_capture_game_view_accepts_region_as_object(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: _capture_reply(300, 150, (300, 150)))

    asyncio.run(
        server.capture_game_view(region=server.RegionBox(x=10, y=20, width=300, height=150))
    )

    assert _sent(fake_bridge) == (
        "capture_game_view",
        {"region": [10, 20, 300, 150]},
    )


def test_instructions_describe_the_loop_with_threshold_and_max_iterations() -> None:
    text = server.INSTRUCTIONS

    for step in ("set_target_design", "build", "compare_to_target", "diff_to_target", "update_ui_element"):
        assert step in text
    assert f"ssim >= {server.SIMILARITY_THRESHOLD}" in text
    assert f"{server.MAX_ITERATIONS} correction rounds" in text
    assert server.SIMILARITY_THRESHOLD == 0.95
    assert server.MAX_ITERATIONS == 8


def test_region_box_rejects_empty_or_negative_rectangles() -> None:
    with pytest.raises(pydantic.ValidationError):
        server.RegionBox(x=0, y=0, width=0, height=10)
    with pytest.raises(pydantic.ValidationError):
        server.RegionBox(x=-1, y=0, width=10, height=10)
    with pytest.raises(pydantic.ValidationError):
        server.RegionBox(x=0, y=0, width=10, height=10, extra=1)


def test_capture_game_view_leaves_out_unset_crop_and_size(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: _capture_reply(1080, 1920, (1080, 1920)))

    asyncio.run(server.capture_game_view())

    assert _sent(fake_bridge) == ("capture_game_view", {})


def test_read_console_sends_only_set_filters(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"entries": []})

    asyncio.run(server.read_console())
    asyncio.run(server.read_console(count=10, types=["error", "warning"], clear=True))

    assert fake_bridge.requests == [
        ("read_console", {"count": 50, "clear": False}),
        ("read_console", {"count": 10, "clear": True, "types": ["error", "warning"]}),
    ]


def test_editor_error_becomes_tool_error(fake_bridge: FakeBridge) -> None:
    def handler(command: str, params: dict[str, Any]) -> None:
        raise FakeBridgeError("parent not found: Canvas/Nope")

    fake_bridge.respond_with(handler)

    with pytest.raises(ToolError, match="parent not found: Canvas/Nope"):
        asyncio.run(server.create_ui_element(type="panel", parent="Canvas/Nope"))


def test_ui_node_rejects_unknown_fields() -> None:
    with pytest.raises(pydantic.ValidationError):
        server.UiNode.model_validate({"type": "panel", "sizeDeltaTypo": [1, 2]})


def test_ui_node_rejects_unknown_anchor_preset() -> None:
    with pytest.raises(pydantic.ValidationError):
        server.UiNode(type="panel", anchor_preset="middle-somewhere")  # type: ignore[arg-type]


def test_create_ui_element_sends_slider_and_toggle_options_in_camel_case(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"path": "Canvas/Volume"})

    asyncio.run(
        server.create_ui_element(
            type="slider", name="Volume", min_value=0.0, max_value=10.0, value=4.0, whole_numbers=True,
        )
    )
    assert _sent(fake_bridge) == (
        "create_ui_element",
        {"type": "slider", "name": "Volume", "minValue": 0.0, "maxValue": 10.0, "value": 4.0, "wholeNumbers": True},
    )


def test_create_ui_element_keeps_false_toggle_state(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"path": "Canvas/Music"})

    asyncio.run(server.create_ui_element(type="toggle", name="Music", is_on=False))

    assert _sent(fake_bridge) == ("create_ui_element", {"type": "toggle", "name": "Music", "isOn": False})


def test_create_ui_element_sends_input_field_and_dropdown_options(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"path": "Canvas/Name"})

    asyncio.run(
        server.create_ui_element(
            type="inputfield", name="Name", placeholder="Your name", character_limit=0, text="",
        )
    )
    assert _sent(fake_bridge) == (
        "create_ui_element",
        {"type": "inputfield", "name": "Name", "placeholder": "Your name", "characterLimit": 0, "text": ""},
    )

    fake_bridge.requests.clear()
    asyncio.run(
        server.create_ui_element(type="dropdown", name="Quality", options=["Low", "High"], selected_index=1)
    )
    assert _sent(fake_bridge) == (
        "create_ui_element",
        {"type": "dropdown", "name": "Quality", "options": ["Low", "High"], "selectedIndex": 1},
    )


def test_create_ui_element_sends_scroll_rect_axes(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"path": "Canvas/List"})

    asyncio.run(server.create_ui_element(type="scrollrect", name="List", horizontal=False, vertical=True))

    assert _sent(fake_bridge) == (
        "create_ui_element",
        {"type": "scrollrect", "name": "List", "horizontal": False, "vertical": True},
    )


def test_create_ui_element_rejects_input_field_with_tmp_engine(fake_bridge: FakeBridge) -> None:
    with pytest.raises(ToolError, match="legacy"):
        asyncio.run(server.create_ui_element(type="inputfield", text_engine="tmp"))
    assert fake_bridge.requests == []


def test_build_ui_tree_sends_interactive_controls_in_camel_case(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"created": []})

    root = server.UiNode(
        type="scrollrect",
        name="Credits",
        vertical=True,
        horizontal=False,
        children=[
            server.UiNode(type="toggle", name="Fullscreen", is_on=True),
            server.UiNode(type="dropdown", name="Quality", options=["Low", "High"], selected_index=0),
            server.UiNode(type="slider", name="Volume", min_value=0.0, max_value=1.0, value=0.5),
        ],
    )
    asyncio.run(server.build_ui_tree(root=root))

    _, params = _sent(fake_bridge)
    assert params["root"] == {
        "type": "scrollrect",
        "name": "Credits",
        "vertical": True,
        "horizontal": False,
        "children": [
            {"type": "toggle", "name": "Fullscreen", "isOn": True, "children": []},
            {"type": "dropdown", "name": "Quality", "options": ["Low", "High"], "selectedIndex": 0, "children": []},
            {"type": "slider", "name": "Volume", "minValue": 0.0, "maxValue": 1.0, "value": 0.5, "children": []},
        ],
    }


def test_ui_node_rejects_input_field_with_tmp_engine() -> None:
    with pytest.raises(pydantic.ValidationError):
        server.UiNode(type="inputfield", text_engine="tmp")


def test_ui_node_rejects_negative_character_limit() -> None:
    with pytest.raises(pydantic.ValidationError):
        server.UiNode(type="inputfield", character_limit=-1)


def test_create_ui_element_rejects_dropdown_with_tmp_engine(fake_bridge: FakeBridge) -> None:
    with pytest.raises(ToolError, match="dropdown.*legacy"):
        asyncio.run(server.create_ui_element(type="dropdown", text_engine="tmp"))
    assert fake_bridge.requests == []


def test_create_ui_element_accepts_dropdown_with_legacy_engine(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"path": "Canvas/Quality"})

    asyncio.run(server.create_ui_element(type="dropdown", name="Quality", text_engine="legacy"))

    assert _sent(fake_bridge) == (
        "create_ui_element",
        {"type": "dropdown", "name": "Quality", "textEngine": "legacy"},
    )


def test_ui_node_rejects_dropdown_with_tmp_engine() -> None:
    with pytest.raises(pydantic.ValidationError):
        server.UiNode(type="dropdown", text_engine="tmp")


def test_update_ui_element_sends_control_state_in_camel_case(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"path": "Canvas/Volume"})

    asyncio.run(
        server.update_ui_element(
            path="Canvas/Volume", value=0.25, min_value=0.0, max_value=1.0, whole_numbers=False,
        )
    )
    assert _sent(fake_bridge) == (
        "update_ui_element",
        {"path": "Canvas/Volume", "value": 0.25, "minValue": 0.0, "maxValue": 1.0, "wholeNumbers": False},
    )

    fake_bridge.requests.clear()
    asyncio.run(
        server.update_ui_element(
            path="Canvas/Quality", options=["Low", "High"], selected_index=0, is_on=False,
            placeholder="Name", character_limit=0, horizontal=True, vertical=False,
        )
    )
    assert _sent(fake_bridge) == (
        "update_ui_element",
        {
            "path": "Canvas/Quality", "options": ["Low", "High"], "selectedIndex": 0, "isOn": False,
            "placeholder": "Name", "characterLimit": 0, "horizontal": True, "vertical": False,
        },
    )


def test_create_ui_element_sends_grid_layout_in_camel_case(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"path": "Canvas/Icons"})

    layout = server.LayoutOptions(type="grid", cell_size=[100.0, 50.0], columns=3, child_alignment="upper-left")
    asyncio.run(server.create_ui_element(type="panel", name="Icons", layout=layout))

    assert _sent(fake_bridge) == (
        "create_ui_element",
        {
            "type": "panel", "name": "Icons",
            "layout": {"type": "grid", "cellSize": [100.0, 50.0], "columns": 3, "childAlignment": "upper-left"},
        },
    )


def test_create_ui_element_sends_size_fit_and_child_control_options(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"path": "Canvas/Menu"})

    layout = server.LayoutOptions(
        spacing=8, padding=[4.0, 4.0, 4.0, 4.0], size_fit="vertical",
        child_force_expand_width=True, child_control_height=False,
    )
    asyncio.run(server.create_ui_element(type="panel", name="Menu", layout=layout))

    _, params = _sent(fake_bridge)
    assert params["layout"] == {
        "spacing": 8, "padding": [4.0, 4.0, 4.0, 4.0], "sizeFit": "vertical",
        "childForceExpandWidth": True, "childControlHeight": False,
    }


def test_update_ui_element_sends_layout_removal(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"path": "Canvas/Menu"})

    asyncio.run(server.update_ui_element(path="Canvas/Menu", layout=server.LayoutOptions(type="none")))

    assert _sent(fake_bridge) == ("update_ui_element", {"path": "Canvas/Menu", "layout": {"type": "none"}})


def test_build_ui_tree_sends_nested_layout_in_camel_case(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"created": []})

    root = server.UiNode(
        type="panel", name="Grid",
        layout=server.LayoutOptions(type="grid", cell_size=[10.0, 10.0], columns=2),
    )
    asyncio.run(server.build_ui_tree(root=root))

    _, params = _sent(fake_bridge)
    assert params["root"]["layout"] == {"type": "grid", "cellSize": [10.0, 10.0], "columns": 2}


def test_layout_options_reject_unknown_key_and_bad_values() -> None:
    with pytest.raises(pydantic.ValidationError):
        server.LayoutOptions.model_validate({"type": "vertical", "spacng": 2})
    with pytest.raises(pydantic.ValidationError):
        server.LayoutOptions(padding=[1.0, 2.0, 3.0])
    with pytest.raises(pydantic.ValidationError):
        server.LayoutOptions(type="grid", cell_size=[0.0, 10.0])
    with pytest.raises(pydantic.ValidationError):
        server.LayoutOptions(columns=0)
    with pytest.raises(pydantic.ValidationError):
        server.LayoutOptions(child_alignment="top-middle")  # type: ignore[arg-type]
    with pytest.raises(pydantic.ValidationError):
        server.LayoutOptions(size_fit="diagonal")  # type: ignore[arg-type]


def test_create_ui_element_sends_layout_element_and_aspect_ratio_in_camel_case(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"path": "Canvas/Card"})

    asyncio.run(
        server.create_ui_element(
            type="panel", name="Card",
            layout_element=server.LayoutElementOptions(min_width=100.0, flexible_width=1.0, ignore_layout=False),
            aspect_ratio_fitter=server.AspectRatioOptions(mode="envelope-parent", ratio=1.5),
        )
    )

    assert _sent(fake_bridge) == (
        "create_ui_element",
        {
            "type": "panel", "name": "Card",
            "layoutElement": {"minWidth": 100.0, "flexibleWidth": 1.0, "ignoreLayout": False},
            "aspectRatioFitter": {"mode": "envelope-parent", "ratio": 1.5},
        },
    )


def test_update_ui_element_removes_components_with_false_and_sets_mask(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"path": "Canvas/Card"})

    asyncio.run(
        server.update_ui_element(
            path="Canvas/Card", layout_element=False, aspect_ratio_fitter=False, rect_mask_2d=True,
        )
    )

    assert _sent(fake_bridge) == (
        "update_ui_element",
        {"path": "Canvas/Card", "layoutElement": False, "aspectRatioFitter": False, "rectMask2D": True},
    )


def test_create_ui_element_sends_rect_mask_false(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"path": "Canvas/Frame"})

    asyncio.run(server.create_ui_element(type="panel", name="Frame", rect_mask_2d=False))

    assert _sent(fake_bridge) == ("create_ui_element", {"type": "panel", "name": "Frame", "rectMask2D": False})


def test_build_ui_tree_sends_component_keys_in_camel_case(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"created": []})

    root = server.UiNode(
        type="panel", name="Frame", rect_mask_2d=True,
        children=[server.UiNode(type="image", name="Icon", layout_element=server.LayoutElementOptions(preferred_width=64.0))],
    )
    asyncio.run(server.build_ui_tree(root=root))

    _, params = _sent(fake_bridge)
    assert params["root"]["rectMask2D"] is True
    assert params["root"]["children"][0]["layoutElement"] == {"preferredWidth": 64.0}


def test_layout_component_models_reject_bad_values() -> None:
    with pytest.raises(pydantic.ValidationError):
        server.LayoutElementOptions(min_width=-1.0)
    with pytest.raises(pydantic.ValidationError):
        server.LayoutElementOptions.model_validate({"minWidthTypo": 1})
    with pytest.raises(pydantic.ValidationError):
        server.AspectRatioOptions(mode="stretchy")  # type: ignore[arg-type]
    with pytest.raises(pydantic.ValidationError):
        server.AspectRatioOptions(ratio=0.0)


def test_set_component_property_sends_the_four_arguments(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"path": "Canvas/Title", "component": "Text", "property": "m_FontSize"})

    result = asyncio.run(
        server.set_component_property(path="Canvas/Title", component="Text", property="m_FontData.m_FontSize", value=42)
    )

    assert _sent(fake_bridge) == (
        "set_component_property",
        {"path": "Canvas/Title", "component": "Text", "property": "m_FontData.m_FontSize", "value": 42},
    )
    assert result == {"path": "Canvas/Title", "component": "Text", "property": "m_FontSize"}


def test_set_component_property_keeps_null_value_to_clear_a_reference(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"path": "Canvas/Icon", "component": "Image", "property": "m_Sprite"})

    asyncio.run(server.set_component_property(path="Canvas/Icon", component="Image", property="m_Sprite", value=None))

    command, params = _sent(fake_bridge)
    assert command == "set_component_property"
    assert "value" in params and params["value"] is None


def test_set_component_property_sends_vectors_and_colours_unchanged(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"path": "Canvas/Panel", "component": "Image", "property": "m_Color"})

    asyncio.run(server.set_component_property(path="Canvas/Panel", component="Image", property="m_Color", value="#FF8000"))
    assert _sent(fake_bridge)[1]["value"] == "#FF8000"

    fake_bridge.requests.clear()
    asyncio.run(server.set_component_property(path="Canvas/Panel", component="RectTransform", property="m_SizeDelta", value=[100.0, 50.0]))
    assert _sent(fake_bridge)[1]["value"] == [100.0, 50.0]


def test_set_component_property_surfaces_bridge_type_errors(fake_bridge: FakeBridge) -> None:
    def handler(command: str, params: dict[str, Any]) -> None:
        raise FakeBridgeError("'Text.m_FontData.m_FontSize' expects an integer, got 3.7.")

    fake_bridge.respond_with(handler)

    with pytest.raises(ToolError, match="expects an integer"):
        asyncio.run(server.set_component_property(path="Canvas/Title", component="Text", property="m_FontData.m_FontSize", value=3.7))


def test_save_as_prefab_sends_camel_case_and_default_overwrite(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(
        lambda command, params: {
            "prefabPath": "Assets/UI/MainMenu.prefab", "source": "Canvas/MainMenu",
            "childCount": 3, "sceneObjectLinked": False, "undoable": False,
        }
    )

    result = asyncio.run(server.save_as_prefab(path="Canvas/MainMenu", prefab_path="Assets/UI/MainMenu.prefab"))

    assert _sent(fake_bridge) == (
        "save_as_prefab",
        {"path": "Canvas/MainMenu", "prefabPath": "Assets/UI/MainMenu.prefab", "overwrite": False},
    )
    assert result["sceneObjectLinked"] is False and result["undoable"] is False


def test_save_as_prefab_passes_overwrite(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"prefabPath": "Assets/UI/Card.prefab"})

    asyncio.run(server.save_as_prefab(path="Canvas/Card", prefab_path="Assets/UI/Card.prefab", overwrite=True))

    assert _sent(fake_bridge)[1]["overwrite"] is True


def test_save_as_prefab_surfaces_existing_prefab_error(fake_bridge: FakeBridge) -> None:
    def handler(command: str, params: dict[str, Any]) -> None:
        raise FakeBridgeError("A prefab already exists at 'Assets/UI/Card.prefab'. Pass \"overwrite\": true to replace it.")

    fake_bridge.respond_with(handler)

    with pytest.raises(ToolError, match="already exists"):
        asyncio.run(server.save_as_prefab(path="Canvas/Card", prefab_path="Assets/UI/Card.prefab"))


def test_save_scene_omits_path_to_save_in_place(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"scene": "Assets/Scenes/Main.unity", "dirty": False})

    result = asyncio.run(server.save_scene())

    assert _sent(fake_bridge) == ("save_scene", {"overwrite": False})
    assert result == {"scene": "Assets/Scenes/Main.unity", "dirty": False}


def test_save_scene_sends_path_and_overwrite(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(lambda command, params: {"scene": "Assets/Scenes/Copy.unity", "dirty": False})

    asyncio.run(server.save_scene(path="Assets/Scenes/Copy.unity", overwrite=True))

    assert _sent(fake_bridge) == (
        "save_scene",
        {"overwrite": True, "path": "Assets/Scenes/Copy.unity"},
    )


def _layout_and_capture_handler(check_sizes: list[tuple[int, int]], issues: list[list[dict[str, Any]]]):
    def handler(command: str, params: dict[str, Any]) -> dict[str, Any]:
        if command == "check_layout":
            return {
                "checks": [
                    {"width": w, "height": h, "elements": 3, "issues": issues[i]}
                    for i, (w, h) in enumerate(check_sizes)
                ]
            }
        assert command == "capture_game_view"
        return {
            "captures": [
                {
                    "width": w,
                    "height": h,
                    "file": f"Temp/ui-agent/capture_{i}.png",
                    "pngBase64": base64.b64encode(b"\x89PNG\r\n\x1a\nfake").decode("ascii"),
                }
                for i, (w, h) in enumerate(check_sizes)
            ]
        }

    return handler


def test_check_layout_reports_overlap_and_off_screen_per_resolution(fake_bridge: FakeBridge) -> None:
    issues = [
        [{"type": "overlap", "path": "Canvas/A", "other": "Canvas/B"}],
        [{"type": "offScreen", "path": "Canvas/C"}, {"type": "outOfBounds", "path": "Canvas/D"}],
    ]
    fake_bridge.respond_with(_layout_and_capture_handler([(1920, 1080), (1280, 720)], issues))

    result = asyncio.run(server.check_layout(resolutions=[[1920, 1080], [1280, 720]]))

    assert [(e["width"], e["height"]) for e in result["resolutions"]] == [(1920, 1080), (1280, 720)]
    assert result["resolutions"][0]["issues"] == issues[0]
    assert result["resolutions"][1]["issues"] == issues[1]
    assert result["resolutions"][0]["file"] == "Temp/ui-agent/capture_0.png"
    assert result["resolutions"][0]["elements"] == 3


def test_check_layout_sends_the_same_resolutions_to_both_commands(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(_layout_and_capture_handler([(1920, 1080)], [[]]))

    asyncio.run(server.check_layout(resolutions=[(1920, 1080)]))

    assert fake_bridge.requests == [
        ("check_layout", {"resolutions": [[1920, 1080]]}),
        ("capture_game_view", {"resolutions": [[1920, 1080]]}),
    ]


def test_check_layout_omits_images_by_default(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(_layout_and_capture_handler([(800, 600)], [[]]))

    result = asyncio.run(server.check_layout(resolutions=[[800, 600]]))

    assert isinstance(result, dict)
    assert "pngBase64" not in str(result)


def test_check_layout_attaches_one_png_per_resolution_when_asked(fake_bridge: FakeBridge) -> None:
    fake_bridge.respond_with(_layout_and_capture_handler([(800, 600), (400, 300)], [[], []]))

    result = asyncio.run(server.check_layout(resolutions=[[800, 600], [400, 300]], return_images=True))

    assert isinstance(result, list)
    report, first, second = result
    assert len(report["resolutions"]) == 2
    assert isinstance(first, Image) and isinstance(second, Image)
    assert first.data == b"\x89PNG\r\n\x1a\nfake"


def test_check_layout_resolution_limits_match_the_bridge() -> None:
    adapter = pydantic.TypeAdapter(server.Resolutions)

    assert adapter.validate_python([[16, 16], [4096, 4096]]) == [(16, 16), (4096, 4096)]
    for bad in ([[8, 600]], [[800, 4097]], [], [[800, 600]] * 9, [[800]], [[800, 600, 1]]):
        with pytest.raises(pydantic.ValidationError):
            adapter.validate_python(bad)


def test_check_layout_reports_a_size_mismatch_as_tool_error(fake_bridge: FakeBridge) -> None:
    def handler(command: str, params: dict[str, Any]) -> dict[str, Any]:
        if command == "check_layout":
            return {"checks": [{"width": 800, "height": 600, "elements": 1, "issues": []}]}
        return {"captures": [{"width": 1024, "height": 768, "file": "x.png", "pngBase64": ""}]}

    fake_bridge.respond_with(handler)

    with pytest.raises(ToolError, match="disagree on a size"):
        asyncio.run(server.check_layout(resolutions=[[800, 600]]))
