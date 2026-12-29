using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace GoPrevis;

/// <summary>
/// Encodes RGB frames into an MP4 while the shot is still being rendered, without picture files in between.
/// The finished file is checked and only then gets its name, so a stopped export never leaves a broken video.
/// </summary>
public sealed class ShotVideoStream : IAsyncDisposable
{
    readonly Process _process;
    readonly string _output, _temporary;
    readonly int _width, _height;
    readonly double _fps;
    readonly Channel<byte[]> _frames = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(3) { SingleReader = true });
    readonly Task _writing;
    readonly Task<string> _errors;
    int _count;
    bool _finished;

    ShotVideoStream(Process process, string output, string temporary, double fps, int width, int height)
    {
        _process = process; _output = output; _temporary = temporary; _fps = fps; _width = width; _height = height;
        _errors = process.StandardError.ReadToEndAsync();
        _writing = Task.Run(WriteFramesAsync);
    }

    /// <param name="audioInput">Extra FFmpeg input arguments ending with -i and a sound file, or null for a silent video.</param>
    public static ShotVideoStream Open(string output, double fps, int width, int height, IReadOnlyList<string>? audioInput = null)
    {
        output = Path.GetFullPath(output);
        if ((width & 1) != 0 || (height & 1) != 0) throw new ArgumentException("MP4 needs even image dimensions.");
        if (File.Exists(output)) throw new IOException("The MP4 output already exists: " + output);
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        string temporary = Path.Combine(Path.GetDirectoryName(output)!, Path.GetFileNameWithoutExtension(output) + ".partial-" + Guid.NewGuid().ToString("N") + ".mp4");
        var start = new ProcessStartInfo(ShotVideoEncoder.FindBinary("ffmpeg")) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardError = true };
        void Add(params string[] values) { foreach (string value in values) start.ArgumentList.Add(value); }
        Add("-hide_banner", "-loglevel", "error", "-n", "-f", "rawvideo", "-pix_fmt", "rgb24", "-s", FormattableString.Invariant($"{width}x{height}"), "-framerate", FrameRates.Argument(fps), "-i", "pipe:0");
        if (audioInput != null) { foreach (string value in audioInput) start.ArgumentList.Add(value); Add("-map", "0:v", "-map", "1:a", "-c:a", "aac", "-b:a", "256k"); }
        else Add("-an");
        Add(ShotVideoEncoder.OutputArguments);
        start.ArgumentList.Add(temporary);
        var process = Process.Start(start) ?? throw new IOException("The bundled video tool could not be started.");
        return new ShotVideoStream(process, output, temporary, fps, width, height);
    }

    async Task WriteFramesAsync()
    {
        try
        {
            await foreach (var frame in _frames.Reader.ReadAllAsync().ConfigureAwait(false))
                await _process.StandardInput.BaseStream.WriteAsync(frame).ConfigureAwait(false);
            _process.StandardInput.Close();
        }
        catch (Exception ex) { _frames.Writer.TryComplete(ex); throw; }
    }

    public async Task AddAsync(byte[] rgb, CancellationToken cancellation = default)
    {
        try { await _frames.Writer.WriteAsync(rgb, cancellation); _count++; }
        catch (ChannelClosedException) { throw await EncoderErrorAsync(); }
    }

    async Task<IOException> EncoderErrorAsync()
    {
        try { _process.StandardInput.Close(); } catch (IOException) { } catch (InvalidOperationException) { }
        await _process.WaitForExitAsync();
        return new IOException("MP4 encoding failed (FFmpeg exit " + _process.ExitCode + "). " + (await _errors).Trim());
    }

    public async Task<VideoProbeInfo> FinishAsync(CancellationToken cancellation = default)
    {
        _frames.Writer.TryComplete();
        try { await _writing.WaitAsync(cancellation); }
        catch (Exception ex) when (ex is IOException or ChannelClosedException) { throw await EncoderErrorAsync(); }
        await _process.WaitForExitAsync(cancellation);
        if (_process.ExitCode != 0) throw await EncoderErrorAsync();
        var probe = await ShotVideoEncoder.ProbeAsync(_temporary, cancellation);
        if (probe.Codec != "h264" || probe.Width != _width || probe.Height != _height || probe.FrameCount != _count || Math.Abs(probe.Fps - _fps) > .001)
            throw new InvalidDataException(string.Create(CultureInfo.InvariantCulture, $"The encoded MP4 does not match the rendered shot ({probe.Width} × {probe.Height}, {probe.FrameCount} of {_count} frames, {probe.Fps:0.###} fps)."));
        File.Move(_temporary, _output, false); _finished = true;
        return probe;
    }

    public async ValueTask DisposeAsync()
    {
        _frames.Writer.TryComplete();
        if (!_finished)
        {
            try { if (!_process.HasExited) _process.Kill(true); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
            try { await _process.WaitForExitAsync(); await _writing; } catch (Exception ex) when (ex is IOException or ChannelClosedException or ObjectDisposedException) { }
            try { File.Delete(_temporary); } catch (IOException ex) { Godot.GD.PushWarning("Could not remove an unfinished video: " + ex.Message); }
        }
        _process.Dispose();
    }
}
