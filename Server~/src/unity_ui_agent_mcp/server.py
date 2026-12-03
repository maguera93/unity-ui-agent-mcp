"""MCP tools that build and inspect uGUI layouts in the Unity Editor.

Each tool forwards to a command handled by the Editor bridge in Editor/UiAgentBridge.cs.
"""

from __future__ import annotations

import base64
import json
import re
from pathlib import Path
from typing import Annotated, Any, Literal

from mcp.server.mcpserver import Image, MCPServer
from mcp.server.mcpserver.exceptions import ToolError
from pydantic import AliasGenerator, BaseModel, ConfigDict, Field, model_validator
from pydantic.alias_generators import to_camel

from . import __version__
from .compare import align_reference, diff_heatmap, pixel_diff, ssim_unit, worst_regions
from .crop import crop_png
from .unity_client import UnityClient, UnityError

# Stop criteria of the design loop. The agent reads them in INSTRUCTIONS.
SIMILARITY_THRESHOLD = 0.95  # compare_to_target ssim, 0..1; 1 = identical
MAX_ITERATIONS = 8  # capture-and-fix rounds before the agent stops and reports to the user

INSTRUCTIONS = f"""\
Tools to build and inspect Unity UI (uGUI) in the open Unity Editor.

Design loop: fix the target, build, compare, correct. Repeat until the UI resembles the mockup.
1. Fix the target: set_target_design with the absolute path of the mockup. The Canvas Scalers
   adopt the mockup's resolution, and every later capture uses that size.
2. Build: unity_status to confirm the Editor is connected, get_hierarchy to see what already
   exists, then build_ui_tree with the whole screen as one tree (containers with anchor presets,
   then their content). Use create_ui_element for single additions. Prefer anchor presets and
   layout groups over absolute positions so the UI adapts to other screen sizes.
3. Compare: compare_to_target with the same mockup path. It returns ssim (1 = identical) and
   pixel_diff (0 = identical).
   Stop when ssim >= {SIMILARITY_THRESHOLD} (the UI resembles the mockup), or when you have
   made {MAX_ITERATIONS} correction rounds without reaching it. In the second case, stop and
   report the last ssim and what is still different; do not keep trying.
4. Correct: diff_to_target lists the five regions with the most error and a heat map. Fix the
   first region with update_ui_element, then go back to step 3. Use capture_game_view with
   max_side and region to look at one part of a large screen without the whole image.
5. read_console after each round to catch compiler and runtime errors.

Coordinates follow Unity's RectTransform: anchoredPosition is relative to the anchors and the
pivot, sizes are in reference-resolution pixels of the Canvas Scaler, and +y points up.
Every change is registered with Undo, so the user can revert it with Ctrl+Z.
"""

ElementType = Literal[
    "panel", "image", "text", "button", "empty",
    "toggle", "slider", "inputfield", "dropdown", "scrollrect",
]
TextEngine = Literal["auto", "tmp", "legacy"]
AnchorPreset = Literal[
    "center", "top", "bottom", "left", "right",
    "top-left", "top-right", "bottom-left", "bottom-right",
    "stretch", "stretch-top", "stretch-bottom", "stretch-left", "stretch-right",
    "stretch-horizontal", "stretch-vertical",
]
Vec2 = Annotated[list[float], Field(min_length=2, max_length=2, description="[x, y]")]
Vec4 = Annotated[list[float], Field(min_length=4, max_length=4, description="[left, bottom, right, top]")]


class EffectOptions(BaseModel):
    """Options of an outline or shadow: the bridge gets them in camelCase."""

    model_config = ConfigDict(
        alias_generator=AliasGenerator(serialization_alias=to_camel),
        extra="forbid",
    )

    color: str | None = Field(default=None, description="#RRGGBB or #RRGGBBAA. Default black.")
    distance: Vec2 | None = Field(default=None, description="[x, y] offset in pixels. Shadow default [1, -1].")
    use_graphic_alpha: bool | None = Field(default=None, description="Use the graphic's alpha for the effect. Default true.")


Effect = EffectOptions | Literal[False]

ChildAlignment = Literal[
    "upper-left", "upper-center", "upper-right",
    "middle-left", "middle-center", "middle-right",
    "lower-left", "lower-center", "lower-right",
]


class LayoutOptions(BaseModel):
    """A layout group (vertical, horizontal or grid) or a ContentSizeFitter (sizeFit): camelCase for the bridge."""

    model_config = ConfigDict(
        alias_generator=AliasGenerator(serialization_alias=to_camel),
        extra="forbid",
    )

    type: Literal["vertical", "horizontal", "grid", "none"] | None = Field(default=None, description="Group type: vertical, horizontal, grid, or none to remove the group. Omit it to keep the object's current group: the other keys then change that group, and without a group only size_fit applies. Group keys on an object with no group are an error.")
    spacing: float | None = Field(default=None, ge=0, description="Gap between children in pixels, for every group type (grid uses it on both axes). 0 or more.")
    padding: Annotated[list[float], Field(min_length=4, max_length=4)] | None = Field(default=None, description="[left, right, top, bottom] in pixels.")
    size_fit: Literal["none", "horizontal", "vertical", "both"] | None = Field(default=None, description="Grow the object with its children (ContentSizeFitter). Ignored on a scroll rect's Content.")
    child_alignment: ChildAlignment | None = Field(default=None, description="Where children sit inside the group.")
    child_force_expand_width: bool | None = Field(default=None, description="vertical/horizontal: children take the extra width.")
    child_force_expand_height: bool | None = Field(default=None, description="vertical/horizontal: children take the extra height.")
    child_control_width: bool | None = Field(default=None, description="vertical/horizontal: the group sets each child's width.")
    child_control_height: bool | None = Field(default=None, description="vertical/horizontal: the group sets each child's height.")
    cell_size: Vec2 | None = Field(default=None, description="grid only: [width, height] of each cell, both positive.")
    columns: int | None = Field(default=None, ge=1, description="grid only: fixed number of columns.")

    @model_validator(mode="after")
    def _check_cell_size(self) -> LayoutOptions:
        if self.cell_size is not None and (self.cell_size[0] <= 0 or self.cell_size[1] <= 0):
            raise ValueError("cell_size must be two positive numbers.")
        return self


class LayoutElementOptions(BaseModel):
    """A LayoutElement on one element: sizes in pixels (0 or more) and the ignoreLayout flag."""

    model_config = ConfigDict(
        alias_generator=AliasGenerator(serialization_alias=to_camel),
        extra="forbid",
    )

    min_width: float | None = Field(default=None, ge=0, description="Smallest width the layout gives the element.")
    min_height: float | None = Field(default=None, ge=0, description="Smallest height the layout gives the element.")
    preferred_width: float | None = Field(default=None, ge=0, description="Width the layout tries to give the element.")
    preferred_height: float | None = Field(default=None, ge=0, description="Height the layout tries to give the element.")
    flexible_width: float | None = Field(default=None, ge=0, description="Share of spare width the element takes.")
    flexible_height: float | None = Field(default=None, ge=0, description="Share of spare height the element takes.")
    ignore_layout: bool | None = Field(default=None, description="The parent layout group ignores this element.")


AspectMode = Literal["none", "width-controls-height", "height-controls-width", "fit-in-parent", "envelope-parent"]


class AspectRatioOptions(BaseModel):
    """An AspectRatioFitter on one element: a mode and a width/height ratio above 0."""

    model_config = ConfigDict(
        alias_generator=AliasGenerator(serialization_alias=to_camel),
        extra="forbid",
    )

    mode: AspectMode = Field(default="none", description="How the ratio is kept inside the parent.")
    ratio: float | None = Field(default=None, gt=0, description="Width divided by height, above 0.")


class UiNode(BaseModel):
    """One element of a build_ui_tree spec: the create_ui_element properties plus children."""

    # Inputs and the schema stay snake_case like the other tools; the bridge receives camelCase.
    model_config = ConfigDict(
        alias_generator=AliasGenerator(serialization_alias=to_camel),
        extra="forbid",
    )

    type: ElementType = Field(default="empty", description="panel/image = Image, text = Text, button = Image + Button + Text label, empty = RectTransform only, toggle, slider, inputfield, dropdown, scrollrect = interactive controls.")
    name: str | None = Field(default=None, description="Descriptive, unique among siblings, e.g. 'PlayButton'.")
    anchor_preset: AnchorPreset | None = None
    anchored_position: Vec2 | None = None
    size_delta: Vec2 | None = None
    anchor_min: Vec2 | None = None
    anchor_max: Vec2 | None = None
    pivot: Vec2 | None = None
    offset_min: Vec2 | None = None
    offset_max: Vec2 | None = None
    color: str | None = Field(default=None, description="#RRGGBB or #RRGGBBAA.")
    sprite: str | None = Field(default=None, description="Sprite asset path, e.g. 'Assets/UI/button.png'.")
    text: str | None = None
    font_size: int | None = None
    text_color: str | None = None
    alignment: str | None = None
    font_style: str | None = None
    text_engine: TextEngine | None = Field(default=None, description="Only when creating a text element: tmp (TextMeshPro), legacy (uGUI Text) or auto (TMP if installed). Default auto.")
    font: str | None = Field(default=None, description="Text font: a .ttf/.otf in Assets/ for legacy Text, or the '<name> SDF.asset' made by import_font for tmp.")
    corner_radius: int | None = Field(default=None, ge=0, description="Rounded corners in pixels for panel, image or button. Not together with sprite.")
    outline: Effect | None = Field(default=None, description='Outline {"color": "#000000", "distance": [2, -2]}, or false to remove it.')
    shadow: Effect | None = Field(default=None, description='Shadow {"color": "#00000080", "distance": [2, -2]}, or false to remove it.')
    preserve_aspect: bool | None = Field(default=None, description="Keep the sprite's proportions when the rect has another shape (images only).")
    layout: LayoutOptions | None = Field(default=None, description="Layout group or sizeFit: type vertical/horizontal/grid/none, spacing, padding, size_fit, child_alignment, cell_size, columns.")
    layout_element: LayoutElementOptions | Literal[False] | None = Field(default=None, description='LayoutElement on this element, e.g. {"min_width": 100, "flexible_width": 1}, or false to remove it.')
    aspect_ratio_fitter: AspectRatioOptions | Literal[False] | None = Field(default=None, description='AspectRatioFitter, e.g. {"mode": "envelope-parent", "ratio": 1.5}, or false to remove it.')
    rect_mask_2d: bool | None = Field(default=None, serialization_alias="rectMask2D", description="true adds a RectMask2D that clips children to this rect; false removes it.")
    is_on: bool | None = Field(default=None, description="toggle only: initial on/off state.")
    min_value: float | None = Field(default=None, description="slider only: minimum value.")
    max_value: float | None = Field(default=None, description="slider only: maximum value.")
    value: float | None = Field(default=None, description="slider only: initial value.")
    whole_numbers: bool | None = Field(default=None, description="slider only: snap to whole numbers.")
    placeholder: str | None = Field(default=None, description="inputfield only: hint shown while empty.")
    character_limit: int | None = Field(default=None, ge=0, description="inputfield only: maximum characters, 0 for no limit.")
    options: list[str] | None = Field(default=None, description="dropdown only: the option labels, in order.")
    selected_index: int | None = Field(default=None, ge=0, description="dropdown only: index of the initially selected option.")
    horizontal: bool | None = Field(default=None, description="scrollrect only: scroll horizontally.")
    vertical: bool | None = Field(default=None, description="scrollrect only: scroll vertically.")
    children: list[UiNode] = Field(default_factory=list, description="Content of a scrollrect goes here; for other types, child elements.")

    @model_validator(mode="after")
    def _check_control(self) -> UiNode:
        _check_legacy_text_engine(self.type, self.text_engine)
        return self

    def to_bridge(self) -> dict[str, Any]:
        return self.model_dump(by_alias=True, exclude_none=True)

server = MCPServer(
    name="unity-ui-agent",
    title="Unity UI Agent",
    version=__version__,
    instructions=INSTRUCTIONS,
)
unity = UnityClient()


async def _call(command: str, params: dict[str, Any] | None = None) -> Any:
    try:
        return await unity.call(command, params)
    except UnityError as exc:
        raise ToolError(str(exc)) from exc


LEGACY_TEXT_ONLY_TYPES = ("inputfield", "dropdown")


def _check_legacy_text_engine(element_type: str | None, text_engine: str | None) -> None:
    """Input fields and dropdowns use legacy Text; the bridge only accepts text_engine legacy or auto for them."""
    if element_type in LEGACY_TEXT_ONLY_TYPES and text_engine == "tmp":
        raise ValueError(f"type '{element_type}' supports text_engine 'legacy' or 'auto', not 'tmp'.")


def _ui_params(
    *,
    anchor_preset: str | None = None,
    is_on: bool | None = None,
    min_value: float | None = None,
    max_value: float | None = None,
    value: float | None = None,
    whole_numbers: bool | None = None,
    placeholder: str | None = None,
    character_limit: int | None = None,
    options: list[str] | None = None,
    selected_index: int | None = None,
    horizontal: bool | None = None,
    vertical: bool | None = None,
    anchored_position: list[float] | None = None,
    size_delta: list[float] | None = None,
    anchor_min: list[float] | None = None,
    anchor_max: list[float] | None = None,
    pivot: list[float] | None = None,
    offset_min: list[float] | None = None,
    offset_max: list[float] | None = None,
    color: str | None = None,
    sprite: str | None = None,
    text: str | None = None,
    font_size: int | None = None,
    text_color: str | None = None,
    alignment: str | None = None,
    font_style: str | None = None,
    layout: LayoutOptions | dict[str, Any] | None = None,
    layout_element: LayoutElementOptions | Literal[False] | None = None,
    aspect_ratio_fitter: AspectRatioOptions | Literal[False] | None = None,
    rect_mask_2d: bool | None = None,
    text_engine: str | None = None,
    font: str | None = None,
    corner_radius: int | None = None,
    outline: EffectOptions | Literal[False] | None = None,
    shadow: EffectOptions | Literal[False] | None = None,
    preserve_aspect: bool | None = None,
) -> dict[str, Any]:
    """Map snake_case tool arguments to the camelCase names used by the Unity bridge."""
    values = {
        "anchorPreset": anchor_preset,
        "anchoredPosition": anchored_position,
        "sizeDelta": size_delta,
        "anchorMin": anchor_min,
        "anchorMax": anchor_max,
        "pivot": pivot,
        "offsetMin": offset_min,
        "offsetMax": offset_max,
        "color": color,
        "sprite": sprite,
        "text": text,
        "fontSize": font_size,
        "textColor": text_color,
        "alignment": alignment,
        "fontStyle": font_style,
        "layout": _layout_params(layout),
        "layoutElement": _component_params(layout_element),
        "aspectRatioFitter": _component_params(aspect_ratio_fitter),
        "rectMask2D": rect_mask_2d,
        "textEngine": text_engine,
        "font": font,
        "cornerRadius": corner_radius,
        "outline": _effect_params(outline),
        "shadow": _effect_params(shadow),
        "preserveAspect": preserve_aspect,
        "isOn": is_on,
        "minValue": min_value,
        "maxValue": max_value,
        "value": value,
        "wholeNumbers": whole_numbers,
        "placeholder": placeholder,
        "characterLimit": character_limit,
        "options": options,
        "selectedIndex": selected_index,
        "horizontal": horizontal,
        "vertical": vertical,
    }
    return {key: item for key, item in values.items() if item is not None}


def _component_params(value: BaseModel | bool | None) -> dict[str, Any] | bool | None:
    """A per-element component in camelCase (only the options that were set), or False/None as given."""
    if isinstance(value, BaseModel):
        return value.model_dump(by_alias=True, exclude_none=True)
    return value


def _layout_params(layout: LayoutOptions | dict[str, Any] | None) -> dict[str, Any] | None:
    """A layout in camelCase for the bridge: only the options that were set."""
    if isinstance(layout, LayoutOptions):
        return layout.model_dump(by_alias=True, exclude_none=True)
    return layout


def _effect_params(effect: EffectOptions | Literal[False] | None) -> dict[str, Any] | bool | None:
    """An outline/shadow object in camelCase, or False to remove it, or None when unset."""
    if isinstance(effect, EffectOptions):
        return effect.model_dump(by_alias=True, exclude_none=True)
    return effect


@server.tool()
async def unity_status() -> dict[str, Any]:
    """Check the connection to the Unity Editor: version, project, Play Mode and open prefab."""
    return await _call("ping")


@server.tool()
async def get_hierarchy(
    root: Annotated[str | None, Field(description="Path to start from, e.g. 'Canvas/MainMenu'. Omit for the whole scene (or the open prefab).")] = None,
    max_depth: Annotated[int, Field(ge=0, le=32, description="How many levels of children to include.")] = 8,
    include_inactive: Annotated[bool, Field(description="Include disabled GameObjects.")] = True,
) -> dict[str, Any]:
    """Return the scene hierarchy with UI details: paths, RectTransforms, colours, texts and components."""
    return await _call(
        "get_hierarchy",
        {"root": root, "maxDepth": max_depth, "includeInactive": include_inactive},
    )


@server.tool()
async def create_ui_element(
    type: Annotated[ElementType, Field(description="panel/image = Image, text = Text, button = Image + Button + Text label, empty = RectTransform only.")],
    name: Annotated[str | None, Field(description="GameObject name. Use descriptive names such as 'PlayButton'.")] = None,
    parent: Annotated[str | None, Field(description="Parent path. Omit to use the root Canvas (created with a Canvas Scaler and EventSystem if missing).")] = None,
    anchor_preset: Annotated[AnchorPreset | None, Field(description="Sets anchors and pivot together.")] = None,
    anchored_position: Vec2 | None = None,
    size_delta: Annotated[Vec2 | None, Field(description="Width and height for non-stretched axes; for stretched axes it is the amount added to the parent size.")] = None,
    anchor_min: Vec2 | None = None,
    anchor_max: Vec2 | None = None,
    pivot: Vec2 | None = None,
    offset_min: Annotated[Vec2 | None, Field(description="Left/bottom margins when stretched.")] = None,
    offset_max: Annotated[Vec2 | None, Field(description="Right/top margins when stretched (usually negative).")] = None,
    color: Annotated[str | None, Field(description="#RRGGBB or #RRGGBBAA for the Image (or Text).")] = None,
    sprite: Annotated[str | None, Field(description="Sprite asset path, e.g. 'Assets/UI/button.png'.")] = None,
    text: str | None = None,
    font_size: int | None = None,
    text_color: Annotated[str | None, Field(description="#RRGGBB or #RRGGBBAA.")] = None,
    alignment: Annotated[str | None, Field(description="upper-left, middle-center, lower-right, ...")] = None,
    font_style: Annotated[str | None, Field(description="normal, bold, italic or bold-and-italic.")] = None,
    layout: Annotated[LayoutOptions | None, Field(description='Layout group or sizeFit, e.g. {"type": "vertical", "spacing": 24, "padding": [40, 40, 40, 40], "child_alignment": "upper-center"}.')] = None,
    reference_resolution: Annotated[Vec2 | None, Field(description="Canvas Scaler reference resolution if a Canvas has to be created. Default [1080, 1920].")] = None,
    text_engine: Annotated[TextEngine | None, Field(description="Text elements only, at creation: tmp (TextMeshPro), legacy (uGUI Text) or auto (TMP if installed). Default auto.")] = None,
    font: Annotated[str | None, Field(description="Text only. A .ttf/.otf in Assets/ for legacy Text, or the '<name> SDF.asset' made by import_font for tmp.")] = None,
    corner_radius: Annotated[int | None, Field(ge=0, description="Rounded corners in pixels for panel, image or button. Not together with sprite.")] = None,
    outline: Annotated[EffectOptions | Literal[False] | None, Field(description='Outline {"color": "#000000", "distance": [2, -2]}, or false to remove it.')] = None,
    shadow: Annotated[EffectOptions | Literal[False] | None, Field(description='Shadow {"color": "#00000080", "distance": [2, -2]}, or false to remove it.')] = None,
    preserve_aspect: Annotated[bool | None, Field(description="Keep the sprite's proportions when the rect has another shape (images only).")] = None,
    is_on: Annotated[bool | None, Field(description="toggle only: initial on/off state.")] = None,
    min_value: Annotated[float | None, Field(description="slider only: minimum value.")] = None,
    max_value: Annotated[float | None, Field(description="slider only: maximum value.")] = None,
    value: Annotated[float | None, Field(description="slider only: initial value.")] = None,
    whole_numbers: Annotated[bool | None, Field(description="slider only: snap to whole numbers.")] = None,
    placeholder: Annotated[str | None, Field(description="inputfield only: hint shown while empty.")] = None,
    character_limit: Annotated[int | None, Field(ge=0, description="inputfield only: maximum characters, 0 for no limit.")] = None,
    options: Annotated[list[str] | None, Field(description="dropdown only: the option labels, in order.")] = None,
    selected_index: Annotated[int | None, Field(ge=0, description="dropdown only: index of the initially selected option.")] = None,
    horizontal: Annotated[bool | None, Field(description="scrollrect only: scroll horizontally.")] = None,
    vertical: Annotated[bool | None, Field(description="scrollrect only: scroll vertically.")] = None,
    layout_element: Annotated[LayoutElementOptions | Literal[False] | None, Field(description='LayoutElement, e.g. {"min_width": 100, "flexible_width": 1}, or false to remove it.')] = None,
    aspect_ratio_fitter: Annotated[AspectRatioOptions | Literal[False] | None, Field(description='AspectRatioFitter, e.g. {"mode": "envelope-parent", "ratio": 1.5}, or false to remove it.')] = None,
    rect_mask_2d: Annotated[bool | None, Field(description="true adds a RectMask2D that clips children to this element; false removes it.")] = None,
) -> dict[str, Any]:
    """Create a uGUI element and return its path and RectTransform.

    Types: panel, image, text, button, empty (container), and the interactive controls toggle,
    slider, inputfield, dropdown and scrollrect. A scrollrect's content goes in its Content child,
    created by the Editor. For text, font_size, font_style, alignment and text_color apply to
    TextMeshPro or legacy Text. Import a font with import_font first to get a TMP Font Asset.
    An inputfield or a dropdown supports text_engine legacy or auto only.
    """
    try:
        _check_legacy_text_engine(type, text_engine)
    except ValueError as exc:
        raise ToolError(str(exc)) from exc
    params = {"type": type, "name": name, "parent": parent, "referenceResolution": reference_resolution}
    params = {key: value for key, value in params.items() if value is not None}
    params.update(
        _ui_params(
            anchor_preset=anchor_preset, anchored_position=anchored_position, size_delta=size_delta,
            anchor_min=anchor_min, anchor_max=anchor_max, pivot=pivot,
            offset_min=offset_min, offset_max=offset_max, color=color, sprite=sprite,
            text=text, font_size=font_size, text_color=text_color, alignment=alignment,
            font_style=font_style, layout=layout, text_engine=text_engine, font=font,
            corner_radius=corner_radius, outline=outline, shadow=shadow, preserve_aspect=preserve_aspect,
            is_on=is_on, min_value=min_value, max_value=max_value, value=value,
            whole_numbers=whole_numbers, placeholder=placeholder, character_limit=character_limit,
            options=options, selected_index=selected_index, horizontal=horizontal, vertical=vertical,
            layout_element=layout_element, aspect_ratio_fitter=aspect_ratio_fitter, rect_mask_2d=rect_mask_2d,
        )
    )
    return await _call("create_ui_element", params)


@server.tool()
async def build_ui_tree(
    root: Annotated[UiNode, Field(description="The element to create, with its descendants in 'children'.")],
    parent: Annotated[str | None, Field(description="Parent path. Omit to use the root Canvas (created if missing) or, in Prefab Mode, the prefab root.")] = None,
    reference_resolution: Annotated[Vec2 | None, Field(description="Canvas Scaler reference resolution if a Canvas has to be created. Default [1080, 1920].")] = None,
) -> dict[str, Any]:
    """Create a whole UI hierarchy in one call (up to 500 elements) as a single Undo step.

    Prefer this over many create_ui_element calls when building a screen from a design. If any
    element fails, nothing is created and the error names the failing node. Returns the paths
    of all created elements, for later update_ui_element calls. Interactive controls: toggle
    (is_on), slider (min_value, max_value, value, whole_numbers), inputfield (text, placeholder,
    character_limit), dropdown (options, selected_index) and scrollrect (horizontal, vertical; its
    children go into the Content).
    """
    params: dict[str, Any] = {"root": root.to_bridge()}
    if parent is not None:
        params["parent"] = parent
    if reference_resolution is not None:
        params["referenceResolution"] = reference_resolution
    return await _call("build_ui_tree", params)


@server.tool()
async def update_ui_element(
    path: Annotated[str, Field(description="Path of the GameObject to change, e.g. 'Canvas/MainMenu/PlayButton'.")],
    new_name: str | None = None,
    new_parent: Annotated[str | None, Field(description="Move the element under this parent path.")] = None,
    active: bool | None = None,
    sibling_index: Annotated[int | None, Field(description="Order among siblings; later siblings draw on top.")] = None,
    anchor_preset: AnchorPreset | None = None,
    anchored_position: Vec2 | None = None,
    size_delta: Vec2 | None = None,
    anchor_min: Vec2 | None = None,
    anchor_max: Vec2 | None = None,
    pivot: Vec2 | None = None,
    offset_min: Vec2 | None = None,
    offset_max: Vec2 | None = None,
    color: str | None = None,
    sprite: str | None = None,
    text: str | None = None,
    font_size: int | None = None,
    text_color: str | None = None,
    alignment: str | None = None,
    font_style: str | None = None,
    layout: Annotated[LayoutOptions | None, Field(description='Add or replace a layout group, or set size_fit; {"type": "none"} removes the group.')] = None,
    font: Annotated[str | None, Field(description="Text only. A .ttf/.otf in Assets/ for legacy Text, or the '<name> SDF.asset' made by import_font for tmp.")] = None,
    corner_radius: Annotated[int | None, Field(ge=0, description="Rounded corners in pixels for panel, image or button. Not together with sprite.")] = None,
    outline: Annotated[EffectOptions | Literal[False] | None, Field(description='Outline {"color": "#000000", "distance": [2, -2]}, or false to remove it.')] = None,
    shadow: Annotated[EffectOptions | Literal[False] | None, Field(description='Shadow {"color": "#00000080", "distance": [2, -2]}, or false to remove it.')] = None,
    preserve_aspect: Annotated[bool | None, Field(description="Keep the sprite's proportions when the rect has another shape (images only).")] = None,
    is_on: Annotated[bool | None, Field(description="toggle only: on/off state.")] = None,
    min_value: Annotated[float | None, Field(description="slider only: minimum value.")] = None,
    max_value: Annotated[float | None, Field(description="slider only: maximum value.")] = None,
    value: Annotated[float | None, Field(description="slider only: current value.")] = None,
    whole_numbers: Annotated[bool | None, Field(description="slider only: snap to whole numbers.")] = None,
    placeholder: Annotated[str | None, Field(description="inputfield only: hint shown while empty.")] = None,
    character_limit: Annotated[int | None, Field(ge=0, description="inputfield only: maximum characters, 0 for no limit.")] = None,
    options: Annotated[list[str] | None, Field(description="dropdown only: replaces the option labels.")] = None,
    selected_index: Annotated[int | None, Field(ge=0, description="dropdown only: index of the selected option.")] = None,
    horizontal: Annotated[bool | None, Field(description="scrollrect only: scroll horizontally.")] = None,
    vertical: Annotated[bool | None, Field(description="scrollrect only: scroll vertically.")] = None,
    layout_element: Annotated[LayoutElementOptions | Literal[False] | None, Field(description='LayoutElement, e.g. {"min_width": 100, "flexible_width": 1}, or false to remove it.')] = None,
    aspect_ratio_fitter: Annotated[AspectRatioOptions | Literal[False] | None, Field(description='AspectRatioFitter, e.g. {"mode": "envelope-parent", "ratio": 1.5}, or false to remove it.')] = None,
    rect_mask_2d: Annotated[bool | None, Field(description="true adds a RectMask2D that clips children to this element; false removes it.")] = None,
) -> dict[str, Any]:
    """Change an existing element: RectTransform, colour, sprite, text, layout group, name, parent, active state
    or the state of an interactive control (toggle on/off, slider value, input field placeholder and limit,
    dropdown options and selection, scroll rect axes)."""
    params = {
        "path": path,
        "name": new_name,
        "parent": new_parent,
        "active": active,
        "siblingIndex": sibling_index,
    }
    params = {key: value for key, value in params.items() if value is not None}
    params.update(
        _ui_params(
            anchor_preset=anchor_preset, anchored_position=anchored_position, size_delta=size_delta,
            anchor_min=anchor_min, anchor_max=anchor_max, pivot=pivot,
            offset_min=offset_min, offset_max=offset_max, color=color, sprite=sprite,
            text=text, font_size=font_size, text_color=text_color, alignment=alignment,
            font_style=font_style, layout=layout, font=font,
            corner_radius=corner_radius, outline=outline, shadow=shadow, preserve_aspect=preserve_aspect,
            is_on=is_on, min_value=min_value, max_value=max_value, value=value,
            whole_numbers=whole_numbers, placeholder=placeholder, character_limit=character_limit,
            options=options, selected_index=selected_index, horizontal=horizontal, vertical=vertical,
            layout_element=layout_element, aspect_ratio_fitter=aspect_ratio_fitter, rect_mask_2d=rect_mask_2d,
        )
    )
    return await _call("update_ui_element", params)


@server.tool()
async def delete_object(
    path: Annotated[str, Field(description="Path of the GameObject to delete (with its children).")],
) -> dict[str, Any]:
    """Delete a GameObject. The user can restore it with Undo."""
    return await _call("delete_object", {"path": path})


@server.tool()
async def set_component_property(
    path: Annotated[str, Field(description="Path of the GameObject that holds the component, e.g. 'Canvas/MainMenu/PlayButton'.")],
    component: Annotated[str, Field(description="Component type name, such as 'Image', 'Button' or 'Text'.")],
    property: Annotated[str, Field(description="Unity serialized field name, such as 'm_Color', 'm_Interactable' or 'm_FontData.m_FontSize' (nested fields use dots).")],
    value: Annotated[Any, Field(description="The new value as JSON: a number, bool, string, enum name or index, hex colour '#RRGGBB', [x, y], [x, y, z], [x, y, z, w], [x, y, width, height], an asset path under Assets/ for an object reference, or null to clear a reference.")],
) -> dict[str, Any]:
    """Set one serialized field of a component on a GameObject, in a single Undo step.

    Use it for properties that have no dedicated tool, for example an Image's raycast target or a
    Text's font size. The value is checked against the field type first; a wrong type changes nothing
    and the error names the expected type. Returns the path, component and property that were set.
    """
    # value stays in the request even when it is null: a null clears an object reference.
    return await _call(
        "set_component_property",
        {"path": path, "component": component, "property": property, "value": value},
    )


@server.tool()
async def save_as_prefab(
    path: Annotated[str, Field(description="Path of the scene object to save as a prefab, e.g. 'Canvas/MainMenu'.")],
    prefab_path: Annotated[str, Field(description="Project path of the new prefab, e.g. 'Assets/UI/MainMenu.prefab'. Its folder must already exist.")],
    overwrite: Annotated[bool, Field(description="Replace a prefab that already exists at prefab_path.")] = False,
) -> dict[str, Any]:
    """Save a scene object as a prefab asset. The scene object stays as it is and is not linked to the prefab.

    Returns the prefab path, the source path, how many children it has, and sceneObjectLinked=false.
    Not undoable. Refuses while a prefab is open in Prefab Mode.
    """
    return await _call(
        "save_as_prefab",
        {"path": path, "prefabPath": prefab_path, "overwrite": overwrite},
    )


@server.tool()
async def save_scene(
    path: Annotated[str | None, Field(description="Project path to save the active scene to, e.g. 'Assets/Scenes/Main.unity'. Omit to save the scene in place; a scene that was never saved needs a path.")] = None,
    overwrite: Annotated[bool, Field(description="Replace a scene that already exists at path.")] = False,
) -> dict[str, Any]:
    """Save the active scene, or save it to a new path. Refuses while a prefab is open in Prefab Mode.

    Returns the scene path and dirty (true if it still has unsaved changes).
    """
    params: dict[str, Any] = {"overwrite": overwrite}
    if path is not None:
        params["path"] = path
    return await _call("save_scene", params)


@server.tool()
async def set_target_design(
    path: Annotated[str, Field(description="Path of the mockup image to reproduce (PNG or JPG), e.g. 'Assets/Design/menu.png'.")],
) -> dict[str, Any]:
    """Set the mockup the UI must match and its resolution. The Canvas Scalers are fitted to that size.

    Returns the stored path, width, height and how many canvases were adjusted.
    """
    return await _call("set_target_design", {"path": path})


@server.tool()
async def import_font(
    path: Annotated[str, Field(description="Font file inside the project's Assets folder, .ttf or .otf, e.g. 'Assets/Fonts/Inter.ttf'. Copy the file into Assets first.")],
    tmp_font_asset: Annotated[bool, Field(description="Also generate a TextMeshPro Font Asset next to the font (needed for textEngine tmp).")] = True,
    replace: Annotated[bool, Field(description="Overwrite an existing TMP Font Asset generated for this font.")] = False,
) -> dict[str, Any]:
    """Import a font into the project and, by default, generate its TextMeshPro Font Asset.

    Returns the font path, the TMP Font Asset path (null if not generated) and an optional note,
    for example when TextMeshPro is not installed.
    """
    return await _call("import_font", {"path": path, "tmpFontAsset": tmp_font_asset, "replace": replace})


@server.tool()
async def import_sprite(
    path: Annotated[str, Field(description="PNG file inside the project's Assets folder, e.g. 'Assets/UI/panel.png'. Copy the file into Assets first.")],
    border: Annotated[
        Vec4 | None,
        Field(description="Nine-slice borders in pixels: [left, bottom, right, top]. Omit to keep the sprite's current borders."),
    ] = None,
    pixels_per_unit: Annotated[int, Field(ge=1, description="Sprite Pixels Per Unit.")] = 100,
) -> dict[str, Any]:
    """Import a PNG as a Sprite (Single mode), optionally as a nine-slice with the given borders.

    Returns the sprite path, the borders applied, whether it is sliced (any border set), its
    pixels per unit and its size in pixels. Use the path as the sprite argument of
    create_ui_element or update_ui_element.
    """
    params: dict[str, Any] = {"path": path, "pixelsPerUnit": pixels_per_unit}
    if border is not None:
        params["border"] = border
    return await _call("import_sprite", params)


@server.tool()
async def compare_to_target(
    reference_path: Annotated[str, Field(description="Absolute path of the mockup on disk (PNG or JPG), the same image given to set_target_design.")],
) -> dict[str, Any]:
    """Capture the UI at the target size and compare it with the mockup.

    Returns ssim (structural similarity, 1 = identical, clamped to 0..1) and pixel_diff
    (mean difference per channel, 0 = identical, 1 = opposite). The mockup is scaled to the
    capture size when they differ. Use it after each change to see how close the UI is.
    """
    reference, rendered, captured = await _capture_against_mockup(reference_path)
    try:
        ssim = ssim_unit(reference, rendered)
        diff = pixel_diff(reference, rendered)
    except ValueError as exc:
        raise ToolError(str(exc)) from exc
    return {
        "ssim": ssim,
        "pixel_diff": max(0.0, min(1.0, diff)),
        "width": captured["width"],
        "height": captured["height"],
        "file": captured["file"],
    }


@server.tool(structured_output=False)
async def diff_to_target(
    reference_path: Annotated[str, Field(description="Absolute path of the mockup on disk (PNG or JPG), the same image given to set_target_design.")],
) -> list[Any]:
    """Capture the UI at the target size and show where it differs from the mockup.

    Returns the five worst regions as JSON (x, y, width, height in pixels, plus pixels,
    mean_error and total_error, each error 0..1) and a heat map image: black where the UI matches
    the mockup, red to yellow where it differs most. Fix the regions listed first.
    """
    reference, rendered, captured = await _capture_against_mockup(reference_path)
    try:
        heatmap = diff_heatmap(reference, rendered)
        regions = worst_regions(reference, rendered, count=5)
    except ValueError as exc:
        raise ToolError(str(exc)) from exc
    summary = json.dumps(
        {
            "width": captured["width"],
            "height": captured["height"],
            "file": captured["file"],
            "regions": regions,
        }
    )
    return [summary, Image(data=heatmap, format="png")]


async def _capture_against_mockup(reference_path: str) -> tuple[bytes, bytes, dict[str, Any]]:
    """Read the mockup, capture the UI and scale the mockup to the capture size.

    Returns (reference PNG, rendered PNG, the capture_game_view result).
    """
    try:
        mockup = Path(reference_path).read_bytes()
    except OSError as exc:
        raise ToolError(f"Cannot read the mockup at '{reference_path}': {exc}. Pass an absolute path to the PNG or JPG.") from exc

    captured = await _call("capture_game_view", {})
    rendered = base64.b64decode(captured["pngBase64"])
    return align_reference(mockup, rendered), rendered, captured


class RegionBox(BaseModel):
    """A crop rectangle in pixels, origin top-left."""

    model_config = ConfigDict(extra="forbid")

    x: int = Field(ge=0)
    y: int = Field(ge=0)
    width: int = Field(ge=1)
    height: int = Field(ge=1)


CropRegion = Annotated[list[int], Field(min_length=4, max_length=4)] | RegionBox


def _region_list(region: list[int] | RegionBox) -> list[int]:
    """The bridge takes [x, y, width, height]; accept the object form too."""
    if isinstance(region, RegionBox):
        return [region.x, region.y, region.width, region.height]
    if isinstance(region, dict):
        region = RegionBox.model_validate(region)
        return [region.x, region.y, region.width, region.height]
    x, y, width, height = region
    return [x, y, width, height]


@server.tool()
async def crop_from_target(
    reference_path: Annotated[str, Field(description="Absolute path of the mockup on disk (PNG or JPG), the same image given to set_target_design.")],
    region: Annotated[CropRegion, Field(description="Rectangle to cut out, [x, y, width, height] or {x, y, width, height}, in pixels of the mockup, origin top-left.")],
    output_path: Annotated[str, Field(description="Absolute path of the PNG to write inside the Unity project's Assets folder, e.g. 'D:/Game/Assets/UI/Crops/icon.png'. Its folder must exist.")],
    pixels_per_unit: Annotated[int, Field(ge=1, description="Sprite Pixels Per Unit of the imported sprite.")] = 100,
    border: Annotated[Vec4 | None, Field(description="Nine-slice borders in pixels: [left, bottom, right, top]. Omit for a plain sprite.")] = None,
) -> dict[str, Any]:
    """Cut a rectangle out of the mockup, save it under Assets/ and import it as a Sprite.

    The region is in mockup pixels, not in the Unity capture. The file must be inside an
    Assets folder; the Unity path (Assets/...) is derived from it and imported with import_sprite.
    Returns the written file, its size, the Unity asset path and the import result. Use the
    returned sprite path as the sprite argument of create_ui_element or build_ui_tree.
    """
    asset_path = _assets_path_of(output_path)
    try:
        data = Path(reference_path).read_bytes()
    except OSError as exc:
        raise ToolError(f"Cannot read the mockup at '{reference_path}': {exc}. Pass an absolute path to the PNG or JPG.") from exc

    x, y, width, height = _region_list(region)
    try:
        png = crop_png(data, x, y, width, height)
    except ValueError as exc:
        raise ToolError(str(exc)) from exc

    try:
        Path(output_path).write_bytes(png)
    except OSError as exc:
        raise ToolError(f"Cannot write the crop to '{output_path}': {exc}.") from exc

    params: dict[str, Any] = {"path": asset_path, "pixelsPerUnit": pixels_per_unit}
    if border is not None:
        params["border"] = border
    sprite = await _call("import_sprite", params)
    return {"file": output_path, "assetPath": asset_path, "x": x, "y": y, "width": width, "height": height, "sprite": sprite}


def _assets_path_of(output_path: str) -> str:
    """Turn '.../MyGame/Assets/UI/icon.png' into 'Assets/UI/icon.png'. Raises ToolError otherwise."""
    parts = [part for part in re.split(r"[\\/]+", output_path) if part]
    if not parts or not parts[-1].lower().endswith(".png") or "Assets" not in parts[:-1]:
        raise ToolError(
            f"output_path '{output_path}' must be a .png inside the project's Assets folder, "
            "e.g. 'D:/Game/Assets/UI/Crops/icon.png'."
        )
    index = len(parts) - 1 - parts[::-1].index("Assets")
    return "/".join(["Assets", *parts[index + 1:]])


# structured_output=False: the result mixes text and an image, which has no JSON schema.
@server.tool(structured_output=False)
async def capture_game_view(
    width: Annotated[int | None, Field(ge=16, le=4096, description="Defaults to the Canvas Scaler reference width.")] = None,
    height: Annotated[int | None, Field(ge=16, le=4096, description="Defaults to the Canvas Scaler reference height.")] = None,
    background: Annotated[str | None, Field(description="Colour behind the UI when the scene has no main camera, e.g. '#202020'.")] = None,
    max_side: Annotated[int | None, Field(ge=16, le=4096, description="Shrink the longer side to this many pixels, keeping the aspect ratio. Use it to save tokens on large captures.")] = None,
    region: Annotated[CropRegion | None, Field(description="Crop the capture to [x, y, width, height] or {x, y, width, height} in pixels of the (possibly shrunk) capture, origin top-left.")] = None,
) -> list[Any]:
    """Render the UI to a PNG (works in Edit Mode) so you can compare it with the target design.

    Use max_side and region to look at a part of a large screen without sending the whole image.
    The summary reports the size of the source render and of the returned image.
    """
    params: dict[str, Any] = {"width": width, "height": height, "background": background, "maxSide": max_side}
    if region is not None:
        params["region"] = _region_list(region)
    result = await _call("capture_game_view", {k: v for k, v in params.items() if v is not None})
    png = base64.b64decode(result["pngBase64"])
    summary = (
        f"Captured {result['width']}x{result['height']} "
        f"(source {result['sourceWidth']}x{result['sourceHeight']}); saved to {result['file']}"
    )
    return [summary, Image(data=png, format="png")]


SideSize = Annotated[int, Field(ge=16, le=4096)]
ResolutionPair = tuple[SideSize, SideSize]
Resolutions = Annotated[
    list[ResolutionPair],
    Field(min_length=1, max_length=8, description="1 to 8 [width, height] pairs, e.g. [[1920, 1080], [1280, 720]]. Each side 16 to 4096 pixels."),
]


@server.tool()
async def check_layout(
    resolutions: Resolutions,
    return_images: Annotated[bool, Field(description="Attach the PNG of each resolution. Off by default because the captures are large.")] = False,
) -> Any:
    """Check the UI at several screen sizes and report, per size, the elements that overlap a sibling,
    extend past the screen edge ("outOfBounds") or lie fully off screen ("offScreen").

    Read-only: it does not change the scene. Each entry also gives the file of the saved capture.
    The "other" field of an overlap issue names the element it overlaps.
    """
    params: dict[str, Any] = {"resolutions": [[w, h] for w, h in resolutions]}
    checked = await _call("check_layout", params)
    captured = await _call("capture_game_view", params)
    checks = checked.get("checks", [])
    captures = captured.get("captures", [])
    if len(checks) != len(resolutions) or len(captures) != len(resolutions):
        raise ToolError(
            f"Expected {len(resolutions)} results, got {len(checks)} layout checks and {len(captures)} captures."
        )

    entries: list[dict[str, Any]] = []
    images: list[Image] = []
    for check, capture in zip(checks, captures, strict=True):
        if (check["width"], check["height"]) != (capture["width"], capture["height"]):
            raise ToolError("check_layout and capture_game_view disagree on a size; the scene may have changed between the two calls.")
        entries.append(
            {
                "width": check["width"],
                "height": check["height"],
                "file": capture["file"],
                "elements": check["elements"],
                "issues": check["issues"],
            }
        )
        if return_images:
            images.append(Image(data=base64.b64decode(capture["pngBase64"]), format="png"))

    report = {"resolutions": entries}
    if return_images:
        return [report, *images]
    return report


@server.tool()
async def read_console(
    count: Annotated[int, Field(ge=1, le=300)] = 50,
    types: Annotated[list[Literal["error", "warning", "log"]] | None, Field(description="Filter by type; omit for all.")] = None,
    clear: Annotated[bool, Field(description="Clear the buffer after reading.")] = False,
) -> dict[str, Any]:
    """Read recent Unity Console messages, including compiler errors."""
    params: dict[str, Any] = {"count": count, "clear": clear}
    if types:
        params["types"] = types
    return await _call("read_console", params)


def main() -> None:
    server.run()


if __name__ == "__main__":
    main()
