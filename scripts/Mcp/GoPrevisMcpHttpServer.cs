using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis.Mcp;

/// <summary>
/// Loopback-only Streamable HTTP MCP server hosted directly inside the running GoPrevis editor.
/// Serves POST/DELETE/OPTIONS /mcp and GET /health with zero background processes when GoPrevis is closed.
/// </summary>
internal sealed class GoPrevisMcpHttpServer : IDisposable
{
    internal const int DefaultPortStart = 43900;
    internal const int DefaultPortEnd = 43909;

    private const string ModernProtocol = "2026-07-28";
    private const string DefaultProtocol = "2025-11-25";
    private const string ProtocolField = "io.modelcontextprotocol/protocolVersion";
    private static readonly string[] SupportedProtocols = [ModernProtocol, "2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05"];
    private static readonly object ServerCapabilities = new { tools = new { }, resources = new { } };
    private static readonly JsonElement EmptyParams = JsonSerializer.SerializeToElement(new { });
    private static readonly HashSet<string> LiveTools = EditorToolCatalog.List()["tools"]!.AsArray()
        .Select(tool => tool!["name"]!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);

    private const int MaxHeaderBytes = 64 * 1024;
    private const int MaxHeaderCount = 128;
    private const int MaxRequestBytes = 0x7FFFFFC7; // the largest array .NET can hold
    private const int MaxSessions = 256;
    private const int MaxInFlightCalls = 8;
    private static readonly TimeSpan IdleKeepAliveTimeout = TimeSpan.FromSeconds(60);

    private readonly GoPrevisMcpHost _host;
    private readonly string _appVersion;
    private readonly string _applicationDirectory;
    private readonly int _portStart;
    private readonly int _portEnd;
    private readonly object _serverInfo;
    private readonly CancellationTokenSource _stopping = new();
    private readonly ConcurrentDictionary<string, long> _sessions = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _pending = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<TcpClient, byte> _clients = new();

    private TcpListener? _listener;
    private bool _started;
    private bool _disposed;
    private volatile string? _lastError;

    internal GoPrevisMcpHttpServer(
        GoPrevisMcpHost host,
        string appVersion,
        string applicationDirectory,
        int portStart = DefaultPortStart,
        int portEnd = DefaultPortEnd)
    {
        _host = host;
        _appVersion = string.IsNullOrWhiteSpace(appVersion) ? "0.0.0" : appVersion;
        _applicationDirectory = applicationDirectory;
        _portStart = portStart;
        _portEnd = portEnd < portStart ? portStart : portEnd;
        _serverInfo = new { name = "goprevis", title = "GoPrevis", version = _appVersion };
    }

    internal int Port { get; private set; }
    internal string EndpointUrl => $"http://127.0.0.1:{Port}/mcp";
    internal string HealthUrl => $"http://127.0.0.1:{Port}/health";
    internal string? LastError => _lastError;

    internal void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_started) return;

        TcpListener? bound = null;
        SocketException? lastSocketError = null;
        int end = _portStart == 0 ? 0 : _portEnd;
        for (int candidate = _portStart; candidate <= end; candidate++)
        {
            var listener = new TcpListener(IPAddress.Loopback, candidate);
            try
            {
                if (OperatingSystem.IsWindows()) listener.Server.ExclusiveAddressUse = true;
                listener.Start(32);
                bound = listener;
                break;
            }
            catch (SocketException ex) when (ex.SocketErrorCode is SocketError.AddressAlreadyInUse or SocketError.AccessDenied)
            {
                lastSocketError = ex;
                try { listener.Dispose(); } catch { }
            }
            catch
            {
                try { listener.Dispose(); } catch { }
                throw;
            }
        }

        if (bound == null)
        {
            string range = _portStart == end
                ? _portStart.ToString(CultureInfo.InvariantCulture)
                : $"{_portStart}-{end}";
            throw new IOException($"Port {range} is taken by other programs or GoPrevis windows.", lastSocketError);
        }

        _listener = bound;
        Port = ((IPEndPoint)bound.LocalEndpoint).Port;
        _started = true;
        _ = Task.Run(() => AcceptLoopAsync(bound, _stopping.Token));
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken stop)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var client = await listener.AcceptTcpClientAsync(stop).ConfigureAwait(false);
                client.NoDelay = true;
                _clients.TryAdd(client, 0);
                _ = Task.Run(() => ServeClientAsync(client, stop), CancellationToken.None);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (ObjectDisposedException) when (stop.IsCancellationRequested) { }
        catch (SocketException) when (stop.IsCancellationRequested) { }
        catch (Exception ex) { _lastError = ex.Message; }
    }

    private async Task ServeClientAsync(TcpClient client, CancellationToken stop)
    {
        try
        {
            using var stream = client.GetStream();
            var reader = new ConnectionReader(stream);

            while (!stop.IsCancellationRequested)
            {
                HttpRequest? request;
                try
                {
                    request = await ReadRequestAsync(reader, stream, stop).ConfigureAwait(false);
                }
                catch (HttpProtocolError ex)
                {
                    await WriteResponseAsync(stream, ex.StatusCode, ex.Reason,
                        SerializeJson(new { jsonrpc = "2.0", id = (object?)null, error = new { code = ex.RpcCode, message = ex.Message } }),
                        keepAlive: false, sessionId: null, allowedOrigin: null, allowHeader: null, stop).ConfigureAwait(false);
                    return;
                }
                catch (OperationCanceledException) { return; }
                catch (IOException) { return; }

                if (request == null) return;

                bool keepAlive = request.KeepAlive;
                string? allowedOrigin = null;

                if (!IsAllowedLoopbackHost(request.Host))
                {
                    await WriteResponseAsync(stream, 403, "Forbidden",
                        SerializeJson(new { error = "Forbidden host" }),
                        keepAlive: false, sessionId: null, allowedOrigin: null, allowHeader: null, stop).ConfigureAwait(false);
                    return;
                }

                if (!string.IsNullOrEmpty(request.Origin))
                {
                    if (!IsAllowedLoopbackOrigin(request.Origin))
                    {
                        await WriteResponseAsync(stream, 403, "Forbidden",
                            SerializeJson(new { error = "Forbidden origin" }),
                            keepAlive: false, sessionId: null, allowedOrigin: null, allowHeader: null, stop).ConfigureAwait(false);
                        return;
                    }
                    allowedOrigin = request.Origin;
                }

                var response = await HandleRequestAsync(request, stop).ConfigureAwait(false);
                await WriteResponseAsync(stream, response.StatusCode, response.Reason, response.Body,
                    keepAlive && response.KeepAlive, response.SessionId, allowedOrigin, response.AllowHeader, stop).ConfigureAwait(false);
                if (!keepAlive || !response.KeepAlive) return;
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException or OperationCanceledException) { }
        finally
        {
            _clients.TryRemove(client, out _);
            try { client.Dispose(); } catch { }
        }
    }

    private async Task<HttpResponse> HandleRequestAsync(HttpRequest request, CancellationToken stop)
    {
        string path = request.Path;
        string method = request.Method;

        if (path == "/health")
        {
            if (method == "OPTIONS")
                return new HttpResponse(204, "No Content", [], true, null, "GET, OPTIONS");
            if (method != "GET")
                return new HttpResponse(405, "Method Not Allowed", SerializeJson(new { error = "Method not allowed" }), true, null, "GET, OPTIONS");
            return new HttpResponse(200, "OK", SerializeJson(new
            {
                ok = true,
                service = "goprevis-mcp",
                product = "GoPrevis",
                version = _appVersion,
                pid = Environment.ProcessId,
                port = Port,
                mcpUrl = EndpointUrl
            }), true, null, null);
        }

        if (path is not ("/mcp" or "/mcp/"))
            return new HttpResponse(404, "Not Found", SerializeJson(new { error = "Not found" }), true, null, null);

        if (method == "OPTIONS")
            return new HttpResponse(204, "No Content", [], true, null, "POST, DELETE, OPTIONS");

        if (method == "GET")
        {
            return new HttpResponse(405, "Method Not Allowed",
                SerializeJson(new { jsonrpc = "2.0", id = (object?)null, error = new { code = -32000, message = "Method not allowed. Use POST /mcp for JSON-RPC requests." } }),
                true, null, "POST, DELETE, OPTIONS");
        }

        if (method == "DELETE")
        {
            if (request.Headers.TryGetValue("mcp-session-id", out string? deleteSid) && !string.IsNullOrWhiteSpace(deleteSid))
                _sessions.TryRemove(deleteSid.Trim(), out _);
            return new HttpResponse(204, "No Content", [], true, null, null);
        }

        if (method != "POST")
        {
            return new HttpResponse(405, "Method Not Allowed",
                SerializeJson(new { jsonrpc = "2.0", id = (object?)null, error = new { code = -32000, message = "Method not allowed." } }),
                true, null, "POST, DELETE, OPTIONS");
        }

        JsonDocument doc;
        try { doc = JsonDocument.Parse(request.Body); }
        catch (JsonException)
        {
            return new HttpResponse(400, "Bad Request",
                SerializeJson(new { jsonrpc = "2.0", id = (object?)null, error = new { code = -32700, message = "Invalid JSON." } }),
                true, null, null);
        }

        using (doc)
        {
            JsonElement root = doc.RootElement;
            bool isBatch = root.ValueKind == JsonValueKind.Array;
            if (root.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array))
            {
                return new HttpResponse(400, "Bad Request",
                    SerializeJson(new { jsonrpc = "2.0", id = (object?)null, error = new { code = -32600, message = "Invalid JSON-RPC request." } }),
                    true, null, null);
            }

            List<JsonElement> messages = [];
            if (isBatch)
            {
                foreach (var item in root.EnumerateArray()) messages.Add(item.Clone());
                if (messages.Count == 0)
                {
                    return new HttpResponse(400, "Bad Request",
                        SerializeJson(new { jsonrpc = "2.0", id = (object?)null, error = new { code = -32600, message = "Empty JSON-RPC batch." } }),
                        true, null, null);
                }
            }
            else
            {
                messages.Add(root.Clone());
            }

            bool hasInitialize = false;
            bool hasDiscover = false;
            foreach (var item in messages)
            {
                if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("method", out var m) && m.ValueKind == JsonValueKind.String)
                {
                    string? name = m.GetString();
                    if (name == "initialize") hasInitialize = true;
                    else if (name == "server/discover") hasDiscover = true;
                }
            }

            string? incomingSession = request.Headers.TryGetValue("mcp-session-id", out string? rawSid) && !string.IsNullOrWhiteSpace(rawSid)
                ? rawSid.Trim()
                : null;

            if (incomingSession != null && !hasInitialize && !hasDiscover && !_sessions.ContainsKey(incomingSession))
            {
                return new HttpResponse(404, "Not Found",
                    SerializeJson(new { jsonrpc = "2.0", id = (object?)null, error = new { code = -32001, message = "Session not found; please re-initialize." } }),
                    true, null, null);
            }

            string? responseSession = incomingSession;
            if (hasInitialize)
            {
                responseSession = CreateSession();
            }
            else if (incomingSession != null)
            {
                _sessions[incomingSession] = Environment.TickCount64;
            }

            List<JsonNode> replies = [];
            foreach (var message in messages)
            {
                var reply = await HandleJsonRpcAsync(message, stop).ConfigureAwait(false);
                if (reply != null) replies.Add(reply);
            }

            if (replies.Count == 0)
                return new HttpResponse(202, "Accepted", [], true, responseSession, null);

            byte[] payload = isBatch
                ? JsonSerializer.SerializeToUtf8Bytes(new JsonArray(replies.ToArray()))
                : JsonSerializer.SerializeToUtf8Bytes(replies[0]);
            return new HttpResponse(200, "OK", payload, true, responseSession, null);
        }
    }

    private async Task<JsonNode?> HandleJsonRpcAsync(JsonElement request, CancellationToken stop)
    {
        if (request.ValueKind != JsonValueKind.Object
            || !request.TryGetProperty("jsonrpc", out var rpc) || rpc.ValueKind != JsonValueKind.String || rpc.GetString() != "2.0"
            || !request.TryGetProperty("method", out var methodField) || methodField.ValueKind != JsonValueKind.String)
        {
            return RpcError(null, -32600, "Invalid JSON-RPC request.");
        }

        string method = methodField.GetString()!;
        JsonElement p = request.TryGetProperty("params", out var provided) ? provided : EmptyParams;
        bool hasId = request.TryGetProperty("id", out var id);
        if (hasId && id.ValueKind is not (JsonValueKind.String or JsonValueKind.Number or JsonValueKind.Null))
            return RpcError(null, -32600, "Request ID must be a string or number.");

        if (!hasId || id.ValueKind == JsonValueKind.Null)
        {
            if (method == "notifications/cancelled" && p.ValueKind == JsonValueKind.Object
                && p.TryGetProperty("requestId", out var cancelled)
                && _pending.TryGetValue(cancelled.GetRawText(), out var active))
            {
                try { active.Cancel(); } catch (ObjectDisposedException) { }
            }
            return null;
        }

        if (p.ValueKind != JsonValueKind.Object)
            return RpcError(id, -32602, "Parameters must be an object.");

        bool modern = p.TryGetProperty("_meta", out var meta) && meta.ValueKind == JsonValueKind.Object
            && meta.TryGetProperty(ProtocolField, out _);
        if (modern && (!meta.TryGetProperty(ProtocolField, out var metaVersion) || metaVersion.ValueKind != JsonValueKind.String || metaVersion.GetString() != ModernProtocol))
        {
            return RpcError(id, -32022, "Unsupported protocol version.",
                new { supported = SupportedProtocols, requested = meta.GetProperty(ProtocolField) });
        }

        if (method == "initialize")
        {
            string requested = p.TryGetProperty("protocolVersion", out var revision) && revision.ValueKind == JsonValueKind.String
                ? revision.GetString()!
                : DefaultProtocol;
            string negotiated = SupportedProtocols.Contains(requested, StringComparer.Ordinal) ? requested : DefaultProtocol;
            return RpcSuccess(id, new
            {
                protocolVersion = negotiated,
                capabilities = ServerCapabilities,
                serverInfo = _serverInfo,
                instructions = ProgramKnowledge.Instructions
            });
        }

        if (method == "server/discover")
        {
            return RpcSuccess(id, new
            {
                resultType = "complete",
                supportedVersions = SupportedProtocols,
                capabilities = ServerCapabilities,
                _meta = new Dictionary<string, object> { ["io.modelcontextprotocol/serverInfo"] = _serverInfo },
                instructions = ProgramKnowledge.Instructions
            });
        }

        if (method == "ping")
            return RpcSuccess(id, modern ? new { resultType = "complete" } : (object)new { });

        if (method is not ("tools/list" or "tools/call" or "resources/list" or "resources/read" or "resources/templates/list"))
            return RpcError(id, -32601, "Unknown method.");

        if (method == "tools/call" && (!p.TryGetProperty("name", out var toolName) || toolName.ValueKind != JsonValueKind.String
            || (p.TryGetProperty("arguments", out var arguments) && arguments.ValueKind != JsonValueKind.Object)))
        {
            return RpcError(id, -32602, "A tool call requires a name and object arguments.");
        }

        if (_pending.Count >= MaxInFlightCalls)
            return RpcError(id, -32000, "Too many in-flight tool calls.");

        string requestKey = id.GetRawText();
        using var callerCancel = CancellationTokenSource.CreateLinkedTokenSource(stop);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(callerCancel.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(48));
        bool tracked = _pending.TryAdd(requestKey, callerCancel);
        try
        {
            JsonNode result;
            switch (method)
            {
                case "tools/list":
                    result = ProgramKnowledge.ListTools();
                    break;
                case "resources/list":
                    result = ProgramKnowledge.ListResources();
                    break;
                case "resources/templates/list":
                    result = new JsonObject { ["resourceTemplates"] = new JsonArray() };
                    break;
                case "resources/read":
                    if (!p.TryGetProperty("uri", out var uri) || uri.ValueKind != JsonValueKind.String)
                        return RpcError(id, -32602, "A resource URI is required.");
                    try { result = ProgramKnowledge.ReadResource(p); }
                    catch (ArgumentException ex) { return RpcError(id, -32002, ex.Message); }
                    break;
                default:
                    string name = p.GetProperty("name").GetString()!;
                    if (name == "get_python_environment")
                    {
                        result = await ProgramKnowledge.PythonEnvironmentAsync(p, timeout.Token, _applicationDirectory).ConfigureAwait(false);
                        break;
                    }
                    if (ProgramKnowledge.TryCall(p, out result)) break;
                    if (!LiveTools.Contains(name))
                        return RpcError(id, -32602, "Unknown GoPrevis tool.");
                    result = await _host.DispatchAsync("tools/call", p, timeout.Token).ConfigureAwait(false);
                    break;
            }
            if (modern && result is JsonObject obj) obj["resultType"] = "complete";
            return RpcSuccess(id, result);
        }
        catch (OperationCanceledException) when (callerCancel.IsCancellationRequested)
        {
            return RpcError(id, -32000, "Request cancelled.");
        }
        catch (OperationCanceledException)
        {
            return RpcError(id, -32000, "GoPrevis timed out. Inspect the scene before retrying an edit.");
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or TimeoutException
            or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            return RpcError(id, -32000, error.Message);
        }
        finally
        {
            if (tracked) _pending.TryRemove(requestKey, out _);
        }
    }

    private string CreateSession()
    {
        if (_sessions.Count >= MaxSessions)
        {
            var oldest = _sessions.OrderBy(pair => pair.Value).Take(_sessions.Count - MaxSessions + 1).Select(pair => pair.Key).ToArray();
            foreach (string key in oldest) _sessions.TryRemove(key, out _);
        }
        string sid = Guid.NewGuid().ToString("D");
        _sessions[sid] = Environment.TickCount64;
        return sid;
    }

    private static JsonNode RpcSuccess(JsonElement id, object result) =>
        JsonSerializer.SerializeToNode(new { jsonrpc = "2.0", id, result })!;

    private static JsonNode RpcError(JsonElement? id, int code, string message, object? data = null)
    {
        object error = data == null ? new { code, message } : new { code, message, data };
        return JsonSerializer.SerializeToNode(new { jsonrpc = "2.0", id, error })!;
    }

    private static byte[] SerializeJson<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value);

    private static bool IsAllowedLoopbackHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host)) return false;
        string trimmed = host.Trim();
        string hostname;
        if (trimmed.StartsWith("[", StringComparison.Ordinal))
        {
            int close = trimmed.IndexOf(']');
            if (close < 0) return false;
            hostname = trimmed[..(close + 1)];
            if (close + 1 < trimmed.Length)
            {
                if (trimmed[close + 1] != ':' || !IsValidPort(trimmed[(close + 2)..])) return false;
            }
        }
        else
        {
            int colon = trimmed.IndexOf(':');
            if (colon >= 0)
            {
                hostname = trimmed[..colon];
                if (!IsValidPort(trimmed[(colon + 1)..])) return false;
            }
            else
            {
                hostname = trimmed;
            }
        }
        return hostname.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase)
            || hostname.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || hostname.Equals("[::1]", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsAllowedLoopbackOrigin(string origin)
    {
        if (!Uri.TryCreate(origin.Trim(), UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme is not ("http" or "https")) return false;
        if (!string.IsNullOrEmpty(uri.UserInfo) || uri.AbsolutePath != "/" || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
            return false;
        return uri.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase)
            || uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || uri.Host.Equals("[::1]", StringComparison.OrdinalIgnoreCase)
            || uri.Host.Equals("::1", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsValidPort(string portText) =>
        int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out int port) && port is >= 1 and <= 65535;

    private static async Task<HttpRequest?> ReadRequestAsync(ConnectionReader reader, NetworkStream stream, CancellationToken stop)
    {
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(stop);
        idle.CancelAfter(IdleKeepAliveTimeout);

        string? requestLine = await reader.ReadLineAsync(8192, idle.Token).ConfigureAwait(false);
        if (requestLine == null) return null;

        string[] parts = requestLine.Split(' ');
        if (parts.Length != 3 || !parts[2].StartsWith("HTTP/1.", StringComparison.Ordinal))
            throw new HttpProtocolError(400, "Bad Request", -32600, "Malformed HTTP request line.");

        string method = parts[0].ToUpperInvariant();
        string rawTarget = parts[1];
        string version = parts[2];
        int queryIndex = rawTarget.IndexOf('?');
        string path = queryIndex >= 0 ? rawTarget[..queryIndex] : rawTarget;

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int headerBytes = requestLine.Length;
        for (int count = 0; count < MaxHeaderCount; count++)
        {
            string? line = await reader.ReadLineAsync(8192, idle.Token).ConfigureAwait(false);
            if (line == null) return null;
            if (line.Length == 0) break;

            headerBytes += line.Length + 2;
            if (headerBytes > MaxHeaderBytes)
                throw new HttpProtocolError(400, "Bad Request", -32600, "HTTP headers exceed size limit.");

            int colon = line.IndexOf(':');
            if (colon <= 0)
                throw new HttpProtocolError(400, "Bad Request", -32600, "Malformed HTTP header.");

            string name = line[..colon].Trim();
            string value = line[(colon + 1)..].Trim();
            if (name.Equals("host", StringComparison.OrdinalIgnoreCase) && headers.ContainsKey("host"))
                throw new HttpProtocolError(400, "Bad Request", -32600, "Duplicate Host header.");

            if (headers.TryGetValue(name, out string? existing))
                headers[name] = existing + ", " + value;
            else
                headers[name] = value;
        }

        if (headers.TryGetValue("expect", out string? expect) && expect.Contains("100-continue", StringComparison.OrdinalIgnoreCase))
        {
            byte[] cont = "HTTP/1.1 100 Continue\r\n\r\n"u8.ToArray();
            await stream.WriteAsync(cont, stop).ConfigureAwait(false);
            await stream.FlushAsync(stop).ConfigureAwait(false);
        }

        byte[] body = [];
        bool chunked = headers.TryGetValue("transfer-encoding", out string? te)
            && te.Contains("chunked", StringComparison.OrdinalIgnoreCase);
        if (chunked)
        {
            body = await reader.ReadChunkedAsync(MaxRequestBytes, idle.Token).ConfigureAwait(false);
        }
        else if (headers.TryGetValue("content-length", out string? clText))
        {
            if (!int.TryParse(clText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int contentLength) || contentLength < 0)
                throw new HttpProtocolError(400, "Bad Request", -32600, "Invalid Content-Length.");
            if (contentLength > MaxRequestBytes)
                throw new HttpProtocolError(413, "Payload Too Large", -32600, "Request body exceeds size limit.");
            if (contentLength > 0)
                body = await reader.ReadExactAsync(contentLength, idle.Token).ConfigureAwait(false);
        }

        headers.TryGetValue("connection", out string? connection);
        bool keepAlive = version == "HTTP/1.1"
            ? !HasHeaderToken(connection, "close")
            : HasHeaderToken(connection, "keep-alive");

        headers.TryGetValue("host", out string? host);
        headers.TryGetValue("origin", out string? origin);
        return new HttpRequest(method, path, host, origin, headers, body, keepAlive);
    }

    private static bool HasHeaderToken(string? headerValue, string token)
    {
        if (string.IsNullOrWhiteSpace(headerValue)) return false;
        foreach (string part in headerValue.Split(','))
        {
            if (part.Trim().Equals(token, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static async Task WriteResponseAsync(
        NetworkStream stream,
        int statusCode,
        string reason,
        byte[] body,
        bool keepAlive,
        string? sessionId,
        string? allowedOrigin,
        string? allowHeader,
        CancellationToken stop)
    {
        var sb = new StringBuilder(256);
        sb.Append("HTTP/1.1 ").Append(statusCode.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(reason).Append("\r\n");
        if (body.Length > 0)
            sb.Append("Content-Type: application/json; charset=utf-8\r\n");
        sb.Append("Content-Length: ").Append(body.Length.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
        sb.Append("Cache-Control: no-store\r\n");
        if (!string.IsNullOrEmpty(sessionId))
            sb.Append("Mcp-Session-Id: ").Append(sessionId).Append("\r\n");
        if (!string.IsNullOrEmpty(allowHeader))
            sb.Append("Allow: ").Append(allowHeader).Append("\r\n");
        if (!string.IsNullOrEmpty(allowedOrigin))
        {
            sb.Append("Access-Control-Allow-Origin: ").Append(allowedOrigin).Append("\r\n");
            sb.Append("Vary: Origin\r\n");
            sb.Append("Access-Control-Expose-Headers: Mcp-Session-Id\r\n");
            if (statusCode == 204 && !string.IsNullOrEmpty(allowHeader))
            {
                sb.Append("Access-Control-Allow-Methods: ").Append(allowHeader).Append("\r\n");
                sb.Append("Access-Control-Allow-Headers: Content-Type, Accept, Mcp-Session-Id, MCP-Protocol-Version\r\n");
            }
        }
        sb.Append("Connection: ").Append(keepAlive ? "keep-alive" : "close").Append("\r\n\r\n");

        byte[] headerBytes = Encoding.ASCII.GetBytes(sb.ToString());
        await stream.WriteAsync(headerBytes, stop).ConfigureAwait(false);
        if (body.Length > 0)
            await stream.WriteAsync(body, stop).ConfigureAwait(false);
        await stream.FlushAsync(stop).ConfigureAwait(false);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _stopping.Cancel(); } catch { }
        try { _listener?.Stop(); } catch { }
        try { _listener?.Dispose(); } catch { }
        foreach (var client in _clients.Keys)
        {
            try { client.Dispose(); } catch { }
        }
        _clients.Clear();
        foreach (var pending in _pending.Values)
        {
            try { pending.Cancel(); } catch { }
        }
        _pending.Clear();
        _sessions.Clear();
        _stopping.Dispose();
    }

    private sealed record HttpRequest(
        string Method,
        string Path,
        string? Host,
        string? Origin,
        Dictionary<string, string> Headers,
        byte[] Body,
        bool KeepAlive);

    private sealed record HttpResponse(
        int StatusCode,
        string Reason,
        byte[] Body,
        bool KeepAlive,
        string? SessionId,
        string? AllowHeader);

    private sealed class HttpProtocolError(int statusCode, string reason, int rpcCode, string message) : Exception(message)
    {
        internal int StatusCode => statusCode;
        internal string Reason => reason;
        internal int RpcCode => rpcCode;
    }

    private sealed class ConnectionReader(NetworkStream stream)
    {
        private readonly byte[] _buffer = new byte[16384];
        private int _offset;
        private int _count;

        private async Task<bool> FillAsync(CancellationToken ct)
        {
            _offset = 0;
            _count = await stream.ReadAsync(_buffer.AsMemory(), ct).ConfigureAwait(false);
            return _count > 0;
        }

        internal async Task<string?> ReadLineAsync(int maxLength, CancellationToken ct)
        {
            using var line = new MemoryStream(128);
            bool anyRead = false;
            while (true)
            {
                if (_offset >= _count)
                {
                    if (!await FillAsync(ct).ConfigureAwait(false))
                        return anyRead ? Encoding.ASCII.GetString(line.ToArray()).TrimEnd('\r') : null;
                }
                anyRead = true;
                int newline = Array.IndexOf(_buffer, (byte)'\n', _offset, _count - _offset);
                int chunk = (newline >= 0 ? newline : _count) - _offset;
                if (line.Length + chunk > maxLength)
                    throw new HttpProtocolError(400, "Bad Request", -32600, "HTTP header line exceeds limit.");
                if (chunk > 0) line.Write(_buffer, _offset, chunk);
                if (newline >= 0)
                {
                    _offset = newline + 1;
                    return Encoding.ASCII.GetString(line.ToArray()).TrimEnd('\r');
                }
                _offset = _count;
            }
        }

        internal async Task<byte[]> ReadExactAsync(int length, CancellationToken ct)
        {
            byte[] result = new byte[length];
            int copied = 0;
            while (copied < length)
            {
                if (_offset >= _count)
                {
                    if (!await FillAsync(ct).ConfigureAwait(false))
                        throw new HttpProtocolError(400, "Bad Request", -32600, "Unexpected end of HTTP request body.");
                }
                int take = Math.Min(length - copied, _count - _offset);
                Buffer.BlockCopy(_buffer, _offset, result, copied, take);
                _offset += take;
                copied += take;
            }
            return result;
        }

        internal async Task<byte[]> ReadChunkedAsync(int maxLength, CancellationToken ct)
        {
            using var output = new MemoryStream();
            while (true)
            {
                string? sizeLine = await ReadLineAsync(128, ct).ConfigureAwait(false);
                if (sizeLine == null)
                    throw new HttpProtocolError(400, "Bad Request", -32600, "Unexpected EOF in chunked body.");
                int semi = sizeLine.IndexOf(';');
                string hex = (semi >= 0 ? sizeLine[..semi] : sizeLine).Trim();
                if (!int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int chunkSize) || chunkSize < 0)
                    throw new HttpProtocolError(400, "Bad Request", -32600, "Invalid chunk size.");
                if (chunkSize == 0)
                {
                    // Consume optional trailer headers up to blank line
                    while (true)
                    {
                        string? trailer = await ReadLineAsync(4096, ct).ConfigureAwait(false);
                        if (string.IsNullOrEmpty(trailer)) break;
                    }
                    return output.ToArray();
                }
                if (output.Length + chunkSize > maxLength)
                    throw new HttpProtocolError(413, "Payload Too Large", -32600, "Request body exceeds size limit.");
                byte[] chunk = await ReadExactAsync(chunkSize, ct).ConfigureAwait(false);
                output.Write(chunk, 0, chunk.Length);
                string? crlf = await ReadLineAsync(16, ct).ConfigureAwait(false);
                if (crlf == null || crlf.Length != 0)
                    throw new HttpProtocolError(400, "Bad Request", -32600, "Malformed chunk terminator.");
            }
        }
    }
}
