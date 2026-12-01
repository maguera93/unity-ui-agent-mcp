---
title: Material para el README final
tags: [readme, documentacion]
updated_by: opus-planner-sp2prep
updated_at: 2026-12-01T17:01:53.8559488+01:00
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
- `baseline.json` is **provisional** (from a dry run, all values null). The "Evaluation results" section needs the first real run and a real baseline.
- Roadmap: "Evaluation suite" becomes done once the real baseline is committed.

### Left for the human (Spanish)
1. **Primera ejecución real** con `claude -p` (gasta tokens; tope de SP2: 60 % semanal). Empezar por un caso. El modo real (claude + uv + Unity + bridge) no se ha ejecutado nunca.
2. **`uv` no está en el PATH** de esta máquina: instalarlo o pasar `--uv-bin <ruta>`.
3. **Línea base real:** `report.py <carpeta> --write-baseline Evals~/baseline.json` y commit en la rama del sprint («evals: línea base real»).
4. **`scripts/` sin `.meta`:** al abrir `Evals~/UnityProject`, Unity crea `scripts.meta` y `*.ps1.meta` sin seguimiento en el repo. Falta una tarea para renombrar la carpeta a `scripts~` o versionar los `.meta`.
