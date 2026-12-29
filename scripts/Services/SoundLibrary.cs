using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace GoPrevis;

/// <summary>A sound file read once into samples that can be mixed from any place, and its waveform.</summary>
public sealed class SoundFile
{
    /// <summary>Loudest sample in every hundredth of a second, 0–255.</summary>
    public const int PeaksPerSecond = 100;
    public required string Path { get; init; }
    internal string Stamp { get; init; } = "";
    public Task Loading { get; internal set; } = Task.CompletedTask;
    public string Samples { get; internal set; } = "";
    public double Duration { get; internal set; }
    public byte[] Peaks { get; internal set; } = Array.Empty<byte>();
    /// <summary>What went wrong, or null.</summary>
    public string? Problem { get; internal set; }
    public bool Ready => Loading.IsCompleted && Problem == null;
}

/// <summary>Reads any sound or video that FFmpeg knows. The decoded samples are kept in a cache folder.</summary>
public static class SoundLibrary
{
    static readonly ConcurrentDictionary<string, SoundFile> Files = new(AssetLocator.Paths);
    static string _cache = "";

    /// <summary>Folder for decoded samples. Those not used for thirty days are removed; they are made again when needed.</summary>
    public static void UseCache(string directory)
    {
        _cache = directory; Directory.CreateDirectory(directory);
        _ = Task.Run(() =>
        {
            foreach (string file in Directory.EnumerateFiles(directory, "*.pcm"))
                try { if (File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddDays(-30)) File.Delete(file); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        });
    }

    /// <summary>Known at once; Loading completes when its samples and waveform are there. Never throws for a bad file, see Problem.</summary>
    /// <param name="refresh">Looks whether the file has changed or come back since it was read.</param>
    public static SoundFile Get(string path, bool refresh = false)
    {
        path = Path.GetFullPath(path);
        if (!refresh && Files.TryGetValue(path, out var known)) return known;
        string file = AssetLocator.Locate(path); var info = new FileInfo(file);
        string stamp = info.Exists ? file + "|" + info.Length + "|" + info.LastWriteTimeUtc.Ticks : "";
        if (Files.TryGetValue(path, out known) && known.Stamp == stamp && (known.Problem == null || stamp == "")) return known;
        var sound = new SoundFile { Path = path, Stamp = stamp };
        if (!info.Exists) sound.Problem = "The sound file is missing: " + Path.GetFileName(path);
        else sound.Loading = Task.Run(() => LoadAsync(sound, file));
        return Files[path] = sound;
    }

    static async Task LoadAsync(SoundFile sound, string file)
    {
        try
        {
            string samples = Path.Combine(_cache, ProjectDocumentStore.ComputeSha256Hex(sound.Stamp)[..32].ToLowerInvariant() + ".pcm");
            if (File.Exists(samples)) File.SetLastWriteTimeUtc(samples, DateTime.UtcNow);
            else
            {
                string part = samples + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    // FFmpeg makes a mono sound 3 dB quieter when it turns it into stereo, so both sides get the same samples here.
                    var probe = await ShotVideoEncoder.RunProcessAsync(ShotVideoEncoder.FindBinary("ffprobe"), new[] { "-v", "error", "-select_streams", "a:0", "-show_entries", "stream=channels", "-of", "csv=p=0", file }, null, default).ConfigureAwait(false);
                    var stereo = probe.Output.Trim().TrimEnd(',') == "1" ? new[] { "-af", "pan=stereo|c0=c0|c1=c0" } : new[] { "-ac", "2" };
                    var result = await ShotVideoEncoder.RunProcessAsync(ShotVideoEncoder.FindBinary("ffmpeg"), new[] { "-hide_banner", "-loglevel", "error", "-nostdin", "-y", "-i", file,
                        "-map", "0:a:0", "-f", "s16le", "-ar", SoundMixer.Rate.ToString() }.Concat(stereo).Append(part), null, default).ConfigureAwait(false);
                    if (result.Error.Contains("matches no streams")) throw new InvalidDataException("The file has no sound.");
                    if (!File.Exists(part) || new FileInfo(part).Length < SoundMixer.BytesPerFrame) throw new InvalidDataException(Regex.Replace(result.Error, @"\[[^\]]* @ [^\]]*\] ", "").Trim().Split('\n')[0].Trim() is { Length: > 0 } error ? error : "The file has no sound.");
                    File.Move(part, samples, true);
                }
                finally { TemporaryFiles.Remove(part); }
            }
            Measure(sound, samples); sound.Samples = samples;
        }
        catch (Exception ex) { sound.Problem = Path.GetFileName(sound.Path) + " cannot be read as sound. " + ex.Message; }
    }

    static void Measure(SoundFile sound, string samples)
    {
        using var stream = new FileStream(samples, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        long frames = stream.Length / SoundMixer.BytesPerFrame; const int step = SoundMixer.Rate / SoundFile.PeaksPerSecond;
        var peaks = new byte[(frames + step - 1) / step]; var block = new byte[step * SoundMixer.BytesPerFrame];
        for (int i = 0; i < peaks.Length; i++)
        {
            int count = stream.ReadAtLeast(block, block.Length, false), loudest = 0;
            foreach (short sample in System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(block.AsSpan(0, count & ~1))) loudest = Math.Max(loudest, Math.Abs((int)sample));
            peaks[i] = (byte)Math.Min(255, (loudest + 127) / 128);
        }
        sound.Duration = frames / (double)SoundMixer.Rate; sound.Peaks = peaks;
    }
}
