using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Nodes;
using GoPrevis.Mcp;

namespace GoPrevis.McpBridge;

internal sealed class EditorConnection(int? requestedPid)
{
    private LocalMcpSession? _session;
    private readonly object _selectionLock = new();

    private LocalMcpSession Select()
    {
        lock (_selectionLock)
        {
            var sessions = LocalMcpSession.Discover().Where(s => requestedPid == null || s.Pid == requestedPid).ToList();
            if (_session != null)
            {
                if (sessions.Contains(_session)) return _session;
                throw new InvalidOperationException("The selected GoPrevis session has closed or disabled MCP. Reconnect the client to choose a new session.");
            }
            if (sessions.Count == 0)
                throw new InvalidOperationException("Open your project and enable MCP in GoPrevis's Edit menu, then retry.");
            if (sessions.Count != 1)
                throw new InvalidOperationException("Multiple enabled GoPrevis sessions: " +
                    string.Join(", ", sessions.Select(s => s.Pid)) + ". Select one with server arguments --pid <PID>.");
            return _session = sessions[0];
        }
    }

    internal async Task<JsonNode> CallAsync(string method, JsonElement parameters, CancellationToken cancel)
    {
        var session = Select();
        using var pipe = new NamedPipeClientStream(".", session.PipeName, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(2500, cancel).ConfigureAwait(false);
        await LocalMcpPacket.WriteAsync(pipe, new { method, @params = parameters }, LocalMcpPacket.RequestLimit, cancel);
        var packet = await LocalMcpPacket.ReadAsync(pipe, LocalMcpPacket.ResponseLimit, cancel);
        if (packet.TryGetProperty("error", out var error)) throw new InvalidOperationException(error.GetString());
        return JsonNode.Parse(packet.GetProperty("result").GetRawText()) ?? throw new InvalidDataException("Missing editor result.");
    }
}
