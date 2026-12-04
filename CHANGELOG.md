# Changelog

All notable changes to this project are documented here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the project uses [Semantic Versioning](https://semver.org/spec/v2.0.0.html): `package.json`, `Server~/pyproject.toml` and `Server~/src/unity_ui_agent_mcp/__init__.py` always carry the same version, and `Server~/tests/test_version.py` checks it.

## [Unreleased]

## [0.3.0] - 2026-12-03

### Added
- Design loop: `set_target_design`, `compare_to_target` (SSIM and pixel difference) and `diff_to_target` (worst regions and a heat map). `capture_game_view` takes `max_side`, `region` and `resolutions`.
- Visual fidelity: `import_font`, `import_sprite` (9-slice) and `crop_from_target`; TextMeshPro text, `corner_radius`, `outline`, `shadow` and `preserve_aspect` on the create, update and build tools.
- Interactive controls (`toggle`, `slider`, `inputfield`, `dropdown`, `scrollrect`) and layout components (layout groups, `ContentSizeFitter`, `LayoutElement`, `AspectRatioFitter`, `RectMask2D`).
- `set_component_property`, `save_as_prefab`, `save_scene` and `check_layout`.
- Evaluation suite in `Evals~/` with 10 reference mockups; the committed baseline passes 10/10 with mean SSIM 0.962.
- The Python MCP server is packaged for PyPI, so it can run with `uvx unity-ui-agent-mcp` without a manual install of its dependencies.
- Semantic versioning: the Unity package and the Python package share one version number.
- `build_ui_tree`: creates a whole UI hierarchy in one call, as a single Undo step. If any node fails, nothing is created and the error names the node.

### Fixed
- `capture_game_view` rendered nothing in Prefab Mode: the capture camera was placed under the prefab root and outside the prefab's preview scene. UI prefabs whose root is not a Canvas are now rendered through their "Canvas (Environment)".
- In Prefab Mode, paths included "Canvas (Environment)", so returned paths could not be used in later calls; and elements created without a parent went to a new Canvas outside the prefab instead of under the prefab root.
- `create_ui_element` left a half-configured element (and a new Canvas) behind when a property was invalid.
- The MCP server retried requests after a timeout, which could apply a change twice. It now retries only when the connection is refused (Unity reloading).

### Security
- The bridge rejects requests with an `Origin` header or without `Content-Type: application/json`, so web pages open in a browser cannot send commands to it.

## [0.1.0] - 2026-11-30

### Added
- Editor HTTP bridge with a main-thread command queue and automatic restart after domain reloads.
- Commands: `ping`, `get_hierarchy`, `create_ui_element`, `update_ui_element`, `delete_object`, `capture_game_view` and `read_console`.
- Edit-Mode UI capture to PNG.
- Prefab Mode support.
- Undo for every change.
- `Window > UI Agent (MCP)` status window.
- Python MCP server (`Server~/`) with typed tools and retries while Unity recompiles.
