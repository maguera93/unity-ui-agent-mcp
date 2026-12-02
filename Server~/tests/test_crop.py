"""crop.py and the crop_from_target tool: the rectangle is cut from the mockup, not from the capture."""

from __future__ import annotations

import asyncio
import io
from pathlib import Path

import numpy as np
import pytest
from mcp.server.mcpserver.exceptions import ToolError
from PIL import Image

from unity_ui_agent_mcp import server
from unity_ui_agent_mcp.crop import crop_png
from unity_ui_agent_mcp.unity_client import UnityClient

from .conftest import FakeBridge


@pytest.fixture(autouse=True)
def bridge_client(monkeypatch: pytest.MonkeyPatch, unity_client: UnityClient) -> UnityClient:
    monkeypatch.setattr(server, "unity", unity_client)
    return unity_client


def _mockup(width: int = 10, height: int = 8) -> bytes:
    """A gradient where each pixel encodes its own position, so a wrong offset is visible."""
    xs, ys = np.meshgrid(np.arange(width), np.arange(height))
    rgb = np.stack([xs * 20, ys * 20, np.zeros_like(xs)], axis=2).astype(np.uint8)
    out = io.BytesIO()
    Image.fromarray(rgb, "RGB").save(out, format="PNG")
    return out.getvalue()


def _decode(data: bytes) -> np.ndarray:
    with Image.open(io.BytesIO(data)) as image:
        return np.asarray(image.convert("RGBA"))


def test_crop_png_cuts_the_exact_rectangle() -> None:
    cropped = _decode(crop_png(_mockup(), x=2, y=3, width=4, height=2))

    assert cropped.shape == (2, 4, 4)
    assert tuple(cropped[0, 0][:2]) == (2 * 20, 3 * 20)
    assert tuple(cropped[1, 3][:2]) == (5 * 20, 4 * 20)


def test_crop_png_keeps_alpha() -> None:
    out = io.BytesIO()
    Image.new("RGBA", (4, 4), (255, 0, 0, 128)).save(out, format="PNG")

    cropped = _decode(crop_png(out.getvalue(), 0, 0, 2, 2))

    assert cropped[0, 0, 3] == 128


@pytest.mark.parametrize(
    ("x", "y", "width", "height"),
    [(8, 0, 4, 1), (0, 6, 1, 4), (0, 0, 0, 1), (-1, 0, 1, 1)],
)
def test_crop_png_rejects_regions_outside_or_empty(x: int, y: int, width: int, height: int) -> None:
    with pytest.raises(ValueError):
        crop_png(_mockup(), x, y, width, height)


def _assets_dir(tmp_path: Path) -> Path:
    folder = tmp_path / "MyGame" / "Assets" / "UI" / "Crops"
    folder.mkdir(parents=True)
    return folder


def test_crop_from_target_writes_the_png_and_imports_it_as_a_sprite(tmp_path: Path, fake_bridge: FakeBridge) -> None:
    mockup = tmp_path / "menu.png"
    mockup.write_bytes(_mockup())
    output = _assets_dir(tmp_path) / "icon.png"
    fake_bridge.respond_with(lambda command, params: {"sprite": params["path"], "sliced": False})

    result = asyncio.run(server.crop_from_target(reference_path=str(mockup), region=[1, 2, 3, 4], output_path=str(output)))

    assert _decode(output.read_bytes()).shape == (4, 3, 4)
    assert fake_bridge.requests == [("import_sprite", {"path": "Assets/UI/Crops/icon.png", "pixelsPerUnit": 100})]
    assert result["assetPath"] == "Assets/UI/Crops/icon.png"
    assert result["x"] == 1 and result["y"] == 2 and result["width"] == 3 and result["height"] == 4
    assert result["sprite"] == {"sprite": "Assets/UI/Crops/icon.png", "sliced": False}


def test_crop_from_target_sends_border_and_pixels_per_unit(tmp_path: Path, fake_bridge: FakeBridge) -> None:
    mockup = tmp_path / "menu.png"
    mockup.write_bytes(_mockup())
    output = _assets_dir(tmp_path) / "panel.png"
    fake_bridge.respond_with(lambda command, params: {"sprite": params["path"]})

    asyncio.run(
        server.crop_from_target(
            reference_path=str(mockup), region=[0, 0, 5, 5], output_path=str(output),
            pixels_per_unit=50, border=[1, 1, 1, 1],
        )
    )

    assert fake_bridge.requests == [
        ("import_sprite", {"path": "Assets/UI/Crops/panel.png", "pixelsPerUnit": 50, "border": [1, 1, 1, 1]})
    ]


def test_crop_from_target_refuses_an_output_outside_assets(tmp_path: Path, fake_bridge: FakeBridge) -> None:
    mockup = tmp_path / "menu.png"
    mockup.write_bytes(_mockup())
    output = tmp_path / "icon.png"

    with pytest.raises(ToolError, match="inside the project's Assets folder"):
        asyncio.run(server.crop_from_target(reference_path=str(mockup), region=[0, 0, 2, 2], output_path=str(output)))

    assert not output.exists()
    assert fake_bridge.requests == []


def test_crop_from_target_accepts_the_object_region(tmp_path: Path, fake_bridge: FakeBridge) -> None:
    mockup = tmp_path / "menu.png"
    mockup.write_bytes(_mockup())
    output = _assets_dir(tmp_path) / "icon.png"
    fake_bridge.respond_with(lambda command, params: {"sprite": params["path"]})

    asyncio.run(
        server.crop_from_target(
            reference_path=str(mockup),
            region={"x": 0, "y": 0, "width": 5, "height": 5},
            output_path=str(output),
        )
    )

    assert _decode(output.read_bytes()).shape == (5, 5, 4)


def test_crop_from_target_reports_a_region_outside_the_mockup(tmp_path: Path) -> None:
    mockup = tmp_path / "menu.png"
    mockup.write_bytes(_mockup())

    with pytest.raises(ToolError, match="does not fit"):
        asyncio.run(
            server.crop_from_target(
                reference_path=str(mockup), region=[9, 0, 5, 1], output_path=str(_assets_dir(tmp_path) / "x.png")
            )
        )


def test_crop_from_target_reports_an_unreadable_mockup(tmp_path: Path) -> None:
    with pytest.raises(ToolError, match="Cannot read the mockup"):
        asyncio.run(
            server.crop_from_target(
                reference_path=str(tmp_path / "missing.png"), region=[0, 0, 1, 1], output_path=str(_assets_dir(tmp_path) / "x.png")
            )
        )
