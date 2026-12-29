using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace GoPrevis;

/// <summary>A project opens without the files it cannot find. This part shows what is missing and puts found files back.</summary>
public partial class GoPrevisApp
{
    /// <param name="Names">File names under which the source may be stored elsewhere, the most likely first.</param>
    sealed record MissingFile(string Path, string[] Filters, List<string> UsedBy, List<string> Names, string? Problem);

    static readonly string[] ModelFilters = { "*.glb,*.gltf,*.fbx ; 3D models" }, MotionFilters = { "*.bvh ; BVH motion capture" },
        MediaFilters = { "*.png,*.jpg,*.jpeg,*.webp,*.bmp,*.mp4,*.mov,*.mkv,*.webm,*.avi,*.m4v,*.ogv ; Images and videos" };
    readonly HashSet<string> _unreadableImages = new(AssetLocator.Paths);
    AcceptDialog? _missingDialog;
    ItemList? _missingList;
    Label? _missingNote;
    Button? _missingChoose, _missingSearch, _missingRetry;
    bool _saveWhenIdle, _missingSearching;

    bool OperationRunning()
    {
        if (!IsBusy) return false;
        Status(_exportBusy ? "Not available while GoPrevis is exporting. Wait for the export or cancel it."
            : _aiBusy ? "Not available while AI Director is working. Wait for it or cancel it."
            : "Not available while a connected agent is rendering a preview. Try again in a moment.");
        return true;
    }

    // ---- Loading without the file ----

    Entry ImportModelOrStandIn(ObjectData data)
    {
        try
        {
            // A library model can always be taken from the library again.
            if (!string.IsNullOrEmpty(data.ModelPath) && !AssetLocator.Exists(data.ModelPath) &&
                data.LibraryModelId is { Length: > 0 } id && ContentCatalog.Find(id) is { SourcePath.Length: > 0 } model)
                AssetLocator.Remember(data.ModelPath, ContentCatalog.MaterializeSource(model));
            return ImportModelData(data);
        }
        catch (Exception ex)
        {
            GD.PushWarning($"{data.Name}: {ex.Message}");
            return AddModelStandIn(data, ex.Message);
        }
    }

    /// <summary>A box in the place of the model. It is an editor helper, so it never appears in exported frames.</summary>
    Entry AddModelStandIn(ObjectData data, string problem)
    {
        var root = new Node3D(); root.SetMeta("entry_id", data.Id); _world.AddChild(root);
        var entry = new Entry { Data = data, Node = root, Animation = data.ModelAnimation ?? "", ModelProblem = problem, Model = ModelStandIn(root, data.ModelPath) };
        _entries.Add(entry);
        return entry;
    }

    static Node3D ModelStandIn(Node3D root, string? path)
    {
        var size = Vector3.One; var center = new Vector3(0, .5f, 0); var model = new Node3D { Name = "MissingFile" }; root.AddChild(model);
        model.AddChild(new MeshInstance3D
        {
            Name = "MissingModel", Position = center, Mesh = new BoxMesh { Size = size }, Layers = StudioCameraRig.EditorLayer,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(1, .35f, .3f, .35f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha, CullMode = BaseMaterial3D.CullModeEnum.Disabled
            }
        });
        model.AddChild(new Label3D
        {
            Name = "MissingLabel", Position = center, Layers = StudioCameraRig.EditorLayer, FontSize = 32, OutlineSize = 6, PixelSize = .00045f,
            FixedSize = true, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true, Modulate = new Color("ffb4a8"),
            Text = "Missing model\n" + Path.GetFileName(path)
        });
        var picker = new StaticBody3D { Name = "PickBody", CollisionLayer = 1, CollisionMask = 0 }; picker.SetMeta("scene_root", root);
        picker.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size }, Position = center }); model.AddChild(picker);
        return model;
    }

    void RebuildTrackOrStandStill(Entry entry)
    {
        try { RebuildTrack(entry); return; }
        catch (Exception ex) { GD.PushWarning($"{entry.Data.Name}: {ex.Message}"); }
        // Damaged clips stay in the project; the actor plays the others until their file is replaced.
        var actor = (RiggedActor)entry.Node;
        foreach (var clip in PlayableClips(entry, entry.Data.MotionClips))
        {
            try { actor.SetMotionClips(new[] { clip }); }
            catch (Exception ex) { if (!string.IsNullOrWhiteSpace(clip.MotionPath)) entry.MotionProblems[Path.GetFullPath(clip.MotionPath)] = ex.Message; else throw; }
        }
        RebuildTrack(entry);
    }

    bool LegacyMotionLoads(Entry entry)
    {
        if (!AssetLocator.Exists(entry.Data.MotionPath)) return false;
        try { BvhMotion.FromFile(entry.Data.MotionPath!); return true; }
        catch (Exception ex) { entry.MotionProblems[Path.GetFullPath(entry.Data.MotionPath!)] = ex.Message; return false; }
    }

    // ---- What is missing ----

    List<MissingFile> MissingFiles()
    {
        var found = new Dictionary<string, MissingFile>(AssetLocator.Paths);
        void Add(string? path, string[] filters, string usedBy, string? problem, params string[] names)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            string full = Path.GetFullPath(path);
            if (problem == null && AssetLocator.Exists(full)) return;
            if (!found.TryGetValue(full, out var item))
                found[full] = item = new(full, filters, new(), new() { Path.GetFileName(full) }, AssetLocator.Exists(full) ? problem : null);
            if (!item.UsedBy.Contains(usedBy)) item.UsedBy.Add(usedBy);
            foreach (string name in names) if (!item.Names.Contains(name, StringComparer.OrdinalIgnoreCase)) item.Names.Add(name);
        }
        foreach (var entry in _entries)
        {
            var data = entry.Data;
            string? Broken(string? path) => string.IsNullOrWhiteSpace(path) ? null : entry.MotionProblems.GetValueOrDefault(Path.GetFullPath(path));
            // Bundled files are named after object IDs; an imported object keeps the name of its original file.
            Add(data.ModelPath, ModelFilters, data.Name, entry.ModelProblem, data.Name + ".glb", data.Name + ".gltf", data.Name + ".fbx");
            foreach (var clip in data.MotionClips)
                if (clip.MotionPath != data.ModelPath && !(entry.Node is RiggedActor actor && !string.IsNullOrWhiteSpace(clip.MotionPath) && actor.HasMotionSource(clip.MotionPath)))
                    Add(clip.MotionPath, MotionFilters, data.Name, Broken(clip.MotionPath), clip.Name + ".bvh");
            if (data.MotionClips.Count == 0) Add(data.MotionPath, MotionFilters, data.Name, Broken(data.MotionPath), data.MotionName + ".bvh");
            foreach (var part in data.Appearance?.PartOverrides ?? new())
                Add(part.AlbedoTexturePath, MediaFilters, data.Name, part.AlbedoTexturePath is { } image && _unreadableImages.Contains(image) ? "The image could not be decoded." : null);
        }
        foreach (var sound in _sounds) Add(sound.Path, SoundFilters, sound.Name + " sound", FileOf(sound) is { Loading.IsCompleted: true, Problem: { } trouble } ? trouble : null, sound.Name + Path.GetExtension(sound.Path));
        foreach (var camera in _cameras) Add(camera.Reference.Path, MediaFilters, camera.Name + " background", null);
        foreach (var change in _stateChanges)
            Add(change.ModelPath, ModelFilters, ChangeTargetName(change) + " · " + ChangeScopeName(change), null, change.ModelSource == null ? "" : Path.GetFileName(change.ModelSource.Path));
        return found.Values.ToList();
    }

    static string MissingFilesNote(IReadOnlyCollection<string> missing) => missing.Count == 0 ? ""
        : $" · {missing.Count} missing {(missing.Count == 1 ? "file was" : "files were")} not included: {string.Join(", ", missing.Take(3).Select(Path.GetFileName))}{(missing.Count > 3 ? "…" : "")}. File › Missing files… finds {(missing.Count == 1 ? "it" : "them")}.";

    void ReportMissingFiles()
    {
        if (MissingFiles() is not { Count: > 0 } missing) { _missingDialog?.Hide(); return; }
        ShowMissingFiles();
        Status($"Opened {ProjectDisplayName} without {missing.Count} missing {(missing.Count == 1 ? "file" : "files")}.");
    }

    // ---- Finding the files ----

    void ShowMissingFiles()
    {
        if (_missingDialog == null) BuildMissingFilesDialog();
        RefreshMissingFiles();
        if (!_missingDialog!.Visible) _missingDialog.PopupCentered(new Vector2I(640, 380));
    }

    void BuildMissingFilesDialog()
    {
        _missingDialog = new AcceptDialog { Title = "Missing files", Exclusive = false, WrapControls = false, OkButtonText = "Close" };
        AddChild(_missingDialog);
        var box = new VBoxContainer(); box.AddThemeConstantOverride("separation", 8); _missingDialog.AddChild(box);
        _missingNote = Text("", 12, true); _missingNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        // Without a width the wrapped text measures one word per line and pushes the buttons out of the dialog.
        _missingNote.CustomMinimumSize = new Vector2(600, 0); box.AddChild(_missingNote);
        _missingList = new ItemList { SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill }; box.AddChild(_missingList);
        _missingChoose = Button("Choose file…", ChooseMissingFile); _missingSearch = Button("Search folder…", ChooseMissingFolder);
        _missingRetry = Button("Check again", () => RelinkFiles(new Dictionary<string, string>()));
        _missingRetry.TooltipText = "Load the files that are back in their original place.";
        box.AddChild(Row(_missingChoose, _missingSearch, _missingRetry));
        _missingList.ItemActivated += _ => ChooseMissingFile();
    }

    void RefreshMissingFiles()
    {
        if (_missingList == null) return;
        var missing = MissingFiles();
        int selected = _missingList.GetSelectedItems().FirstOrDefault();
        _missingList.Clear();
        foreach (var file in missing)
        {
            int row = _missingList.AddItem($"{string.Join(", ", file.UsedBy)}  ·  {(file.Filters == ModelFilters ? "model" : file.Filters == MotionFilters ? "motion" : "image or video")}  ·  {file.Problem ?? Path.GetFileName(file.Path)}");
            _missingList.SetItemMetadata(row, file.Path); _missingList.SetItemTooltip(row, file.Path);
        }
        if (missing.Count > 0) _missingList.Select(Math.Clamp(selected, 0, missing.Count - 1));
        _missingNote!.Text = _missingSearching ? "Searching the folder…" : missing.Count == 0 ? "Every file of this project is in place."
            : "These files could not be loaded. The project works without them: objects are shown as red boxes and nothing is lost when you save.";
        _missingChoose!.Disabled = _missingSearch!.Disabled = _missingRetry!.Disabled = _missingSearching || missing.Count == 0;
    }

    void ChooseMissingFile()
    {
        if (_missingList!.GetSelectedItems() is not { Length: > 0 } rows) return;
        string path = _missingList.GetItemMetadata(rows[0]).AsString();
        if (MissingFiles().FirstOrDefault(file => AssetLocator.Paths.Equals(file.Path, path)) is not { } missing) { RefreshMissingFiles(); return; }
        _missingDialog!.Hide();
        ChooseFile("Find " + Path.GetFileName(path), FileDialog.FileModeEnum.OpenFile, missing.Filters, chosen =>
        {
            // The other files usually lie next to the one the user found.
            var found = MatchMissingFiles(MissingFiles(), Directory.EnumerateFiles(Path.GetDirectoryName(Path.GetFullPath(chosen))!));
            found[path] = Path.GetFullPath(chosen);
            RelinkFiles(found);
            if (MissingFiles().Count > 0) ShowMissingFiles();
        }, ShowMissingFiles, purpose: "missing");
    }

    void ChooseMissingFolder()
    {
        _missingDialog!.Hide();
        ChooseFile("Search a folder for the missing files", FileDialog.FileModeEnum.OpenDir, Array.Empty<string>(),
            folder => RunSafeAsync(() => SearchMissingFilesAsync(folder), "Missing files"), ShowMissingFiles, purpose: "missing");
    }

    async Task SearchMissingFilesAsync(string folder)
    {
        var missing = MissingFiles(); _missingSearching = true; ShowMissingFiles();
        Dictionary<string, string> found;
        try
        {
            found = await Task.Run(() => MatchMissingFiles(missing, Directory.EnumerateFiles(folder, "*",
                new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })));
        }
        finally { _missingSearching = false; RefreshMissingFiles(); }
        // The user may have opened another project meanwhile; RelinkFiles changes only references that still exist.
        if (found.Count > 0) RelinkFiles(found);
        else Status("No missing file was found in " + folder + ".");
    }

    /// <summary>Pairs missing files with candidates by name. Among equal names the one whose folders match best wins.</summary>
    static Dictionary<string, string> MatchMissingFiles(List<MissingFile> missing, IEnumerable<string> candidates)
    {
        var best = new Dictionary<string, (string File, int Rank)>(AssetLocator.Paths);
        var wanted = missing.SelectMany(file => file.Names.Select((name, order) => (name, order, file.Path)))
            .ToLookup(item => item.name, StringComparer.OrdinalIgnoreCase);
        foreach (string candidate in candidates)
            foreach (var (_, order, path) in wanted[Path.GetFileName(candidate)])
            {
                string full = Path.GetFullPath(candidate);
                var a = full.Split(Path.DirectorySeparatorChar).Reverse(); var b = path.Split(Path.DirectorySeparatorChar).Reverse();
                int rank = a.Zip(b).TakeWhile(pair => AssetLocator.Paths.Equals(pair.First, pair.Second)).Count() * 100 - order;
                if (!best.TryGetValue(path, out var known) || rank > known.Rank) best[path] = (full, rank);
            }
        return best.ToDictionary(item => item.Key, item => item.Value.File, AssetLocator.Paths);
    }

    /// <summary>Points the project at the found files and loads them. One Undo step.</summary>
    void RelinkFiles(IReadOnlyDictionary<string, string> found)
    {
        if (OperationRunning()) return;
        string Map(string path) => !string.IsNullOrWhiteSpace(path) && found.TryGetValue(Path.GetFullPath(path), out var file) ? file : path;
        int beforeCount = MissingFiles().Count;
        var before = Snapshot(); var document = Snapshot();
        foreach (var item in document.Objects)
        {
            if (item.ModelPath != null) item.ModelPath = Map(item.ModelPath);
            if (item.MotionPath != null) item.MotionPath = Map(item.MotionPath);
            foreach (var clip in item.MotionClips) clip.MotionPath = Map(clip.MotionPath);
            foreach (var part in item.Appearance?.PartOverrides ?? new()) if (part.AlbedoTexturePath != null) part.AlbedoTexturePath = Map(part.AlbedoTexturePath);
        }
        foreach (var sound in document.Sounds) sound.Path = Map(sound.Path);
        foreach (var camera in document.Cameras) camera.Reference.Path = Map(camera.Reference.Path);
        foreach (var change in document.StateChanges) if (change.ModelPath != null) change.ModelPath = Map(change.ModelPath);
        string? objectId = _selected?.Data.Id, cameraId = _selectedCamera?.Id; var multiIds = _multiSelectedIds.ToList(); double time = _time;
        StopHistoryPlayback(); StopPoseEditing(); _referenceLoadedPath = "";
        try { Restore(document, "", true); }
        catch { Restore(before, "", true); throw; }
        if (found.Count > 0) PushUndoSnapshot(before);
        SetTime(time); RestoreInteractionSelection(objectId, cameraId, multiIds);
        RefreshProjectDirtyState(); RefreshMissingFiles();
        int left = MissingFiles().Count;
        Status(left == 0 ? "All files of the project are loaded." : $"{beforeCount - left} of {beforeCount} missing files loaded. {left} still missing.");
        if (left == 0) _missingDialog?.Hide();
    }
}
