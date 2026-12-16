using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace TranslationEditor
{
    public partial class McpServer
    {
        //
        // HTTP Layer
        //

        private async Task HandleRequestAsync(ServerRun run, HttpListenerContext context)
        {
            HttpListenerRequest req = context.Request;
            HttpListenerResponse res = context.Response;
            var elapsed = Stopwatch.StartNew();
            JToken requestId = null;
            string logMethod = "-";

            try
            {
                // Browsers always send Origin on cross-site requests; native MCP clients never do.
                if (req.Headers["Origin"] != null || !IsLoopback(req.RemoteEndPoint))
                {
                    SetEmptyResponse(res, HttpStatusCode.Forbidden);
                    return;
                }

                if (req.HttpMethod != "POST")
                {
                    res.Headers["Allow"] = "POST";
                    SetEmptyResponse(res, HttpStatusCode.MethodNotAllowed);
                    return;
                }

                if (!IsJsonContentType(req.ContentType))
                {
                    SetEmptyResponse(res, HttpStatusCode.UnsupportedMediaType);
                    return;
                }

                if (!AcceptsJson(req.Headers["Accept"]))
                {
                    SetEmptyResponse(res, HttpStatusCode.NotAcceptable);
                    return;
                }

                byte[] bodyBytes = await ReadBodyAsync(req.InputStream, MaxRequestBodyBytes, run.Token).ConfigureAwait(false);
                if (bodyBytes == null)
                {
                    SetEmptyResponse(res, HttpStatusCode.RequestEntityTooLarge);
                    return;
                }

                JObject rpc;
                try
                {
                    rpc = ParseJson(Encoding.UTF8.GetString(bodyBytes)) as JObject;
                }
                catch (JsonException)
                {
                    throw ParseError();
                }
                if (rpc == null)
                    throw InvalidRequest("JSON-RPC message must be an object");

                requestId = ReadRequestId(rpc);
                ParsedRequest request = ParseRequest(rpc, requestId);
                logMethod = request.Method;

                // Notifications expect no JSON-RPC response.
                if (request.IsNotification)
                {
                    SetEmptyResponse(res, HttpStatusCode.Accepted);
                    return;
                }

                JObject result = await DispatchRequestAsync(request, run.Port, run.Token).ConfigureAwait(false);
                await WriteJsonAsync(res, HttpStatusCode.OK, CreateResultResponse(request.Id, result)).ConfigureAwait(false);
            }
            catch (ProtocolException ex)
            {
                await TryWriteJsonAsync(res, ex.Status,
                    CreateErrorResponse(requestId, ex.Code, ex.Message)).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                SetEmptyResponse(res, HttpStatusCode.ServiceUnavailable);
            }
            catch (Exception ex)
            {
                Log("Request failed: " + ex);
                await TryWriteJsonAsync(res, HttpStatusCode.InternalServerError,
                    CreateErrorResponse(requestId, InternalErrorCode, ex.Message)).ConfigureAwait(false);
            }
            finally
            {
                LogResponse(req, logMethod, res, elapsed);
                try { res.Close(); } catch { }
            }
        }

        private static async Task<byte[]> ReadBodyAsync(Stream input, int maxBytes, CancellationToken token)
        {
            using (var memory = new MemoryStream())
            {
                byte[] chunk = new byte[8192];
                int read;
                while ((read = await input.ReadAsync(chunk, 0, chunk.Length, token).ConfigureAwait(false)) > 0)
                {
                    if (memory.Length + read > maxBytes)
                        return null;
                    memory.Write(chunk, 0, read);
                }
                return memory.ToArray();
            }
        }

        private static bool IsLoopback(IPEndPoint endpoint)
        {
            return endpoint != null && IPAddress.IsLoopback(endpoint.Address);
        }

        private static string GetMediaType(string header)
        {
            if (string.IsNullOrEmpty(header))
                return null;
            int semicolon = header.IndexOf(';');
            return (semicolon >= 0 ? header.Substring(0, semicolon) : header).Trim();
        }

        private static bool IsJsonContentType(string contentType)
        {
            return string.Equals(GetMediaType(contentType), "application/json", StringComparison.OrdinalIgnoreCase);
        }

        private static bool AcceptsJson(string accept)
        {
            if (string.IsNullOrEmpty(accept))
                return true;
            foreach (string part in accept.Split(','))
            {
                string mediaType = GetMediaType(part);
                if (string.Equals(mediaType, "application/json", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(mediaType, "application/*", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(mediaType, "*/*", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static async Task WriteJsonAsync(HttpListenerResponse res, HttpStatusCode status, JObject payload)
        {
            byte[] buffer = Encoding.UTF8.GetBytes(payload.ToString(Formatting.None));
            res.StatusCode = (int)status;
            res.ContentType = "application/json; charset=utf-8";
            res.ContentLength64 = buffer.Length;
            await res.OutputStream.WriteAsync(buffer, 0, buffer.Length).ConfigureAwait(false);
        }

        private async Task TryWriteJsonAsync(HttpListenerResponse res, HttpStatusCode status, JObject payload)
        {
            try
            {
                await WriteJsonAsync(res, status, payload).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log("Response write failed: " + ex.Message);
            }
        }

        private static void SetEmptyResponse(HttpListenerResponse res, HttpStatusCode status)
        {
            res.StatusCode = (int)status;
            res.ContentLength64 = 0;
            res.KeepAlive = false;
        }

        private void LogResponse(HttpListenerRequest req, string method, HttpListenerResponse res, Stopwatch elapsed)
        {
            int statusCode = 0;
            try { statusCode = res.StatusCode; } catch { }
            Log(string.Format("{0} {1} -> {2} ({3} ms)", req.HttpMethod, method, statusCode, elapsed.ElapsedMilliseconds));
        }
    }
}
