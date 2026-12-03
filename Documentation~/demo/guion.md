# Guion de la demo (GIF o vídeo corto)

Objetivo: en unos 60–90 s, mostrar el bucle diseño → construcción → comparación → corrección con un menú principal real. La grabación la hace el humano siguiendo estos pasos; el resultado se guarda en `Documentation~/demo/demo.gif` (o `demo.mp4`) y se enlaza desde el README.

## Material

- Mockup: [`mockup-menu-principal.png`](mockup-menu-principal.png) (1920×1080, licencia del repositorio, generado en `Evals~/cases/case-06-menu-principal-escritorio/`).
- Unity 2021.3 o 6 con el paquete `com.marcaguera.unity-ui-agent` instalado y la ventana **Window > UI Agent (MCP)** en *Running on http://127.0.0.1:6400/*.
- Un cliente MCP (Claude Code) con el servidor registrado: `claude mcp add unity-ui-agent -- uvx unity-ui-agent-mcp`.
- Escena vacía, Game View a 1920×1080, Interaction Mode en *No Throttling*.
- Cerrar otras instancias de Unity: el bridge usa el puerto 6400.

## Prompt

```
Reproduce the design in the mockup at C:/ruta/absoluta/Documentation~/demo/mockup-menu-principal.png.
Use set_target_design with that absolute path first. Build the main menu with build_ui_tree:
a full-screen dark blue gradient background, the title "AURORA" centred near the top,
the subtitle "Cronicas del puerto" below it, and four stacked buttons (Nueva partida, Continuar,
Opciones, Salir) in a vertical layout group, centred. The first button is blue, the others dark grey.
Then compare with the target, fix the worst differences until ssim reaches 0.95, and read the Console.
```

Sustituye la ruta por la absoluta de tu equipo (el README pide rutas absolutas).

## Pasos en pantalla

| # | Qué se ve | Herramienta | Mostrar |
|---|---|---|---|
| 1 | El mockup y la escena vacía | `set_target_design` | El Canvas Scaler adopta 1920×1080. |
| 2 | El agente crea la jerarquía de una vez | `build_ui_tree` | El Hierarchy llenándose; un solo paso de Undo. |
| 3 | Primera captura | `capture_game_view` | Render del menú con su propio fondo. |
| 4 | Puntuación frente al diseño | `compare_to_target` | `ssim` por debajo de 0.95 (la primera vez suele quedarse cerca). |
| 5 | Las regiones con más error y el mapa de calor | `diff_to_target` | Las cinco regiones peores. |
| 6 | Corrección de una región | `update_ui_element` | Ajuste de color o de espaciado. |
| 7 | Nueva comparación | `compare_to_target` | `ssim` ≥ 0.95; el agente se detiene y da el resultado. |
| 8 | Consola limpia | `read_console` | Sin errores. |

Corta la grabación en el paso 7 y mete un rótulo con el `ssim` final. Si una ejecución no llega a 0.95, no la repitas hasta que salga bien: graba la que sale, mostrando el límite de 8 rondas, o usa un segundo intento y di en el texto cuál es.

## Checklist de grabación (humano)

- [ ] Escena limpia, Game View 1920×1080, sin ventanas de Unity encima.
- [ ] Ruta absoluta del mockup correcta en el prompt.
- [ ] Exportar a `Documentation~/demo/demo.gif` (≤ 10 MB) o `Documentation~/demo/demo.mp4`.
- [ ] Anotar el `ssim` final real y actualizar la frase del README si es distinto.
- [ ] Enlazar el fichero en el README (sección «Demo»).

## Notas

- Lo que el agente hace puede variar de una ejecución a otra; el guion indica qué mostrar, no un resultado garantizado.
- No edites el mockup ni los casos de `Evals~/`: son la referencia de la evaluación.
