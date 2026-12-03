# unity-ui-agent-mcp (Python MCP server)

MCP server that lets AI agents such as Claude Code build, inspect and visually check uGUI layouts in the Unity Editor. It talks to the Unity Editor bridge (the `com.marcaguera.unity-ui-agent` package) over HTTP on `127.0.0.1:6400`.

Requires [uv](https://docs.astral.sh/uv/) and the Unity package from the repository: https://github.com/maguera93/unity-ui-agent-mcp

## Run

```bash
uvx unity-ui-agent-mcp
```

Register it in Claude Code:

```bash
claude mcp add unity-ui-agent -- uvx unity-ui-agent-mcp
```

Set `UNITY_UI_AGENT_PORT` if the Unity bridge does not use the default port 6400.

The full setup, the tool list and the design loop are in the [repository README](https://github.com/maguera93/unity-ui-agent-mcp#readme).
