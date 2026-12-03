# Release v0.3.0: checklist para el humano

Lo que el agente ha preparado (todo en la rama del sprint, sin publicar):

- Versión `0.3.0` en `package.json`, `Server~/pyproject.toml` y `Server~/src/unity_ui_agent_mcp/__init__.py`. El test `Server~/tests/test_version.py` comprueba que coinciden.
- Sección `[0.3.0]` en `CHANGELOG.md`.
- Workflow `.github/workflows/pypi.yml` (se dispara al publicar una release).
- Metadatos de PyPI (`Server~/pyproject.toml`) y de OpenUPM (`package.json`).
- README con instalación por `uvx` y por OpenUPM, tabla de resultados y sección de demo.
- `Evals~/results.csv` y la tabla del README, generados desde `Evals~/baseline.json`.

## 1. Antes de etiquetar

1. Fusiona la rama del sprint en `master` (lo decides tú; el agente no fusiona).
2. Confirma la fecha de `## [0.3.0] - 2026-12-03` en `CHANGELOG.md`: pon la fecha real de la release.
3. ~~Graba la demo~~ Hecho: grabada el 2026-12-03 en Unity 6 (SSIM 0.962 en la primera pasada), en `Documentation~/demo/demo.gif` y enlazada en la sección «Demo» del README.
4. Confirma que el nombre `unity-ui-agent-mcp` sigue libre en PyPI (la comprobación automática no fue concluyente).

## 2. PyPI (trusted publishing, una sola vez)

1. En pypi.org, crea el proyecto `unity-ui-agent-mcp` (o, si no existe aún, configura el publisher en su página de creación pendiente).
2. Añade un **trusted publisher** de GitHub: owner `maguera93`, repositorio `unity-ui-agent-mcp`, workflow `pypi.yml`, environment `pypi`.
3. En GitHub, crea el environment `pypi` (Settings > Environments). Opcional: exige revisión manual para ese entorno.
4. No añadas ningún token: el workflow usa OIDC.

## 3. Etiqueta y release

```powershell
git checkout master
git pull
git tag -a v0.3.0 -m "v0.3.0"
git push origin v0.3.0
```

Luego, en GitHub, **Releases > Draft a new release** sobre la etiqueta `v0.3.0`, con el texto de la sección `[0.3.0]` del CHANGELOG, y pulsa **Publish release**. Eso dispara `pypi.yml`, que comprueba que la etiqueta coincide con la versión y publica en PyPI.

## 4. OpenUPM

1. Registra el paquete en OpenUPM (https://openupm.com) con el repositorio `https://github.com/maguera93/unity-ui-agent-mcp` y la versión `v0.3.0`. Revisa que `package.json` tiene `name`, `version`, `displayName`, `unity`, `license` y `repository`.
2. Comprueba que `openupm add com.marcaguera.unity-ui-agent` instala el paquete.

## 5. Comprobación final

- `uvx unity-ui-agent-mcp` arranca desde PyPI.
- La instalación por OpenUPM funciona en un proyecto de Unity limpio.
- Los enlaces del README responden.
