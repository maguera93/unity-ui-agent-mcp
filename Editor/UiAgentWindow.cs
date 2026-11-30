using UnityEditor;
using UnityEngine;

namespace MarcAguera.UnityUiAgent
{
    /// <summary>
    /// Window > UI Agent (MCP): shows the bridge status and the command to register the MCP
    /// server in Claude Code.
    /// </summary>
    public class UiAgentWindow : EditorWindow
    {
        [MenuItem("Window/UI Agent (MCP)")]
        public static void Open()
        {
            GetWindow<UiAgentWindow>("UI Agent (MCP)");
        }

        void OnInspectorUpdate()
        {
            Repaint();
        }

        void OnGUI()
        {
            EditorGUILayout.LabelField("Bridge", EditorStyles.boldLabel);

            var status = UiAgentBridge.IsRunning ? $"Running on http://127.0.0.1:{UiAgentBridge.Port}/" : "Stopped";
            EditorGUILayout.LabelField("Status", status);
            EditorGUILayout.LabelField("Commands handled", UiAgentBridge.CommandsHandled.ToString());
            EditorGUILayout.LabelField("Last command", UiAgentBridge.LastCommand ?? "-");

            if (!string.IsNullOrEmpty(UiAgentBridge.LastError))
            {
                EditorGUILayout.HelpBox(UiAgentBridge.LastError, MessageType.Error);
            }

            EditorGUILayout.Space();

            using (new EditorGUI.DisabledScope(UiAgentBridge.IsRunning))
            {
                var port = EditorGUILayout.IntField("Port", UiAgentBridge.Port);
                if (port != UiAgentBridge.Port && port > 1024 && port < 65536)
                {
                    UiAgentBridge.Port = port;
                }
            }

            var enabled = EditorGUILayout.Toggle("Start automatically", UiAgentBridge.Enabled);
            if (enabled != UiAgentBridge.Enabled)
            {
                UiAgentBridge.Enabled = enabled;
            }

            EditorGUILayout.BeginHorizontal();
            if (UiAgentBridge.IsRunning)
            {
                if (GUILayout.Button("Stop"))
                {
                    UiAgentBridge.Stop();
                }
            }
            else if (GUILayout.Button("Start"))
            {
                UiAgentBridge.Start();
            }

            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Connect Claude Code", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "Run this once from your Unity project folder (replace the path with where you cloned the repository):",
                MessageType.Info);

            var command = ClaudeCodeCommand();
            EditorGUILayout.SelectableLabel(command, EditorStyles.textArea, GUILayout.Height(40));

            if (GUILayout.Button("Copy command"))
            {
                EditorGUIUtility.systemCopyBuffer = command;
            }

            EditorGUILayout.Space();
            EditorGUILayout.HelpBox(
                "Tip: set Preferences > General > Interaction Mode to 'No Throttling' so commands run quickly while Unity is in the background.",
                MessageType.None);
        }

        static string ClaudeCodeCommand()
        {
            var portArgument = UiAgentBridge.Port == UiAgentBridge.DefaultPort
                ? string.Empty
                : $" -e UNITY_UI_AGENT_PORT={UiAgentBridge.Port}";

            return $"claude mcp add unity-ui-agent{portArgument} -- uv run --directory \"/path/to/unity-ui-agent-mcp/Server~\" unity-ui-agent-mcp";
        }
    }
}
