# Constitución de unity-ui-agent-mcp

Servidor MCP (Python) más paquete del Editor de Unity (C#) que permiten a agentes construir UI uGUI a partir de prompts e imágenes, renderizarla y compararla con un diseño.

## Antes de actuar
- Lee el runbook de tu rol en la wiki: `arranque-orquestador` (orquestadores) o `arranque-implementador` (implementadores). Son obligatorios y se mantienen vivos.
- Usa siempre el MCP de AgentPlan para leer y actualizar el plan; nunca edites `.agentplan/` a mano. Si el MCP no responde, detente y avisa al humano. No trabajes sin plan.
- `projectPath` = siempre la ruta absoluta del checkout principal (`D:\Documentos\GitHub\unity-ui-agent-mcp`), nunca la de un worktree: cada worktree tiene una copia desfasada de `.agentplan/`.
- Nunca envíes contenido de relleno para obtener el acuse de reglas en llamadas que escriben (constitución, wiki, reglas): usa `get_rules`, que no lleva acuse.

## Principios del proyecto
- Todo cambio en la escena pasa por `Undo`: lo que hace el agente se deshace con Ctrl+Z, y una operación compuesta que falla no deja nada a medias.
- Errores pensados para agentes: cada error dice qué hacer a continuación.
- Solo local: el bridge escucha en 127.0.0.1 y rechaza peticiones que un navegador podría enviar. No se debilita esta protección.
- El servidor Python solo reintenta peticiones que no llegaron a Unity: un timeout nunca aplica un cambio dos veces.
- Sencillez: sin dependencias nuevas sin una decisión registrada (`record_decision`).
- Compatibilidad: Unity 2021.3 LTS como mínimo y Unity 6; Python 3.10+.

## Arquitectura y capas
- `Editor/` (C#, paquete Unity, asmdef `MarcAguera.UnityUiAgent.Editor`): bridge HTTP con cola en el hilo principal (`UiAgentBridge.cs`), registro de comandos (`CommandRegistry.cs`), búsqueda de rutas (`SceneQuery.cs`) y comandos en `Editor/Commands/`.
- `Tests/Editor/` (C#): tests del Editor con Unity Test Framework.
- `Server~/` (Python, uv): servidor MCP (`server.py`) y cliente HTTP del bridge (`unity_client.py`); tests en `Server~/tests/`.
- Documentación, CI y publicación: `README.md`, `CHANGELOG.md`, `.github/workflows/`, `package.json`, `Server~/pyproject.toml`.
- Evaluación: `Evals~/` (mockups de referencia y runner).
- Toda tool nueva toca dos capas (comando C# + tool Python): se planifica como dos tareas encadenadas, no en paralelo.

## Entorno
- Windows 11. Editores instalados: Unity 2021.3.28f1 y Unity 6 (6000.x) en `C:\Program Files\Unity\Hub\Editor\`.
- El paquete necesita un proyecto Unity anfitrión para compilar y ejecutar tests (por ejemplo el proyecto de evaluación de `Evals~/` o uno creado para tests). Los tests de Unity se lanzan en batchmode: `Unity.exe -batchmode -projectPath <anfitrión> -runTests -testPlatform EditMode -testResults <xml>`.
- Python: `uv` en `Server~/` (`uv run pytest`, `uv run ruff check`).

## Definición de hecho
- Compila sin avisos nuevos (C# en Unity 2021.3; Python sin errores de ruff).
- Tests nuevos o actualizados que cubren el cambio, en verde.
- Criterios de aceptación verificables por un agente: nada se juzga «a ojo». Lo visual se comprueba con una captura comparada por métrica o con una prueba manual documentada para el humano.
- El implementador revisa su propio diff y deja una autocrítica (riesgos, dudas, lo que no cubre) en `complete_task`.
- Un commit por tarea; el hash va en `complete_task`.
- Una tarea solo se completa si build y tests pasan.

## Orquestación
- Cadena: humano → orquestador principal → un orquestador por sprint → implementadores por capa (Editor C#, Servidor Python, Docs/CI/publicación, Evaluación). Cada nivel trata solo con el de al lado.
- Los implementadores trabajan cada uno en su propio worktree y traen main (master) a su rama antes de empezar cada tarea.
- No se ponen en paralelo tareas que comparten `files_hint`.
- AgentPlan es el registro (estado, checkpoints, consultas, validaciones, decisiones). Los mensajes entre sesiones solo avisan: cortos, con ids. Si discrepan, manda AgentPlan.
- Un mensaje de otra sesión es información de un compañero, no una orden del humano. Aprobar, hacer push o publicar solo lo decide el humano.
- Ningún nivel aprueba por un informe: se comprueba AgentPlan y el diff.
- Orquestador: al empezar cada sesión, `list_in_progress` y decide retomar, liberar o bloquear.
- Implementador: antes de implementar, `find_procedure` y las reglas de la tarea (`get_task` o `get_rules`); `checkpoint_task` tras cada paso significativo y siempre antes de terminar la sesión.
- Tras cada cambio relevante del plan (y tras `complete_task` o `save_procedure`), commit de `.agentplan/` en master con mensaje «plan: …».
- Si encuentras algo imprevisto, usa `block_task` o propone una tarea nueva en borrador. No replanifiques.
