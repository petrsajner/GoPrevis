using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace GoPrevis;

/// <summary>States and camera exceptions for connected agents.</summary>
public partial class GoPrevisApp
{
    /// <summary>The state a query names: null for the one in the editor, "scene" for the shared scene without a state.</summary>
    string? McpStateId(JsonObject args, string key = "stateId")
    {
        string? id = args[key]?.GetValue<string>(); if (id is null) return null; if (id is "" or "scene") return "";
        return _states.Any(s => s.Id == id) ? id : throw new ArgumentException("Unknown state: " + id + ". get_states lists them; \"scene\" is the shared scene.");
    }
    /// <summary>Objects a picture leaves out: IDs, or "actors" for every person and animal.</summary>
    HashSet<string>? McpHidden(JsonObject args)
    {
        if (args["hide"] is not JsonArray { Count: > 0 } list) return null;
        var hidden = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in list)
        {
            string id = node?.GetValue<string>() ?? "";
            if (id == "actors") hidden.UnionWith(ActorIds()); else if (_entries.Any(e => e.Data.Id == id)) hidden.Add(id); else throw new ArgumentException("Unknown object in hide: " + id + ". Use object IDs or \"actors\".");
        }
        return hidden;
    }
    /// <summary>People and animals, and what moves with a skeleton.</summary>
    IEnumerable<string> ActorIds() => _entries.Where(e => e.Node is RiggedActor || e.Data.Kind == "actor" || e.NativeTrack != null || e.Data.ActorFamily != "" && e.Data.Kind == "imported").Select(e => e.Data.Id);

    /// <summary>The view to evaluate for a query, or null when the editor already shows it.</summary>
    SceneView? ViewFor(string? stateId, string? cameraId, IReadOnlySet<string>? hidden) =>
        (stateId == null || stateId == _workingStateId) && hidden == null && (cameraId == null || cameraId == ActiveCameraId || !CamerasDiffer) ? null : new(stateId, cameraId, hidden);

    void StageState(ProjectData doc, string kind, string id, JsonObject op, JsonArray results)
    {
        string? Reference(string key, Func<string, bool> known, string what)
        {
            string? value = op[key]?.GetValue<string>(); if (string.IsNullOrEmpty(value) || key == "stateId" && value == "scene") return value == null ? null : "";
            return known(value) ? value : throw new ArgumentException("Unknown " + what + ": " + value);
        }
        bool KnownState(string value) => doc.States.Any(s => s.Id == value); bool KnownCamera(string value) => doc.Cameras.Any(c => c.Id == value);
        switch (kind)
        {
            case "set_state":
            {
                if (id == "scene") throw new ArgumentException("\"scene\" is the shared scene. Choose another ID for a state.");
                var state = doc.States.FirstOrDefault(s => s.Id == id); bool created = state == null;
                if (state == null) doc.States.Add(state = new SceneStateData { Id = id, Name = id });
                state.Name = op["name"]?.GetValue<string>() ?? state.Name; state.Notes = op["notes"]?.GetValue<string>() ?? state.Notes;
                if (Reference("copyFrom", KnownState, "state") is { Length: > 0 } from && from != id)
                    foreach (var change in doc.StateChanges.Where(c => c.StateId == from).ToList()) { var copy = change.Copy(); copy.Id = Guid.NewGuid().ToString("N"); copy.StateId = id; doc.StateChanges.Add(copy); }
                results.Add(new JsonObject { ["op"] = kind, ["id"] = id, ["created"] = created }); return;
            }
            case "remove_state":
                if (doc.States.RemoveAll(s => s.Id == id) == 0) throw new ArgumentException("Unknown state: " + id);
                doc.StateChanges.RemoveAll(c => c.StateId == id); foreach (var shot in doc.Shots.Where(s => s.StateId == id)) shot.StateId = ""; foreach (var check in doc.Checks.Where(c => c.StateId == id)) check.StateId = "";
                if (doc.WorkingStateId == id) doc.WorkingStateId = ""; return;
            case "set_working_state":
                if (id != "scene" && !KnownState(id)) throw new ArgumentException("Unknown state: " + id + ". Use \"scene\" for the shared scene.");
                doc.WorkingStateId = id == "scene" ? "" : id; return;
            case "remove_state_change":
                if (doc.StateChanges.RemoveAll(c => c.Id == id) == 0) throw new ArgumentException("Unknown state change: " + id + ". get_states lists them."); return;
            case "set_state_change":
            {
                var target = doc.Objects.FirstOrDefault(o => o.Id == id); if (target == null && id != "scene") throw new ArgumentException("Unknown object: " + id + ". Use an object ID or \"scene\".");
                string state = Reference("stateId", KnownState, "state") ?? "", camera = Reference("cameraId", KnownCamera, "camera") ?? "", part = op["part"]?.GetValue<string>() ?? "";
                if (part != "")
                {
                    if (target == null) throw new ArgumentException("Scene settings have no parts.");
                    if (op["values"] != null || op["file"] != null || op["position"] != null || op["rotation"] != null || op["scale"] != null) throw new ArgumentException("A part of a model takes visible only.");
                    if (_entries.FirstOrDefault(e => e.Data.Id == id) is { ModelProblem: null } live && live.Data.ModelPath == target.ModelPath) part = live.Node.GetPathTo(AgentMeshPart(live, part)).ToString();
                }
                var change = doc.StateChanges.LastOrDefault(c => c.StateId == state && c.CameraId == camera && c.TargetId == id && (c.Part == part || part != "" && c.Part != "" && SamePart(target!, c.Part, part)));
                if (change == null) doc.StateChanges.Add(change = new StateChangeData { StateId = state, CameraId = camera, TargetId = id, Part = part });
                if (op["visible"] is { } visible) { if (id == "scene") throw new ArgumentException("visible belongs to an object or a part of its model."); change.Values["Visible"] = visible.GetValue<bool>() ? 1 : 0; }
                foreach (var (key, group) in new[] { ("position", "Position"), ("rotation", "Rotation"), ("scale", "Scale") })
                    if (op[key]?.Deserialize<float[]>() is { } vector)
                    {
                        if (id == "scene") throw new ArgumentException("Scene settings have no " + key + "."); AiVector(vector, group, group == "Scale");
                        for (int a = 0; a < 3; a++) change.Values["Transform." + group + "." + "XYZ"[a]] = vector[a];
                    }
                foreach (var (path, value) in op["values"]?.AsObject() ?? new JsonObject())
                {
                    if (value == null) { change.Values.Remove(path); continue; }
                    if (!StateProperty(path) || path.StartsWith("Scene.", StringComparison.Ordinal) != (id == "scene")) throw new ArgumentException("A state cannot change " + path + ". It takes Visible, Opacity, Color, Transform, Light, Link and Path of objects, and Scene properties of \"scene\"; get_properties lists the paths.");
                    double number = value.GetValue<double>();
                    // Objects added in the same batch are not live yet; their values are limited when they are shown.
                    if (id == "scene" || _entries.Any(e => e.Data.Id == id))
                    {
                        var binding = AnimationBindings(id).FirstOrDefault(b => b.Path == path) ?? throw new ArgumentException("Unknown property on " + id + ": " + path + ". Use get_properties.");
                        if (number < binding.Minimum || number > binding.Maximum) throw new ArgumentException(FormattableString.Invariant($"{path} goes from {binding.Minimum} to {binding.Maximum}."));
                    }
                    change.Values[path] = number;
                }
                if (op["file"]?.GetValue<string>() is { } file)
                {
                    if (target == null || IsSceneLightKind(target.Kind) || IsNullHelperKind(target.Kind) || target.Kind == "actor" || target.Link != null) throw new ArgumentException("Only an object with a model can have another model in a state.");
                    if (file == "") (change.ModelPath, change.ModelSource) = (null, null);
                    else { string full = FindMcpModel(file); (change.ModelPath, change.ModelSource) = (StoreModel(full), ModelSourceOf(full)); }
                }
                change.Enabled = op["enabled"]?.GetValue<bool>() ?? change.Enabled;
                if (change.IsEmpty) { doc.StateChanges.Remove(change); results.Add(new JsonObject { ["op"] = kind, ["removed"] = change.Id, ["note"] = "The change holds no value any more." }); return; }
                results.Add(new JsonObject { ["op"] = kind, ["id"] = id, ["changeId"] = change.Id, ["does"] = SceneStates.Describe(change) }); return;
            }
        }
    }

    object DescribeChange(StateChangeData c) => new
    {
        id = c.Id, stateId = c.StateId, cameraId = c.CameraId, scope = ChangeScopeName(c), targetId = c.TargetId, target = ChangeTargetName(c), part = c.Part == "" ? null : c.Part, enabled = c.Enabled,
        inForce = StatesInForce().TryGetValue(c.TargetId, out var list) && list.Contains(c), values = c.Values, model = string.IsNullOrEmpty(c.ModelPath) ? null : ModelLabel(c.ModelPath, c.ModelSource)
    };

    JsonObject McpStates(JsonObject args)
    {
        string? target = args["targetId"]?.GetValue<string>(); object? comparison = null;
        if (args["compare"] is JsonArray compare)
        {
            if (compare.Count != 2) throw new ArgumentException("compare takes two views, each with stateId, cameraId or both.");
            (string State, string Camera) View(JsonNode? node)
            {
                var row = node as JsonObject ?? throw new ArgumentException("Each view is an object with stateId, cameraId or both."); string camera = row["cameraId"]?.GetValue<string>() ?? "";
                if (camera != "" && _cameras.All(c => c.Id != camera)) throw new ArgumentException("Unknown camera: " + camera); return (McpStateId(row) ?? "", camera);
            }
            var (first, second) = (View(compare[0]), View(compare[1]));
            comparison = SceneStates.Compare(_stateChanges, first, second).Where(d => target == null || d.TargetId == target).Select(d => new { targetId = d.TargetId, target = TargetName(d.TargetId), part = d.Part == "" ? null : d.Part, property = d.Property, first = d.First ?? "shared", second = d.Second ?? "shared" }).ToArray();
        }
        return McpResult(new
        {
            revision = McpDocumentRevision(), workingStateId = _workingStateId == "" ? "scene" : _workingStateId, states = _states.Select(s => new { id = s.Id, name = s.Name, notes = s.Notes, changes = _stateChanges.Count(c => c.StateId == s.Id), shots = _shots.Where(x => x.StateId == s.Id).Select(x => x.Id) }),
            changes = _stateChanges.Where(c => target == null || c.TargetId == target).Select(DescribeChange), checks = _checks.Select(DescribeCheck), comparison
        });
    }
    string TargetName(string id) => id == "scene" ? "Scene settings" : _entries.FirstOrDefault(e => e.Data.Id == id)?.Data.Name ?? id;
}
