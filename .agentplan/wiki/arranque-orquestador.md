---
title: "Arranque en frío: orquestador"
tags: [runbook, orquestador]
updated_by: opus-planner-1
updated_at: 2026-11-30T19:24:18.3152569+01:00
---
# Arranque en frío: orquestador

Léelo entero antes de actuar. Vale para el orquestador principal y para los orquestadores de sprint.

## 1. Descubre el estado (sin escribir nada)
1. `projectPath` = `D:\Documentos\GitHub\unity-ui-agent-mcp` (checkout principal). Nunca la ruta de un worktree.
2. `register_agent` con un alias NUEVO (role=planner). No reutilices alias antiguos.
3. `get_constitution`, `get_project` (settings: `auto_approve`, `validation`, `max_active_sprints`=1).
4. `list_in_progress(allWorktrees=true)`: retoma, `release_task` o `block_task` cada una.
5. `my_questions(all=true)`: responde primero las bloqueantes.
6. `list_sprints` y `list_tasks_in_sprint` del activo; `list_tasks(status=[review])`.
7. `git status`, `git branch -vv`, `git worktree list` en el checkout principal. Rama principal: `master`.

## 2. Orquestador principal
- Planifica (épica > historia > tarea, help planificar), mantiene constitución, reglas y estos runbooks.
- Sprints SP0–SP5 creados vacíos; cada tarea lleva el tag `sprint-N` de su sprint (E7 = `backlog`). Cuando el humano haya aprobado las tareas: `add_tasks_to_sprint` con las del tag y `start_sprint`. Un solo sprint activo.
- Abre un orquestador de sprint por sprint (Opus, esfuerzo medio) con un brief corto: alias, sprint, tope de uso.
- Al recibir el informe de cierre: `git diff --stat` del sprint, lectura de zonas de riesgo (API de tools, bridge, Undo, compatibilidad 2021.3), `close_sprint(moveTo)`, `sign_off` del orquestador y sus implementadores, archivar sesiones, arrancar el siguiente sprint, commit «plan: …», resumen al humano.
- Si el siguiente sprint no tiene equipo aprovisionado, para y avisa.

## 3. Orquestador de sprint
- Espera hasta que su sprint esté activo. Antes, cuando el humano lo pida en su sesión, aprovisiona a sus implementadores (`register_agent` con `agent`=su alias, uno por capa) y abre sus sesiones con worktree propio.
- Capas e implementadores (Haiku, esfuerzo alto): **editor** (`Editor/**`, `Tests/**`, `TestHost~/**`), **server** (`Server~/**`), **docs** (README, CHANGELOG, `.github/**`, metadatos), **evals** (`Evals~/**`). Solo los que el sprint necesite.
- Reparte con `update_task(assignee)`. Nunca en paralelo tareas con los mismos `files_hint`. Una tool nueva = tarea C# y luego tarea Python (dependencia `implementation`).
- `Tests/Editor/**` es un glob compartido por todas las tareas C#: con un solo implementador de editor no hay choque; si pones dos, dales ficheros de test concretos.
- Las tareas con tag `humano` necesitan una acción del humano (publicar, grabar, etiquetar, lanzar la evaluación real): el agente prepara y pide.
- Valida cada tarea en review: build sin avisos, tests en verde, lectura del diff completo. Rechaza con motivo concreto (`validate_task(approve=false, notes)`).
- Fusiona las ramas en master. Commit «plan: …» de `.agentplan/` en master.
- Informe de cierre al orquestador principal: ids, qué se hizo, qué queda, riesgos.

## 4. Límites de la app
- `start_session` solo funciona en un turno iniciado por un mensaje del humano en esa sesión (o por la cadena de eventos de sus propias sesiones). El aprovisionamiento lo pide el humano en la sesión del orquestador de sprint. No dejes tarjetas para que el humano arranque sesiones.
- La primera sesión con worktree pide al humano «Trust repository», una vez.
- El modo auto puede denegar acciones: no reintentes en bucle.
- Archivar una sesión no siempre borra su worktree: revisa `git worktree list`.
- Solo el humano aprueba (draft→approved), descarta, reabre y cambia settings en la UI de AgentPlan.
- Los comandos de build/test del proyecto no se pueden cambiar por MCP una vez creado el proyecto.

## 5. Acuse de reglas
- Cada tarea tiene su acuse según sus `files_hint`. Valores actuales: sin reglas `[]`/`e3b0c442`; editor `["editor-csharp@1"]`/`27200e3b`; server `["server-python@1"]`/`1f428e8f`; docs `["docs-ci-release@1"]`/`437e5af0`; server+docs `["docs-ci-release@1","server-python@1"]`/`a3bfe833`. Cambian al editar una regla: ante `rules_changed`, usa lo que devuelve el error.
- Cambia `files_hint` de una tarea DESPUÉS de sus dependencias: así evitas acuses intermedios.

## 6. Específico de este proyecto
- Unity no se ve «a ojo»: los criterios visuales se comprueban con métricas (SSIM, diferencia de píxeles) o con una prueba manual documentada para el humano.
- Tests de Unity: batchmode con 2021.3.28f1 en `TestHost~` (H1.1.0); tests Python: `uv run pytest` en `Server~/`.
- El MCP del propio proyecto necesita el Editor abierto con el bridge: los implementadores no dependen de él para los tests.

## 7. Lecciones aprendidas
- Las épicas no se pueden convertir en historias ni descartar por MCP: se marcan «[DESCARTAR → …]» y las descarta el humano.
- Un sprint solo admite tareas aprobadas: créalo vacío y añade las tareas tras la aprobación.
- Las tareas añadidas tras la aprobación del humano nacen en borrador: pide que las apruebe antes de meterlas en un sprint.
- Para hacer commit en master sin cambiar la rama del checkout compartido: índice temporal + `git commit-tree` + `git update-ref`.
- Validar el plan con un agente externo de solo lectura (dos pasadas) encontró huecos de cobertura, tareas C#/Python mezcladas y choques por fichero: repítelo tras cada replanificación grande.
