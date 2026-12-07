using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace GoPrevis;

public sealed record RecoveryMetadata(string OriginalProjectPath, DateTime SavedUtc, long DocumentRevision);

/// <summary>
/// Atomic periodic auto-save and crash recovery storage. Keeps a temporary recovery snapshot
/// while unsaved edits exist and clears it automatically after clean saves or clean exits.
/// Editors that run side by side share one recovery folder. Each of them writes into a folder of its own
/// below it and holds a lock file there for as long as its snapshot exists, so no editor reads, overwrites
/// or deletes the snapshot of another. A snapshot whose lock is free belongs to an editor that is no longer
/// running; <see cref="ClaimAbandoned"/> hands it to the next editor that starts.
/// </summary>
public sealed class RecoveryService : IDisposable
{
    const string SnapshotFile = "autosave.goprevis", MetadataFile = "recovery-meta.json", LockFile = "editor.lock", EditorFolderPrefix = "editor-";
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    readonly string _directory;
    FileStream? _lock;
    long _lastSavedRevision = -1;
    double _elapsedSinceLastSave;

    public string SnapshotPath => Path.Combine(_directory, SnapshotFile);
    public string MetadataPath => Path.Combine(_directory, MetadataFile);
    public bool HasRecovery => File.Exists(SnapshotPath) && File.Exists(MetadataPath);
    public double IntervalSeconds { get; set; } = 90;

    public RecoveryService(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory)) throw new ArgumentException("Recovery directory is required.", nameof(directory));
        _directory = Path.GetFullPath(directory);
    }

    /// <summary>The storage of one running editor: a folder of its own below the folder that all editors share.</summary>
    public static RecoveryService ForRunningEditor(string sharedFolder) =>
        new(Path.Combine(sharedFolder, $"{EditorFolderPrefix}{Environment.ProcessId}-{Guid.NewGuid().ToString("N")[..12]}"));

    /// <summary>
    /// Takes over the snapshots below <paramref name="sharedFolder"/> whose editor is no longer running, newest first.
    /// Each one stays claimed, and hidden from other starting editors, until it is discarded or disposed.
    /// </summary>
    public static List<AbandonedRecovery> ClaimAbandoned(string sharedFolder)
    {
        var found = new List<AbandonedRecovery>();
        sharedFolder = Path.GetFullPath(sharedFolder);
        string[] folders;
        // Only the folders editors make for themselves: anything else the user keeps here is left alone.
        try { folders = Directory.Exists(sharedFolder) ? Directory.GetDirectories(sharedFolder, EditorFolderPrefix + "*") : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { folders = []; }
        // GoPrevis 0.31.5 and older wrote the snapshot of every editor directly into the shared folder.
        foreach (string folder in folders.Prepend(sharedFolder))
        {
            var store = new RecoveryService(folder);
            if (folder == sharedFolder && !File.Exists(store.SnapshotPath) && !File.Exists(store.MetadataPath)) continue;
            try { store.HoldLock(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; } // Its editor is running, or another starting editor has claimed it.
            var loaded = store.LoadRecovery();
            if (loaded != null) found.Add(new AbandonedRecovery(store, loaded.Value.Document, loaded.Value.Metadata));
            // Nothing to offer: the folder of an editor that ended without a snapshot, or a snapshot that cannot be read.
            else if (store.HasRecovery || !File.Exists(store.SnapshotPath)) store.ClearRecovery();
            // A snapshot whose description was never written is not offered, and it is not deleted either.
            else store.Dispose();
        }
        return found.OrderByDescending(recovery => recovery.Metadata.SavedUtc).ToList();
    }

    public bool Tick(double deltaSeconds, bool isDirty, long currentRevision)
    {
        if (!isDirty || currentRevision == _lastSavedRevision)
        {
            _elapsedSinceLastSave = 0;
            return false;
        }
        _elapsedSinceLastSave += Math.Max(0, deltaSeconds);
        return _elapsedSinceLastSave >= Math.Max(1, IntervalSeconds);
    }

    public void SaveRecovery(ProjectData document, string originalProjectPath, long revision)
    {
        ArgumentNullException.ThrowIfNull(document);
        HoldLock();
        string snapTmp = SnapshotPath + ".tmp";
        string metaTmp = MetadataPath + ".tmp";
        try
        {
            File.WriteAllText(snapTmp, JsonSerializer.Serialize(document, Json));
            File.Move(snapTmp, SnapshotPath, true);
            var meta = new RecoveryMetadata(originalProjectPath ?? "", DateTime.UtcNow, revision);
            File.WriteAllText(metaTmp, JsonSerializer.Serialize(meta, Json));
            File.Move(metaTmp, MetadataPath, true);
            _lastSavedRevision = revision;
            _elapsedSinceLastSave = 0;
        }
        finally
        {
            Remove(snapTmp);
            Remove(metaTmp);
        }
    }

    public (ProjectData Document, RecoveryMetadata Metadata)? LoadRecovery()
    {
        if (!HasRecovery) return null;
        try
        {
            var doc = JsonSerializer.Deserialize<ProjectData>(File.ReadAllText(SnapshotPath));
            var meta = JsonSerializer.Deserialize<RecoveryMetadata>(File.ReadAllText(MetadataPath));
            return doc != null && meta != null ? (doc, meta) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public void ClearRecovery()
    {
        _elapsedSinceLastSave = 0;
        _lastSavedRevision = -1;
        Remove(SnapshotPath);
        Remove(MetadataPath);
        // A snapshot that could not be deleted stays locked, so no starting editor offers the work of this running one.
        if (!File.Exists(SnapshotPath) && !File.Exists(MetadataPath)) ReleaseLock();
    }

    /// <summary>The editor stops using the folder. A snapshot it did not clear stays for the next editor that starts.</summary>
    public void Dispose() => ReleaseLock();

    // Taken before the first write and kept while the snapshot exists. A crash releases it with the process.
    void HoldLock()
    {
        if (_lock != null) return;
        Directory.CreateDirectory(_directory);
        _lock = new FileStream(Path.Combine(_directory, LockFile), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    void ReleaseLock()
    {
        _lock?.Dispose();
        _lock = null;
        if (File.Exists(SnapshotPath) || File.Exists(MetadataPath)) return;
        Remove(Path.Combine(_directory, LockFile));
        // Fails while the folder holds anything else, for example the folders of other editors.
        try { Directory.Delete(_directory); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    static void Remove(string file)
    {
        try { File.Delete(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>A snapshot left by an editor that is no longer running, held for the editor that found it.</summary>
public sealed class AbandonedRecovery : IDisposable
{
    readonly RecoveryService _store;

    public ProjectData Document { get; }
    public RecoveryMetadata Metadata { get; }

    internal AbandonedRecovery(RecoveryService store, ProjectData document, RecoveryMetadata metadata)
    {
        _store = store;
        Document = document;
        Metadata = metadata;
    }

    /// <summary>Deletes the snapshot: it was recovered, or the user does not want it.</summary>
    public void Discard() => _store.ClearRecovery();

    /// <summary>Gives the snapshot back unanswered; the next editor that starts offers it again.</summary>
    public void Dispose() => _store.Dispose();
}
