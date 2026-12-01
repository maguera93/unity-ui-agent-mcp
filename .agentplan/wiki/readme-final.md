---
title: Material para el README final
tags: [readme, documentacion]
updated_by: opus-planner-1
updated_at: 2026-12-01T12:04:34.0439089+01:00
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
