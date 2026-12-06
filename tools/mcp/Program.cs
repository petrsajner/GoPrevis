using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using GoPrevis.Mcp;
using GoPrevis.McpBridge;

int? pid = null;
bool allowLaunch = true;
const string usage = "Usage: GoPrevis.Mcp [--pid <GoPrevis process ID>] [--no-launch]";
for (int index = 0; index < args.Length; index++)
{
    if (args[index] == "--no-launch") { allowLaunch = false; continue; }
    if (args[index] == "--help") { Console.Error.WriteLine(usage); return 0; }
    if (args[index] == "--pid" && !pid.HasValue && index + 1 < args.Length &&
        int.TryParse(args[++index], out int value) && value > 0) { pid = value; continue; }
    Console.Error.WriteLine(usage);
    return 2;
}
using var connection = new EditorConnection(pid, allowLaunch);
using var bridge = new StdioServer(connection);
try { await bridge.RunAsync(Console.OpenStandardInput(), Console.OpenStandardOutput()); }
catch (IOException error) { Console.Error.WriteLine("MCP stream closed: " + error.Message); }
return 0;

internal sealed class StdioServer(EditorConnection editor) : IDisposable
{
    private const string Modern = "2026-07-28";
    private static readonly string[] Legacy = ["2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05"];
    private static readonly string[] Supported = [Modern, .. Legacy];
    private const string ProtocolField = "io.modelcontextprotocol/protocolVersion";
    private static readonly object Info = new { name = "goprevis", title = "GoPrevis", version = "0.31.4" };
    private static readonly object Capabilities = new { tools = new { }, resources = new { } };
    private static readonly HashSet<string> LiveTools = EditorToolCatalog.List()["tools"]!.AsArray()
        .Select(tool => tool!["name"]!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
    private static readonly JsonElement Empty = JsonSerializer.SerializeToElement(new { });
    private readonly SemaphoreSlim _writing = new(1, 1);
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _pending = new();
    private readonly CancellationTokenSource _stopping = new();
    private Stream _output = Stream.Null;
    private int _legacyPhase;
    private bool _detachedConsoleIo;

    internal async Task RunAsync(Stream input, Stream output)
    {
        _output = output;
        // Windows inherited stdin/stdout may already be in a synchronous kernel
        // read/write when cancellation occurs. Keep that work off the process
        // lifetime path; allow pending editor calls a bounded interval to unwind.
        var processing = Task.Run(() => ProcessInputAsync(input));
        if (await Task.WhenAny(processing, editor.SessionEnded) == processing)
        {
            await processing;
            return;
        }
        var draining = Task.WhenAll(_stopping.CancelAsync(), processing);
        if (await Task.WhenAny(draining, Task.Delay(1000)) == draining)
        {
            try { await draining; }
            catch (OperationCanceledException) when (_stopping.IsCancellationRequested) { }
            catch (IOException) when (_stopping.IsCancellationRequested) { }
        }
        else _detachedConsoleIo = true;
    }

    private async Task ProcessInputAsync(Stream input)
    {
        var running = new List<Task>();
        try
        {
            await foreach (var frame in Frames(input, _stopping.Token))
            {
                _stopping.Token.ThrowIfCancellationRequested();
                for (int index = running.Count - 1; index >= 0; index--)
                    if (running[index].IsCompleted) { await running[index]; running.RemoveAt(index); }
                if (frame == null) { await ErrorAsync(null, -32700, "Message exceeds the size limit."); continue; }
                JsonElement request;
                try { using var doc = JsonDocument.Parse(frame); request = doc.RootElement.Clone(); }
                catch (JsonException) { await ErrorAsync(null, -32700, "Invalid JSON."); continue; }
                // Begin dispatch in read order. Only editor calls and stdout writes can suspend.
                running.Add(HandleAsync(request));
                if (running.Count > 24) await Task.WhenAny(running);
            }
        }
        finally { _stopping.Cancel(); await Task.WhenAll(running); }
    }

    private async Task HandleAsync(JsonElement request)
    {
        if (request.ValueKind != JsonValueKind.Object || !request.TryGetProperty("jsonrpc", out var rpc)
            || rpc.ValueKind != JsonValueKind.String || rpc.GetString() != "2.0"
            || !request.TryGetProperty("method", out var methodField) || methodField.ValueKind != JsonValueKind.String)
        { await ErrorAsync(null, -32600, "Invalid JSON-RPC request."); return; }
        string method = methodField.GetString()!;
        var p = request.TryGetProperty("params", out var provided) ? provided : Empty;
        bool hasId = request.TryGetProperty("id", out var id);
        if (hasId && id.ValueKind is not (JsonValueKind.String or JsonValueKind.Number))
        { await ErrorAsync(null, -32600, "Request ID must be a string or number."); return; }
        if (!hasId)
        {
            if (method == "notifications/initialized" && _legacyPhase == 1) _legacyPhase = 2;
            if (method == "notifications/cancelled" && p.ValueKind == JsonValueKind.Object
                && p.TryGetProperty("requestId", out var cancelled) && _pending.TryGetValue(cancelled.GetRawText(), out var work))
            { try { work.Cancel(); } catch (ObjectDisposedException) { } }
            return;
        }
        if (p.ValueKind != JsonValueKind.Object)
        { await ErrorAsync(id, -32602, "Parameters must be an object."); return; }
        bool modern = p.TryGetProperty("_meta", out var meta) && meta.ValueKind == JsonValueKind.Object
            && meta.TryGetProperty(ProtocolField, out _);
        if (modern && (!meta.TryGetProperty(ProtocolField, out var version) || version.ValueKind != JsonValueKind.String || version.GetString() != Modern))
        {
            await ErrorAsync(id, -32022, "Unsupported protocol version.", new { supported = Supported, requested = meta.GetProperty(ProtocolField) });
            return;
        }
        if (method == "initialize" && !modern)
        {
            if (_legacyPhase != 0) { await ErrorAsync(id, -32600, "Already initialized."); return; }
            if (!p.TryGetProperty("protocolVersion", out var revision) || revision.ValueKind != JsonValueKind.String
                || !p.TryGetProperty("capabilities", out var capabilities) || capabilities.ValueKind != JsonValueKind.Object
                || !p.TryGetProperty("clientInfo", out var identity) || identity.ValueKind != JsonValueKind.Object)
            { await ErrorAsync(id, -32602, "Expected protocolVersion, capabilities and clientInfo."); return; }
            _legacyPhase = 1;
            await SuccessAsync(id, new { protocolVersion = Legacy.Contains(revision.GetString()) ? revision.GetString() : Legacy[0],
                capabilities = Capabilities, serverInfo = Info, instructions = ProgramKnowledge.Instructions });
            return;
        }
        if (method == "server/discover")
        {
            await SuccessAsync(id, new { resultType = "complete", supportedVersions = Supported, capabilities = Capabilities,
                _meta = new Dictionary<string, object> { ["io.modelcontextprotocol/serverInfo"] = Info },
                instructions = ProgramKnowledge.Instructions });
            return;
        }
        if (method == "ping") { await SuccessAsync(id, modern ? new { resultType = "complete" } : (object)new { }); return; }
        if (!modern && _legacyPhase < 2) { await ErrorAsync(id, -32002, "Initialize the MCP connection first."); return; }
        if (method is not ("tools/list" or "tools/call" or "resources/list" or "resources/read" or "resources/templates/list"))
        { await ErrorAsync(id, -32601, "Unknown method."); return; }
        if (method == "tools/call" && (!p.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String
            || (p.TryGetProperty("arguments", out var arguments) && arguments.ValueKind != JsonValueKind.Object)))
        { await ErrorAsync(id, -32602, "A tool call requires a name and object arguments."); return; }
        if (_pending.Count >= 8) { await ErrorAsync(id, -32000, "Too many in-flight tool calls."); return; }

        string key = id.GetRawText();
        using var client = CancellationTokenSource.CreateLinkedTokenSource(_stopping.Token);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(client.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(48));
        if (!_pending.TryAdd(key, client)) { await ErrorAsync(id, -32600, "Request ID already in use."); return; }
        try
        {
            JsonNode result;
            switch (method)
            {
                case "tools/list": result = ProgramKnowledge.ListTools(); break;
                case "resources/list": result = ProgramKnowledge.ListResources(); break;
                case "resources/templates/list": result = new JsonObject { ["resourceTemplates"] = new JsonArray() }; break;
                case "resources/read":
                    if (!p.TryGetProperty("uri", out var uri) || uri.ValueKind != JsonValueKind.String)
                    { await ErrorAsync(id, -32602, "A resource URI is required."); return; }
                    try { result = ProgramKnowledge.ReadResource(p); }
                    catch (ArgumentException ex) { await ErrorAsync(id, -32002, ex.Message); return; }
                    break;
                default:
                    if (p.GetProperty("name").GetString() == "get_python_environment")
                    {
                        result = await ProgramKnowledge.PythonEnvironmentAsync(p, timeout.Token);
                        break;
                    }
                    if (ProgramKnowledge.TryCall(p, out result)) break;
                    if (!LiveTools.Contains(p.GetProperty("name").GetString()!))
                    { await ErrorAsync(id, -32602, "Unknown GoPrevis tool."); return; }
                    result = await editor.CallAsync(method, p, timeout.Token);
                    break;
            }
            if (modern && result is JsonObject obj) obj["resultType"] = "complete";
            if (!client.IsCancellationRequested) await SuccessAsync(id, result);
        }
        catch (OperationCanceledException) when (client.IsCancellationRequested) { }
        catch (OperationCanceledException) { await ErrorAsync(id, -32000, "GoPrevis timed out. Inspect the scene before retrying an edit."); }
        catch (Exception error) when (error is IOException or InvalidOperationException or TimeoutException or UnauthorizedAccessException
            or InvalidDataException or JsonException)
        { if (!client.IsCancellationRequested) await ErrorAsync(id, -32000, error.Message); }
        finally { _pending.TryRemove(key, out _); }
    }

    private Task SuccessAsync(JsonElement id, object result) => SendAsync(new { jsonrpc = "2.0", id, result });
    private Task ErrorAsync(JsonElement? id, int code, string message, object? data = null)
    {
        object error = data == null ? new { code, message } : new { code, message, data };
        return SendAsync(new { jsonrpc = "2.0", id, error });
    }

    private async Task SendAsync<T>(T message)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(message);
        var stop = _stopping.Token;
        await _writing.WaitAsync(stop);
        try { await _output.WriteAsync(bytes,stop); await _output.WriteAsync(new byte[] { 10 },stop); await _output.FlushAsync(stop); }
        finally { _writing.Release(); }
    }

    private static async IAsyncEnumerable<byte[]?> Frames(Stream input, [EnumeratorCancellation] CancellationToken token)
    {
        byte[] buffer = new byte[8192];
        using var current = new MemoryStream();
        bool tooLarge = false;
        int count;
        while ((count = await input.ReadAsync(buffer, token)) != 0)
        {
            for (int start = 0; start < count;)
            {
                int end = Array.IndexOf(buffer, (byte)10, start, count - start);
                int length = (end >= 0 ? end : count) - start;
                if (current.Length + length > LocalMcpPacket.RequestLimit) tooLarge = true;
                if (!tooLarge) current.Write(buffer, start, length);
                if (end < 0) break;
                yield return tooLarge ? null : current.ToArray();
                current.SetLength(0);
                tooLarge = false;
                start = end + 1;
            }
        }
    }
    public void Dispose()
    {
        // A blocked OS console call may still return before Main finishes exiting.
        if (!_detachedConsoleIo) { _stopping.Dispose(); _writing.Dispose(); }
    }
}
