using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace GoPrevis;

/// <summary>Mixes the sounds of a scene at any scene time. Playback and export share it, so both sound the same.</summary>
public sealed class SoundMixer : IDisposable
{
    public const int Rate = 48000, BytesPerFrame = 4;
    // Cuts inside a sound would click without a few milliseconds of fade.
    const int EdgeFrames = Rate / 200;

    sealed record Voice(FileStream Samples, long Start, long Length, long Offset, float Gain);
    readonly List<Voice> _voices = new();
    byte[] _bytes = Array.Empty<byte>();

    public static long Frames(double seconds) => (long)Math.Round(seconds * Rate);

    /// <param name="sounds">Every sound with its decoded 48 kHz 16-bit stereo samples.</param>
    public SoundMixer(IEnumerable<(SoundData Sound, string Samples)> sounds)
    {
        try
        {
            foreach (var (sound, samples) in sounds)
            {
                if (sound.Muted) continue;
                var stream = new FileStream(samples, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
                long offset = Frames(sound.Offset), available = stream.Length / BytesPerFrame - offset;
                _voices.Add(new(stream, Frames(sound.Start), Math.Min(available, sound.Duration > 0 ? Frames(sound.Duration) : available), offset, (float)Math.Pow(10, sound.Volume / 20)));
            }
        }
        catch { Dispose(); throw; }
    }

    /// <summary>Adds the sounds from one frame of the scene on to interleaved stereo samples.</summary>
    public void Add(long sceneFrame, Span<float> stereo)
    {
        int frames = stereo.Length / 2;
        foreach (var voice in _voices)
        {
            long first = Math.Max(sceneFrame, voice.Start), last = Math.Min(sceneFrame + frames, voice.Start + voice.Length);
            if (last <= first) continue;
            int count = (int)(last - first), target = (int)(first - sceneFrame) * 2; long inside = first - voice.Start;
            if (_bytes.Length < count * BytesPerFrame) _bytes = new byte[count * BytesPerFrame];
            voice.Samples.Position = (voice.Offset + inside) * BytesPerFrame;
            count = voice.Samples.ReadAtLeast(_bytes.AsSpan(0, count * BytesPerFrame), count * BytesPerFrame, false) / BytesPerFrame;
            for (int i = 0; i < count; i++)
            {
                long at = inside + i; float gain = voice.Gain / 32768f;
                if (at < EdgeFrames && (voice.Offset > 0)) gain *= (at + 1) / (float)EdgeFrames;
                if (voice.Length - at <= EdgeFrames) gain *= (voice.Length - at) / (float)EdgeFrames;
                stereo[target + i * 2] += BinaryPrimitives.ReadInt16LittleEndian(_bytes.AsSpan(i * 4)) * gain;
                stereo[target + i * 2 + 1] += BinaryPrimitives.ReadInt16LittleEndian(_bytes.AsSpan(i * 4 + 2)) * gain;
            }
        }
    }

    /// <summary>Writes the sound of scene ranges one after another as raw 16-bit stereo. Each range starts exactly where its first picture does.</summary>
    public void Write(Stream output, IEnumerable<(double Start, double Length)> ranges)
    {
        var mix = new float[Rate / 5 * 2]; var bytes = new byte[mix.Length * 2]; double time = 0;
        foreach (var (start, length) in ranges)
        {
            long position = Frames(start), left = Frames(time + length) - Frames(time); time += length;
            while (left > 0)
            {
                int frames = (int)Math.Min(left, mix.Length / 2); var part = mix.AsSpan(0, frames * 2); part.Clear(); Add(position, part);
                for (int i = 0; i < part.Length; i++) BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2), (short)Math.Clamp(MathF.Round(part[i] * 32768), short.MinValue, short.MaxValue));
                output.Write(bytes, 0, frames * BytesPerFrame); position += frames; left -= frames;
            }
        }
    }

    public void Dispose() { foreach (var voice in _voices) voice.Samples.Dispose(); _voices.Clear(); }
}

/// <summary>A place in what is being played: scene ranges one after another, once or in a loop.</summary>
public sealed class PlaybackCursor
{
    public IReadOnlyList<(double Start, double End)> Ranges { get; }
    readonly bool _loop;
    int _index;
    double _time;
    public bool Ended => _index >= Ranges.Count;
    public double Time => Ended ? double.PositiveInfinity : _time;

    public PlaybackCursor(IReadOnlyList<(double Start, double End)> ranges, bool loop, double time) { Ranges = ranges; _loop = loop && ranges.Any(r => r.End > r.Start); _time = time; Settle(); }

    public bool Same(IReadOnlyList<(double Start, double End)> ranges, bool loop) => (loop && ranges.Any(r => r.End > r.Start)) == _loop && Ranges.SequenceEqual(ranges);
    public void Advance(double seconds) { if (Ended) return; _time += seconds; Settle(); }

    void Settle()
    {
        while (!Ended && _time >= Ranges[_index].End - 1e-9)
        {
            double over = Math.Max(0, _time - Ranges[_index].End);
            if (++_index == Ranges.Count && _loop) _index = 0;
            if (!Ended) _time = Ranges[_index].Start + over;
        }
    }

    /// <summary>Mixes the next frames and moves on. After the end it stays silent.</summary>
    public void Read(SoundMixer mixer, Span<float> stereo)
    {
        while (stereo.Length > 0 && !Ended)
        {
            int frames = (int)Math.Clamp(Math.Ceiling((Ranges[_index].End - _time) * SoundMixer.Rate - 1e-6), 1, stereo.Length / 2);
            mixer.Add(SoundMixer.Frames(_time), stereo[..(frames * 2)]); Advance(frames / (double)SoundMixer.Rate); stereo = stereo[(frames * 2)..];
        }
    }
}
