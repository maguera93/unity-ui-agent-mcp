# Constitución de unity-ui-agent-mcp

## Principios del proyecto
- (rellenar)

## Reglas para agentes
- Usa siempre el MCP de AgentPlan para leer y actualizar el plan; no edites .agentplan/ a mano.
- Si el MCP de AgentPlan no responde, detente y avisa al usuario. No trabajes sin plan.
- Orquestador: al empezar cada sesión, llama a list_in_progress y decide retomar, liberar o bloquear.
- Implementador: antes de implementar, consulta find_procedure y las reglas de trabajo de la tarea (get_task o get_rules).
- Haz checkpoint_task tras cada paso significativo y siempre antes de terminar la sesión.
- Una tarea solo se completa si build y tests pasan.
- Tras complete_task o save_procedure, haz commit de .agentplan/ («plan: …») para que el plan quede en el historial de git.
- Si encuentras algo imprevisto, usa block_task o propone una tarea nueva en borrador. No replanifiques.
