using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace GoPrevis.Mcp;

/// <summary>Only marker names are used for discovery. They cannot supply pipe paths or commands.</summary>
internal sealed record LocalMcpSession(int Pid, long StartSecond, string Nonce)
{
    private static string DirectoryPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GoPrevis", "mcp", "sessions");
    internal string PipeName => $"goprevis-{Pid}-{Nonce}";
    private string Marker => Path.Combine(DirectoryPath, $"{Pid}-{StartSecond}-{Nonce}.session");

    internal static LocalMcpSession Create()
    {
        using var process = Process.GetCurrentProcess();
        return new(process.Id, StartTime(process), Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16)));
    }

    private static long StartTime(Process process) =>
        new DateTimeOffset(process.StartTime.ToUniversalTime()).ToUnixTimeSeconds();

    internal void Advertise()
    {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(DirectoryPath);
        else Directory.CreateDirectory(DirectoryPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        using var marker = new FileStream(Marker, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
    }

    internal void Withdraw()
    {
        try { File.Delete(Marker); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    internal static List<LocalMcpSession> Discover()
    {
        List<LocalMcpSession> sessions = [];
        if (!Directory.Exists(DirectoryPath)) return sessions;
        foreach (var marker in Directory.EnumerateFiles(DirectoryPath, "*.session"))
        {
            var fields = Path.GetFileNameWithoutExtension(marker).Split('-');
            if (fields.Length != 3 || !int.TryParse(fields[0], NumberStyles.None, CultureInfo.InvariantCulture, out var pid)
                || !long.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out var start)
                || fields[2].Length != 32 || !fields[2].All(char.IsAsciiHexDigit)) continue;
            try
            {
                using var process = Process.GetProcessById(pid);
                if (!process.HasExited && Math.Abs(StartTime(process) - (double)start) <= 1)
                    sessions.Add(new(pid, start, fields[2]));
            }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException or Win32Exception) { }
        }
        return sessions;
    }
}
