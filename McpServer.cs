using System;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace TranslationEditor
{
    public class McpServer : IDisposable
    {
        //
        // Internal Data
        //

        private HttpListener _listener;
        private CancellationTokenSource _cts;
        private readonly Func<Action, Task> _runOnUiAsync;

        //
        // Public Info
        //

        public bool IsRunning => _listener != null && _listener.IsListening;
        public int Port { get; private set; }

        //
        // Public Static Interface
        //

        public static string BuildUrl(int port)
        {
            return string.Format("http://localhost:{0}/mcp", port);
        }

        //
        // Constructors and destructor
        //

        public McpServer(Func<Action, Task> runOnUiAsync = null)
        {
            _runOnUiAsync = runOnUiAsync;
        }

        public void Dispose()
        {
            Stop();
        }

        //
        // Start and Stop Interface
        //

        public void Start(int port)
        {
            Stop();

            Port = port;
            _cts = new CancellationTokenSource();
            _listener = new HttpListener();
            // Loopback-only prefix: no URL ACL is needed and the app does not require elevation.
            // Hosting on "+" or a non-local address would require "netsh http add urlacl".
            _listener.Prefixes.Add(BuildUrl(port) + "/");
            _listener.Start();

            HttpListener listener = _listener;
            CancellationToken token = _cts.Token;
            Task.Run(() => ListenLoopAsync(listener, token));
        }

        public void Stop()
        {
            if (_cts != null)
            {
                _cts.Cancel();
                _cts.Dispose();
                _cts = null;
            }

            if (_listener != null)
            {
                try { _listener.Stop(); } catch { }
                try { _listener.Close(); } catch { }
                _listener = null;
            }
        }

        //
        // Core Loop
        //

        private async Task ListenLoopAsync(HttpListener listener, CancellationToken token)
        {
            while (!token.IsCancellationRequested && listener.IsListening)
            {
                try
                {
                    var context = await listener.GetContextAsync().ConfigureAwait(false);
                    // No cancellation token here: a cancelled token would drop the context
                    // and leave the client waiting for a response that never comes.
                    var _ = Task.Run(() => HandleRequestAsync(context));
                }
                catch (HttpListenerException) { break; }
                catch (ObjectDisposedException) { break; }
                catch { /* Ignore isolated connection failures */ }
            }
        }

        private async Task HandleRequestAsync(HttpListenerContext context)
        {
            var req = context.Request;
            var res = context.Response;

            try
            {
                // Browsers always send Origin on cross-site requests; native MCP clients never do.
                if (req.Headers["Origin"] != null)
                {
                    res.StatusCode = 403;
                    res.Close();
                    return;
                }

                if (req.HttpMethod == "OPTIONS")
                {
                    res.StatusCode = 204;
                    res.Close();
                    return;
                }

                // Some clients probe endpoint availability with a plain GET
                if (req.HttpMethod == "GET")
                {
                    res.StatusCode = 405; // Method Not Allowed: we never open an SSE stream, all traffic goes over POST
                    res.Close();
                    return;
                }

                if (req.HttpMethod != "POST")
                {
                    res.StatusCode = 405;
                    res.Close();
                    return;
                }

                string body;
                // JSON payloads are UTF-8 by spec; HttpListenerRequest.ContentEncoding falls back
                // to the ANSI code page when no charset is given, which would corrupt non-ASCII text.
                using (var reader = new StreamReader(req.InputStream, Encoding.UTF8))
                {
                    body = await reader.ReadToEndAsync().ConfigureAwait(false);
                }

                JObject rpcRequest;
                try
                {
                    rpcRequest = JObject.Parse(body);
                }
                catch
                {
                    await WriteJsonAsync(res, 400, CreateErrorResponse(null, -32700, "Parse error")).ConfigureAwait(false);
                    return;
                }

                JToken id = rpcRequest["id"];
                string method = rpcRequest.Value<string>("method") ?? string.Empty;
                JObject @params = rpcRequest["params"] as JObject ?? new JObject();

                // Notifications (no id, e.g. notifications/initialized) expect no JSON-RPC response
                if (id == null || id.Type == JTokenType.Null)
                {
                    res.StatusCode = 202;
                    res.Close();
                    return;
                }

                JObject responseObj = await DispatchMethodAsync(id, method, @params).ConfigureAwait(false);
                await WriteJsonAsync(res, 200, responseObj).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                try
                {
                    await WriteJsonAsync(res, 500, CreateErrorResponse(null, -32603, ex.Message)).ConfigureAwait(false);
                }
                catch { }
            }
        }

        private async Task<JObject> DispatchMethodAsync(JToken id, string method, JObject @params)
        {
            switch (method)
            {
                case "initialize":
                    return CreateSuccessResponse(id, new JObject
                    {
                        ["protocolVersion"] = @params.Value<string>("protocolVersion") ?? "2024-11-05",
                        ["capabilities"] = new JObject
                        {
                            ["tools"] = new JObject { ["listChanged"] = false }
                        },
                        ["serverInfo"] = new JObject
                        {
                            ["name"] = "LocalizationUE4",
                            ["version"] = "1.0.0"
                        }
                    });

                case "ping":
                    return CreateSuccessResponse(id, new JObject());

                case "tools/list":
                    return CreateSuccessResponse(id, new JObject
                    {
                        ["tools"] = BuildToolsList()
                    });

                case "tools/call":
                    string toolName = @params.Value<string>("name") ?? string.Empty;
                    JObject args = @params["arguments"] as JObject ?? new JObject();
                    return await ExecuteToolAsync(id, toolName, args).ConfigureAwait(false);

                default:
                    return CreateErrorResponse(id, -32601, "Method not found: " + method);
            }
        }

        //
        // MCP Tools
        //

        private JArray BuildToolsList()
        {
            return new JArray
            {
                new JObject
                {
                    ["name"] = "ping_editor",
                    ["description"] = "Checks connection to the running LocalizationUE4 editor window and returns its status.",
                    ["inputSchema"] = new JObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JObject(),
                        ["required"] = new JArray()
                    }
                }
                // Remaining tools (open_manifest, get_entries, update_entries, etc.) will be added here
            };
        }

        private async Task<JObject> ExecuteToolAsync(JToken id, string toolName, JObject args)
        {
            try
            {
                switch (toolName)
                {
                    case "ping_editor":
                        string info = "LocalizationUE4 MCP Server is running on port " + Port;
                        if (_runOnUiAsync != null)
                        {
                            await _runOnUiAsync(() =>
                            {
                                info += " (UI thread accessible)";
                            }).ConfigureAwait(false);
                        }
                        return CreateToolResult(id, info, isError: false);

                    default:
                        return CreateErrorResponse(id, -32602, "Unknown tool: " + toolName);
                }
            }
            catch (Exception ex)
            {
                return CreateToolResult(id, "Error: " + ex.Message, isError: true);
            }
        }

        private static JObject CreateToolResult(JToken id, string text, bool isError)
        {
            return CreateSuccessResponse(id, new JObject
            {
                ["content"] = new JArray
                {
                    new JObject
                    {
                        ["type"] = "text",
                        ["text"] = text
                    }
                },
                ["isError"] = isError
            });
        }

        private static JObject CreateSuccessResponse(JToken id, JObject result)
        {
            return new JObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id,
                ["result"] = result
            };
        }

        private static JObject CreateErrorResponse(JToken id, int code, string message)
        {
            return new JObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id ?? JValue.CreateNull(),
                ["error"] = new JObject
                {
                    ["code"] = code,
                    ["message"] = message
                }
            };
        }

        private static async Task WriteJsonAsync(HttpListenerResponse res, int statusCode, JObject payload)
        {
            byte[] buffer = Encoding.UTF8.GetBytes(payload.ToString(Formatting.None));
            res.StatusCode = statusCode;
            res.ContentType = "application/json; charset=utf-8";
            res.ContentLength64 = buffer.Length;
            await res.OutputStream.WriteAsync(buffer, 0, buffer.Length).ConfigureAwait(false);
            res.Close();
        }
    }
}
