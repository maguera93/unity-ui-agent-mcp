using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace MarcAguera.UnityUiAgent
{
    /// <summary>
    /// Local HTTP bridge between the MCP server and the Unity Editor.
    ///
    /// Requests arrive on a background thread, but almost all of the Unity API can only be
    /// used from the main thread. Each request is therefore queued and executed from
    /// <see cref="EditorApplication.update"/>, while the HTTP thread waits for the result.
    ///
    /// The bridge is stopped before every domain reload (script recompilation, entering Play
    /// Mode) and started again by the static constructor once the new domain is loaded. The
    /// MCP server retries while that happens.
    /// </summary>
    [InitializeOnLoad]
    public static class UiAgentBridge
    {
        public const int DefaultPort = 6400;

        const string PortPrefKey = "MarcAguera.UnityUiAgent.Port";
        const string EnabledPrefKey = "MarcAguera.UnityUiAgent.Enabled";
        const int MainThreadTimeoutMs = 30000;
        const int CommandsPerFrame = 8;

        static HttpListener listener;
        static Thread listenThread;
        static readonly ConcurrentQueue<PendingCommand> Pending = new ConcurrentQueue<PendingCommand>();
        static volatile bool running;

        public static bool IsRunning => running;
        public static string LastError { get; private set; }
        public static int CommandsHandled { get; private set; }
        public static string LastCommand { get; private set; }

        public static int Port
        {
            get => EditorPrefs.GetInt(PortPrefKey, DefaultPort);
            set => EditorPrefs.SetInt(PortPrefKey, value);
        }

        public static bool Enabled
        {
            get => EditorPrefs.GetBool(EnabledPrefKey, true);
            set => EditorPrefs.SetBool(EnabledPrefKey, value);
        }

        static UiAgentBridge()
        {
            EditorApplication.update += PumpMainThread;
            AssemblyReloadEvents.beforeAssemblyReload += Stop;
            EditorApplication.quitting += Stop;

            if (Enabled)
            {
                Start();
            }
        }

        public static void Start()
        {
            if (running)
            {
                return;
            }

            try
            {
                listener = new HttpListener();
                listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
                listener.Start();

                running = true;
                LastError = null;

                listenThread = new Thread(ListenLoop) { IsBackground = true, Name = "UnityUiAgentBridge" };
                listenThread.Start();
            }
            catch (Exception e)
            {
                running = false;
                LastError = e.Message;
                Debug.LogWarning($"[UI Agent] Could not start the bridge on port {Port}: {e.Message}");
            }
        }

        public static void Stop()
        {
            running = false;

            try
            {
                listener?.Stop();
                listener?.Close();
            }
            catch (Exception)
            {
                // The listener may already be disposed; nothing else to clean up.
            }

            listener = null;

            while (Pending.TryDequeue(out var command))
            {
                command.Complete(Error("The bridge stopped (Unity is recompiling, entering Play Mode or closing). Retry in a few seconds."));
            }
        }

        static void ListenLoop()
        {
            while (running)
            {
                HttpListenerContext context;
                try
                {
                    context = listener.GetContext();
                }
                catch (Exception)
                {
                    // GetContext throws when the listener is stopped.
                    break;
                }

                ThreadPool.QueueUserWorkItem(_ => Handle(context));
            }
        }

        static void Handle(HttpListenerContext context)
        {
            JObject response;

            try
            {
                var request = context.Request;
                var path = request.Url.AbsolutePath;

                if (request.HttpMethod == "GET" && path == "/health")
                {
                    response = new JObject { ["ok"] = true, ["result"] = new JObject { ["status"] = "running" } };
                }
                else if (request.HttpMethod == "POST" && path == "/command" && !IsTrustedClient(request, out var reason))
                {
                    context.Response.StatusCode = 403;
                    response = Error(reason);
                }
                else if (request.HttpMethod == "POST" && path == "/command")
                {
                    string body;
                    using (var reader = new StreamReader(request.InputStream, Encoding.UTF8))
                    {
                        body = reader.ReadToEnd();
                    }

                    var json = JObject.Parse(body);
                    var name = (string)json["command"];
                    var parameters = json["params"] as JObject ?? new JObject();

                    var command = new PendingCommand(name, parameters);
                    Pending.Enqueue(command);

                    response = command.Wait(MainThreadTimeoutMs)
                               ?? Error($"Timed out after {MainThreadTimeoutMs / 1000}s waiting for the Unity main thread. Is a modal dialog open?");
                }
                else
                {
                    response = Error("Use GET /health or POST /command with {\"command\": \"...\", \"params\": {...}}.");
                }
            }
            catch (Exception e)
            {
                response = Error(e.Message);
            }

            WriteResponse(context, response);
        }

        /// <summary>
        /// Rejects requests that a web page could send to localhost. Browsers always add an
        /// Origin header to cross-site POSTs, and without a CORS preflight answer they can only
        /// send "simple" content types such as text/plain, never application/json. The MCP
        /// server sends application/json and no Origin.
        /// </summary>
        static bool IsTrustedClient(HttpListenerRequest request, out string reason)
        {
            if (!string.IsNullOrEmpty(request.Headers["Origin"]))
            {
                reason = "Requests from web pages are not accepted.";
                return false;
            }

            var contentType = request.ContentType ?? "";
            if (!contentType.StartsWith("application/json", StringComparison.OrdinalIgnoreCase))
            {
                reason = "Content-Type must be application/json.";
                return false;
            }

            reason = null;
            return true;
        }

        static void WriteResponse(HttpListenerContext context, JObject response)
        {
            try
            {
                var bytes = Encoding.UTF8.GetBytes(response.ToString(Formatting.None));
                context.Response.ContentType = "application/json";
                context.Response.ContentLength64 = bytes.Length;
                context.Response.OutputStream.Write(bytes, 0, bytes.Length);
                context.Response.OutputStream.Close();
            }
            catch (Exception)
            {
                // The client disconnected; nothing to report.
            }
        }

        static void PumpMainThread()
        {
            var budget = CommandsPerFrame;

            while (budget-- > 0 && Pending.TryDequeue(out var command))
            {
                JObject result;

                try
                {
                    result = new JObject
                    {
                        ["ok"] = true,
                        ["result"] = CommandRegistry.Execute(command.Name, command.Parameters)
                    };
                }
                catch (Exception e)
                {
                    result = Error(e.Message);
                }

                CommandsHandled++;
                LastCommand = command.Name;
                command.Complete(result);
            }
        }

        internal static JObject Error(string message)
        {
            return new JObject { ["ok"] = false, ["error"] = message };
        }

        sealed class PendingCommand
        {
            public readonly string Name;
            public readonly JObject Parameters;

            readonly ManualResetEventSlim done = new ManualResetEventSlim(false);
            JObject result;

            public PendingCommand(string name, JObject parameters)
            {
                Name = name;
                Parameters = parameters;
            }

            public void Complete(JObject value)
            {
                result = value;
                done.Set();
            }

            public JObject Wait(int timeoutMs)
            {
                return done.Wait(timeoutMs) ? result : null;
            }
        }
    }
}
