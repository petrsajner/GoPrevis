using System;
using System.IO;
using System.Text.Json;

namespace GoPrevis;

public sealed record RecoveryMetadata(string OriginalProjectPath, DateTime SavedUtc, long DocumentRevision);

/// <summary>
/// Atomic periodic auto-save and crash recovery storage. Keeps a temporary recovery snapshot
/// while unsaved edits exist and clears it automatically after clean saves or clean exits.
/// </summary>
public sealed class RecoveryService
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    readonly string _directory;
    long _lastSavedRevision = -1;
    double _elapsedSinceLastSave;

    public string SnapshotPath => Path.Combine(_directory, "autosave.goprevis");
    public string MetadataPath => Path.Combine(_directory, "recovery-meta.json");
    public bool HasRecovery => File.Exists(SnapshotPath) && File.Exists(MetadataPath);
    public double IntervalSeconds { get; set; } = 90;

    public RecoveryService(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory)) throw new ArgumentException("Recovery directory is required.", nameof(directory));
        _directory = Path.GetFullPath(directory);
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
        Directory.CreateDirectory(_directory);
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
            try { if (File.Exists(snapTmp)) File.Delete(snapTmp); } catch (IOException) { }
            try { if (File.Exists(metaTmp)) File.Delete(metaTmp); } catch (IOException) { }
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
        try { if (File.Exists(SnapshotPath)) File.Delete(SnapshotPath); } catch (IOException) { }
        try { if (File.Exists(MetadataPath)) File.Delete(MetadataPath); } catch (IOException) { }
    }
}
