using System.ComponentModel;
using System.Diagnostics;
using GoPrevis.Mcp;

namespace GoPrevis.McpBridge;

/// <summary>Ends a live connection with its editor, or an offline listener with the last editor.</summary>
internal sealed class EditorLifetime : IDisposable
{
    private readonly CancellationTokenSource _monitorStop = new();
    private readonly TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly object _gate = new();
    private LocalMcpSession? _bound;
    private string? _lastClose;
    private readonly HashSet<LocalMcpSession> _observed = [];
    internal Task Ended => _ended.Task;

    internal EditorLifetime()
    {
        _lastClose = LocalMcpSession.ReadLastClose();
        var initial = ActiveSessions();
        if (initial != null) _observed.UnionWith(initial);
        _ = MonitorAsync(_monitorStop.Token);
    }

    internal void Bind(LocalMcpSession session)
    {
        lock (_gate)
        {
            if (_ended.Task.IsCompleted) throw new InvalidOperationException("The GoPrevis session ended. Reconnect to start a new session.");
            if (_bound != null) return;
            _bound = session;
            _ = WatchProcessAsync(session, _monitorStop.Token);
        }
    }

    internal void End() => _ended.TrySetResult();

    private async Task WatchProcessAsync(LocalMcpSession session, CancellationToken stop)
    {
        try
        {
            using var process = Process.GetProcessById(session.Pid);
            long start = new DateTimeOffset(process.StartTime.ToUniversalTime()).ToUnixTimeSeconds();
            if (Math.Abs(start - (double)session.StartSecond) <= 1)
                await process.WaitForExitAsync(stop).ConfigureAwait(false);
            End();
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (ArgumentException) { End(); }
        catch (InvalidOperationException) { End(); }
        catch (Win32Exception) { /* The endpoint marker is still monitored. */ }
    }

    private static List<LocalMcpSession>? ActiveSessions()
    {
        try { return LocalMcpSession.Discover(); }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    internal void ObserveAvailable(List<LocalMcpSession> available)
    {
        lock (_gate)
        {
            if (_bound != null) return;
            string? generation = LocalMcpSession.ReadLastClose();
            bool hadEditor = _observed.Count != 0;
            bool notified = generation != null && generation != _lastClose;
            if (generation != null) _lastClose = generation;
            _observed.UnionWith(available);
            // A failed or disabled listener can disappear while its editor lives.
            // Remember that process until it exits rather than treating the lost pipe as a window close.
            _observed.RemoveWhere(s => !available.Contains(s) && !s.IsProcessRunning());
            if (_observed.Count == 0 && (notified || hadEditor)) End();
        }
    }

    private async Task MonitorAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
        try
        {
            while (await timer.WaitForNextTickAsync(stop).ConfigureAwait(false))
            {
                LocalMcpSession? bound;
                lock (_gate) bound = _bound;
                if (bound != null)
                {
                    if (!bound.IsProcessRunning()) End();
                }
                else if (ActiveSessions() is {} sessions) ObserveAvailable(sessions);
                if (Ended.IsCompleted) return;
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
    }

    public void Dispose()
    {
        _monitorStop.Cancel();
        _monitorStop.Dispose();
    }
}
