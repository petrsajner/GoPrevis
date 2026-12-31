using System;
using System.IO;

namespace GoPrevis.Mcp;

/// <summary>Access preference shared by all editor windows and the stdio server for this OS account.</summary>
internal static class LocalMcpAccess
{
    /// <summary>Checks keep their state apart from the setting of the user.</summary>
    internal static string? TestDirectory { get; set; }
    internal static string StateDirectory => TestDirectory ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GoPrevis", "mcp");
    private static string DisabledFile => Path.Combine(StateDirectory, "disabled");

    internal static bool Enabled
    {
        get
        {
            try { _ = File.GetAttributes(DisabledFile); return false; }
            catch (FileNotFoundException) { return true; }
            catch (DirectoryNotFoundException) { return true; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
    }

    internal static void EnsureDirectory(string directory)
    {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(directory);
        else Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    internal static void SetEnabled(bool enabled)
    {
        if (enabled)
        {
            if (Directory.Exists(StateDirectory)) File.Delete(DisabledFile);
            return;
        }
        EnsureDirectory(StateDirectory);
        using var marker = new FileStream(DisabledFile, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite);
    }
}
