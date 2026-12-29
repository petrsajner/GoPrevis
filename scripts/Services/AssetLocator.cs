using System;
using System.Collections.Concurrent;
using System.IO;

namespace GoPrevis;

/// <summary>
/// Finds the file behind a project reference. Saving bundles every source file with the project; when the
/// original is moved or deleted later in the session, the remembered copy takes its place. References in the
/// document and in Undo history stay as they are.
/// </summary>
public static class AssetLocator
{
    public static readonly StringComparer Paths =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    static readonly ConcurrentDictionary<string, Func<string?>> Copies = new(Paths);

    public static void Remember(string source, string copy)
    {
        copy = Path.GetFullPath(copy);
        Remember(source, () => copy);
    }

    /// <summary>The copy is produced when it is first needed, for example unpacked from a saved scene archive.</summary>
    public static void Remember(string source, Func<string?> copy) => Copies[Path.GetFullPath(source)] = copy;

    /// <summary>The file itself when it exists, else its remembered copy. A file that cannot be found keeps its own path.</summary>
    public static string Locate(string path)
    {
        string full = Path.GetFullPath(path);
        if (File.Exists(full) || !Copies.TryGetValue(full, out var find)) return full;
        try { return find() is { } copy && File.Exists(copy) ? copy : full; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { return full; }
    }

    public static bool Exists(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try { return File.Exists(Locate(path)); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { return false; }
    }
}
