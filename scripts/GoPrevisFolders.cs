using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace GoPrevis;

// Folders of the scene tree. They keep a large scene in order and hide or lock a whole part of it; nothing moves with them.
public partial class GoPrevisApp
{
    List<SceneFolderData> _folders = new();
    readonly HashSet<string> _hiddenFolders = new(StringComparer.Ordinal), _lockedFolders = new(StringComparer.Ordinal);
    string _selectedFolderId = "";

    SceneFolderData? FolderById(string? id) => string.IsNullOrEmpty(id) ? null : _folders.FirstOrDefault(f => f.Id == id);
    /// <summary>The folder the object is listed in: its own, unless it is attached to another object and listed under that.</summary>
    SceneFolderData? FolderOf(Entry entry) => string.IsNullOrEmpty(entry.Data.FolderId) || entry.Data.Parent?.TargetId is { Length: > 0 } parent && _entries.Any(e => e.Data.Id == parent) ? null : FolderById(entry.Data.FolderId);
    bool InHiddenFolder(Entry entry) => _hiddenFolders.Count > 0 && entry.Data.FolderId is { Length: > 0 } id && _hiddenFolders.Contains(id) && FolderOf(entry) != null;
    bool InLockedFolder(Entry entry) => _lockedFolders.Count > 0 && entry.Data.FolderId is { Length: > 0 } id && _lockedFolders.Contains(id) && FolderOf(entry) != null;
    bool CameraLocked(CameraEntry camera) => camera.Locked || camera.FolderId is { Length: > 0 } id && _lockedFolders.Contains(id);
    IEnumerable<SceneFolderData> FolderChain(SceneFolderData? folder)
    {
        for (int step = 0; folder != null && step <= _folders.Count; step++) { yield return folder; folder = FolderById(folder.ParentId); }
    }
    SceneFolderData? HidingFolder(Entry entry) => InHiddenFolder(entry) ? FolderChain(FolderOf(entry)).FirstOrDefault(f => f.Hidden) : null;
    string SectionOf(Entry entry) => IsSceneLightKind(entry.Data.Kind) ? SceneFolders.Lights
        : entry.Node is RiggedActor || !string.IsNullOrEmpty(entry.Data.ActorFamily) || entry.NativeTrack != null ? SceneFolders.Characters : SceneFolders.Props;

    List<SceneFolderData> SnapshotFolders() => _folders.Select(f => { var copy = f.Copy(); copy.Collapsed = _outlinerCollapsedIds.Contains("fold:" + f.Id); return copy; }).ToList();
    void ApplyFolders(IEnumerable<SceneFolderData>? folders)
    {
        var known = _folders.Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
        _folders = (folders ?? Array.Empty<SceneFolderData>()).Select(f => f.Copy()).ToList();
        foreach (var folder in _folders)
        {
            // Undo does not fold or unfold the tree.
            if (!known.Contains(folder.Id)) { if (folder.Collapsed) _outlinerCollapsedIds.Add("fold:" + folder.Id); else _outlinerCollapsedIds.Remove("fold:" + folder.Id); }
            if (FolderById(folder.ParentId) == null) folder.ParentId = "";
            if (SceneFolders.Sections.All(s => s.Id != folder.Section)) folder.Section = SceneFolders.Props;
        }
        foreach (var folder in _folders) if (folder.ParentId != "" && SceneFolders.Inside(_folders, folder.ParentId, folder.Id)) folder.ParentId = "";
        FoldersChanged();
    }
    /// <summary>Works out again what the folders hide and lock.</summary>
    void FoldersChanged()
    {
        _hiddenFolders.Clear(); _lockedFolders.Clear();
        foreach (var folder in _folders)
        {
            if (FolderById(folder.ParentId) is { } above) folder.Section = FolderChain(above).Last().Section;
            foreach (var over in FolderChain(folder)) { if (over.Hidden) _hiddenFolders.Add(folder.Id); if (over.Locked) _lockedFolders.Add(folder.Id); }
        }
        if (FolderById(_selectedFolderId) == null) _selectedFolderId = "";
    }
    void FoldersEdited(string status)
    {
        FoldersChanged(); ApplyEffectiveVisibilityToAllEntries(); RefreshAllObjectLabels(); RefreshObjects(); RefreshProjectDirtyState(); Status(status);
    }

    List<Entry> FolderEntries(string id) => _entries.Where(e => FolderOf(e) is { } folder && SceneFolders.Inside(_folders, folder.Id, id)).ToList();
    List<CameraEntry> FolderCameras(string id) => _cameras.Where(c => SceneFolders.Inside(_folders, c.FolderId ?? "", id)).ToList();

    string FreeFolderName(string parentId, string section)
    {
        bool Taken(string name) => _folders.Any(f => f.ParentId == parentId && f.Section == section && f.Name == name);
        string free = "New folder"; for (int n = 2; Taken(free); n++) free = $"New folder {n}"; return free;
    }
    /// <summary>What a command of the tree works with: the selected rows without those that are in another selected row.</summary>
    List<string> OutlinerTargets()
    {
        var keys = new List<string>();
        if (_selectedFolderId != "") keys.Add("fold:" + _selectedFolderId);
        if (_selectedCamera != null) keys.Add("cam:" + _selectedCamera.Id);
        keys.AddRange(SelectedEntries().Select(e => "obj:" + e.Data.Id));
        if (keys.Any(_outlinerMarked.Contains)) keys.AddRange(_outlinerMarked.Where(k => !k.StartsWith("obj:", StringComparison.Ordinal) || _multiSelectedIds.Contains(k[4..])));
        return OutermostKeys(keys);
    }
    List<string> OutermostKeys(IEnumerable<string> keys)
    {
        var all = keys.Distinct(StringComparer.Ordinal).Where(KeyExists).ToList();
        var folders = all.Where(k => k.StartsWith("fold:", StringComparison.Ordinal)).Select(k => k[5..]).ToHashSet(StringComparer.Ordinal);
        var objects = all.Where(k => k.StartsWith("obj:", StringComparison.Ordinal)).Select(k => k[4..]).ToHashSet(StringComparer.Ordinal);
        bool InFolders(SceneFolderData? folder) => FolderChain(folder).Any(f => folders.Contains(f.Id));
        return all.Where(k =>
        {
            if (k.StartsWith("fold:", StringComparison.Ordinal)) return !InFolders(FolderById(FolderById(k[5..])!.ParentId));
            if (k.StartsWith("cam:", StringComparison.Ordinal)) return !InFolders(FolderById(_cameras.First(c => c.Id == k[4..]).FolderId));
            var entry = _entries.First(e => e.Data.Id == k[4..]); var seen = new HashSet<string>(StringComparer.Ordinal);
            for (Entry? up = entry; up != null && seen.Add(up.Data.Id); up = _entries.FirstOrDefault(e => e.Data.Id == up.Data.Parent?.TargetId))
                if (up != entry && objects.Contains(up.Data.Id) || InFolders(FolderOf(up))) return false;
            return true;
        }).ToList();
    }
    bool KeyExists(string key) => key.StartsWith("obj:", StringComparison.Ordinal) ? _entries.Any(e => e.Data.Id == key[4..])
        : key.StartsWith("cam:", StringComparison.Ordinal) ? _cameras.Any(c => c.Id == key[4..]) : key.StartsWith("fold:", StringComparison.Ordinal) && FolderById(key[5..]) != null;
    string KeyName(string key) => key.StartsWith("obj:", StringComparison.Ordinal) ? _entries.FirstOrDefault(e => e.Data.Id == key[4..])?.Data.Name ?? ""
        : key.StartsWith("cam:", StringComparison.Ordinal) ? _cameras.FirstOrDefault(c => c.Id == key[4..])?.Name ?? "" : key.StartsWith("fold:", StringComparison.Ordinal) ? FolderById(key[5..])?.Name ?? "" : "";
    string DescribeKeys(IReadOnlyList<string> keys) => keys.Count == 1 ? KeyName(keys[0]) : $"{keys.Count} items";

    /// <summary>Makes a folder with the given rows in it, where the first of them is.</summary>
    SceneFolderData CreateFolder(string name, string parentId, string section, IReadOnlyList<string> keys)
    {
        PushUndo();
        var folder = new SceneFolderData { ParentId = parentId, Section = FolderById(parentId)?.Section ?? section };
        folder.Name = name != "" ? name : FreeFolderName(parentId, folder.Section); _folders.Add(folder);
        PlaceInFolder(keys, folder.Id, folder.Section);
        _outlinerCollapsedIds.Remove("fold:" + folder.Id); _outlinerCollapsedIds.Remove("sec:" + folder.Section); if (parentId != "") _outlinerCollapsedIds.Remove("fold:" + parentId);
        FoldersEdited(keys.Count == 0 ? $"Added the folder {folder.Name}. Drag objects or cameras into it." : $"Put {DescribeKeys(keys)} into {folder.Name}.");
        SelectFolder(folder.Id); return folder;
    }
    void NewFolderFromSelection()
    {
        if (OperationRunning()) return;
        var keys = OutlinerTargets();
        // A single selected folder is where the new one goes; otherwise the selection goes into the new one.
        if (keys.Count == 1 && _selectedFolderId != "") { RenameInTree("fold:" + CreateFolder("", _selectedFolderId, "", Array.Empty<string>()).Id); return; }
        string parent = "", section = SceneFolders.Props;
        if (keys.Count > 0) (parent, section) = PlaceOfKey(keys[0]);
        RenameInTree("fold:" + CreateFolder("", parent, section, keys).Id);
    }
    (string Folder, string Section) PlaceOfKey(string key)
    {
        if (key.StartsWith("sec:", StringComparison.Ordinal)) return ("", key[4..]);
        if (key.StartsWith("fold:", StringComparison.Ordinal) && FolderById(key[5..]) is { } folder) return (folder.ParentId, folder.Section);
        if (key.StartsWith("cam:", StringComparison.Ordinal)) { var own = FolderById(_cameras.FirstOrDefault(c => c.Id == key[4..])?.FolderId); return (own?.Id ?? "", own?.Section ?? SceneFolders.Cameras); }
        var entry = _entries.FirstOrDefault(e => "obj:" + e.Data.Id == key); if (entry == null) return ("", SceneFolders.Props);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        while (seen.Add(entry.Data.Id) && _entries.FirstOrDefault(e => e.Data.Id == entry.Data.Parent?.TargetId) is { } above) entry = above;
        var place = FolderOf(entry); return (place?.Id ?? "", place?.Section ?? SectionOf(entry));
    }
    /// <summary>Puts rows into a folder, or right into the section. Without undo and without a refresh.</summary>
    List<string> PlaceInFolder(IEnumerable<string> keys, string folderId, string section)
    {
        var placed = new List<string>();
        foreach (string key in OutermostKeys(keys))
        {
            if (key.StartsWith("fold:", StringComparison.Ordinal))
            {
                var folder = FolderById(key[5..])!; if (folderId != "" && SceneFolders.Inside(_folders, folderId, folder.Id)) continue;
                folder.ParentId = folderId; folder.Section = FolderById(folderId)?.Section ?? section;
            }
            else if (key.StartsWith("cam:", StringComparison.Ordinal)) _cameras.First(c => c.Id == key[4..]).FolderId = folderId == "" ? null : folderId;
            else
            {
                var entry = _entries.First(e => e.Data.Id == key[4..]);
                if (!string.IsNullOrEmpty(entry.Data.Parent?.TargetId)) DetachObjectParent(entry, keepWorldPose: true, pushUndo: false);
                entry.Data.FolderId = folderId == "" ? null : folderId;
            }
            placed.Add(key);
        }
        return placed;
    }
    void MoveToFolder(IReadOnlyList<string> keys, string folderId, string section)
    {
        if (keys.Count == 0 || OperationRunning()) return;
        if (folderId != "" && keys.All(k => k.StartsWith("fold:", StringComparison.Ordinal) && SceneFolders.Inside(_folders, folderId, k[5..]))) { Status("A folder cannot be put into itself."); return; }
        PushUndo(); var placed = PlaceInFolder(keys, folderId, section); KeepMarked(placed);
        string Label(string id) => SceneFolders.Sections.First(s => s.Id == id).Label;
        string where = FolderById(folderId)?.Name ?? Label(section);
        var elsewhere = folderId != "" ? null : placed.Where(k => !k.StartsWith("fold:", StringComparison.Ordinal)).Select(k => PlaceOfKey(k).Section).FirstOrDefault(s => s != section);
        FoldersEdited(elsewhere != null ? $"Taken out of the folder and listed under {Label(elsewhere)}. A folder made in {Label(section)} can hold it there." : $"Moved {DescribeKeys(placed)} to {where}.");
    }
    /// <summary>Removes the folder. What was in it moves one level up.</summary>
    void DeleteFolder(SceneFolderData folder)
    {
        if (OperationRunning()) return;
        PushUndo(); RemoveFolder(_folders, folder, _entries.Select(e => e.Data), id => { foreach (var camera in _cameras.Where(c => c.FolderId == folder.Id)) camera.FolderId = id; });
        FoldersEdited($"Removed the folder {folder.Name}. Its contents moved one level up.");
    }
    static void RemoveFolder(List<SceneFolderData> folders, SceneFolderData folder, IEnumerable<ObjectData> objects, Action<string?> cameras)
    {
        string? up = folder.ParentId == "" ? null : folder.ParentId;
        foreach (var inside in folders.Where(f => f.ParentId == folder.Id)) inside.ParentId = folder.ParentId;
        foreach (var item in objects.Where(o => o.FolderId == folder.Id)) item.FolderId = up;
        cameras(up); folders.Remove(folder);
    }
    void ToggleFolderHidden(SceneFolderData folder)
    {
        if (OperationRunning()) return;
        PushUndo(); folder.Hidden = !folder.Hidden; FoldersEdited(folder.Name + (folder.Hidden ? " hidden with everything in it." : " shown."));
    }
    void ToggleFolderLocked(SceneFolderData folder)
    {
        if (OperationRunning()) return;
        PushUndo(); folder.Locked = !folder.Locked; FoldersEdited(folder.Name + (folder.Locked ? " locked with everything in it." : " unlocked."));
    }
    void SelectFolder(string id)
    {
        if (FolderById(id) == null) return;
        _outlinerMarked.Clear(); _multiSelectedIds.Clear(); Select(null);
        _selectedFolderId = id; SyncOutlinerSelection(force: true);
    }
    void SelectFolderContents(string id)
    {
        var entries = FolderEntries(id); var cameras = FolderCameras(id);
        if (entries.Count > 0) SelectEntries(entries, $"Selected {entries.Count} objects of {FolderById(id)?.Name}.");
        else if (cameras.Count > 0) { _outlinerMarked.Clear(); foreach (var camera in cameras) _outlinerMarked.Add("cam:" + camera.Id); SelectCamera(cameras[0]); Status($"Selected {cameras.Count} cameras of {FolderById(id)?.Name}."); }
        else Status("The folder is empty.");
    }
    void FrameFolder(string id)
    {
        var entries = FolderEntries(id); if (entries.Count == 0) { Status("There are no objects in the folder to frame."); return; }
        SelectEntries(entries); FrameSelected(); SelectFolder(id);
    }
    void SoloFolder(string id)
    {
        SelectEntries(FolderEntries(id)); ToggleIsolateSelected(); SelectFolder(id);
    }

    /// <summary>Sorts what is in no folder yet into folders by how the names begin. The names stay as they are.</summary>
    /// <returns>How many things got a folder.</returns>
    int SortIntoFoldersByName(string? onlySection = null)
    {
        if (OperationRunning()) return 0;
        var loose = _entries.Where(e => FolderOf(e) == null && !(e.Data.Parent?.TargetId is { Length: > 0 } parent && _entries.Any(p => p.Data.Id == parent))).Select(e => (Key: "obj:" + e.Data.Id, e.Data.Name, Section: SectionOf(e)))
            .Concat(_cameras.Where(c => FolderById(c.FolderId) == null).Select(c => (Key: "cam:" + c.Id, c.Name, Section: SceneFolders.Cameras))).Where(i => onlySection == null || i.Section == onlySection).ToList();
        var plan = loose.GroupBy(i => i.Section).SelectMany(g => SceneFolders.SortByName(g.Select(i => (i.Key, i.Name))).Select(p => (Section: g.Key, Key: p.Id, p.Path))).ToList();
        if (plan.Count == 0) { Status("No three names begin alike, so there is nothing to sort. Make folders with + Add > Folder."); return 0; }
        PushUndo(); int before = _folders.Count; var made = new List<SceneFolderData>();
        foreach (var (section, key, path) in plan.OrderBy(p => string.Join("\u0001", p.Path), SceneFolders.NaturalOrder))
        {
            string parent = "";
            foreach (string name in path)
            {
                var folder = _folders.FirstOrDefault(f => f.ParentId == parent && f.Section == section && f.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (folder == null) { _folders.Add(folder = new() { Name = name, ParentId = parent, Section = section }); made.Add(folder); _outlinerCollapsedIds.Add("fold:" + folder.Id); }
                parent = folder.Id;
            }
            PlaceInFolder(new[] { key }, parent, section);
        }
        FoldersEdited($"Sorted {plan.Count} items into {_folders.Count - before} new folders by their names. Ctrl+Z puts them back.");
        return plan.Count;
    }

    // ---- Agents ----

    static void StageFolder(ProjectData doc, string kind, string id, System.Text.Json.Nodes.JsonObject op)
    {
        AiId(id);
        var folder = doc.Folders.FirstOrDefault(f => f.Id == id);
        if (kind == "remove_folder")
        {
            if (folder == null) throw new ArgumentException("Unknown folder: " + id);
            RemoveFolder(doc.Folders, folder, doc.Objects, up => { foreach (var camera in doc.Cameras.Where(c => c.FolderId == id)) camera.FolderId = up; }); return;
        }
        if (folder == null)
        {
            if (doc.Objects.Any(o => o.Id == id) || doc.Cameras.Any(c => c.Id == id)) throw new ArgumentException($"{id} is an object or a camera. Choose another ID for the folder.");
            doc.Folders.Add(folder = new() { Id = id, Name = id });
        }
        if (op["name"]?.GetValue<string>() is { } name) folder.Name = name;
        if (op["parentId"]?.GetValue<string>() is { } parent)
        {
            if (parent != "" && doc.Folders.All(f => f.Id != parent)) throw new ArgumentException("Unknown folder: " + parent);
            if (parent != "" && SceneFolders.Inside(doc.Folders, parent, id)) throw new ArgumentException("A folder cannot be put into itself.");
            folder.ParentId = parent;
        }
        if (op["section"]?.GetValue<string>() is { } section)
            folder.Section = SceneFolders.Sections.Any(s => s.Id == section) ? section : throw new ArgumentException("Unknown section: " + section + ". Use " + string.Join(", ", SceneFolders.Sections.Select(s => s.Id)) + ".");
        folder.Hidden = op["hidden"]?.GetValue<bool>() ?? folder.Hidden; folder.Locked = op["locked"]?.GetValue<bool>() ?? folder.Locked;
        foreach (var node in op["itemIds"]?.AsArray() ?? new())
        {
            string item = node!.GetValue<string>();
            if (doc.Objects.FirstOrDefault(o => o.Id == item) is { } data) data.FolderId = id;
            else if (doc.Cameras.FirstOrDefault(c => c.Id == item) is { } camera) camera.FolderId = id;
            else throw new ArgumentException("Unknown object or camera: " + item);
        }
    }
    static string? FolderFromArgs(ProjectData doc, System.Text.Json.Nodes.JsonObject op)
    {
        string id = op["folderId"]?.GetValue<string>() ?? "";
        return id == "" ? null : doc.Folders.Any(f => f.Id == id) ? id : throw new ArgumentException("Unknown folder: " + id);
    }
}
