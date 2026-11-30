using System;
using System.Collections.Concurrent;
using System.IO;
using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis.Mcp;

/// <summary>Local editor endpoint. Pump serializes all application calls on the Godot thread.</summary>
internal sealed class GoPrevisMcpHost : IDisposable
{
    private const int Connections = 4;
    private readonly Func<string, JsonElement, CancellationToken, Task<JsonNode>> _dispatch;
    private readonly LocalMcpSession _session = LocalMcpSession.Create();
    private readonly CancellationTokenSource _stopping = new();
    private readonly ConcurrentQueue<Request> _requests = new();
    private readonly SemaphoreSlim _connectionSlots = new(Connections);
    private bool _started;
    private bool _disposed;
    private int _executing;
    private volatile string? _lastError;
    private sealed record Request(string Method, JsonElement Parameters,
        TaskCompletionSource<JsonNode> Result, CancellationToken Token);

    internal GoPrevisMcpHost(Func<string, JsonElement, CancellationToken, Task<JsonNode>> dispatch) => _dispatch = dispatch;
    internal int SessionId => _session.Pid;
    internal string? LastError => _lastError;
    internal void MarkActive() => _session.MarkActive();

    internal void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_started) return;
        var listener = NewListener();
        try { _session.Advertise(); }
        catch { listener.Dispose(); throw; }
        _started = true;
        _ = Task.Run(() => ListenAsync(listener, _stopping.Token));
    }

    private NamedPipeServerStream NewListener() => new(_session.PipeName, PipeDirection.InOut, Connections,
        PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

    private async Task ListenAsync(NamedPipeServerStream first, CancellationToken stop)
    {
        NamedPipeServerStream? listener = first;
        try
        {
            while (!stop.IsCancellationRequested)
            {
                await _connectionSlots.WaitAsync(stop).ConfigureAwait(false);
                listener ??= NewListener();
                await listener.WaitForConnectionAsync(stop).ConfigureAwait(false);
                _ = ServeAsync(listener, stop);
                listener = null;
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception error) { _lastError = error.Message; }
        finally { listener?.Dispose(); _session.Withdraw(); }
    }

    private async Task ServeAsync(NamedPipeServerStream pipe, CancellationToken stop)
    {
        using (var lifetime = CancellationTokenSource.CreateLinkedTokenSource(stop))
        {
            lifetime.CancelAfter(TimeSpan.FromSeconds(45));
            try
            {
                var data = await LocalMcpPacket.ReadAsync(pipe, LocalMcpPacket.RequestLimit, lifetime.Token).ConfigureAwait(false);
                if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("method", out var method)
                    || method.ValueKind != JsonValueKind.String || method.GetString() is not ("tools/list" or "tools/call")
                    || !data.TryGetProperty("params", out var parameters) || parameters.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException("Invalid editor request.");
                var result = new TaskCompletionSource<JsonNode>(TaskCreationOptions.RunContinuationsAsynchronously);
                // A disconnected or cancelled client cannot leave a request pending if the editor stalls.
                if (_requests.Count >= Connections * 2) throw new InvalidOperationException("Editor MCP queue is full.");
                _requests.Enqueue(new(method.GetString()!, parameters, result, lifetime.Token));
                var disconnected = WaitForDisconnectAsync(pipe, lifetime.Token);
                if (await Task.WhenAny(result.Task, disconnected).ConfigureAwait(false) == disconnected) return;
                var value = await result.Task.ConfigureAwait(false);
                await LocalMcpPacket.WriteAsync(pipe, new { result = value }, LocalMcpPacket.ResponseLimit, lifetime.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch (Exception error)
            {
                try { await LocalMcpPacket.WriteAsync(pipe, new { error = error.Message }, 32768, lifetime.Token).ConfigureAwait(false); }
                catch (Exception sendError) when (sendError is IOException or OperationCanceledException or InvalidOperationException) { }
            }
            finally
            {
                lifetime.Cancel();
                pipe.Dispose();
                _connectionSlots.Release();
            }
        }
    }

    private static async Task WaitForDisconnectAsync(Stream pipe, CancellationToken token)
    {
        try { await pipe.ReadAsync(new byte[1], token).ConfigureAwait(false); }
        catch (Exception error) when (error is IOException or OperationCanceledException or ObjectDisposedException) { }
    }

    internal void Pump()
    {
        if (_disposed || Volatile.Read(ref _executing) != 0) return;
        while (_requests.TryDequeue(out var work))
        {
            if (work.Token.IsCancellationRequested) continue;
            Volatile.Write(ref _executing, 1);
            _ = RunOnMainThreadAsync(work);
            break;
        }
    }

    private async Task RunOnMainThreadAsync(Request work)
    {
        try
        {
            work.Token.ThrowIfCancellationRequested();
            work.Result.TrySetResult(await _dispatch(work.Method, work.Parameters, work.Token));
        }
        catch (OperationCanceledException) { work.Result.TrySetCanceled(work.Token); }
        catch (Exception error) { work.Result.TrySetException(error); }
        finally { Volatile.Write(ref _executing, 0); }
    }

    internal void CloseWithEditor()
    {
        if (_disposed) return;
        Dispose();
        if (_started) _session.NotifyEditorClosed();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _stopping.Cancel();
        _session.Withdraw();
        while (_requests.TryDequeue(out var work)) work.Result.TrySetCanceled();
    }
}
