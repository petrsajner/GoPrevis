using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace GoPrevis;

/// <summary>
/// Owns bounded Undo/Redo history, saved-state dirty tracking and document revisioning
/// independent of Godot UI widgets.
/// </summary>
public sealed class ProjectDocumentStore
{
    public const int DefaultMaxUndoSteps = 120;

    sealed class SavedProjectState
    {
        public string FileHash = "";
        public readonly HashSet<string> ContentHashes = new(StringComparer.Ordinal);
    }

    readonly Stack<(ProjectData Document, string Path)> _undo = new();
    readonly Stack<(ProjectData Document, string Path)> _redo = new();
    readonly Dictionary<string, SavedProjectState> _savedStates = new(
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    readonly HashSet<string> _cleanUntitledStates = new(StringComparer.Ordinal);

    internal Stack<(ProjectData Document, string Path)> UndoStack => _undo;
    internal Stack<(ProjectData Document, string Path)> RedoStack => _redo;

    public int MaxUndoSteps { get; set; } = DefaultMaxUndoSteps;
    public long Revision { get; private set; }
    /// <summary>Changes with every edit the dirty check notices, including edits without an Undo step. The part of the hash after | does not count.</summary>
    public long ContentVersion { get; private set; }
    string _lastContentHash = "";
    public bool IsDirty { get; private set; }
    public bool DirtyTrackingReady { get; private set; }
    public int DirtyTrackingSuspended { get; set; }
    public int UndoCount => _undo.Count;
    public int RedoCount => _redo.Count;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    public event Action? HistoryChanged;
    public event Action<bool>? DirtyChanged;
    public event Action? DocumentMutated;

    public static string ComputeSha256Hex(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    public static string ComputeSha256Hex(string text) => ComputeSha256Hex(Encoding.UTF8.GetBytes(text));

    public void PushUndo(ProjectData snapshot, string projectPath)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _undo.Push((snapshot, projectPath ?? ""));
        TrimUndoHistory();
        _redo.Clear();
        Revision++;
        HistoryChanged?.Invoke();
        DocumentMutated?.Invoke();
    }

    public bool TryPopUndo(ProjectData currentSnapshot, string currentPath, out (ProjectData Document, string Path) previous)
    {
        if (_undo.Count == 0)
        {
            previous = default;
            return false;
        }
        _redo.Push((currentSnapshot, currentPath ?? ""));
        previous = _undo.Pop();
        Revision++;
        HistoryChanged?.Invoke();
        DocumentMutated?.Invoke();
        return true;
    }

    public bool TryPopRedo(ProjectData currentSnapshot, string currentPath, out (ProjectData Document, string Path) next)
    {
        if (_redo.Count == 0)
        {
            next = default;
            return false;
        }
        _undo.Push((currentSnapshot, currentPath ?? ""));
        TrimUndoHistory();
        next = _redo.Pop();
        Revision++;
        HistoryChanged?.Invoke();
        DocumentMutated?.Invoke();
        return true;
    }

    public bool DiscardLastUndo()
    {
        if (_undo.Count == 0) return false;
        _undo.Pop();
        Revision++;
        HistoryChanged?.Invoke();
        return true;
    }

    public bool TryCancelLastUndo(out (ProjectData Document, string Path) previous)
    {
        if (_undo.Count == 0)
        {
            previous = default;
            return false;
        }
        previous = _undo.Pop();
        Revision++;
        HistoryChanged?.Invoke();
        DocumentMutated?.Invoke();
        return true;
    }

    public void ClearHistory()
    {
        _undo.Clear();
        _redo.Clear();
        HistoryChanged?.Invoke();
    }

    public void RebindPaths(string previousPath, string savedPath)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        bool SameProject(string path) =>
            path == "" || previousPath == ""
                ? path == previousPath
                : Path.GetFullPath(path).Equals(Path.GetFullPath(previousPath), comparison);

        void Rebind(Stack<(ProjectData Document, string Path)> history)
        {
            var states = history.ToArray();
            history.Clear();
            foreach (var state in states.Reverse())
                history.Push((state.Document, SameProject(state.Path) ? savedPath : state.Path));
        }

        Rebind(_undo);
        Rebind(_redo);
    }

    public (ProjectData Document, string Path)[] SnapshotUndo() => _undo.ToArray();
    public (ProjectData Document, string Path)[] SnapshotRedo() => _redo.ToArray();

    public void RestoreHistory(IEnumerable<(ProjectData Document, string Path)> undoEntries, IEnumerable<(ProjectData Document, string Path)> redoEntries)
    {
        _undo.Clear();
        _redo.Clear();
        foreach (var entry in undoEntries.Reverse()) _undo.Push(entry);
        foreach (var entry in redoEntries.Reverse()) _redo.Push(entry);
        TrimUndoHistory();
        HistoryChanged?.Invoke();
    }

    public void MarkClean(string projectPath, string contentHash, string? fileText = null)
    {
        if (string.IsNullOrEmpty(projectPath))
        {
            _cleanUntitledStates.Add(contentHash);
        }
        else
        {
            string fullPath = Path.GetFullPath(projectPath);
            string fileHash = fileText == null ? "" : ComputeSha256Hex(fileText);
            if (!_savedStates.TryGetValue(fullPath, out var saved) || saved.FileHash != fileHash)
                _savedStates[fullPath] = saved = new SavedProjectState { FileHash = fileHash };
            // The same saved JSON may be loaded with bundled paths or still reference original sources.
            saved.ContentHashes.Add(contentHash);
        }
        DirtyTrackingReady = true;
        SetDirty(false);
    }

    public bool IsCleanHash(string projectPath, string contentHash)
    {
        if (string.IsNullOrEmpty(projectPath)) return _cleanUntitledStates.Contains(contentHash);
        string fullPath = Path.GetFullPath(projectPath);
        return _savedStates.TryGetValue(fullPath, out var saved) && saved.ContentHashes.Contains(contentHash);
    }

    public void RefreshDirty(string projectPath, Func<string> computeContentHash)
    {
        if (!DirtyTrackingReady || DirtyTrackingSuspended > 0) return;
        string hash = computeContentHash();
        string content = hash.Split('|')[0];
        if (content != _lastContentHash) { _lastContentHash = content; ContentVersion++; }
        SetDirty(!IsCleanHash(projectPath, hash));
    }

    public void SetDirty(bool dirty)
    {
        if (IsDirty == dirty) return;
        IsDirty = dirty;
        DirtyChanged?.Invoke(dirty);
    }

    public void NotifyMutated()
    {
        Revision++;
        DocumentMutated?.Invoke();
    }

    void TrimUndoHistory()
    {
        int limit = Math.Max(1, MaxUndoSteps);
        if (_undo.Count <= limit) return;
        var kept = _undo.Take(limit).ToArray();
        _undo.Clear();
        for (int i = kept.Length - 1; i >= 0; i--) _undo.Push(kept[i]);
    }
}
