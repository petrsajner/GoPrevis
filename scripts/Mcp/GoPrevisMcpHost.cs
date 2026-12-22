using System;
using System.Collections.Concurrent;
using System.Globalization;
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
    private readonly TimeSpan _requestTime;
    private readonly LocalMcpSession _session = LocalMcpSession.Create();
    private readonly CancellationTokenSource _stopping = new();
    private readonly ConcurrentQueue<Request> _requests = new();
    private readonly SemaphoreSlim _connectionSlots = new(Connections);
    private bool _started;
    private bool _disposed;
    private volatile Request? _running;
    private volatile string? _lastError;
    private sealed class Request(string method, JsonElement parameters, CancellationToken token)
    {
        internal string Method => method;
        internal JsonElement Parameters => parameters;
        internal CancellationToken Token => token;
        internal TaskCompletionSource<JsonNode> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        /// <summary>Environment.TickCount64 at the moment the editor began the request; zero while it waits its turn.</summary>
        internal long Started;
        internal string Tool => method == "tools/call" && parameters.TryGetProperty("name", out var name)
            && name.ValueKind == JsonValueKind.String && name.GetString() is { Length: > 0 } tool ? tool : method;
    }

    /// <param name="requestTime">How long one request may take from connection to result; 45 seconds unless a check shortens it.</param>
    internal GoPrevisMcpHost(Func<string, JsonElement, CancellationToken, Task<JsonNode>> dispatch, TimeSpan? requestTime = null)
    {
        _dispatch = dispatch;
        _requestTime = requestTime ?? TimeSpan.FromSeconds(45);
    }
    internal int SessionId => _session.Pid;
    internal string PipeName => _session.PipeName;
    internal string? LastError => _lastError;
    internal void MarkActive() => _session.MarkActive();

    /// <summary>Runs one local MCP request on the Godot main thread with the host's queue and timeout rules.</summary>
    internal async Task<JsonNode> DispatchAsync(string method, JsonElement parameters, CancellationToken cancel)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (method is not ("tools/list" or "tools/call"))
            throw new InvalidDataException("Invalid editor request.");
        if (parameters.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Parameters must be an object.");
        if (_requests.Count >= Connections * 2)
            throw new InvalidOperationException("Editor MCP queue is full.");

        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(_stopping.Token, cancel);
        lifetime.CancelAfter(_requestTime);
        var request = new Request(method, parameters.Clone(), lifetime.Token);
        _requests.Enqueue(request);
        try
        {
            return await request.Result.Task.WaitAsync(lifetime.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested && !_stopping.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            string message = Unanswered(request, lifetime.IsCancellationRequested, _stopping.IsCancellationRequested);
            if (_stopping.IsCancellationRequested) throw new InvalidOperationException(message);
            throw new TimeoutException(message);
        }
        finally
        {
            if (!request.Result.Task.IsCompleted)
            {
                try { lifetime.Cancel(); } catch (ObjectDisposedException) { }
            }
        }
    }

    /// <param name="advertise">False keeps the endpoint out of discovery, for a check that connects by <see cref="PipeName"/>.</param>
    internal void Start(bool advertise = true)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_started) return;
        var listener = NewListener();
        if (advertise)
        {
            try { _session.Advertise(); }
            catch { listener.Dispose(); throw; }
        }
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
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(stop);
        lifetime.CancelAfter(_requestTime);
        Request? request = null;
        try
        {
            object reply;
            try
            {
                var data = await LocalMcpPacket.ReadAsync(pipe, LocalMcpPacket.RequestLimit, lifetime.Token).ConfigureAwait(false);
                if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("method", out var method)
                    || method.ValueKind != JsonValueKind.String || method.GetString() is not ("tools/list" or "tools/call")
                    || !data.TryGetProperty("params", out var parameters) || parameters.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException("Invalid editor request.");
                if (_requests.Count >= Connections * 2) throw new InvalidOperationException("Editor MCP queue is full.");
                // Cancelling the token tells the editor to stop: the client left, the time ran out or the endpoint closes.
                request = new(method.GetString()!, parameters, lifetime.Token);
                _requests.Enqueue(request);
                var left = ClientLeftAsync(pipe, lifetime.Token);
                await Task.WhenAny(request.Result.Task, left).ConfigureAwait(false);
                if (!request.Result.Task.IsCompleted)
                {
                    if (await left.ConfigureAwait(false)) return; // The client hung up: nobody is left to answer.
                    throw new OperationCanceledException(lifetime.Token);
                }
                reply = new { result = await request.Result.Task.ConfigureAwait(false) };
            }
            catch (OperationCanceledException)
            { reply = new { error = Unanswered(request, lifetime.IsCancellationRequested, stop.IsCancellationRequested) }; }
            catch (Exception error) { reply = new { error = error.Message }; }
            // The answer is sent on its own clock. The request's time may be spent, and that must never close the pipe
            // without a word: the client would only see an unexplained end of stream.
            using var sending = new CancellationTokenSource(_requestTime);
            try { await LocalMcpPacket.WriteAsync(pipe, reply, LocalMcpPacket.ResponseLimit, sending.Token).ConfigureAwait(false); }
            catch (InvalidDataException error)
            { await LocalMcpPacket.WriteAsync(pipe, new { error = error.Message }, LocalMcpPacket.ResponseLimit, sending.Token).ConfigureAwait(false); }
        }
        catch (Exception error) when (error is IOException or OperationCanceledException or InvalidOperationException or ObjectDisposedException) { }
        finally
        {
            lifetime.Cancel();
            pipe.Dispose();
            _connectionSlots.Release();
        }
    }

    /// <summary>Says why a request ends without a result, in words an agent can act on.</summary>
    private string Unanswered(Request? request, bool ended, bool closing)
    {
        if (closing)
            return request == null ? "GoPrevis closed its local endpoint."
                : $"GoPrevis closed its local endpoint before it answered {request.Tool}: the editor is closing or local AI access was switched off.";
        string limit = _requestTime.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture) + " seconds";
        if (request == null) return $"GoPrevis received no complete request within {limit}.";
        if (!ended) return $"GoPrevis stopped {request.Tool} before it finished.";
        if (Volatile.Read(ref request.Started) != 0)
            return $"GoPrevis did not finish {request.Tool} within {limit}, so this call returns without its result. " +
                "The editor was told to stop it, but an edit or a file operation that had already begun may still complete: " +
                "read the scene again (get_scene) before you retry.";
        if (_running is { } busy)
        {
            string running = ((Environment.TickCount64 - Volatile.Read(ref busy.Started)) / 1000.0).ToString("0", CultureInfo.InvariantCulture);
            return $"GoPrevis did not start {request.Tool} within {limit}: the editor was still working on {busy.Tool}, " +
                $"which it began {running} seconds ago. This call changed nothing; retry it once the editor answers again.";
        }
        return $"GoPrevis did not start {request.Tool} within {limit}: the editor ran no requests in that time " +
            "(it may be loading or saving a project, or waiting on a system dialog). This call changed nothing; retry it once the editor responds.";
    }

    /// <summary>True when the client closed its end, false when the token ended the wait first.</summary>
    private static async Task<bool> ClientLeftAsync(Stream pipe, CancellationToken token)
    {
        try { await pipe.ReadAsync(new byte[1], token).ConfigureAwait(false); return true; }
        catch (OperationCanceledException) { return false; }
        catch (Exception error) when (error is IOException or ObjectDisposedException) { return true; }
    }

    internal void Pump()
    {
        if (_disposed) return;
        // A request nobody waits for any more leaves the queue even while another one runs,
        // so the queue only counts requests that can still be answered.
        while (_requests.TryPeek(out var head) && head.Token.IsCancellationRequested) _requests.TryDequeue(out _);
        if (_running != null) return;
        while (_requests.TryDequeue(out var work))
        {
            if (work.Token.IsCancellationRequested) continue;
            Volatile.Write(ref work.Started, Environment.TickCount64);
            _running = work;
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
        finally { _running = null; }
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
