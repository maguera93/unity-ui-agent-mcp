# Unity UI Agent (MCP)

[![Python server](https://github.com/maguera93/unity-ui-agent-mcp/actions/workflows/python.yml/badge.svg)](https://github.com/maguera93/unity-ui-agent-mcp/actions/workflows/python.yml)

Let AI agents such as **Claude Code** build, inspect and visually check **uGUI** layouts inside the Unity Editor, through the [Model Context Protocol](https://modelcontextprotocol.io).

The goal is a design-to-UI loop: the agent reads a mockup, builds the layout with real Unity components, renders it, compares the render with the design and fixes the differences until they match.

![Demo: Claude Code builds a main menu from a mockup in Unity](Documentation~/demo/demo.gif)

> **Status:** v0.3.0, the first public release. The MCP server is on [PyPI](https://pypi.org/project/unity-ui-agent-mcp/), so `uvx unity-ui-agent-mcp` runs it with nothing else to install. On the 10 reference mockups of the evaluation suite the agent reaches the 0.95 similarity target in every case (mean SSIM 0.962). Figma input is on the roadmap below.

### What's new in 0.3

- **Install in two steps:** the server runs from PyPI with `uvx`, and the Unity package installs from a git URL (OpenUPM listing pending).
- **Interactive controls:** toggles, sliders, input fields, dropdowns and scroll views, besides panels, images, texts and buttons.
- **Real layouts:** horizontal, vertical and grid layout groups, `ContentSizeFitter`, `LayoutElement`, `AspectRatioFitter` and `RectMask2D`.
- **Visual fidelity:** TextMeshPro text with imported fonts, 9-slice sprites, rounded corners, outlines and shadows, and artwork cropped straight from the mockup.
- **Any component property:** `set_component_property` edits any serialized field of any component, with Undo.
- **Save the result:** as a prefab or into the open scene.
- **Responsive checks:** `check_layout` renders the UI at several resolutions and reports elements that leave the screen or overlap.

## How it works

```mermaid
flowchart LR
    A[Claude Code<br/>or any MCP client] -- MCP over stdio --> B[Python MCP server<br/>Server~/]
    B -- HTTP on 127.0.0.1:6400 --> C[Editor bridge<br/>Editor/UiAgentBridge.cs]
    C -- main-thread queue --> D[Unity Editor<br/>scene or prefab]
```

| Part | What it does |
|---|---|
| `Editor/` (C#, Unity package) | A local HTTP bridge inside the Editor. It queues each request and runs it on the main thread, because most of the Unity API is main-thread only. Commands create and edit uGUI elements, describe the hierarchy, render the UI to PNG and read the Console. |
| `Server~/` (Python) | The MCP server. It exposes typed tools to the agent, maps them to bridge commands and retries automatically while Unity recompiles scripts. |

### Design decisions

- **Main-thread queue.** HTTP requests arrive on background threads; they are queued and executed from `EditorApplication.update`, a few per frame so the Editor stays responsive.
- **Domain reloads.** The bridge stops before every script recompilation or Play Mode entry and restarts afterwards. The Python server retries for up to 20 s, so the agent never sees the gap.
- **Everything is undoable.** Every change goes through Unity's `Undo` system, so anything the agent does can be reverted with Ctrl+Z. A whole `build_ui_tree` call is one Undo step, and a call that fails leaves nothing half-built.
- **Edit-Mode screenshots.** Screen Space - Overlay canvases are not drawn by any camera. For the capture, they are switched temporarily to Screen Space - Camera with a hidden camera, rendered at the Canvas Scaler resolution, then restored. The agent can check its work without entering Play Mode.
- **Prefab Mode aware.** When a prefab is open in Prefab Mode, paths resolve inside that prefab, new elements go under the prefab root by default and captures render the prefab, so the agent can build UI prefabs as well as scene UI.
- **Local only.** The bridge listens on 127.0.0.1 and rejects requests that a web page could send (any request with an `Origin` header or without `Content-Type: application/json`). The MCP server only retries requests that never reached Unity, so a timeout cannot apply a change twice.
- **Agent-friendly errors.** Errors explain what to do next, for example "No GameObject found at path 'X'. Use get_hierarchy to see the available paths."

## Tools

| Tool | Purpose |
|---|---|
| `unity_status` | Check the connection, Unity version, Play Mode and open prefab. |
| `get_hierarchy` | Scene or prefab tree with paths, RectTransforms, colours, texts and components. |
| `create_ui_element` | Create a panel, image, text, button, empty container or interactive control (`toggle`, `slider`, `inputfield`, `dropdown`, `scrollrect`) with anchors, size, colour, sprite and text. Text can use TextMeshPro (`text_engine`, `font`); images take `corner_radius`, `outline`, `shadow` and `preserve_aspect`. Layout groups, `ContentSizeFitter`, `LayoutElement`, `AspectRatioFitter` and `RectMask2D` are added with the element, and incompatible combinations are rejected. Creates the Canvas (with Canvas Scaler) and EventSystem if missing. |
| `build_ui_tree` | Create a whole screen in one call: a tree of elements with the same properties as `create_ui_element` plus `children`. Up to 500 elements, one Undo step, all-or-nothing. |
| `update_ui_element` | Change any of the above, rename, re-parent, reorder or enable/disable. |
| `set_component_property` | Set any serialized field of any component through `SerializedObject`, with Undo: numbers, booleans, strings, enums, colours, vectors, `Rect` and asset references under `Assets/`. |
| `delete_object` | Delete a GameObject (undoable). |
| `import_font` | Import a font file and create a TextMeshPro Font Asset. |
| `import_sprite` | Import a PNG as a Sprite, optionally with 9-slice borders. |
| `set_target_design` | Set the mockup the UI must match (absolute PNG or JPG path). The Canvas Scalers adopt its resolution. |
| `crop_from_target` | Crop a region of the mockup and import it as a Sprite, so the UI can reuse the mockup's own artwork. |
| `capture_game_view` | Render the UI to a PNG and return it to the agent as an image. Optional `max_side` shrinks the longer side, `region` crops `[x, y, width, height]` and `resolutions` captures several sizes in one call. |
| `compare_to_target` | Capture the UI and compare it with the mockup: `ssim` (1 = identical) and `pixel_diff` (0 = identical). |
| `diff_to_target` | Capture the UI and return the five regions with the most error plus a heat map (black = match, yellow = largest difference). |
| `check_layout` | Render the UI at several resolutions and report elements that leave the screen and siblings that overlap. |
| `save_as_prefab` | Save a UI element as a prefab under `Assets/`. Cannot be undone. |
| `save_scene` | Save the open scene. Cannot be undone. |
| `read_console` | Recent Console messages, including compiler errors. |

Anchor presets: `center`, `top`, `bottom`, `left`, `right`, `top-left`, `top-right`, `bottom-left`, `bottom-right`, `stretch`, `stretch-top`, `stretch-bottom`, `stretch-left`, `stretch-right`, `stretch-horizontal`, `stretch-vertical`.

## Installation

Requirements: Unity 2021.3 or newer, [uv](https://docs.astral.sh/uv/) (it installs Python 3.10+ for you) and an MCP client such as Claude Code.

### 1. Add the Unity package

Pick one of these options:

- **From OpenUPM** (once the package is listed there), with the [openupm-cli](https://openupm.com/docs/getting-started.html):

  ```bash
  openupm add com.marcaguera.unity-ui-agent
  ```

- **From Git**: in Unity, open **Window > Package Manager > + > Add package from git URL…** and enter:

  ```
  https://github.com/maguera93/unity-ui-agent-mcp.git
  ```

Then open **Window > UI Agent (MCP)**. The status should read *Running on http://127.0.0.1:6400/*.

### 2. Register the MCP server in Claude Code

The server is published on PyPI as `unity-ui-agent-mcp`. `uv` downloads and runs it, so there is nothing else to install. From your Unity project folder:

```bash
claude mcp add unity-ui-agent -- uvx unity-ui-agent-mcp
```

If you changed the port in the Unity window, add `-e UNITY_UI_AGENT_PORT=<port>` after the server name. Other MCP clients can launch the same command over stdio.

**Developing the server?** Clone this repository and run the server from its source instead:

```bash
git clone https://github.com/maguera93/unity-ui-agent-mcp.git
claude mcp add unity-ui-agent -- uv run --directory "/path/to/unity-ui-agent-mcp/Server~" unity-ui-agent-mcp
```

**Tip:** in Unity, set **Preferences > General > Interaction Mode** to *No Throttling*, so commands run quickly while the Editor is in the background.

## Design loop

Give the agent a mockup and it reproduces the screen, checking itself until the UI resembles the design:

1. `set_target_design` with the **absolute** path of the mockup (PNG or JPG). The Canvas Scalers adopt its resolution, and every later capture renders at that size.
2. Build the screen with `build_ui_tree`, using `get_hierarchy` to see what exists.
3. `compare_to_target` with the same path. The agent stops when `ssim` reaches **0.95**, or after **8** correction rounds without reaching it; then it reports the result instead of looping.
4. `diff_to_target` lists the five worst regions and a heat map. The agent fixes the first region with `update_ui_element` and compares again. `capture_game_view` with `max_side` and `region` checks one part of a large screen.
5. `read_console` after each round, to catch errors.

Both thresholds are constants in `Server~/src/unity_ui_agent_mcp/server.py` (`SIMILARITY_THRESHOLD`, `MAX_ITERATIONS`). Comparison uses numpy, scikit-image and Pillow, which `uv` installs with the server. The mockup and the render must have at least 7 px on each side for SSIM.

## Demo

Claude Code builds a main menu from a mockup in Unity 6, compares the render with the design and reads the Console. In this run the first build reached SSIM 0.962, above the 0.95 target, so no correction rounds were needed. The GIF at the top of this page plays at twice the real speed. The recording script (prompt, mockup and steps) is in [`Documentation~/demo/guion.md`](Documentation~/demo/guion.md), and the mockup is [`Documentation~/demo/mockup-menu-principal.png`](Documentation~/demo/mockup-menu-principal.png).

## Example prompt

```
Build a mobile main menu at 1080x1920: a dark background, the title "SKY RUNNER" at the top,
and three stacked buttons (Play, Shop, Settings) in a vertical layout group, centred with
40 px spacing. Use #FFB300 for the Play button. Capture the result, check that it looks
right and fix anything that doesn't.
```

## Evaluation results

The evaluation suite (`Evals~/`) gives the agent 10 reference mockups and runs it on each one until the SSIM reaches **0.95** or it gives up. Results come from the committed baseline [`Evals~/baseline.json`](Evals~/baseline.json), also exported to [`Evals~/results.csv`](Evals~/results.csv). Each row is one case: SSIM is the measured score (1 = identical), rounds are correction rounds after the first build, and tokens are the total used by the run.

| Case | Result | SSIM | Rounds | Tool calls | Time (s) | Tokens |
|---|---|---:|---:|---:|---:|---:|
| case-01-login-movil | passed | 0.957 | 0 | 8 | 45.6 | 212,023 |
| case-02-ajustes-escritorio | passed | 0.972 | 0 | 6 | 48.7 | 146,942 |
| case-03-inventario-tableta | passed | 0.952 | 2 | 17 | 118.3 | 474,139 |
| case-04-hud-escritorio | passed | 0.976 | 0 | 9 | 55.5 | 249,330 |
| case-05-tienda-movil | passed | 0.971 | 0 | 6 | 40.9 | 210,331 |
| case-06-menu-principal-escritorio | passed | 0.958 | 0 | 6 | 33.4 | 133,821 |
| case-07-dialogo-tableta-apaisada | passed | 0.952 | 0 | 7 | 40.3 | 179,915 |
| case-08-mensajes-movil-compacto | passed | 0.960 | 0 | 6 | 59.7 | 149,543 |
| case-09-perfil-movil-alto | passed | 0.958 | 0 | 9 | 73.5 | 269,765 |
| case-10-pausa-hd | passed | 0.959 | 0 | 7 | 30.2 | 194,840 |
| **Mean** (10/10 passed) | | **0.962** | 0.2 | 8.1 | 54.6 | 222,065 |

## Roadmap

- [ ] **Design input:** read a Figma frame or a mockup image as the target.
- [x] **Visual diff:** score each capture against the target (pixel and structural similarity) so the agent knows when to stop.
- [x] **Evaluation suite:** about 10 reference designs with recorded scores, time and tool calls per run, to measure each change to prompts and tools.
- [x] **TextMeshPro, 9-slice sprites and artwork reused from the mockup.**
- [x] **Interactive controls and layout components.**
- [x] **Save the result** as a prefab or into the scene.
- [x] **Multi-resolution check** for elements off screen or overlapping.
- [x] **Editor tests:** 196 EditMode tests on Unity 2021.3 and Unity 6.
- [ ] **OpenUPM listing** (submitted).

## Project layout

```
package.json                 Unity package manifest
Editor/
  UiAgentBridge.cs           HTTP bridge and main-thread queue
  CommandRegistry.cs         Command name -> handler
  SceneQuery.cs              Path lookup in scenes and Prefab Mode
  JsonParams.cs              Parameter parsing helpers
  UiAgentWindow.cs           Window > UI Agent (MCP)
  Commands/                  Hierarchy, UI, capture and console commands
Server~/                     Python MCP server (ignored by Unity)
  src/unity_ui_agent_mcp/    server.py (tools), compare.py (SSIM and heat map)
Documentation~/              Demo recording, its script and the release checklist (ignored by Unity)
```

## Development and CI

GitHub Actions workflows:

- **Python server** (`.github/workflows/python.yml`): `ruff` and `pytest` in `Server~/`, on Python 3.10 and 3.12, on pushes and pull requests. It needs no secrets.
- **Publish to PyPI** (`.github/workflows/pypi.yml`): when a GitHub release is published, builds the server and uploads it to PyPI with trusted publishing. The release tag must match the version in `Server~/pyproject.toml`. It needs no stored token.
- **Unity Editor tests** (`.github/workflows/unity.yml`): EditMode tests in `TestHost~/`, on Unity 2021.3 and Unity 6. It needs these repository secrets, which the repository owner creates in **Settings > Secrets and variables > Actions**:

| Secret | Value |
| --- | --- |
| `UNITY_LICENSE` | The license file contents for the Unity activation. |
| `UNITY_EMAIL` | The email of the Unity account that owns the license. |
| `UNITY_PASSWORD` | The password of that Unity account. |

Without `UNITY_LICENSE` the Unity job is skipped and the rest of the workflow still passes. Never write these values in the workflow files; the workflows read them only through `secrets.*`.

## License

MIT © Marc Agüera Garcia
