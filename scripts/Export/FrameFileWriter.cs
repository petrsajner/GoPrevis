using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis;

/// <summary>
/// Compresses and writes rendered frames on worker threads while the renderer continues. Adding waits only when so
/// many frames are queued that they would fill the memory. The first error stops the export with its own message.
/// </summary>
public sealed class FrameFileWriter : IDisposable
{
    const long QueueBytes = 768L * 1024 * 1024;
    readonly SemaphoreSlim _slots;
    readonly List<Task> _pending = new();

    public FrameFileWriter(int width, int height)
        => _slots = new((int)Math.Clamp(QueueBytes / Math.Max(1L, width * (long)height * 3), 2, Math.Max(2, System.Environment.ProcessorCount)));

    public async Task AddAsync(Action write, CancellationToken cancellation = default)
    {
        await _slots.WaitAsync(cancellation);
        for (int i = _pending.Count - 1; i >= 0; i--)
        {
            if (!_pending[i].IsCompleted) continue;
            var done = _pending[i]; _pending.RemoveAt(i);
            if (done.IsFaulted) { _slots.Release(); await done; }
        }
        _pending.Add(Task.Run(() => { try { write(); } finally { _slots.Release(); } }, CancellationToken.None));
    }

    /// <summary>Completes when every added file is on the disk.</summary>
    public async Task FlushAsync()
    {
        var tasks = _pending.ToArray(); _pending.Clear();
        await Task.WhenAll(tasks);
    }

    public void Dispose() => _slots.Dispose();
}
