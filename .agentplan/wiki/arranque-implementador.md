---
title: "Arranque en frío: implementador"
tags: [runbook, implementador]
updated_by: opus-planner-1
updated_at: 2026-12-01T12:04:20.2784019+01:00
---
# Arranque en frío: implementador

Léelo entero antes de actuar.

## 1. Identidad y estado
- Tu alias te lo da tu orquestador de sprint en el brief: úsalo en `agent`. No te registres.
- `projectPath` = `D:\Documentos\GitHub\unity-ui-agent-mcp` (checkout principal), aunque trabajes en tu worktree.
- La rama base de tu sprint es `sprint/spN` (te la da el brief). Tu worktree sale de ella; nunca trabajes contra master.
- `list_in_progress`, luego `my_tasks(agent)`.

## 2. Por cada tarea
1. Trae la rama del sprint a la tuya: `git fetch` y `git merge sprint/spN` en tu worktree.
2. `get_task(taskId, fields=[rule_content, acceptance, spec, files_hint, deps])`. Usa el `rules`/`rulesVersion` que devuelve.
3. `find_procedure(título)`, `find_decisions`, `search_history`. Si tu orquestador te cambia el plan (consulta respondida, decisión nueva), relee la tarea antes de seguir: no termines con el plan antiguo.
4. `start_task`. Toca solo los ficheros de tu capa y de la tarea.
5. `checkpoint_task` tras cada paso significativo (lo hecho, lo siguiente, ficheros).
6. Verifica:
   - **Python** (`Server~/`): `uv run ruff check` y `uv run pytest`.
   - **Editor** (C#): `scripts/run_editor_tests.ps1 -UnityExe "C:\Program Files\Unity\Hub\Editor\<versión>\Editor\Unity.exe"` con 2021.3.28f1 y con 6000.3.10f1. El script copia `TestHost~` fuera del paquete y deja XML y log fuera del repo (decisión D-01EGF616). Nunca lances Unity con `-projectPath TestHost~` dentro del paquete. Cierra cualquier otro Unity antes: el bridge usa el puerto 6400 y los tests HTTP fallan si está ocupado. Revisa el XML y el log (errores y avisos de compilación).
   - **Docs/CI**: enlaces y comandos comprobados; workflows validados. game-ci corre Unity en Docker y solo monta el workspace.
7. Revisa tu propio diff completo (`git diff sprint/spN...`).
8. Un commit por tarea. `complete_task(commit=hash, notes=…)` con autocrítica: riesgos, dudas y lo que no cubre.
9. `save_procedure` si el trabajo es repetible.

## 3. Si algo falla
- Spec ambigua o choca con una regla: `ask(to=<tu orquestador>, taskId, blocking=true)`.
- Imprevisto fuera de tu tarea: `add_task_note(type=issue)` y `block_task`; no amplíes el alcance.
- Si repites el mismo comando sin avanzar, para, haz checkpoint y pregunta.
- No marques tests con `[Ignore]` para salir del paso: solo con un bug del paquete documentado y aceptado por el humano.

## 4. Límites
- No apruebas, no haces push, no publicas, no fusionas: eso es de tu orquestador o del humano.
- No puedes ver ventanas ni juzgar «a ojo»: verifica con tests, capturas comparadas por métrica o deja una prueba manual documentada.
- `sign_off(agent)` al terminar tu trabajo.
