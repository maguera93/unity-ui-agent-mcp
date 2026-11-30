# Changelog

## [0.1.0] - 2026-11-30

### Added
- Editor HTTP bridge with a main-thread command queue and automatic restart after domain reloads.
- Commands: `ping`, `get_hierarchy`, `create_ui_element`, `update_ui_element`, `delete_object`, `capture_game_view` and `read_console`.
- Edit-Mode UI capture to PNG.
- Prefab Mode support.
- Undo for every change.
- `Window > UI Agent (MCP)` status window.
- Python MCP server (`Server~/`) with typed tools and retries while Unity recompiles.
