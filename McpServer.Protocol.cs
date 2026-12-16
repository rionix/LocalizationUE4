using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace TranslationEditor
{
    public partial class McpServer
    {
        //
        // Protocol Constants
        //

        private static readonly string[] SupportedProtocolVersions =
        {
            "2024-11-05",
            "2025-03-26",
            "2025-06-18",
            "2025-11-25"
        };
        private const string LatestProtocolVersion = "2025-11-25";

        private const int ParseErrorCode = -32700;
        private const int InvalidRequestCode = -32600;
        private const int MethodNotFoundCode = -32601;
        private const int InvalidParamsCode = -32602;
        private const int InternalErrorCode = -32603;

        private const string ServerName = "LocalizationUE4";
        private static readonly string ServerVersion =
            Assembly.GetExecutingAssembly().GetName().Version.ToString();

        //
        // Request Validation
        //

        private sealed class ParsedRequest
        {
            public JToken Id;
            public string Method;
            public JObject Params;
            public bool IsNotification => Id == null;
        }

        private sealed class ProtocolException : Exception
        {
            public int Code { get; }
            public HttpStatusCode Status { get; }

            public ProtocolException(int code, string message, HttpStatusCode status)
                : base(message)
            {
                Code = code;
                Status = status;
            }
        }

        private static JToken ReadRequestId(JObject rpc)
        {
            JToken id = rpc["id"];
            if (id == null)
                return null;
            if (id.Type != JTokenType.String && id.Type != JTokenType.Integer)
                throw InvalidRequest("Invalid request id");
            return id;
        }

        private static ParsedRequest ParseRequest(JObject rpc, JToken id)
        {
            string method = GetString(rpc, "method");
            if (GetString(rpc, "jsonrpc") != "2.0" || string.IsNullOrEmpty(method))
                throw InvalidRequest("Invalid JSON-RPC request");

            JToken paramsToken = rpc["params"];
            if (paramsToken != null && paramsToken.Type != JTokenType.Object)
                throw InvalidParams("params must be an object");

            return new ParsedRequest
            {
                Id = id,
                Method = method,
                Params = (JObject)paramsToken ?? new JObject()
            };
        }

        private static string GetString(JObject obj, string property)
        {
            JToken token = obj[property];
            return token != null && token.Type == JTokenType.String ? (string)token : null;
        }

        private static JToken ParseJson(string text)
        {
            using (var reader = new JsonTextReader(new StringReader(text)) { DateParseHandling = DateParseHandling.None })
            {
                JToken token = JToken.ReadFrom(reader);
                if (reader.Read())
                    throw new JsonReaderException("Unexpected content after JSON value");
                return token;
            }
        }

        private static ProtocolException ParseError()
        {
            return new ProtocolException(ParseErrorCode, "Parse error", HttpStatusCode.BadRequest);
        }

        private static ProtocolException InvalidRequest(string message)
        {
            return new ProtocolException(InvalidRequestCode, message, HttpStatusCode.BadRequest);
        }

        private static ProtocolException InvalidParams(string message)
        {
            return new ProtocolException(InvalidParamsCode, message, HttpStatusCode.OK);
        }

        private static ProtocolException MethodNotFound(string message)
        {
            return new ProtocolException(MethodNotFoundCode, message, HttpStatusCode.OK);
        }

        //
        // MCP Methods
        //

        private async Task<JObject> DispatchRequestAsync(ParsedRequest request, int port, CancellationToken token)
        {
            switch (request.Method)
            {
                case "initialize":
                    return BuildInitializeResult(NegotiateProtocolVersion(request.Params));

                case "ping":
                    return new JObject();

                case "tools/list":
                    return new JObject { ["tools"] = BuildToolsList() };

                case "tools/call":
                    return await ExecuteToolCallAsync(request.Params, port, token).ConfigureAwait(false);

                default:
                    throw MethodNotFound("Method not found: " + request.Method);
            }
        }

        private static string NegotiateProtocolVersion(JObject @params)
        {
            string requested = GetString(@params, "protocolVersion");
            if (string.IsNullOrEmpty(requested))
                throw InvalidParams("initialize requires params.protocolVersion (string)");
            return SupportedProtocolVersions.Contains(requested) ? requested : LatestProtocolVersion;
        }

        private static JObject BuildInitializeResult(string protocolVersion)
        {
            return new JObject
            {
                ["protocolVersion"] = protocolVersion,
                ["capabilities"] = new JObject
                {
                    ["tools"] = new JObject { ["listChanged"] = false }
                },
                ["serverInfo"] = new JObject
                {
                    ["name"] = ServerName,
                    ["version"] = ServerVersion
                }
            };
        }

        private static JArray BuildToolsList()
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
            };
        }

        //
        // MCP Tools
        //

        private async Task<JObject> ExecuteToolCallAsync(JObject @params, int port, CancellationToken token)
        {
            string toolName = GetString(@params, "name");
            if (string.IsNullOrEmpty(toolName))
                throw InvalidParams("tools/call requires params.name (string)");

            JToken argsToken = @params["arguments"];
            if (argsToken != null && argsToken.Type != JTokenType.Object)
                throw InvalidParams("tools/call params.arguments must be an object");

            if (toolName != "ping_editor")
                throw InvalidParams("Unknown tool: " + toolName);

            try
            {
                string info = "LocalizationUE4 MCP Server is running on port " + port;
                if (_runOnUiAsync != null)
                {
                    await _runOnUiAsync(() =>
                    {
                        info += " (UI thread accessible)";
                    }, token).ConfigureAwait(false);
                }
                return CreateToolResult(info, isError: false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                return CreateToolResult("Error: " + ex.Message, isError: true);
            }
        }

        //
        // Response Helpers
        //

        private static JObject CreateResultResponse(JToken id, JObject result)
        {
            return CreateEnvelope(id, "result", result);
        }

        private static JObject CreateErrorResponse(JToken id, int code, string message)
        {
            return CreateEnvelope(id, "error", new JObject
            {
                ["code"] = code,
                ["message"] = message
            });
        }

        private static JObject CreateEnvelope(JToken id, string property, JToken payload)
        {
            return new JObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id ?? JValue.CreateNull(),
                [property] = payload
            };
        }

        private static JObject CreateToolResult(string text, bool isError)
        {
            return new JObject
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
            };
        }
    }
}
