using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace GoPrevis;

/// <summary>
/// States of one shared scene and exceptions for single cameras. They are applied over keys and shared settings while the scene is
/// evaluated, so the shared scene and its animation never change when another state is shown.
/// </summary>
public partial class GoPrevisApp
{
    List<SceneStateData> _states = new();
    List<StateChangeData> _stateChanges = new();
    List<ContinuityCheckData> _checks = new();
    string _workingStateId = "";

    /// <summary>What a render or a measurement looks at. Null values stand for the state and the camera of the editor.</summary>
    sealed record SceneView(string? StateId = null, string? CameraId = null, IReadOnlySet<string>? Hidden = null);
    SceneView? _sceneView;
    string ShownStateId => _sceneView?.StateId ?? _workingStateId;
    string ShownCameraId => _sceneView?.CameraId ?? (_cameras.Count > 0 && _shot != null ? ActiveCameraId : "");
    string StateName(string id) => id == "" ? "Shared scene" : _states.FirstOrDefault(s => s.Id == id)?.Name ?? "Missing state";
    bool CamerasDiffer => _stateChanges.Any(c => c.Enabled && c.CameraId != "");

    static readonly Dictionary<string, List<StateChangeData>> NothingInForce = new();
    Dictionary<string, List<StateChangeData>> _inForce = NothingInForce;
    (string State, string Camera, long Version) _inForceFor;
    long _statesVersion;
    /// <summary>What the last evaluation changed, so it is put back when a change stops applying.</summary>
    readonly HashSet<string> _stateTouched = new(StringComparer.Ordinal);
    bool _studioHeld;

    Dictionary<string, List<StateChangeData>> StatesInForce()
    {
        if (_stateChanges.Count == 0) return NothingInForce;
        var wanted = (ShownStateId, ShownCameraId, _statesVersion);
        if (_inForceFor != wanted) { _inForce = SceneStates.InForce(_stateChanges, wanted.Item1, wanted.Item2); _inForceFor = wanted; }
        return _inForce;
    }
    void StatesChanged() { _statesVersion++; _inForceFor = default; }

    /// <summary>The change that decides a property now. Null: its keys or the shared setting do.</summary>
    StateChangeData? DecidingChange(string target, string path, string? part = "")
    {
        if (!StatesInForce().TryGetValue(target, out var list)) return null;
        for (int i = list.Count - 1; i >= 0; i--)
            if ((part == "" ? list[i].Part == "" : list[i].Part != "" && _entries.FirstOrDefault(e => e.Data.Id == target) is { } entry && SamePart(entry.Data, list[i].Part, part!)) && (path == "Model" ? !string.IsNullOrEmpty(list[i].ModelPath) : list[i].Values.ContainsKey(path))) return list[i];
        return null;
    }
    double? StateValue(string target, string path) => DecidingChange(target, path)?.Values[path];

    void ApplyStates(ProjectData? data, string baseDirectory)
    {
        _states = (data?.States ?? new()).Select(s => s.Copy()).ToList(); _checks = (data?.Checks ?? new()).Select(c => c.Copy()).ToList();
        _stateChanges = (data?.StateChanges ?? new()).Select(c => c.Copy()).ToList();
        foreach (var change in _stateChanges) if (!string.IsNullOrEmpty(change.ModelPath) && !Path.IsPathRooted(change.ModelPath)) change.ModelPath = Path.GetFullPath(Path.Combine(baseDirectory, change.ModelPath));
        _workingStateId = _states.Any(s => s.Id == data?.WorkingStateId) ? data!.WorkingStateId : "";
        _studioHeld = false; _stateTouched.Add("scene"); PruneStates(); RefreshStateControls();
    }

    /// <summary>Changes of removed objects, cameras and states have nothing left to change.</summary>
    void PruneStates()
    {
        if (_stateChanges.Count > 0)
        {
            var targets = _entries.Select(e => e.Data.Id).Append("scene").ToHashSet(StringComparer.Ordinal); var cameras = _cameras.Select(c => c.Id).Append("").ToHashSet(StringComparer.Ordinal); var states = _states.Select(s => s.Id).Append("").ToHashSet(StringComparer.Ordinal);
            _stateChanges.RemoveAll(c => !targets.Contains(c.TargetId) || !cameras.Contains(c.CameraId) || !states.Contains(c.StateId) || c.IsEmpty);
        }
        StatesChanged();
    }

    /// <summary>Shows another state in the editor. The scene itself does not change.</summary>
    void SetWorkingState(string id)
    {
        if (_states.All(s => s.Id != id)) id = "";
        if (id == _workingStateId) return;
        _workingStateId = id; if (_stateEditScope == 1 && id == "") _stateEditScope = 0;
        SetTime(_time); RefreshStateControls(); RefreshObjects(); RefreshAnimatedProperties(); RefreshProjectDirtyState();
    }

    // ---- Evaluation ----

    IReadOnlyList<AnimationChannelBinding>? _stateBindingSource; readonly Dictionary<(string, string), AnimationChannelBinding> _stateBindings = new();
    AnimationChannelBinding? StateBinding(string target, string path)
    {
        var bindings = NonLegacyAnimationBindings();
        if (!ReferenceEquals(bindings, _stateBindingSource)) { _stateBindings.Clear(); foreach (var b in bindings) _stateBindings.TryAdd((b.TargetId, b.Path), b); _stateBindingSource = bindings; }
        return _stateBindings.GetValueOrDefault((target, path));
    }

    /// <summary>Writes the values in force into the copies made for one evaluation.</summary>
    void ApplyStateValues(string target, List<StateChangeData> changes)
    {
        ObjectAppearanceData? appearance = target == "scene" ? null : _entries.FirstOrDefault(e => e.Data.Id == target)?.Data.Appearance;
        foreach (var change in changes)
        {
            if (change.Part != "")
            {
                if (appearance != null && change.Values.TryGetValue("Visible", out double shown)) (appearance.PartOverrides ??= new()).Add(new PartOverrideData { PartPath = change.Part, Hidden = shown < .5 });
                continue;
            }
            foreach (var (path, value) in change.Values)
                if (!path.StartsWith("Transform.", StringComparison.Ordinal) && StateBinding(target, path) is { } binding) binding.Apply?.Invoke(Math.Clamp(value, binding.Minimum, binding.Maximum));
        }
    }

    Vector3 WithStateTransform(Entry entry, string group, Vector3 value)
    {
        if (_stateChanges.Count == 0 || !StatesInForce().ContainsKey(entry.Data.Id)) return value;
        for (int a = 0; a < 3; a++) if (StateValue(entry.Data.Id, "Transform." + group + "." + "XYZ"[a]) is { } held) value[a] = (float)held;
        return value;
    }

    // ---- Another model in a state ----

    sealed class ModelVariants
    {
        public sealed record Loaded(List<Node> Nodes, Node? Model, AnimationPlayer? Player, string Animation, NativeMotionTrack? Track, float OffsetY);
        public required Loaded Own;
        public readonly Dictionary<string, Loaded> Others = new(AssetLocator.Paths);
        /// <summary>The file shown now; empty for the object's own model.</summary>
        public string Shown = "";
        public string OwnAnimation => Own.Animation;
    }

    /// <summary>Puts another model in the place of the object's own one, or the own one back for null. Both stay loaded.</summary>
    void ShowModel(Entry entry, string? path)
    {
        path ??= "";
        if ((entry.Variants?.Shown ?? "") == path) return;
        if (_objectAppearanceStates.Remove(entry.Data.Id, out var appearance)) { ReleaseObjectAppearanceState(appearance); if (GodotObject.IsInstanceValid(appearance.Label) && appearance.Label.GetParent() == entry.Node) entry.Node.RemoveChild(appearance.Label); }
        entry.Variants ??= new ModelVariants { Own = new(entry.Data.Kind == "imported" && entry.Model != null ? new() { entry.Model } : entry.Node.GetChildren().ToList(), entry.Model, entry.Player, entry.Animation, entry.NativeTrack, entry.ModelOffsetY) };
        var variants = entry.Variants;
        foreach (var node in (variants.Shown == "" ? variants.Own : variants.Others[variants.Shown]).Nodes) if (node.GetParent() == entry.Node) entry.Node.RemoveChild(node);
        ModelVariants.Loaded? next = path == "" ? variants.Own : variants.Others.GetValueOrDefault(path);
        if (next != null)
        {
            foreach (var node in next.Nodes) entry.Node.AddChild(node);
            (entry.Model, entry.Player, entry.Animation, entry.NativeTrack, entry.ModelOffsetY) = (next.Model, next.Player, next.Animation, next.Track, next.OffsetY);
        }
        else
        {
            var data = entry.Data;
            try
            {
                // The other model shares the pivot, units and height of the own one.
                entry.Data = ClonePropertyEvaluation(data); entry.Data.ModelAnimation = null;
                if (data.Kind == "imported") entry.Data.ModelOffsetY = variants.Own.OffsetY; else (entry.Data.ModelGrounded, entry.Data.ModelUnitScale) = (false, 1);
                LoadModelInto(entry, path);
            }
            catch (Exception error)
            {
                GD.PushWarning($"{data.Name}: {error.Message}");
                foreach (var node in entry.Node.GetChildren()) { entry.Node.RemoveChild(node); node.QueueFree(); }
                (entry.Model, entry.Player, entry.Animation, entry.NativeTrack, entry.ModelOffsetY) = (ModelStandIn(entry.Node, path), null, "", null, 0);
            }
            finally { entry.Data = data; }
            variants.Others[path] = new(entry.Node.GetChildren().ToList(), entry.Model, entry.Player, entry.Animation, entry.NativeTrack, entry.ModelOffsetY);
        }
        variants.Shown = path;
        if (entry.NativeTrack != null && entry.Data.MotionClips.Count > 0)
            try { RebuildTrack(entry); } catch (Exception error) when (error is ArgumentException or InvalidOperationException or IOException or KeyNotFoundException) { GD.PushWarning($"{entry.Data.Name}: this model does not have the motion. {error.Message}"); }
    }

    /// <summary>Models of states that are not shown stand outside the tree, so closing the editor does not free them by itself.</summary>
    void FreeHiddenModels()
    {
        foreach (var variants in _entries.Select(e => e.Variants).OfType<ModelVariants>())
            foreach (var node in variants.Others.Values.Append(variants.Own).SelectMany(v => v.Nodes)) if (GodotObject.IsInstanceValid(node) && node.GetParent() == null) node.Free();
    }

    static void FreeEntryNode(Entry entry)
    {
        if (entry.Variants is { } variants)
            foreach (var node in variants.Others.Values.Append(variants.Own).SelectMany(v => v.Nodes)) if (GodotObject.IsInstanceValid(node) && node.GetParent() == null) node.QueueFree();
        entry.Node.QueueFree();
    }

    // ---- Editing ----

    /// <summary>Where edits go: 0 everywhere, 1 only into the shown state, 2 only for the active camera.</summary>
    int _stateEditScope;

    static bool StateProperty(string path) => path == "Visible" || path == "Opacity" || path == "ShowLabel" || new[] { "Transform.", "Color.", "Light.", "Scene.", "Link.", "Path." }.Any(p => path.StartsWith(p, StringComparison.Ordinal));

    StateChangeData ChangeFor(string state, string camera, string target, string part = "")
    {
        var found = _stateChanges.LastOrDefault(c => c.StateId == state && c.CameraId == camera && c.TargetId == target && (c.Part == part || part != "" && c.Part != "" && _entries.FirstOrDefault(e => e.Data.Id == target) is { } entry && SamePart(entry.Data, c.Part, part)));
        if (found == null) _stateChanges.Add(found = new StateChangeData { StateId = state, CameraId = camera, TargetId = target, Part = part });
        // Writing into a change that was turned off starts it afresh.
        else if (!found.Enabled) { found.Enabled = true; found.Values.Clear(); found.ModelPath = null; found.ModelSource = null; }
        StatesChanged(); return found;
    }

    /// <summary>Whether an edit of the property goes into a state or an exception instead of the shared scene.</summary>
    bool StateTakes(string target, string path)
    {
        if (_propertyEvaluating || !StateProperty(path) || target != "scene" && _entries.All(e => e.Data.Id != target)) return false;
        return _stateEditScope != 0 || StateTargetOf(target, path) != null;
    }
    StateChangeData? StateTargetOf(string target, string path)
    {
        if (_stateChanges.Count == 0) return null;
        if (DecidingChange(target, path) is { } own) return own;
        // An edited vector or color stays together in one place.
        int dot = path.LastIndexOf('.'); if (dot < 0 || !(path.StartsWith("Transform.", StringComparison.Ordinal) || path.StartsWith("Color.", StringComparison.Ordinal) || path.StartsWith("Light.Color.", StringComparison.Ordinal))) return null;
        return new[] { "X", "Y", "Z", "R", "G", "B" }.Select(axis => DecidingChange(target, path[..(dot + 1)] + axis)).FirstOrDefault(c => c != null);
    }
    bool WriteState(string target, string path, double value)
    {
        if (!StateTakes(target, path)) return false;
        var deciding = StateTargetOf(target, path); int rank = _stateEditScope == 2 ? 2 : 1;
        var change = _stateEditScope == 0 || deciding != null && deciding.Rank > rank ? deciding! : ChangeFor(_stateEditScope == 1 ? ShownStateId : "", _stateEditScope == 2 ? ShownCameraId : "", target);
        change.Values[path] = value; StatesChanged(); return true;
    }
    /// <summary>Writes a manual transform into the state in charge. False: it belongs to the shared scene.</summary>
    bool WriteStateTransform(Entry entry, string group, Vector3 manual, int? onlyAxis = null)
    {
        string path = "Transform." + group + "."; if (!StateTakes(entry.Data.Id, path + "X")) return false;
        var shown = ManualValue(entry, group);
        for (int a = 0; a < 3; a++) if ((onlyAxis ?? a) == a && !Followed(entry, group, a) && Math.Abs(shown[a] - manual[a]) > 1e-7) WriteState(entry.Data.Id, path + "XYZ"[a], manual[a]);
        return true;
    }
    /// <summary>Writes a color into the state in charge; null takes the color out of it again. False: it belongs to the shared scene.</summary>
    bool WriteStateColor(Entry entry, Color? color)
    {
        if (!StateTakes(entry.Data.Id, "Color.R")) return false;
        if (color is { } chosen) { for (int i = 0; i < 3; i++) WriteState(entry.Data.Id, "Color." + "RGB"[i], Math.Clamp(chosen[i], 0, 1)); return true; }
        if (StateTargetOf(entry.Data.Id, "Color.R") is not { } change) return false;
        foreach (char axis in "RGB") change.Values.Remove("Color." + axis);
        if (change.IsEmpty) _stateChanges.Remove(change);
        StatesChanged(); return true;
    }

    /// <summary>
    /// An edit of several values at once, for example of a light. It works on the values as they are shown; what it changes goes into
    /// the state in charge, or into the shared scene where no state decides.
    /// </summary>
    /// <returns>False when no state is involved and the caller edits the shared values itself.</returns>
    bool EditInState(string target, string prefix, Action edit)
    {
        if (_propertyEvaluating || _stateEditScope == 0 && !(StatesInForce().TryGetValue(target, out var held) && held.Any(c => c.Values.Keys.Any(k => k.StartsWith(prefix, StringComparison.Ordinal))))) return false;
        var bindings = NonLegacyAnimationBindings().Where(b => b.TargetId == target && b.Path.StartsWith(prefix, StringComparison.Ordinal) && b.BaseRead != null && b.Apply != null).ToList();
        var own = bindings.Select(b => b.BaseRead!()).ToList();
        for (int i = 0; i < bindings.Count; i++) if (StateValue(target, bindings[i].Path) is { } value) bindings[i].Apply!(value);
        var shown = bindings.Select(b => b.BaseRead!()).ToList(); edit(); var edited = bindings.Select(b => b.BaseRead!()).ToList();
        for (int i = 0; i < bindings.Count; i++)
            if (Math.Abs(edited[i] - shown[i]) <= 1e-9 || WriteState(target, bindings[i].Path, edited[i])) bindings[i].Apply!(own[i]);
        return true;
    }
    double ShownValue(AnimationChannelBinding binding) => StateValue(binding.TargetId, binding.Path) ?? binding.Read();
    bool OwnVisible(Entry entry) => (StateValue(entry.Data.Id, "Visible") is { } held ? held : entry.Data.Visible ? 1 : 0) >= .5;
    void SetOwnVisible(Entry entry, bool visible) { if (!WriteState(entry.Data.Id, "Visible", visible ? 1 : 0)) entry.Data.Visible = visible; }

    string ChangeTargetName(StateChangeData change) => change.TargetId == "scene" ? "Scene settings" : (_entries.FirstOrDefault(e => e.Data.Id == change.TargetId)?.Data.Name ?? change.TargetId) + (change.Part == "" ? "" : " · " + change.Part.Split('/')[^1]);
    string ChangeScopeName(StateChangeData change)
    {
        string camera = change.CameraId == "" ? "" : _cameras.FirstOrDefault(c => c.Id == change.CameraId)?.Name ?? "Missing camera";
        return change.StateId == "" ? camera == "" ? "Every state" : camera : camera == "" ? StateName(change.StateId) : StateName(change.StateId) + " · " + camera;
    }

    // ---- Where a value comes from ----

    /// <summary>Why an object is or is not seen now, in words.</summary>
    string VisibilitySource(Entry entry)
    {
        var (why, _) = VisibilityReason(entry); return why;
    }
    (string Text, object? HiddenBy) VisibilityReason(Entry entry)
    {
        string Own(Entry item, out bool visible, out string kind)
        {
            if (_sceneView?.Hidden?.Contains(item.Data.Id) == true) { visible = false; kind = "render"; return "left out of this render"; }
            if (DecidingChange(item.Data.Id, "Visible") is { } change) { visible = change.Values["Visible"] >= .5; kind = change.CameraId != "" ? "camera" : "state"; return ChangeScopeName(change); }
            if (item.Data.PropertyAnimation.Channels.TryGetValue("Visible", out var curve) && curve.Keys.Count > 0)
            {
                visible = PropertyCurveRuntime.Evaluate(curve, _time, item.Data.Visible ? 1 : 0) >= .5; kind = "key"; var key = curve.Keys.Where(k => PropertyCurveRuntime.Reached(k.Time, _time)).OrderBy(k => k.Time).LastOrDefault() ?? curve.Keys.OrderBy(k => k.Time).First();
                return FormattableString.Invariant($"key at {key.Time:0.###} s");
            }
            visible = item.Data.Visible; kind = "setting"; return "own setting";
        }
        string source = Own(entry, out bool shown, out string by);
        if (!shown) return ("Hidden: " + source, new { by, source });
        if (HidingFolder(entry) is { } folder) return ($"Hidden: folder {folder.Name}", new { by = "folder", folderId = folder.Id, source = folder.Name });
        var seen = new HashSet<string>(StringComparer.Ordinal) { entry.Data.Id }; string? id = ParentIdAt(entry.Data, _time); bool solo = !IsSoloActive || _isolatedIds.Contains(entry.Data.Id);
        while (!string.IsNullOrEmpty(id) && seen.Add(id) && _entries.FirstOrDefault(e => e.Data.Id == id) is { } parent)
        {
            string above = Own(parent, out bool visible, out string kind);
            if (!visible) return ($"Hidden: parent {parent.Data.Name} ({above})", new { by = "parent", parentId = parent.Data.Id, source = above, parentHiddenBy = kind });
            if (HidingFolder(parent) is { } parentFolder) return ($"Hidden: parent {parent.Data.Name} (folder {parentFolder.Name})", new { by = "folder", folderId = parentFolder.Id, source = parentFolder.Name });
            solo |= _isolatedIds.Contains(parent.Data.Id); id = ParentIdAt(parent.Data, _time);
        }
        if (!solo) return ("Hidden: Solo shows other objects", new { by = "solo", source = "Solo" });
        double opacity = StateValue(entry.Data.Id, "Opacity") ?? PropertyCurveRuntime.Evaluate(entry.Data.PropertyAnimation.Channels.GetValueOrDefault("Opacity"), _time, entry.Data.Appearance.Opacity);
        if (opacity <= 1e-6) return ("Hidden: opacity is 0", new { by = "opacity", source = DecidingChange(entry.Data.Id, "Opacity") is { } faded ? ChangeScopeName(faded) : "own setting" });
        return ("Shown: " + source, null);
    }

    /// <summary>Where the value of a property comes from now.</summary>
    string ValueSource(AnimationChannelBinding binding) => DecidingChange(binding.TargetId, binding.Path) is { } change ? (change.CameraId != "" ? "camera exception " : "state ") + ChangeScopeName(change) : binding.Curve()?.Keys.Count > 0 ? "keys" : "shared setting";
}
