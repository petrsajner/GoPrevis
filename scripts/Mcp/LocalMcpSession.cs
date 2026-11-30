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
    private static string DirectoryPath => Path.Combine(LocalMcpAccess.StateDirectory, "sessions");
    internal string PipeName => $"goprevis-{Pid}-{Nonce}";
    // A bridge with the persistent catalog must not attach to a 0.23 window that lacks its tools.
    private const string MarkerExtension = ".v2.session";
    private string Marker => Path.Combine(DirectoryPath, $"{Pid}-{StartSecond}-{Nonce}{MarkerExtension}");
    private static string LastCloseFile => Path.Combine(LocalMcpAccess.StateDirectory, "last-editor-closed");

    // A generation also catches an editor which opens and closes between two discovery scans.
    internal static string? ReadLastClose()
    {
        try { return File.ReadAllText(LastCloseFile); }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    internal static LocalMcpSession Create()
    {
        using var process = Process.GetCurrentProcess();
        return new(process.Id, StartTime(process), Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16)));
    }

    private static long StartTime(Process process) =>
        new DateTimeOffset(process.StartTime.ToUniversalTime()).ToUnixTimeSeconds();

    internal void Advertise()
    {
        LocalMcpAccess.EnsureDirectory(DirectoryPath);
        using var marker = new FileStream(Marker, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
    }

    internal void MarkActive()
    {
        try { File.SetLastWriteTimeUtc(Marker, DateTime.UtcNow); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    internal void Withdraw()
    {
        try { File.Delete(Marker); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    internal void NotifyEditorClosed()
    {
        string temporary = LastCloseFile + "." + Nonce + "." + Guid.NewGuid().ToString("N");
        try
        {
            if (Discover().Count != 0) return;
            File.WriteAllText(temporary, Nonce);
            try { File.Move(temporary, LastCloseFile, true); }
            finally { File.Delete(temporary); }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    internal bool IsProcessRunning()
    {
        try
        {
            using var process = Process.GetProcessById(Pid);
            return !process.HasExited && Math.Abs(StartTime(process) - (double)StartSecond) <= 1;
        }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
        catch (Win32Exception) { return true; } // A temporarily unreadable process can still be running.
    }

    internal static List<LocalMcpSession> Discover()
    {
        var sessions = new List<(LocalMcpSession Session, DateTime Focused)>();
        if (!Directory.Exists(DirectoryPath)) return [];
        foreach (var marker in Directory.EnumerateFiles(DirectoryPath, "*" + MarkerExtension))
        {
            var fields = Path.GetFileName(marker)[..^MarkerExtension.Length].Split('-');
            if (fields.Length != 3 || !int.TryParse(fields[0], NumberStyles.None, CultureInfo.InvariantCulture, out var pid)
                || !long.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out var start)
                || fields[2].Length != 32 || !fields[2].All(char.IsAsciiHexDigit)) continue;
            try
            {
                using var process = Process.GetProcessById(pid);
                if (!process.HasExited && Math.Abs(StartTime(process) - (double)start) <= 1)
                    sessions.Add((new(pid, start, fields[2]), File.GetLastWriteTimeUtc(marker)));
            }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException or Win32Exception) { }
        }
        sessions.Sort((a,b) =>
        {
            int recent = b.Focused.CompareTo(a.Focused);
            if (recent != 0) return recent;
            recent = b.Session.StartSecond.CompareTo(a.Session.StartSecond);
            return recent != 0 ? recent : b.Session.Pid.CompareTo(a.Session.Pid);
        });
        return sessions.ConvertAll(item => item.Session);
    }
}
