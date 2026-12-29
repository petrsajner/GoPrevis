using System;
using System.IO;
using System.Threading.Tasks;

namespace GoPrevis;

/// <summary>
/// Removes files made only for one operation. Virus scanners and indexers often still read a new file at that moment;
/// a finished save or export must not fail because of it, so the removal is then repeated in the background.
/// </summary>
public static class TemporaryFiles
{
    public static void Remove(string path)
    {
        if (!TryRemove(path)) _ = Task.Run(async () =>
        {
            for (int seconds = 1; seconds <= 32; seconds *= 2) { await Task.Delay(seconds * 1000).ConfigureAwait(false); if (TryRemove(path)) return; }
        });
    }

    static bool TryRemove(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path); else if (Directory.Exists(path)) Directory.Delete(path, true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}
