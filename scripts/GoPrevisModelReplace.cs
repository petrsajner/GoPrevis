using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace GoPrevis;

/// <summary>
/// Replacing the geometry of an object, in every object that shares it or in one. The object keeps its ID, pivot, transform,
/// children, keys and settings; settings of model parts follow the parts, which are recognised by their geometry.
/// </summary>
public partial class GoPrevisApp
{
    // ---- Model files ----

    /// <summary>
    /// A copy named by its content. Overwriting the imported file later changes neither the scene nor Undo; the new version comes in
    /// when it is asked for.
    /// </summary>
    static string StoreModel(string path)
    {
        string full = AssetLocator.Locate(Path.GetFullPath(path)), extension = Path.GetExtension(full).ToLowerInvariant();
        string folder = ProjectSettings.GlobalizePath(DiagnosticRun ? "res://output/test-settings/models" : "user://models"), staged = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp.glb");
        try
        {
            Directory.CreateDirectory(folder);
            if (extension == ".gltf") { PackGltf(full, staged); full = staged; extension = ".glb"; }
            string stored = Path.Combine(folder, AssetRuntimeCache.ContentKey(full) + extension);
            if (AssetLocator.Paths.Equals(full, stored)) return stored;
            if (File.Exists(stored) && AssetRuntimeCache.ContentKey(stored) == Path.GetFileNameWithoutExtension(stored)) return stored;
            string copy = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
            try { File.Copy(full, copy); File.Move(copy, stored, true); } finally { TemporaryFiles.Remove(copy); }
            return stored;
        }
        // Without a copy the model still works from where it is.
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        { GD.PushWarning("The model stays linked to its file: " + error.Message); return Path.GetFullPath(path); }
        finally { TemporaryFiles.Remove(staged); }
    }
    static ModelSourceData ModelSourceOf(string path) => new() { Path = Path.GetFullPath(path), Sha256 = AssetRuntimeCache.ContentKey(path) };

    /// <summary>The file a model came from, also when the project moved together with it. Null when it is not there.</summary>
    string? FindModelSource(ModelSourceData? source)
    {
        if (source == null || source.Path == "") return null;
        if (File.Exists(source.Path)) return source.Path;
        if (_projectPath == "") return null;
        string beside = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_projectPath))!, Path.GetFileName(source.Path));
        return File.Exists(beside) ? beside : null;
    }
    static string ModelLabel(string? path, ModelSourceData? source) => source is { Path.Length: > 0 } ? Path.GetFileName(source.Path) : string.IsNullOrEmpty(path) ? "built-in model" : Path.GetFileName(path);

    // ---- Parts ----

    /// <summary>The model's own root node is named after the file or the import, so parts are compared without it.</summary>
    static string PartKey(ObjectData data, string path) => data.Kind == "imported" ? path.IndexOf('/') is >= 0 and var at ? path[(at + 1)..] : "" : path;
    static bool SamePart(ObjectData data, string first, string second) => first == second || PartKey(data, first) == PartKey(data, second);
    static Node3D? PartNode(Entry entry, string path) => entry.Node.GetNodeOrNull<Node3D>(path) ?? (entry.Data.Kind != "imported" || entry.Model == null ? null
        : PartKey(entry.Data, path) is { Length: > 0 } inner ? entry.Model.GetNodeOrNull<Node3D>(inner) : entry.Model as Node3D);

    static readonly Dictionary<string, List<ModelPart>> _modelParts = new(StringComparer.Ordinal);
    static List<ModelPart> PartsOfModel(string path)
    {
        string key = AssetRuntimeCache.ContentKey(path); if (_modelParts.TryGetValue(key, out var known)) return known;
        var model = AssetRuntimeCache.ReadModel(path);
        try { return _modelParts[key] = PartsUnder(model, model); } finally { model.Free(); }
    }
    static List<ModelPart> PartsUnder(Node root, Node meshes)
    {
        var parts = new List<ModelPart>();
        foreach (var mesh in Descendants(meshes).OfType<MeshInstance3D>().Where(m => m.Mesh != null && m.Mesh.GetSurfaceCount() > 0 && (m.Layers & 1u) != 0))
        {
            var place = Transform3D.Identity; for (Node? node = mesh; node != null && node != root; node = node.GetParent()) if (node is Node3D spatial) place = spatial.Transform * place;
            var center = place * mesh.GetAabb().GetCenter();
            parts.Add(new(mesh == root ? "" : root.GetPathTo(mesh).ToString(), ShapeOf(mesh.Mesh), mesh.Mesh.GetSurfaceCount(), new double[] { center.X, center.Y, center.Z }));
        }
        return parts;
    }
    /// <summary>The set of points of a mesh, to a tenth of a millimetre. Exporting it again may split or reorder vertices.</summary>
    static ulong ShapeOf(Mesh mesh)
    {
        var points = new HashSet<(long, long, long)>();
        foreach (var point in mesh.GetFaces()) points.Add(((long)Math.Round(point.X * 1e4), (long)Math.Round(point.Y * 1e4), (long)Math.Round(point.Z * 1e4)));
        ulong sum = (ulong)points.Count;
        foreach (var (x, y, z) in points)
        {
            ulong h = unchecked((ulong)x * 0x9E3779B97F4A7C15UL ^ (ulong)y * 0xC2B2AE3D27D4EB4FUL ^ (ulong)z * 0x165667B19E3779F9UL);
            unchecked { h ^= h >> 31; h *= 0xBF58476D1CE4E5B9UL; h ^= h >> 29; sum += h; }
        }
        return sum;
    }

    // ---- Where parts are used ----

    /// <summary>One setting that belongs to a part of a model.</summary>
    sealed record PartUse(string ObjectId, string Part, string What, Action<string> Move, Action Drop);

    static List<PartUse> PartUses(ProjectData doc, IReadOnlySet<string> objects)
    {
        var uses = new List<PartUse>(); string Name(string id) => doc.Objects.FirstOrDefault(o => o.Id == id)?.Name ?? id;
        foreach (var item in doc.Objects.Where(o => objects.Contains(o.Id)))
            foreach (var part in item.Appearance?.PartOverrides ?? new())
                uses.Add(new(item.Id, part.PartPath, (part.Hidden.HasValue && !HasPartMaterialChange(part) ? "visibility" : "material") + " of " + item.Name, to => part.PartPath = to, () => item.Appearance!.PartOverrides!.Remove(part)));
        foreach (var item in doc.Objects)
            foreach (var key in item.Attachments.Where(k => k.PartPath != "" && objects.Contains(k.TargetId)))
                uses.Add(new(key.TargetId, key.PartPath, FormattableString.Invariant($"hold of {item.Name} from {key.Time:0.###} s"), to => key.PartPath = to, () => key.PartPath = ""));
        foreach (var change in doc.StateChanges.Where(c => c.Part != "" && objects.Contains(c.TargetId)))
            uses.Add(new(change.TargetId, change.Part, "state " + StateLabel(doc, change) + " of " + Name(change.TargetId), to => change.Part = to, () => doc.StateChanges.Remove(change)));
        foreach (var check in doc.Checks)
            foreach (var point in check.Points.Where(p => p.Part != "" && objects.Contains(p.ObjectId)))
                uses.Add(new(point.ObjectId, point.Part, "check " + check.Name, to => point.Part = to, () => check.Points.Remove(point)));
        return uses;
    }
    static string StateLabel(ProjectData doc, StateChangeData change)
    {
        string state = doc.States.FirstOrDefault(s => s.Id == change.StateId)?.Name ?? "", camera = doc.Cameras.FirstOrDefault(c => c.Id == change.CameraId)?.Name ?? "";
        return state != "" && camera != "" ? state + " · " + camera : state + camera;
    }

    /// <summary>Bones and animations that the scene uses on an object, by name.</summary>
    static IEnumerable<(string Bone, string What)> BoneUses(ProjectData doc, ObjectData item)
    {
        foreach (var other in doc.Objects)
        {
            if (other.Parent is { } parent && parent.TargetId == item.Id && !string.IsNullOrEmpty(parent.BoneName)) yield return (parent.BoneName, "parent of " + other.Name);
            foreach (var key in other.Attachments.Where(k => k.TargetId == item.Id && k.BoneName != "")) yield return (key.BoneName, "hold of " + other.Name);
            if (other.Link is { } link)
            {
                if (link.StartTargetId == item.Id && link.StartBone != "") yield return (link.StartBone, "link " + other.Name);
                if (link.EndTargetId == item.Id && link.EndBone != "") yield return (link.EndBone, "link " + other.Name);
            }
        }
        foreach (var check in doc.Checks) foreach (var point in check.Points.Where(p => p.ObjectId == item.Id && p.Bone != "")) yield return (point.Bone, "check " + check.Name);
        foreach (string bone in item.PoseCorrections.Bones.Where(b => b.Value.Count > 0).Select(b => b.Key)) yield return (bone, "pose keys of " + item.Name);
        foreach (string bone in item.StaticPose?.BoneRotations.Keys ?? Enumerable.Empty<string>()) yield return (bone, "pose of " + item.Name);
    }

    // ---- The replacement ----

    sealed class ModelReplacement
    {
        public string From = "", To = "", File = "";
        public ModelSourceData Source = new();
        public readonly List<ObjectData> Objects = new();
        public readonly List<StateChangeData> Changes = new();
        public List<PartMatch> Parts = new();
        public List<ModelPart> Added = new(), Available = new();
        public List<(PartUse Use, PartMatch? Match)> Uses = new();
        public readonly List<string> Problems = new();
        public bool Unchanged;
        public List<string> Lost => Uses.Where(u => u.Match?.To == null).Select(u => u.Use.Part).Distinct().ToList();
    }

    /// <summary>Works out what replacing a model touches. Nothing changes yet.</summary>
    ModelReplacement PlanModelReplacement(ProjectData doc, string id, string? file, bool all, StateChangeData? onlyChange = null)
    {
        var item = doc.Objects.FirstOrDefault(o => o.Id == id) ?? throw new ArgumentException("Unknown object: " + id);
        if (IsSceneLightKind(item.Kind) || IsNullHelperKind(item.Kind) || item.Kind is "actor" or "link" || item.Link != null) throw new ArgumentException(item.Name + " has no model that could be replaced.");
        string? own = onlyChange?.ModelPath ?? item.ModelPath; var source = onlyChange?.ModelSource ?? item.ModelSource;
        file ??= FindModelSource(source) ?? throw new ArgumentException(source is { Path.Length: > 0 }
            ? "The file " + item.Name + " was imported from is not there: " + source.Path + ". Give the new file." : item.Name + " does not know the file it was imported from. Give the new file.");
        var plan = new ModelReplacement { File = file, From = ModelLabel(own, source), To = Path.GetFileName(file), Source = ModelSourceOf(file) };
        string stored = StoreModel(file); plan.Available = PartsOfModel(stored); if (plan.Available.Count == 0) throw new ArgumentException(plan.To + " has no visible geometry.");
        bool imported = item.Kind == "imported"; string content = imported && AssetLocator.Exists(own) ? AssetRuntimeCache.ContentKey(own!) : "";
        plan.Unchanged = content != "" && content == AssetRuntimeCache.ContentKey(stored);
        bool Shares(string? path) => path != null && (path == own || content != "" && AssetLocator.Exists(path) && AssetRuntimeCache.ContentKey(path) == content);
        if (onlyChange == null) plan.Objects.Add(item); else plan.Changes.Add(onlyChange);
        if (all && imported)
        {
            plan.Objects.AddRange(doc.Objects.Where(o => o != item && !o.OwnModel && !item.OwnModel && o.Kind == "imported" && Shares(o.ModelPath)));
            if (onlyChange != null && !item.OwnModel && Shares(item.ModelPath)) plan.Objects.Add(item);
            plan.Changes.AddRange(doc.StateChanges.Where(c => c != onlyChange && Shares(c.ModelPath)));
        }
        var before = imported ? content == "" ? new() : PartsOfModel(own!) : _entries.FirstOrDefault(e => e.Data.Id == id) is { } live ? PartsUnder(live.Node, live.Node) : new();
        plan.Parts = ModelPartMatcher.Match(before, plan.Available);
        var kept = plan.Parts.Where(p => p.To != null).Select(p => p.To!).ToHashSet(); plan.Added = plan.Available.Where(p => !kept.Contains(p)).ToList();
        foreach (var use in PartUses(doc, plan.Objects.Select(o => o.Id).ToHashSet(StringComparer.Ordinal)))
        {
            var owner = doc.Objects.First(o => o.Id == use.ObjectId); string key = PartKey(owner, use.Part);
            plan.Uses.Add((use, plan.Parts.FirstOrDefault(p => p.From.Path == key)));
        }
        var nodes = new HashSet<string>(StringComparer.Ordinal); var clips = new HashSet<string>(StringComparer.Ordinal); var model = AssetRuntimeCache.ReadModel(stored);
        try
        {
            foreach (var node in Descendants(model))
            {
                if (node is Skeleton3D skeleton) for (int i = 0; i < skeleton.GetBoneCount(); i++) nodes.Add(skeleton.GetBoneName(i));
                if (node is AnimationPlayer player) clips.UnionWith(player.GetAnimationList());
            }
        }
        finally { model.Free(); }
        foreach (var target in plan.Objects)
        {
            foreach (var group in BoneUses(doc, target).Where(b => !nodes.Contains(b.Bone)).GroupBy(b => b.Bone)) plan.Problems.Add($"no bone {group.Key} ({string.Join(", ", group.Select(b => b.What).Distinct())})");
            foreach (var clip in target.MotionClips.Where(c => c.MotionPath == target.ModelPath && !clips.Contains(c.SourceAnimation ?? c.Name))) plan.Problems.Add($"no animation {clip.SourceAnimation ?? clip.Name} (motion of {target.Name})");
        }
        return plan;
    }

    /// <summary>Writes a planned replacement into the document. Parts with settings must have a counterpart or be given up on purpose.</summary>
    void ApplyModelReplacement(ProjectData doc, ModelReplacement plan, IReadOnlyDictionary<string, string>? map = null, IReadOnlyCollection<string>? drop = null)
    {
        string? Mapped(PartUse use) { var owner = doc.Objects.First(o => o.Id == use.ObjectId); return map?.FirstOrDefault(m => m.Key == use.Part || m.Key == PartKey(owner, use.Part)).Value; }
        ModelPart Available(string path) => plan.Available.FirstOrDefault(p => p.Path == path || p.Path == PartKey(new ObjectData { Kind = "imported" }, path))
            ?? throw new ArgumentException($"{plan.To} has no part {path}. Its parts: {PartList(plan.Available.Select(p => p.Path))}.");
        var moves = new List<(PartUse Use, string To)>(); var gone = new List<PartUse>(); var open = new List<PartUse>();
        foreach (var (use, match) in plan.Uses)
        {
            var owner = doc.Objects.First(o => o.Id == use.ObjectId);
            if (Mapped(use) is { Length: > 0 } chosen) moves.Add((use, "Model/" + Available(chosen).Path));
            else if (drop?.Any(d => d == use.Part || d == PartKey(owner, use.Part)) == true) gone.Add(use);
            else if (match?.To is { } to) moves.Add((use, "Model/" + to.Path));
            else open.Add(use);
        }
        if (open.Count > 0) throw new ArgumentException($"{plan.To} has no counterpart for parts with settings: " + string.Join("; ", open.GroupBy(u => u.Part).Select(g => $"{g.Key} ({string.Join(", ", g.Select(u => u.What).Distinct())})"))
            + $". Nothing was changed. Say which new part takes over, or give the settings up. New parts without a counterpart: {(plan.Added.Count == 0 ? "none" : PartList(plan.Added.Select(p => p.Path)))}.");
        if (plan.Problems.Count > 0) throw new ArgumentException($"{plan.To} cannot take over: {string.Join("; ", plan.Problems)}. Nothing was changed.");
        foreach (var (use, to) in moves) use.Move(to.TrimEnd('/')); foreach (var use in gone) use.Drop();
        string stored = StoreModel(plan.File);
        foreach (var item in plan.Objects)
        {
            foreach (var clip in item.MotionClips) if (clip.MotionPath == item.ModelPath) clip.MotionPath = stored;
            if (item.ModelGrounded && item.ModelOffsetY == null && _entries.FirstOrDefault(e => e.Data.Id == item.Id) is { ModelProblem: null, Data.Kind: "imported" } live) item.ModelOffsetY = live.ModelOffsetY;
            if (item.LibraryModelId == null && item.ModelSource == null && item.ActorFamily == "fox") item.ModelUnitScale = MotionCatalog.FoxModelScale;
            item.Kind = "imported"; item.ModelPath = stored; item.ModelSource = plan.Source.Copy(); item.LibraryModelId = null; item.Shape = null;
        }
        foreach (var change in plan.Changes) { change.ModelPath = stored; change.ModelSource = plan.Source.Copy(); }
    }
    static string PartList(IEnumerable<string> parts) { var all = parts.ToList(); return string.Join(", ", all.Take(30)) + (all.Count > 30 ? $" and {all.Count - 30} more (inspect_object lists them)" : ""); }

    static JsonObject DescribeReplacement(ProjectData doc, ModelReplacement plan)
    {
        JsonArray List(IEnumerable<object> rows) => JsonSerializer.SerializeToNode(rows.ToArray(), AiDirectorClient.Json)!.AsArray();
        return new JsonObject
        {
            ["from"] = plan.From, ["to"] = plan.To, ["sha256"] = plan.Source.Sha256, ["sameContent"] = plan.Unchanged,
            ["objects"] = List(plan.Objects.Select(o => new { id = o.Id, name = o.Name })), ["states"] = List(plan.Changes.Select(c => new { changeId = c.Id, targetId = c.TargetId, where = StateLabel(doc, c) })),
            ["parts"] = new JsonObject
            {
                ["same"] = plan.Parts.Count(p => p.How == "same"), ["moved"] = List(plan.Parts.Where(p => p.How == "moved").Select(p => new { from = p.From.Path, to = p.To!.Path })),
                ["changed"] = List(plan.Parts.Where(p => p.How == "changed").Select(p => p.To!.Path)), ["missing"] = List(plan.Parts.Where(p => p.To == null).Select(p => p.From.Path)), ["added"] = List(plan.Added.Select(p => p.Path))
            },
            ["uses"] = List(plan.Uses.Select(u => new { objectId = u.Use.ObjectId, what = u.Use.What, part = PartKey(new ObjectData { Kind = "imported" }, u.Use.Part), how = u.Match?.How ?? "missing" }))
        };
    }

    JsonObject StageModelReplacement(ProjectData doc, string id, JsonObject op)
    {
        string? file = op["file"]?.GetValue<string>() is { Length: > 0 } given ? FindMcpModel(given) : null; string scope = op["scope"]?.GetValue<string>() ?? "all";
        if (scope is not ("all" or "this")) throw new ArgumentException("scope is all (every object with this model) or this (only this object).");
        StateChangeData? change = op["stateChangeId"]?.GetValue<string>() is { Length: > 0 } changeId ? doc.StateChanges.FirstOrDefault(c => c.Id == changeId && c.TargetId == id && !string.IsNullOrEmpty(c.ModelPath)) ?? throw new ArgumentException("This object has no other model in the state change " + changeId + ".") : null;
        var geometry = op["geometry"]?.Deserialize<AiMeshGeometry>(AiDirectorClient.Json);
        if (geometry != null && file != null) throw new ArgumentException("Give either a file or geometry.");
        if (geometry != null) file = AgentBuildMesh(id, "", geometry).ModelPath;
        var plan = PlanModelReplacement(doc, id, file, scope == "all", change); var result = DescribeReplacement(doc, plan); result["op"] = "replace_model"; result["id"] = id;
        if (geometry != null && MeshChecks.Problems(geometry) is { Count: > 0 } problems) result["warnings"] = new JsonArray(problems.Select(p => (JsonNode?)p).ToArray());
        var map = op["partMap"]?.AsObject().ToDictionary(p => p.Key, p => p.Value?.GetValue<string>() ?? "", StringComparer.Ordinal);
        ApplyModelReplacement(doc, plan, map, op["drop"]?.Deserialize<string[]>());
        // Written geometry has no file of its own that could be read again.
        if (geometry != null) { foreach (var item in plan.Objects) item.ModelSource = null; foreach (var held in plan.Changes) held.ModelSource = null; }
        MarkBuilt(doc, id, op);
        if (op["alsoIds"]?.Deserialize<string[]>() is { Length: > 0 } others)
        {
            if (change != null) throw new ArgumentException("alsoIds are objects; a state change is replaced on its own.");
            foreach (string other in others.Where(o => o != id))
            {
                var more = PlanModelReplacement(doc, other, plan.File, false); ApplyModelReplacement(doc, more, map, op["drop"]?.Deserialize<string[]>());
                if (geometry != null) foreach (var item in more.Objects) item.ModelSource = null;
                MarkBuilt(doc, other, op, true);
            }
            result["alsoReplaced"] = others.Length;
        }
        return result;
    }

    // ---- By hand ----

    ConfirmationDialog? _replaceDialog; VBoxContainer? _replaceRows; CheckButton? _replaceAll; Label? _replaceNote;
    readonly List<(string Part, OptionButton Choice)> _replaceChoices = new();
    string _replaceId = "", _replaceFile = "";

    void ReplaceSelectedModel(bool reload)
    {
        if (OperationRunning() || _selected is not { } entry) return;
        if (reload && FindModelSource(entry.Data.ModelSource) is { } source) { ShowModelReplacement(entry.Data.Id, source); return; }
        string id = entry.Data.Id;
        ChooseFile("Replace the model of " + entry.Data.Name, FileDialog.FileModeEnum.OpenFile, new[] { "*.glb,*.gltf,*.fbx ; 3D models" }, path => ShowModelReplacement(id, path), purpose: "model");
    }

    void ShowModelReplacement(string id, string file)
    {
        if (_replaceDialog == null)
        {
            _replaceDialog = new ConfirmationDialog { Title = "Replace model", Exclusive = true, OkButtonText = "Replace", DialogHideOnOk = false, MinSize = new Vector2I(560, 0) }; AddChild(_replaceDialog);
            var box = new VBoxContainer(); box.AddThemeConstantOverride("separation", 8); _replaceDialog.AddChild(box);
            _replaceNote = Text("", 12, true); _replaceNote.AutowrapMode = TextServer.AutowrapMode.WordSmart; _replaceNote.CustomMinimumSize = new Vector2(540, 0); box.AddChild(_replaceNote);
            _replaceAll = new CheckButton(); _replaceAll.Toggled += _ => { if (!_refreshing) RefreshModelReplacement(); }; box.AddChild(_replaceAll);
            _replaceRows = new VBoxContainer(); _replaceRows.AddThemeConstantOverride("separation", 4); box.AddChild(_replaceRows);
            _replaceDialog.Confirmed += ConfirmModelReplacement;
        }
        (_replaceId, _replaceFile) = (id, file); _refreshing = true; _replaceAll!.ButtonPressed = true; _refreshing = false;
        RefreshModelReplacement(); _replaceDialog.ResetSize(); _replaceDialog.PopupCentered();
    }

    void RefreshModelReplacement()
    {
        var doc = Snapshot(); var plan = PlanModelReplacement(doc, _replaceId, _replaceFile, true); int shared = plan.Objects.Count + plan.Changes.Count;
        _replaceAll!.Text = $"In all {shared} places that use this model"; _replaceAll.Visible = shared > 1; if (!_replaceAll.ButtonPressed) plan = PlanModelReplacement(doc, _replaceId, _replaceFile, false);
        string Names(IEnumerable<string> all) { var list = all.ToList(); return string.Join(", ", list.Take(8)) + (list.Count > 8 ? $" and {list.Count - 8} more" : ""); }
        var lines = new List<string> { plan.From + "  →  " + plan.To + (plan.Unchanged ? "\nThe file has the same content as the model in the scene." : ""), "Objects: " + Names(plan.Objects.Select(o => o.Name)) };
        if (plan.Changes.Count > 0) lines.Add("States: " + Names(plan.Changes.Select(c => ChangeTargetName(c) + " in " + StateLabel(doc, c))));
        var moved = plan.Parts.Where(p => p.How == "moved").ToList(); var changed = plan.Parts.Where(p => p.How == "changed").ToList();
        if (moved.Count > 0) lines.Add("Renamed or moved parts: " + Names(moved.Select(p => p.From.Leaf + " → " + p.To!.Leaf)));
        if (changed.Count > 0) lines.Add("Parts with new geometry: " + Names(changed.Select(p => p.To!.Leaf)));
        if (plan.Uses.Count > 0) lines.Add("Settings that move over: " + Names(plan.Uses.Where(u => u.Match?.To != null).Select(u => u.Use.What + " (" + u.Match!.To!.Leaf + ")").Distinct()));
        if (plan.Problems.Count > 0) lines.Add("The new model cannot take over: " + string.Join("; ", plan.Problems));
        if (DescribeFollowers(plan.Objects.Select(o => o.Id).ToHashSet(StringComparer.Ordinal)) is { Length: > 0 } followers) lines.Add(followers + "\nReplacing the model disconnects that. What followed stays where it is.");
        if (plan.Lost.Count > 0) lines.Add("These parts have settings, but the new model has no counterpart for them. Choose one for each:");
        _replaceNote!.Text = string.Join("\n", lines); _replaceChoices.Clear();
        foreach (var child in _replaceRows!.GetChildren()) { _replaceRows.RemoveChild(child); child.QueueFree(); }
        foreach (string part in plan.Lost)
        {
            var choice = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill, ClipText = true }; choice.AddItem("Choose…"); choice.AddItem("Give the settings up");
            foreach (var to in plan.Available) { choice.AddItem(to.Path); choice.SetItemMetadata(choice.ItemCount - 1, to.Path); }
            var label = Text(part.Split('/')[^1] + " · " + string.Join(", ", plan.Uses.Where(u => u.Use.Part == part).Select(u => u.Use.What).Distinct()), 11, true); label.ClipText = true; label.SizeFlagsHorizontal = SizeFlags.ExpandFill; label.TooltipText = part;
            _replaceRows.AddChild(Row(label, choice)); _replaceChoices.Add((part, choice));
        }
    }

    void ConfirmModelReplacement()
    {
        if (_replaceChoices.FirstOrDefault(c => c.Choice.Selected <= 0) is { Part: { } open }) { Status("Choose what takes over the settings of " + open.Split('/')[^1] + "."); return; }
        try
        {
            ReplaceModel(_replaceId, _replaceFile, _replaceAll!.ButtonPressed, _replaceChoices.Where(c => c.Choice.Selected > 1).ToDictionary(c => c.Part, c => c.Choice.GetItemMetadata(c.Choice.Selected).AsString()),
                _replaceChoices.Where(c => c.Choice.Selected == 1).Select(c => c.Part).ToList());
            _replaceDialog!.Hide();
        }
        catch (Exception error) { Error(error.Message); }
    }

    void ReplaceModel(string id, string file, bool all, IReadOnlyDictionary<string, string>? map = null, IReadOnlyCollection<string>? drop = null)
    {
        var doc = Snapshot(); var plan = PlanModelReplacement(doc, id, file, all); ApplyModelReplacement(doc, plan, map, drop); SettleFollows(doc, new(), FollowedNow());
        ReplaceDocument(doc); int count = plan.Objects.Count + plan.Changes.Count; Status($"{plan.From} replaced by {plan.To} in {count} {(count == 1 ? "place" : "places")}.");
    }

    /// <summary>Shows a changed copy of the document. One Undo step; what did not change stays loaded.</summary>
    void ReplaceDocument(ProjectData document)
    {
        var before = Snapshot(); string? objectId = _selected?.Data.Id, cameraId = _selectedCamera?.Id; var multiIds = _multiSelectedIds.ToList(); double time = _time;
        StopHistoryPlayback(); StopPoseEditing();
        try { Restore(document, "", true); } catch { Restore(before, "", true); SetTime(time); RestoreInteractionSelection(objectId, cameraId, multiIds); throw; }
        PushUndoSnapshot(before); SetTime(time); RestoreInteractionSelection(objectId, cameraId, multiIds); RefreshProjectDirtyState();
    }
}
