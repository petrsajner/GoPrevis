using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Nodes;
using GoPrevis.Mcp;

namespace GoPrevis.McpBridge;

internal sealed class EditorConnection(int? requestedPid, bool allowLaunch) : IDisposable
{
    private LocalMcpSession? _session;
    private readonly EditorLifetime _lifetime = new();
    internal Task SessionEnded => _lifetime.Ended;
    private readonly SemaphoreSlim _selecting = new(1, 1);
    private const string DisabledMessage = "GoPrevis MCP access is disabled for this account. Enable it in the editor's Edit menu.";

    private async Task<LocalMcpSession> SelectAsync(CancellationToken cancel)
    {
        await _selecting.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            if (!LocalMcpAccess.Enabled) throw new InvalidOperationException(DisabledMessage);
            var sessions = LocalMcpSession.Discover();
            _lifetime.ObserveAvailable(sessions);
            if (SessionEnded.IsCompleted) throw new InvalidOperationException("The GoPrevis session ended. Reconnect for a new session.");
            if (_session != null)
            {
                if (sessions.Contains(_session)) return _session;
                if (_session.IsProcessRunning())
                    return _session = sessions.FirstOrDefault(s => s.Pid == _session.Pid && s.StartSecond == _session.StartSecond)
                        ?? throw new InvalidOperationException("This editor's MCP endpoint is temporarily unavailable.");
                _lifetime.End();
                throw new InvalidOperationException("The connected GoPrevis editor closed. Reconnect for a new session.");
            }
            LocalMcpSession target;
            if (requestedPid.HasValue)
                target = sessions.FirstOrDefault(s => s.Pid == requestedPid)
                    ?? throw new InvalidOperationException($"GoPrevis PID {requestedPid} has no available MCP endpoint.");
            else if (sessions.Count > 0) target = sessions[0];
            else if (allowLaunch) target = await FindOrLaunchAsync(cancel).ConfigureAwait(false);
            else throw new InvalidOperationException("No GoPrevis editor is available and --no-launch is enabled.");
            _lifetime.Bind(target);
            return _session = target;
        }
        finally { _selecting.Release(); }
    }

    private async Task<LocalMcpSession> FindOrLaunchAsync(CancellationToken cancel)
    {
        string executable = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..",
            OperatingSystem.IsWindows() ? "GoPrevis.exe" : "GoPrevis"));
        if (!File.Exists(executable))
            throw new FileNotFoundException("Could not find the GoPrevis editor beside this MCP installation. Launch an editor or use the installed MCP helper.", executable);

        // All stdio processes for this user share this lock. A process crash releases the OS file handle.
        LocalMcpAccess.EnsureDirectory(LocalMcpAccess.StateDirectory);
        using var launchLock = await AcquireLaunchLockAsync(cancel).ConfigureAwait(false);
        if (!LocalMcpAccess.Enabled) throw new InvalidOperationException(DisabledMessage);
        var sessions = LocalMcpSession.Discover();
        _lifetime.ObserveAvailable(sessions);
        if (SessionEnded.IsCompleted) throw new InvalidOperationException("The GoPrevis session ended. Reconnect for a new session.");
        if (sessions.Count > 0) return sessions[0];

        // Also recognize a manually launched editor that is still loading its project. This covers a
        // cancelled launch whose helper exited before the new editor could advertise its endpoint.
        using var process = FindStartingEditor(executable) ?? StartEditor(executable);
        var waiting = Stopwatch.StartNew();
        while (waiting.Elapsed < TimeSpan.FromSeconds(33))
        {
            cancel.ThrowIfCancellationRequested();
            if (!LocalMcpAccess.Enabled) throw new InvalidOperationException(DisabledMessage);
            sessions = LocalMcpSession.Discover();
            if (sessions.Count > 0) return sessions.FirstOrDefault(s => s.Pid == process.Id) ?? sessions[0];
            if (process.HasExited) throw new InvalidOperationException("GoPrevis exited before its local editor endpoint was ready.");
            await Task.Delay(125, cancel).ConfigureAwait(false);
        }
        throw new TimeoutException("GoPrevis is running but its editor endpoint is not ready. Check the application and call get_scene again.");
    }

    private static Process StartEditor(string executable)
    {
        var start = new ProcessStartInfo
        {
            WorkingDirectory = Path.GetDirectoryName(executable)!,
            FileName = executable,
            UseShellExecute = OperatingSystem.IsWindows()
        };
        if (!OperatingSystem.IsWindows())
        {
            // Give the GUI its own stdio descriptors so renderer output cannot enter the MCP channel.
            // Pass the executable as a positional argument, never interpolated shell text.
            start.FileName = "/bin/sh";
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add("exec \"$1\" </dev/null >/dev/null 2>&1");
            start.ArgumentList.Add("goprevis-mcp-launch");
            start.ArgumentList.Add(executable);
        }
        try { return Process.Start(start) ?? throw new InvalidOperationException("Could not start GoPrevis."); }
        catch (Win32Exception error) { throw new InvalidOperationException("Could not start GoPrevis: " + error.Message, error); }
    }

    private static Process? FindStartingEditor(string executable)
    {
        int? selected = null;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(executable)))
        {
            using (process)
            {
                if (selected.HasValue) continue;
                try
                {
                    if (!process.HasExited && string.Equals(process.MainModule?.FileName, executable, comparison))
                        selected = process.Id;
                }
                catch (Exception error) when (error is Win32Exception or InvalidOperationException or NotSupportedException) { }
            }
        }
        try { return selected.HasValue ? Process.GetProcessById(selected.Value) : null; }
        catch (ArgumentException) { return null; }
    }

    private static async Task<FileStream> AcquireLaunchLockAsync(CancellationToken cancel)
    {
        string file = Path.Combine(LocalMcpAccess.StateDirectory, "editor-launch.lock");
        var waiting = Stopwatch.StartNew();
        while (true)
        {
            cancel.ThrowIfCancellationRequested();
            try { return new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (waiting.Elapsed < TimeSpan.FromSeconds(35))
            { await Task.Delay(125, cancel).ConfigureAwait(false); }
        }
    }

    internal async Task<JsonNode> CallAsync(string method, JsonElement parameters, CancellationToken cancel)
    {
        var session = await SelectAsync(cancel).ConfigureAwait(false);
        using var pipe = new NamedPipeClientStream(".", session.PipeName, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(2500, cancel).ConfigureAwait(false);
        await LocalMcpPacket.WriteAsync(pipe, new { method, @params = parameters }, LocalMcpPacket.RequestLimit, cancel);
        JsonElement packet;
        try { packet = await LocalMcpPacket.ReadAsync(pipe, LocalMcpPacket.ResponseLimit, cancel); }
        catch (EndOfStreamException)
        {
            // The editor answers every request it accepts, so a bare end of stream means the editor itself went away.
            string tool = method == "tools/call" && parameters.TryGetProperty("name", out var name) ? name.GetString() ?? method : method;
            throw new IOException($"GoPrevis closed the connection before it answered {tool}. The editor may have been closed or " +
                "restarted; call get_scene to see whether it responds, then retry.");
        }
        if (packet.TryGetProperty("error", out var error)) throw new InvalidOperationException(error.GetString());
        return JsonNode.Parse(packet.GetProperty("result").GetRawText()) ?? throw new InvalidDataException("Missing editor result.");
    }

    public void Dispose() => _lifetime.Dispose();
}
