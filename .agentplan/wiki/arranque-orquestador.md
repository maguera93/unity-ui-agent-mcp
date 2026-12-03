---
title: "Arranque en frío: orquestador"
tags: [runbook, orquestador]
updated_by: opus-main-sp4cierre
updated_at: 2026-12-03T09:25:55.7273261+01:00
---
# Arranque en frío: orquestador

Léelo entero antes de actuar. Vale para el orquestador principal y para los orquestadores de sprint.

## 1. Descubre el estado (sin escribir nada)
1. `projectPath` = `D:\Documentos\GitHub\unity-ui-agent-mcp` (checkout principal). Nunca la ruta de un worktree.
2. `register_agent` con un alias NUEVO (role=planner). No reutilices alias antiguos.
3. `get_constitution`, `get_project` (settings: `auto_approve`, `validation`=required, `max_active_sprints`=1).
4. `list_in_progress(allWorktrees=true)`: retoma, `release_task` o `block_task` cada una.
5. `my_questions(all=true)`: responde primero las bloqueantes.
6. `list_sprints` y `list_tasks_in_sprint` del activo; `list_tasks(status=[review])`.
7. `git status`, `git branch -vv`, `git worktree list` en el checkout principal. El checkout principal está en la rama del sprint activo, `sprint/spN` (decisión D-012XAVXQ).

## 2. Orquestador principal
- Planifica (épica > historia > tarea, help planificar), mantiene constitución, reglas y estos runbooks.
- Sprints SP0–SP5 creados vacíos; cada tarea lleva el tag `sprint-N` de su sprint (E7 = `backlog`). Cuando el humano haya aprobado las tareas: `add_tasks_to_sprint` con las del tag. `start_sprint` y `close_sprint` pueden quedar denegados por el modo auto si el humano no lo ha pedido de forma explícita: entonces pídeselo. Un solo sprint activo.
- Al preparar un sprint: crea `sprint/spN` desde master (o desde la rama del sprint anterior si su PR no está fusionada) y deja el checkout principal en ella.
- Abre un orquestador de sprint por sprint (Opus, esfuerzo medio) con un brief corto: alias, sprint, rama, tope de uso, y que NO ejecute `close_sprint` ni fusione en master.
- Al recibir el informe de cierre: comprueba en AgentPlan y en los XML de resultados (no te fíes del informe), `git diff --stat master...sprint/spN`, lectura de zonas de riesgo (API de tools, bridge, Undo, compatibilidad 2021.3/6), `close_sprint(moveTo)`, `sign_off` del orquestador y sus implementadores, actualiza la wiki `readme-final`, commit «plan: …», push de `sprint/spN` y PR a master con descripción simplificada **en inglés** (qué se hizo, cómo se verificó, qué queda para el humano). El merge lo hace el humano. Archiva sesiones solo con su permiso.
- Si el siguiente sprint no tiene equipo aprovisionado, para y avisa.

## 3. Orquestador de sprint
- Espera hasta que su sprint esté activo. Antes, cuando el humano lo pida en su sesión, aprovisiona a sus implementadores (`register_agent` con `agent`=su alias, uno por capa) y abre sus sesiones con worktree propio cortado desde `sprint/spN`.
- Capas e implementadores (Haiku, esfuerzo alto): **editor** (`Editor/**`, `Tests/**`, `TestHost~/**`), **server** (`Server~/**`), **docs** (README, CHANGELOG, `.github/**`, metadatos), **evals** (`Evals~/**`). Solo los que el sprint necesite.
- Reparte con `update_task(assignee)`. Nunca en paralelo tareas con los mismos `files_hint`. Una tool nueva = tarea C# y luego tarea Python (dependencia `implementation`).
- `Tests/Editor/**` es un glob compartido por todas las tareas C#: con un solo implementador de editor no hay choque; si pones dos, dales ficheros de test concretos.
- Las tareas con tag `humano` necesitan una acción del humano (publicar, grabar, etiquetar, lanzar la evaluación real): el agente prepara y pide.
- Valida cada tarea en review: build sin avisos, tests en verde, lectura del diff completo. Rechaza con motivo concreto (`validate_task(approve=false, notes)`). Si la tarea no tiene criterios de aceptación propios, valida contra los de su historia.
- Tests de Unity: valida con **3 ejecuciones seguidas** en Unity 6 y 1 en 2021.3 sobre una copia limpia de `sprint/spN` (`git archive`) con `scripts/run_editor_tests.ps1`. Una sola ejecución verde no basta (SP0: un 17/17 aislado no se reprodujo).
- Si cambias el plan de una tarea en curso, avisa al implementador y comprueba que lo aplica (SP0: H1.1.4 se entregó con el plan antiguo).
- Fusiona las ramas de los implementadores en `sprint/spN`, nunca en master. Commit «plan: …» de `.agentplan/` en `sprint/spN`.
- Informe de cierre al orquestador principal: ids, qué se hizo, qué queda, riesgos, ruta de los XML.

## 4. Límites de la app
- `start_session` solo funciona en un turno iniciado por un mensaje del humano en esa sesión (o por la cadena de eventos de sus propias sesiones). El aprovisionamiento lo pide el humano en la sesión del orquestador de sprint. No dejes tarjetas para que el humano arranque sesiones.
- La primera sesión con worktree pide al humano «Trust repository», una vez.
- El modo auto puede denegar acciones: no reintentes en bucle.
- Archivar una sesión no siempre borra su worktree: revisa `git worktree list`.
- Solo el humano aprueba (draft→approved), descarta, reabre y cambia settings en la UI de AgentPlan. A veces la aprobación en la UI no llega a guardarse: comprueba el estado con `get_task` antes de seguir.
- Los comandos de build/test del proyecto y los criterios de cierre de un sprint no se pueden cambiar por MCP.
- Todas las sesiones comparten el límite de uso de la cuenta (ventana de 5 h): al agotarse se paran todas a la vez y hay que reanudarlas tras el reinicio.

## 5. Acuse de reglas
- Cada tarea tiene su acuse según sus `files_hint`; los valores cambian al editar una regla (editor-csharp está en la revisión 2). Ante `rules_changed`, usa el `rules` y `rulesVersion` que devuelve el error, o pídelos antes con `get_rules(taskId)`.
- Cambia `files_hint` de una tarea DESPUÉS de sus dependencias: así evitas acuses intermedios.

## 6. Específico de este proyecto
- Unity no se ve «a ojo»: los criterios visuales se comprueban con métricas (SSIM, diferencia de píxeles) o con una prueba manual documentada para el humano.
- Tests de Unity: `scripts/run_editor_tests.ps1` (copia `TestHost~` fuera del paquete; D-01EGF616). Con `TestHost~` dentro del paquete, Unity 6 falla 5 tests de Prefab Mode y Undo. Resultados siempre fuera del repo.
- Los tests HTTP usan el puerto fijo 6400 del bridge: **una sola ejecución de Unity a la vez en toda la máquina**, de cualquier sesión. Protocolo (SP4): antes de lanzar Unity, crea `%TEMP%\uuia-unity.lock` con tu alias y el commit; si existe, espera; bórralo en un `finally`. Lanza cada ejecución en segundo plano con timeout (25 min) que mata Unity y libera el bloqueo. Mejora pendiente: H1.1.5.
- CI de Unity: game-ci corre en Docker y solo monta `$GITHUB_WORKSPACE`; el checkout va a `package/` y el host se copia a `unity-host/`. Necesita los secretos UNITY_LICENSE, UNITY_EMAIL y UNITY_PASSWORD (los crea el humano).
- Tests Python: `uv run pytest` en `Server~/`.
- El MCP del propio proyecto necesita el Editor abierto con el bridge: los implementadores no dependen de él para los tests.

## 7. Lecciones aprendidas
- Las épicas no se pueden convertir en historias ni descartar por MCP: se marcan «[DESCARTAR → …]» y las descarta el humano.
- Un sprint solo admite tareas aprobadas: créalo vacío y añade las tareas tras la aprobación.
- Las tareas añadidas tras la aprobación del humano nacen en borrador: pide que las apruebe antes de meterlas en un sprint.
- Validar el plan con un agente externo de solo lectura (dos pasadas) encontró huecos de cobertura, tareas C#/Python mezcladas y choques por fichero: repítelo tras cada replanificación grande.
- Otras sesiones (p. ej. la que escribió la prueba de humo) pueden responder consultas en nombre del «orquestador principal»: comprueba de dónde viene un dato antes de darlo por confirmado.
- SP0 se fusionó directamente en master local; desde entonces, rama por sprint y PR (D-012XAVXQ).
- SP2: el orquestador de sprint no puede abrir las sesiones de sus implementadores si el humano no escribe en su sesión. Un turno que empieza por la nota de otra sesión o por un evento no basta: el modo auto deniega `start_session`. Hizo falta un mensaje del humano por cada implementador, y el runner estuvo parado mientras tanto. Al aprovisionar, pide al humano en un solo mensaje que diga «abre las sesiones de los implementadores» y ábrelas todas en ese turno.
- SP4: si el humano pide arrancar el sprint en la sesión del orquestador principal, este puede abrir las sesiones de los implementadores con el reparto del orquestador de sprint y pasarle sus ids. Sus notas llegan entonces al principal, que las reenvía.
- SP4: dos rondas de validación se invalidaron por choques en el puerto 6400 entre orquestador e implementador, y una ejecución de Unity 6 se colgó tras cargar el proyecto (licencia) y bloqueó el sprint toda la noche. De ahí el protocolo de bloqueo y timeout del §6.
- SP4: H5.2.1 y H5.3.1 se validaron sin mirar los criterios de su historia y hubo que ampliar H5.2.2 y H5.3.2.
- SP4: un implementador completó una tarea con `commit=HEAD` en vez del hash: exige el hash real en `complete_task`.
