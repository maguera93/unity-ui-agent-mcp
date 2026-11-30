using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

namespace MarcAguera.UnityUiAgent
{
    /// <summary>
    /// read_console: keeps the latest Console messages in a ring buffer so the agent can check
    /// for compile errors or warnings after its changes.
    /// </summary>
    [InitializeOnLoad]
    static class ConsoleCommands
    {
        const int Capacity = 300;
        const int MaxStackTraceLength = 1500;

        static readonly LinkedList<JObject> Entries = new LinkedList<JObject>();
        static readonly object Gate = new object();

        static ConsoleCommands()
        {
            Application.logMessageReceivedThreaded += OnLog;
            CompilationPipeline.assemblyCompilationFinished += OnCompiled;

            AssemblyReloadEvents.beforeAssemblyReload += () =>
            {
                Application.logMessageReceivedThreaded -= OnLog;
                CompilationPipeline.assemblyCompilationFinished -= OnCompiled;
            };
        }

        static void OnLog(string message, string stackTrace, LogType type)
        {
            var entry = new JObject
            {
                ["type"] = Normalise(type),
                ["message"] = message,
                ["time"] = DateTime.Now.ToString("HH:mm:ss"),
            };

            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
            {
                entry["stackTrace"] = stackTrace != null && stackTrace.Length > MaxStackTraceLength
                    ? stackTrace.Substring(0, MaxStackTraceLength)
                    : stackTrace;
            }

            Add(entry);
        }

        /// <summary>
        /// Compiler errors are not sent through Application.logMessageReceived, so they are
        /// collected from the compilation pipeline. When compilation fails there is no domain
        /// reload, so these entries survive until the agent reads them.
        /// </summary>
        static void OnCompiled(string assemblyPath, CompilerMessage[] messages)
        {
            foreach (var message in messages)
            {
                if (message.type != CompilerMessageType.Error && message.type != CompilerMessageType.Warning)
                {
                    continue;
                }

                Add(new JObject
                {
                    ["type"] = message.type == CompilerMessageType.Error ? "error" : "warning",
                    ["message"] = message.message,
                    ["file"] = message.file,
                    ["line"] = message.line,
                    ["source"] = "compiler",
                    ["time"] = DateTime.Now.ToString("HH:mm:ss"),
                });
            }
        }

        static void Add(JObject entry)
        {
            lock (Gate)
            {
                Entries.AddLast(entry);
                while (Entries.Count > Capacity)
                {
                    Entries.RemoveFirst();
                }
            }
        }

        public static JToken Read(JObject p)
        {
            var count = Mathf.Clamp(JsonParams.Int(p, "count", 50), 1, Capacity);
            var types = p["types"] is JArray array
                ? new HashSet<string>(array.Select(t => ((string)t).ToLowerInvariant()))
                : null;

            List<JObject> result;
            lock (Gate)
            {
                result = Entries
                    .Where(e => types == null || types.Contains((string)e["type"]))
                    .Reverse()
                    .Take(count)
                    .Reverse()
                    .ToList();

                if (JsonParams.Bool(p, "clear", false))
                {
                    Entries.Clear();
                }
            }

            return new JObject
            {
                ["count"] = result.Count,
                ["entries"] = new JArray(result),
                ["note"] = "Only messages logged since the last script reload are kept.",
            };
        }

        static string Normalise(LogType type)
        {
            switch (type)
            {
                case LogType.Error:
                case LogType.Exception:
                case LogType.Assert:
                    return "error";
                case LogType.Warning:
                    return "warning";
                default:
                    return "log";
            }
        }
    }
}
