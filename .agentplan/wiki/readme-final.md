---
title: Material para el README final
tags: [readme, documentacion]
updated_by: opus-main-sp5cierre
updated_at: 2026-12-03T15:28:12.2007435+01:00
---
# Material para el README final

Página viva que mantiene el orquestador principal: al cerrar cada sprint añade aquí, **en inglés y listo para pegar**, lo que ese sprint aporta al README final (funciones, instalación, desarrollo, decisiones visibles para el usuario). Al terminar el proyecto (H6.x), el README se redacta a partir de esta página.

## Estructura prevista del README final
1. Pitch y demo (GIF) — E6/H6.3
2. How it works (arquitectura) — ya existe en el README
3. Tools — se amplía en E2, E4, E5
4. The design-to-UI loop (objetivo, puntuación, diferencias, criterio de parada) — E2
5. Installation (`uvx`, OpenUPM, git URL) — E6
6. Evaluation results — E3, H6.4
7. Development, testing and CI — SP0
8. Roadmap and license

---

## SP0 · Quality and CI (closed 2026-12-01)

### Development and testing
- **Editor tests.** 17 EditMode tests in `Tests/Editor/` (Unity Test Framework) cover `build_ui_tree`, Undo, Prefab Mode, captures and the bridge's local-only HTTP checks. They run on Unity 2021.3 LTS and Unity 6.
- **Run them locally** with `scripts/run_editor_tests.ps1 -UnityExe "<path to Unity.exe>"`. The script copies the `TestHost~` project outside the package folder before running (Unity 6 fails Prefab Mode tests when the host lives inside the package) and writes the NUnit XML and the log outside the repo. Close any other Unity instance first: the bridge listens on port 6400.
- **Server tests.** `uv run pytest` and `uv run ruff check` in `Server~/`. The tests use a fake HTTP bridge, so they need no Unity.
- **Install check.** `scripts/check_install.ps1` creates a clean Unity project, adds the package from the git URL and compiles it.

### CI
- `python.yml`: ruff and pytest on Python 3.10 and 3.12, no secrets needed.
- `unity.yml`: EditMode tests on Unity 2021.3 and Unity 6 with game-ci. Needs the `UNITY_LICENSE`, `UNITY_EMAIL` and `UNITY_PASSWORD` repository secrets; without them the job is skipped.
- README badge for the Python workflow.

### Notes for the final README
- Mention Unity 6 support explicitly now that it is tested.
- Known limitation until H1.1.5: Editor HTTP tests use the fixed port 6400.

---

## SP1 · Image → UI (closed 2026-12-01, PR #3)

### Tools
| Tool | What it does |
|---|---|
| `set_target_design` | Set the mockup the UI must match (absolute PNG or JPG path). The Canvas Scalers adopt its resolution. |
| `capture_game_view` | Now takes optional `max_side` (shrinks the longer side) and `region` (`[x, y, width, height]` crop). |
| `compare_to_target` | Capture the UI and compare it with the mockup: `ssim` (1 = identical) and `pixel_diff` (0 = identical). |
| `diff_to_target` | Capture the UI and return the five regions with the most error plus a heat map (black = match, yellow = largest difference). |

### The design-to-UI loop
1. `set_target_design` with the absolute path of the mockup. Every later capture renders at its resolution.
2. Build the screen with `build_ui_tree`, using `get_hierarchy` to see what exists.
3. `compare_to_target`. The agent stops when `ssim` reaches **0.95**, or after **8** correction rounds without reaching it, and reports the result.
4. `diff_to_target` lists the five worst regions; the agent fixes the first one with `update_ui_element` and compares again. `capture_game_view` with `max_side` and `region` checks one part of a large screen.
5. `read_console` after each round to catch errors.

Both thresholds are constants in `Server~/src/unity_ui_agent_mcp/server.py` (`SIMILARITY_THRESHOLD`, `MAX_ITERATIONS`). The server's INSTRUCTIONS describe this loop and the stop rule to the agent.

### Development
- Comparison lives in `Server~/src/unity_ui_agent_mcp/compare.py` and uses numpy, scikit-image and Pillow (installed by `uv`). SSIM needs at least 7 px on each side.
- New Editor tests: target design, capture `max_side`, capture `region` and target commands (`Tests/Editor/`). New server tests: `test_compare.py` and the new tools in `test_tools.py`.

### Notes for the final README
- Roadmap: "Visual diff" is done; "Design input" is half done (mockup image yes, Figma no).
- The evaluation results (E3) should report `ssim` with the same 0.95 threshold.

---

## SP2 · Evaluation (closed 2026-12-01; first real run pending)

### Evaluation suite (`Evals~/`)
- **10 reference cases** in `Evals~/cases/<id>/`: a `mockup.png` and a `case.json` (resolution, notes, origin, licence). They are original designs drawn by `cases/generate_mockups.py`, which produces identical files on every run. They cover phone portrait, tablet, desktop and HD screens: login, settings, inventory, HUD, shop, main menu, dialog, messages, profile and pause.
- **`validate_cases.py`** checks every case file and the size of every PNG.
- **`UnityProject/`**: a Unity 6 project that loads the package from the local path, with the scene `Assets/Scenes/Eval.unity`.
- **`run_eval.py`** runs each case with `claude -p` (stream JSON, only the project's MCP tools plus `Read`). It resets the scene through the bridge before each case and measures SSIM itself at the end (`measure_case.py`, the same comparison as `compare_to_target`), so it never trusts the score the agent reports. A case passes with SSIM ≥ 0.95, no timeout (900 s by default) and exit code 0. `--dry-run` walks all cases with a fake agent, with no Unity and no tokens. Options: `--cases`, `--out`, `--timeout`, `--model`, `--claude-bin`, `--uv-bin`.
- **`report.py`** writes a Markdown or JSON report with per-case and total metrics (SSIM, rounds, time, tool calls, tokens, pass rate). `--baseline` shows the change against `baseline.json`; `--write-baseline` stores a run as the new baseline. Cases without an SSIM count as failures.
- **Tests:** 105 pytest tests (`python -m pytest Evals~/tests`), no Unity needed.

### How to run it
1. Open `Evals~/UnityProject` in Unity 6 with the `Eval` scene, with no other Unity instance open (the bridge uses port 6400).
2. `python Evals~/run_eval.py --out <folder outside the repo>` (try one case first with `--cases case-10-pausa-hd`).
3. `python Evals~/report.py <folder> --baseline Evals~/baseline.json --md <folder>/report.md`.

### Notes for the final README
- The real baseline (`baseline.json`) was committed after SP2: **8/10 cases pass**; case-03 and case-09 fail.
- Roadmap: "Evaluation suite" is done.

### Left for the human (Spanish)
1. **`scripts/` sin `.meta`:** al abrir `Evals~/UnityProject`, Unity crea `scripts.meta` y `*.ps1.meta` sin seguimiento en el repo. Falta una tarea para renombrar la carpeta a `scripts~` o versionar los `.meta`.

---

## SP3 · Visual fidelity (closed 2026-12-02, PR #5)

### Tools
| Tool | What it does |
|---|---|
| `import_font` | Import a font file and create a TextMeshPro Font Asset with a dynamic atlas. |
| `import_sprite` | Import a PNG as a Sprite, optionally with 9-slice borders. Works on a file that was just written to disk. |
| `crop_from_target` | Crop a region of the target mockup, save it under `Assets/` and import it as a Sprite, so the UI can reuse the mockup's own artwork. |

The create, update and build tools (`create_ui_element`, `update_ui_element`, `build_ui_tree`) now take:
- `text_engine` (`tmp` or `legacy`) and `font` for text. TextMeshPro is used when it is installed and falls back to legacy `Text` when it is not.
- `corner_radius` for rounded corners (a rounded-rect sprite shipped with the package plus `pixelsPerUnitMultiplier`).
- `outline` and `shadow` effects.
- `preserve_aspect` for images.

### How it works
- **No hard dependency on TextMeshPro.** The package detects it with asmdef `versionDefines` (symbol `UI_AGENT_TMP`) and reaches it through reflection, so it compiles in projects without TMP.
- **Undo:** created objects are registered in Undo right after creation, so a creation that fails partway leaves nothing behind.

### Development and testing
- 81 EditMode tests pass on Unity 6 (6000.3) and 2021.3; an SSIM test checks `corner_radius` against a committed reference image.
- 85 server tests (`uv run pytest` in `Server~/`).

### Notes for the final README
- Roadmap: "TextMeshPro", "9-slice sprites" and "Reuse artwork from the mockup" are done.
- Known limitations: TMP is used through reflection (an API removed in a future TMP version would fail at run time, not at compile time); `corner_radius` loads its sprite from a path that includes the package name.
- The "Evaluation results" section needs a real run after SP3 to show whether these tools improve on the SP2 baseline (8/10).

### Left for the human (Spanish)
1. **Evaluación real tras el SP3** contra `Evals~/baseline.json` (unos 800k tokens por caso): sin ella no está confirmado que no haya regresiones de fidelidad.
2. Revisar en la PR #5: TMP por reflexión (`enableWordWrapping` obsoleto en Unity 6), la ruta del PNG de `corner_radius` y la escritura a disco de `crop_from_target`.
3. Sigue pendiente lo de `scripts/` sin `.meta` (SP2).

---

## SP4 · Components and persistence (closed 2026-12-03)

### Tools
| Tool | What it does |
|---|---|
| `set_component_property` | Set any serialized field of any component on a UI element, by component type and property path, through `SerializedObject` with Undo. Supports numbers, booleans, strings, enums, colours, `Vector2/3/4`, `Vector2Int/3Int`, `Rect` and object references (an asset path under `Assets/`, type-checked; `null` clears it). Unsupported types fail with the list of supported ones. |
| `save_as_prefab` | Save a UI element as a prefab asset under `Assets/`. |
| `save_scene` | Save the open scene. |
| `check_layout` | Render the UI at several resolutions and report, per resolution, elements that leave the screen and siblings that overlap. Images are returned only with `return_images=true`. |

The create, update and build tools now also create and configure:
- **Interactive controls:** `toggle`, `slider`, `inputfield`, `dropdown` and `scrollrect` (with viewport, content and scrollbars).
- **Layout:** horizontal, vertical and grid layout groups (padding, spacing, alignment, child control), `ContentSizeFitter`, `LayoutElement`, `AspectRatioFitter` and `RectMask2D`, with validation of incompatible combinations.

`capture_game_view` takes `resolutions` to capture several sizes in one call.

### How it works
- **Saving cannot be undone:** `save_as_prefab` and `save_scene` write to disk, return `undoable=false` and refuse to run in Prefab Mode.
- **`check_layout`** temporarily switches Screen Space Overlay canvases to a camera with a RenderTexture and restores them afterwards. Overlap detection is between siblings only, with a 0.5 px tolerance.

### Development and testing
- 196 EditMode tests pass on Unity 6 (6000.3.10f1, three runs) and 2021.3.28f1, on a clean `git archive` copy.
- 122 server tests (`uv run pytest`) and `ruff` clean in `Server~/`.

### Notes for the final README
- Roadmap: "Interactive controls", "Layout groups", "Generic property editing", "Save as prefab/scene" and "Multi-resolution check" are done.
- Known limitations: `capture_game_view` with `resolutions` can return very large responses (base64 per size); `check_layout` only checks siblings for overlap; saving is not undoable.

### Left for the human (Spanish)
1. **Evaluación real** contra `Evals~/baseline.json` para ver si los controles y el layout mejoran los casos 03 y 09. (Hecha tras el SP4 con el arnés corregido: 10/10, SSIM medio 0.962; es la línea base actual.)
2. **Puerto 6400 compartido (H1.1.5):** en el SP4 dos rondas de tests se invalidaron por choques y una ejecución de Unity 6 se colgó toda la noche. Se resolvió con un bloqueo en `%TEMP%\uuia-unity.lock` y un timeout de 25 min por ejecución; falta resolver H1.1.5.
3. Mejoras menores: el error «Expected N results…» de `check_layout` no dice qué hacer; `update_ui_element` no revierte cambios parciales al fallar; la tarea H5.1.2 quedó con `commit: HEAD` en AgentPlan (su código está fusionado y validado sobre `f399749`).
4. Sigue pendiente lo de `scripts/` sin `.meta` (SP2).

---

## SP5 · Release (closed 2026-12-03)

This sprint wrote the final README sections from this page. What it added:

### Installation
- **Server from PyPI:** `uvx unity-ui-agent-mcp` (works once 0.3.0 is published). `Server~/README.md` is the PyPI project page.
- **Unity package from OpenUPM:** `openupm add com.marcaguera.unity-ui-agent` (works once the package is registered). The git URL install still works.

### Versioning and release
- Semantic versioning from **0.3.0**, kept in sync in `package.json`, `Server~/pyproject.toml` and `__init__.py`; `Server~/tests/test_version.py` fails if they drift.
- `CHANGELOG.md` has a `[0.3.0]` section.
- `.github/workflows/pypi.yml` publishes to PyPI with trusted publishing (OIDC, no token) when a GitHub release is published, and fails if the tag is not `v{version}`.
- `Documentation~/release-v0.3.md` is the step-by-step release checklist for the human.

### Demo and results
- `Documentation~/demo/demo.gif`, recorded in Unity 6 (SSIM 0.962 on the first pass), linked from the README's Demo section. The script is in `Documentation~/demo/guion.md`.
- Evaluation results table in the README and `Evals~/results.csv`, exported from `Evals~/baseline.json` (10/10, mean SSIM 0.962).
- Docs live in `Documentation~/` (not `docs/`) so Unity does not import them into users' projects.

### Development and testing
- 124 server tests, `ruff` clean, `uv build` gives 0.3.0, `twine check` passes, and `uvx` runs from the built wheel. No Editor code changed, so no Unity run was needed.

### Left for the human (Spanish)
1. Fecha real en `CHANGELOG.md` `[0.3.0]`, PyPI (trusted publisher + environment `pypi` en GitHub), etiqueta `v0.3.0` y release en GitHub, y registro en OpenUPM. Detalle en `Documentation~/release-v0.3.md`.
2. `actionlint` no se pudo ejecutar en local: `pypi.yml` se verá por primera vez al publicar la release.
3. **`scripts/` sin `.meta` y 5 `.meta` con GUID inválido** (LayoutCheck, SaveCommands y 3 de test): la Console los muestra al instalar el paquete. Sigue pendiente desde el SP2; renombrar a `scripts~/` o versionar los `.meta`.
4. El commit de plan `dde64c0` arrastró cambios de `.agentplan` anteriores ajenos al SP5 (project.yaml, H1.1.5 T-01M8RE6M).
