using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Godot;

namespace GoPrevis;

/// <summary>Builds a native Blender project from an evaluated animated scene using the user's Blender installation.</summary>
public static class BlenderSceneExporter
{
    public static string? FindExecutable(string? preferred = null)
    {
        string filename = OperatingSystem.IsWindows() ? "blender.exe" : "blender";
        var candidates = new List<string?> { preferred, System.Environment.GetEnvironmentVariable("BLENDER_PATH") };
        foreach (string directory in (System.Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            if (!string.IsNullOrWhiteSpace(directory)) candidates.Add(Path.Combine(directory.Trim('"'), filename));

        if (OperatingSystem.IsWindows())
        {
            foreach (string root in new[] {
                Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.ProgramFiles), "Blender Foundation"),
                Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "Programs", "Blender Foundation") })
            {
                if (!Directory.Exists(root)) continue;
                try
                {
                    foreach (string directory in Directory.EnumerateDirectories(root, "Blender*").OrderByDescending(ParseDirectoryVersion))
                        candidates.Add(Path.Combine(directory, filename));
                }
                catch (Exception error) when (error is UnauthorizedAccessException or IOException) { }
            }
        }
        if (OperatingSystem.IsMacOS()) candidates.Add("/Applications/Blender.app/Contents/MacOS/Blender");
        foreach (string? candidate in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidate)) continue;
            string path = candidate.Trim('"');
            if (OperatingSystem.IsMacOS() && path.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
                path = Path.Combine(path, "Contents", "MacOS", "Blender");
            if (Path.IsPathFullyQualified(path) && File.Exists(path)) return Path.GetFullPath(path);
        }
        return null;
    }

    static Version ParseDirectoryVersion(string directory)
    {
        string name = Path.GetFileName(directory).Replace("Blender", "", StringComparison.OrdinalIgnoreCase).Trim();
        return Version.TryParse(name, out var version) ? version : new Version(0, 0);
    }

    public static async Task ConvertAsync(string executable, string animatedGlb, string outputBlend, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!File.Exists(executable)) throw new FileNotFoundException("Choose the Blender executable to export a .blend file.", executable);
        string source = Path.GetFullPath(animatedGlb), destination = Path.GetFullPath(outputBlend);
        if (!File.Exists(source)) throw new FileNotFoundException("The animated glTF scene is missing.", source);
        if (!Path.GetExtension(destination).Equals(".blend", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Choose a .blend filename.", nameof(outputBlend));
        string directory = Path.GetDirectoryName(destination)!;
        Directory.CreateDirectory(directory);
        string scratch = Path.Combine(directory, ".goprevis-" + Guid.NewGuid().ToString("N") + ".blend");
        string helper = FindHelper();
        try
        {
            var info = new ProcessStartInfo(executable) {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true,
                WorkingDirectory = directory
            };
            foreach (string argument in new[] { "--background", "--factory-startup", "--disable-autoexec", "--python-exit-code", "1", "--python", helper, "--", source, scratch })
                info.ArgumentList.Add(argument);

            using var process = new Process { StartInfo = info };
            if (!process.Start()) throw new IOException("Could not start Blender.");
            static void Stop(Process child)
            {
                try { if (!child.HasExited) child.Kill(entireProcessTree: true); }
                catch (Exception error) when (error is InvalidOperationException or Win32Exception) { }
            }
            using var registration = cancellationToken.Register(() => Stop(process));
            Task<string> stdout = ReadTailAsync(process.StandardOutput), stderr = ReadTailAsync(process.StandardError);
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (process.ExitCode != 0)
            {
                string detail = string.Join("\n", new[] {stdout.Result,stderr.Result}.Where(s => !string.IsNullOrWhiteSpace(s)));
                throw new IOException("Blender could not save the animated scene.\n" + (detail.Length > 2000 ? detail[^2000..] : detail));
            }
            using (FileStream result = File.OpenRead(scratch))
            {
                var header = new byte[7];
                if (result.Length < 64 || result.Read(header) != header.Length || !header.AsSpan().SequenceEqual("BLENDER"u8))
                    throw new InvalidDataException("Blender did not write a valid project.");
            }
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(scratch, destination, overwrite: true);
        }
        finally { if (File.Exists(scratch)) File.Delete(scratch); }
    }

    static string FindHelper()
    {
        string relative = Path.Combine("tools", "blender", "goprevis_to_blend.py");
        string[] paths = {
            Path.Combine(Path.GetDirectoryName(OS.GetExecutablePath())!, relative),
            ProjectSettings.GlobalizePath("res://tools/blender/goprevis_to_blend.py")
        };
        return paths.FirstOrDefault(File.Exists) ?? throw new FileNotFoundException("GoPrevis's Blender conversion script is missing. Reinstall GoPrevis or use the complete portable package.");
    }

    static async Task<string> ReadTailAsync(StreamReader reader)
    {
        var text = new StringBuilder();
        while (await reader.ReadLineAsync().ConfigureAwait(false) is string line)
        {
            text.AppendLine(line);
            if (text.Length > 8192) text.Remove(0, text.Length - 8192);
        }
        return text.ToString();
    }
}
