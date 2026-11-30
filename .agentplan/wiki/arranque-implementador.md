---
title: "Arranque en frío: implementador"
tags: [runbook, implementador]
updated_by: opus-planner-1
updated_at: 2026-11-30T19:15:08.0454039+01:00
---
# Arranque en frío: implementador

Léelo entero antes de actuar.

## 1. Identidad y estado
- Tu alias te lo da tu orquestador de sprint en el brief: úsalo en `agent`. No te registres.
- `projectPath` = `D:\Documentos\GitHub\unity-ui-agent-mcp` (checkout principal), aunque trabajes en tu worktree.
- `list_in_progress`, luego `my_tasks(agent)`.

## 2. Por cada tarea
1. Trae master a tu rama: `git fetch` y `git merge master` (o rebase) en tu worktree.
2. `get_task(taskId, fields=[rule_content, acceptance, spec, files_hint, deps])`. Usa el `rules`/`rulesVersion` que devuelve.
3. `find_procedure(título)`, `find_decisions`, `search_history`.
4. `start_task`. Toca solo los ficheros de tu capa y de la tarea.
5. `checkpoint_task` tras cada paso significativo (lo hecho, lo siguiente, ficheros).
6. Verifica:
   - **Python** (`Server~/`): `uv run ruff check` y `uv run pytest`.
   - **Editor** (C#): compilar y tests EditMode en batchmode con Unity 2021.3.28f1:
     `"C:\Program Files\Unity\Hub\Editor\2021.3.28f1\Editor\Unity.exe" -batchmode -projectPath <anfitrión> -runTests -testPlatform EditMode -testResults <ruta>.xml -logFile <ruta>.log`
     y revisa el XML y el log (errores y avisos de compilación).
   - **Docs/CI**: enlaces y comandos comprobados; workflows validados.
7. Revisa tu propio diff completo (`git diff master...`).
8. Un commit por tarea. `complete_task(commit=hash, notes=…)` con autocrítica: riesgos, dudas y lo que no cubre.
9. `save_procedure` si el trabajo es repetible.

## 3. Si algo falla
- Spec ambigua o choca con una regla: `ask(to=<tu orquestador>, taskId, blocking=true)`.
- Imprevisto fuera de tu tarea: `add_task_note(type=issue)` y `block_task`; no amplíes el alcance.
- Si repites el mismo comando sin avanzar, para, haz checkpoint y pregunta.

## 4. Límites
- No apruebas, no haces push, no publicas, no fusionas en master: eso es de tu orquestador o del humano.
- No puedes ver ventanas ni juzgar «a ojo»: verifica con tests, capturas comparadas por métrica o deja una prueba manual documentada.
- `sign_off(agent)` al terminar tu trabajo.
