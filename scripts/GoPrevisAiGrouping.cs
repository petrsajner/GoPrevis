using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;

namespace GoPrevis;

/// <summary>
/// Groups, shapes, follows and hand-overs in the plans of AI Director. What has to be measured in the shown scene
/// goes through the operations of agents, so a plan and an agent get the same result and the same explanations.
/// </summary>
public partial class GoPrevisApp
{
    static string AiAssetId(ObjectData data) => IsNullHelperKind(data.Kind) ? "group" : data.LibraryModelId ?? data.Kind;
    static bool Given(float[]? value) => value is { Length: 3 };
    static bool ChangesParent(ObjectData data, string? parentId) => parentId != null && !(parentId == (data.Parent?.TargetId ?? "") && string.IsNullOrEmpty(data.Parent?.BoneName));

    /// <summary>A new group, shape or complete copy of a plan. Null when the object is made in another way.</summary>
    ObjectData? StageAiStructure(ProjectData doc, AiObject item, ObjectData? existing)
    {
        bool copy = !string.IsNullOrEmpty(item.CopyObjectId);
        if (copy)
        {
            if (existing != null || item.AssetId != "" || !string.IsNullOrEmpty(item.SourceObjectId) || item.Profile != null || item.Geometry != null) throw new ArgumentException("A copy of " + item.CopyObjectId + " needs a new id and no other source of geometry.");
            StageCopy(doc, item.Id, new() { ["sourceId"] = item.CopyObjectId }, (_, otherwise) => otherwise); existing = doc.Objects.First(o => o.Id == item.Id);
        }
        if (item.Shape is { } wanted)
        {
            var values = new Dictionary<string, double>(StringComparer.Ordinal); foreach (var value in wanted.Values ?? new()) values[value.Name] = value.Value;
            if (existing != null) { StageShape(existing, wanted.Type, values); return existing; }
            if (item.AssetId != "" || !string.IsNullOrEmpty(item.SourceObjectId) || item.Profile != null || item.Geometry != null) throw new ArgumentException("A new shape needs no other source of geometry. Leave assetId empty.");
            var shape = ParametricShapes.With(wanted.Type, null, values); string name = item.Name != "" ? item.Name : char.ToUpperInvariant(shape.Type[0]) + shape.Type[1..];
            var made = AgentBuildMesh(item.Id, name, ParametricShapes.Build(shape)); made.Name = name; made.Shape = shape; doc.Objects.Add(made); return made;
        }
        if (copy) return existing;
        if (existing != null || item.AssetId != "group") return null;
        var group = new ObjectData { Id = item.Id, Name = item.Name != "" ? item.Name : "Group", Kind = "null" }; doc.Objects.Add(group); return group;
    }

    /// <summary>Base position, rotation and scale. The motion of the object goes along, whichever way its keys are stored.</summary>
    static void AiPlace(ObjectData data, AiObject item)
    {
        void Own(string group, float[] stored, float[] wanted)
        {
            if (!Given(wanted)) return;
            ShiftOwn(data, Array.Empty<StateChangeData>(), group, stored, group == "Scale" ? Divided(Vector(wanted), Vector(stored)) : Vector(wanted) - Vector(stored)); wanted.CopyTo(stored, 0);
        }
        if (Given(item.PathOffset) && data.PathOffset is not { Length: 3 }) data.PathOffset = new float[3];
        if (data.Path.Enabled) Own("Position", data.PathOffset, item.PathOffset); else if (Given(item.PathOffset)) data.PathOffset = item.PathOffset.ToArray();
        // What is held moves in the scene, and a place in a new parent is set together with the parent.
        if (data.Attachments.Count == 0 && !ChangesParent(data, item.ParentId))
        {
            if (data.Parent != null) PlaceStored(data, item.Position, item.Rotation);
            else { if (data.Path.Enabled) { if (Given(item.Position)) data.Position = item.Position.ToArray(); } else Own("Position", data.Position, item.Position); Own("Rotation", data.Rotation, item.Rotation); }
            Own("Scale", data.Scale, item.Scale);
        }
        else if (data.Attachments.Count > 0) Own("Scale", data.Scale, item.Scale);
    }

    /// <summary>Keys of a plan are corrections of the base. Curves made in the editor hold whole values and count before corrections.</summary>
    static void AiObjectKeys(ObjectData data, List<AiKey> keys, double duration)
    {
        AiKeys(data.TransformAnimation, keys, duration, false);
        var written = new List<(ScalarAnimationCurve Curve, AiKey Key, double Value)>();
        foreach (var key in keys)
            for (int axis = 0; axis < 3; axis++)
            {
                if (!data.PropertyAnimation.Channels.TryGetValue("Transform." + key.Channel + "." + "XYZ"[axis], out var curve) || curve.Keys.Count == 0) continue;
                float own = (key.Channel == "Position" ? data.Path.Enabled ? data.PathOffset : data.Position : key.Channel == "Rotation" ? data.Rotation : data.Scale)[axis];
                double from = data.Attachments.Count > 0 ? PropertyCurveRuntime.Evaluate(curve, key.Time, own) : own;
                written.Add((curve, key, key.Channel == "Scale" ? from * key.Value[axis] : from + key.Value[axis]));
            }
        foreach (var (curve, key, value) in written) PropertyCurveRuntime.ApplyPreset(curve, PropertyCurveRuntime.Upsert(curve, key.Time, value).Id, key.Easing == "Curved" ? "Bezier" : key.Easing);
    }

    /// <summary>Names a plan refers to, so that a wrong one is explained before the scene is touched.</summary>
    static void CheckAiGrouping(ProjectData doc, AiScenePlan plan)
    {
        foreach (var item in plan.Objects)
        {
            var data = doc.Objects.First(o => o.Id == item.Id); void Known(string id, string use) { if (doc.Objects.All(o => o.Id != id)) throw new ArgumentException($"{data.Name}: unknown object {use}: {id}"); }
            if (item.Parent != null && item.ParentId != null) throw new ArgumentException($"{data.Name}: use parentId for a group or an object, or parent for a bone. Not both.");
            if (ChangesParent(data, item.ParentId))
            {
                if (item.ParentId != "") Known(item.ParentId!, "as parentId");
                if (data.Attachments.Count > 0) throw new ArgumentException($"{data.Name} is held through hand-overs, which decide what carries it. Change handOvers instead of parentId.");
            }
            foreach (var follow in item.Follows ?? new()) if (follow.SourceId != "") Known(follow.SourceId, "to follow");
            foreach (var hand in item.HandOvers ?? new())
            {
                AiTime(hand.Time, doc.Duration, "Hand-over time"); if (hand.Action is not ("Attach" or "Release" or "Remove")) throw new ArgumentException("The action of a hand-over is Attach, Release or Remove.");
                if (hand.Action == "Attach") Known(hand.TargetId, "to be held by");
            }
            foreach (var reach in item.Reaches ?? new())
            {
                if (data.Kind != "actor") throw new ArgumentException($"{data.Name} has no hands to reach with. Reaches belong to people.");
                AiTime(reach.Time, doc.Duration, "Reach time"); if (reach.TargetId != "") Known(reach.TargetId, "to reach"); else if (!Given(reach.Position)) throw new ArgumentException($"{data.Name}: a reach needs a targetId or a position.");
            }
        }
    }

    JsonObject? AiEdit(List<JsonObject> operations)
    {
        if (operations.Count == 0) return null;
        string? undoable = _lastMcpUndoRevision;
        try { return McpEdit(new() { ["expectedRevision"] = McpDocumentRevision(), ["operations"] = new JsonArray(operations.Select(o => (JsonNode)o).ToArray()) }, CancellationToken.None); }
        finally { _lastMcpUndoRevision = undoable; }
    }
    static JsonNode Json3(float[] value) => JsonSerializer.SerializeToNode(value)!;

    /// <summary>Parents and follows of a plan. An object stays where it stands unless the plan gives its place.</summary>
    void ApplyAiGrouping(AiScenePlan plan, ISet<string> existed)
    {
        var operations = new List<JsonObject>();
        foreach (var item in plan.Objects)
        {
            var data = _entries.First(e => e.Data.Id == item.Id).Data; if (!ChangesParent(data, item.ParentId)) continue;
            // A new object is placed in its parent; an existing one and a copy have a place in the scene already.
            bool made = !existed.Contains(item.Id) && string.IsNullOrEmpty(item.CopyObjectId) && string.IsNullOrEmpty(item.SourceObjectId);
            var op = new JsonObject { ["op"] = "set_item", ["id"] = item.Id, ["parent"] = item.ParentId };
            foreach (var (key, given, own) in new[] { ("position", item.Position, data.Position), ("rotation", item.Rotation, data.Rotation), ("scale", item.Scale, data.Scale) }) if (Given(given)) op[key] = Json3(given); else if (made) op[key] = Json3(own);
            operations.Add(op);
        }
        foreach (var item in plan.Objects)
            foreach (var follow in item.Follows ?? new())
            {
                var op = new JsonObject { ["op"] = follow.SourceId == "" ? "unfollow_point" : "follow_point", ["id"] = item.Id, ["axis"] = follow.Axis };
                if (follow.SourceId != "") { op["sourceId"] = follow.SourceId; op["point"] = follow.Point; op["overwrite"] = follow.Overwrite; if (follow.Offset is { } offset) op["offset"] = offset; }
                operations.Add(op);
            }
        AiEdit(operations);
        CheckAiPropertyKeys("scene", plan.ScenePropertyKeys); foreach (var item in plan.Objects) CheckAiPropertyKeys(item.Id, item.PropertyKeys); foreach (var camera in plan.Cameras) CheckAiPropertyKeys(camera.Id, camera.PropertyKeys);
        foreach (var item in plan.Objects.Where(o => existed.Contains(o.Id)))
        {
            var entry = _entries.First(e => e.Data.Id == item.Id); if (entry.Data.Attachments.Count == 0) continue;
            if (Given(item.Position)) MoveHeld(entry, "Position", Vector(item.Position)); if (Given(item.Rotation)) MoveHeld(entry, "Rotation", Vector(item.Rotation));
        }
        SetTime(_time);
    }

    /// <summary>What the hands of the last plan reached, for the review of the plan.</summary>
    readonly List<object> _aiReaches = new();

    /// <summary>In the order of time, so that a hand is at a prop before it takes it and carries it from then on.</summary>
    void ApplyAiReachesAndHandOvers(AiScenePlan plan)
    {
        var operations = new List<JsonObject>(); _aiReaches.Clear();
        foreach (var item in plan.Objects)
            foreach (var reach in item.Reaches ?? new())
            {
                var op = new JsonObject { ["op"] = "reach", ["id"] = item.Id, ["time"] = reach.Time, ["lean"] = reach.Lean, ["easing"] = reach.Easing };
                foreach (var (key, value) in new[] { ("hand", reach.Hand), ("targetId", reach.TargetId), ("bone", reach.Bone), ("part", reach.Part) }) if (value != "") op[key] = value;
                foreach (var (key, value) in new[] { ("from", reach.From), ("until", reach.Until), ("back", reach.Back) }) if (value is { } time) op[key] = time;
                if (Given(reach.Position)) op["position"] = Json3(reach.Position); operations.Add(op);
            }
        bool reaches = operations.Count > 0;
        foreach (var item in plan.Objects)
            foreach (var hand in item.HandOvers ?? new())
            {
                var op = new JsonObject { ["op"] = hand.Action == "Attach" ? "attach_object" : hand.Action == "Release" ? "release_object" : "remove_hand_over", ["id"] = item.Id, ["time"] = hand.Time };
                if (hand.Action == "Attach")
                {
                    op["targetId"] = hand.TargetId; op["inheritRotation"] = hand.InheritRotation; op["keepMotion"] = hand.KeepMotion; if (hand.Bone != "") op["bone"] = hand.Bone; if (hand.Part != "") op["part"] = hand.Part;
                    if (hand.Until is { } until) op["until"] = until; if (Given(hand.Position)) op["position"] = Json3(hand.Position); if (Given(hand.Rotation)) op["rotation"] = Json3(hand.Rotation);
                }
                operations.Add(op);
            }
        if (reaches) operations = operations.OrderBy(o => o["op"]!.GetValue<string>() == "remove_hand_over" ? -1 : o["time"]!.GetValue<double>()).ToList();
        if (AiEdit(operations)?["content"]?[0]?["text"]?.GetValue<string>() is { } answer && JsonNode.Parse(answer)?["results"] is JsonArray results) foreach (var result in results.OfType<JsonObject>().Where(r => r["op"]?.GetValue<string>() == "reach")) _aiReaches.Add(new { target = result["id"]!.GetValue<string>(), reach = result.DeepClone() });
    }

    /// <summary>A key on a value the target does not have would be saved and never do anything.</summary>
    void CheckAiPropertyKeys(string id, List<AiPropertyKey>? keys)
    {
        if (keys == null || keys.Count == 0) return;
        var known = AnimationBindings(id).Select(b => b.Path).ToList(); string name = _entries.FirstOrDefault(e => e.Data.Id == id)?.Data.Name ?? _cameras.FirstOrDefault(c => c.Id == id)?.Name ?? id;
        foreach (string path in keys.Select(k => k.Path).Distinct())
        {
            if (!known.Contains(path)) throw new ArgumentException($"{name} has no animated value {path}. " + (path.StartsWith("Shape.", StringComparison.OrdinalIgnoreCase) ? "Values of a shape have no keys; animate Transform.Scale instead. " : "") + "It has: " + string.Join(", ", known.Where(p => !p.StartsWith("Pose", StringComparison.Ordinal) && !p.StartsWith("Motion.", StringComparison.Ordinal))) + ".");
            if (FollowOn(id, path) != null) throw new ArgumentException($"{path} of {name} follows a point, so it has no keys of its own. Disconnect it in follows first.");
        }
    }

    /// <summary>Moves an object within what holds it at the playhead, with its motion there.</summary>
    void MoveHeld(Entry entry, string group, Vector3 to)
    {
        var by = to - AnimatedObjectManual(entry, group, _time); double from = AttachmentAt(entry.Data, _time)?.Time ?? 0, next = AttachmentKeyData.NextTime(entry.Data.Attachments, _time);
        if (from == entry.Data.Attachments.Min(k => k.Time)) from = double.NegativeInfinity;
        var stored = group == "Rotation" ? entry.Data.Rotation : entry.Data.Path.Enabled ? entry.Data.PathOffset : entry.Data.Position;
        for (int axis = 0; axis < 3; axis++)
            if (entry.Data.PropertyAnimation.Channels.TryGetValue("Transform." + group + "." + "XYZ"[axis], out var curve) && curve.Keys.Count > 0) { foreach (var key in curve.Keys.Where(k => k.Time >= from - 1e-6 && k.Time < next - 1e-6)) key.Value += by[axis]; }
            else stored[axis] += by[axis];
    }

    /// <summary>What a plan does with groups, shapes, follows and hand-overs, and what a follow keeps from it.</summary>
    void ReviewAiGrouping(AiPlanReview review, ProjectData doc, AiObject item, ObjectData data)
    {
        string Name(string id) => doc.Objects.FirstOrDefault(o => o.Id == id)?.Name ?? id;
        if (item.ParentId != null) review.Operations.Add(data.Name + ": " + (item.ParentId == "" ? "out of its group" : "belongs to " + Name(item.ParentId)));
        if (item.Shape != null) review.Operations.Add(data.Name + ": " + data.Shape!.Type + " · " + string.Join(", ", data.Shape.Values.Select(v => v.Key + " " + v.Value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture))));
        foreach (var follow in item.Follows ?? new()) review.Operations.Add(data.Name + ": position " + follow.Axis + (follow.SourceId == "" ? " disconnected" : " follows the " + follow.Point + " of " + Name(follow.SourceId)));
        foreach (var hand in item.HandOvers ?? new()) review.Operations.Add(FormattableString.Invariant($"{data.Name}: {(hand.Action == "Attach" ? "held by " + Name(hand.TargetId) + (hand.Bone != "" ? " · " + hand.Bone : "") : hand.Action == "Release" ? "released" : "hand-over removed")} at {hand.Time:0.###} s"));
        foreach (var reach in item.Reaches ?? new()) review.Operations.Add(FormattableString.Invariant($"{data.Name}: {(reach.Hand == "" ? "closer hand" : reach.Hand)} reaches {(reach.TargetId == "" ? "a place" : Name(reach.TargetId))} at {reach.Time:0.##} s"));
        var kept = data.Follows.Where(f => f.Index >= 0 && (item.Follows ?? new()).All(n => n.Axis != f.Axis)).ToList();
        if (Given(item.Position) && FollowedNote(doc, data, item.Position, kept) is { } note) review.Warnings.Add(new("followed_position", item.Id, note, "To change it, give follows with the same axis, sourceId and point and a new offset, or an empty sourceId to disconnect it."));
        foreach (var follow in kept.Where(f => item.Keys.Any(k => k.Channel == "Position" && k.Value[f.Index] != 0))) review.Warnings.Add(new("followed_keys", item.Id, $"Position {follow.Axis} of {data.Name} follows {PointName(doc, follow)}, so position keys do not move it on this axis.", "Disconnect the follow on this axis if the keys should count."));
        if (!string.IsNullOrEmpty(item.SourceObjectId) && string.IsNullOrEmpty(item.SourcePart) && doc.Objects.FirstOrDefault(o => o.Id == item.SourceObjectId)?.Shape != null) review.Warnings.Add(new("copy_without_values", item.Id, "A geometry copy of " + Name(item.SourceObjectId) + " is an ordinary model without editable values.", "Use copyObjectId to copy the shape with its values."));
    }
    string? FollowedNote(ProjectData doc, ObjectData item, float[] place, IEnumerable<PointFollowData> follows)
        => follows.Where(f => StoredFollowed(doc, item, f) is { } value && !BuiltPartData.Same(value, place[f.Index])).ToList() is { Count: > 0 } held
            ? string.Join(" ", held.Select(f => $"Position {f.Axis} follows {PointName(doc, f)} and stays with it; follow_point changes the offset.")) : null;
}
