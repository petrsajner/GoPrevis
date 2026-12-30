using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace GoPrevis;

/// <summary>
/// Hand-overs: an object is taken by a hand, a prop or the world at a time, without a jump. Between two hand-overs
/// its transform keys are in the space of what holds it, so they stay ordinary keys that can be edited by hand.
/// </summary>
public partial class GoPrevisApp
{
    static readonly string[] PoseGroups = { "Position", "Rotation", "Scale" };
    /// <summary>What happens to the transform keys between a hand-over and the next one.</summary>
    enum FollowingKeys { Drop, KeepValues, KeepWorldPose, BakeWorldPose }

    /// <summary>A time on the frame grid of the shot, computed as playback and rendering compute it.</summary>
    double FrameTime(double time) { double frame = Math.Round(time * _fps); return Math.Abs(time * _fps - frame) < .02 ? frame / _fps : time; }
    static AttachmentKeyData? AttachmentAt(ObjectData data, double time) => data.Attachments.Count == 0 ? null : AttachmentKeyData.At(data.Attachments, time);
    static string? ParentIdAt(ObjectData data, double time) => data.Attachments.Count == 0 ? data.Parent?.TargetId : AttachmentAt(data, time)!.TargetId;
    bool AttachedNow(Entry entry) => !string.IsNullOrEmpty(ParentIdAt(entry.Data, _time));
    string AttachmentLabel(AttachmentKeyData key)
    {
        if (key.TargetId == "") return "World";
        string name = _entries.FirstOrDefault(e => e.Data.Id == key.TargetId)?.Data.Name ?? "Missing object";
        string detail = key.BoneName != "" ? key.BoneName : key.PartPath != "" ? key.PartPath.Split('/')[^1] : "";
        return detail == "" ? name : name + " · " + detail;
    }

    Transform3D AttachmentAnchor(Entry target, AttachmentKeyData key)
    {
        if (key.PartPath != "" && PartNode(target, key.PartPath) is { } part)
            return new Transform3D(part.GlobalBasis.Orthonormalized(), part.GlobalPosition);
        return ParentAnchorTransform(target, key.BoneName);
    }
    /// <summary>The scale an object takes over; a bone or a model part passes on none.</summary>
    static Vector3 AttachmentScale(Entry target, AttachmentKeyData key) => key.BoneName == "" && key.PartPath == "" ? target.Node.GlobalBasis.Scale : Vector3.One;
    static Vector3 Divided(Vector3 value, Vector3 by) => new(Math.Abs(by.X) > 1e-5f ? value.X / by.X : value.X, Math.Abs(by.Y) > 1e-5f ? value.Y / by.Y : value.Y, Math.Abs(by.Z) > 1e-5f ? value.Z / by.Z : value.Z);

    /// <summary>Places an object held at this time; its keys are its pose in the space of the holder.</summary>
    void PlaceAttached(Entry entry, Entry target, AttachmentKeyData key)
    {
        var anchor = AttachmentAnchor(target, key); var scale = AttachmentScale(target, key);
        var basis = Basis.FromEuler(AnimatedObjectManual(entry, "Rotation", _time) * Mathf.Pi / 180f).Orthonormalized();
        var offset = WithFollowed(entry, AnimatedObjectManual(entry, "Position", _time)) * scale; var size = AnimatedObjectManual(entry, "Scale", _time) * scale;
        entry.Node.GlobalTransform = key.InheritRotation
            ? new Transform3D((anchor.Basis * basis).Orthonormalized().ScaledLocal(size), anchor * offset)
            : new Transform3D(basis.ScaledLocal(size), anchor.Origin + offset);
    }

    /// <summary>The key values that give an object a world pose at the playhead, whatever holds it there.</summary>
    Vector3 ManualForWorld(Entry entry, string group, Transform3D world, Vector3 reference)
    {
        var key = AttachmentAt(entry.Data, _time); var target = key == null || key.TargetId == "" ? null : _entries.FirstOrDefault(e => e.Data.Id == key.TargetId);
        if (target != null)
        {
            var anchor = AttachmentAnchor(target, key!); var scale = AttachmentScale(target, key!);
            if (group == "Position") return Divided(key!.InheritRotation ? anchor.AffineInverse() * world.Origin : world.Origin - anchor.Origin, scale);
            if (group == "Scale") return Divided(world.Basis.Scale, scale);
            return MotionKeys.EulerNear(key!.InheritRotation ? anchor.Basis.Inverse() * world.Basis.Orthonormalized() : world.Basis, reference);
        }
        if (group == "Scale") return world.Basis.Scale;
        if (!entry.Data.Path.Enabled) return group == "Position" ? world.Origin : MotionKeys.EulerNear(world.Basis, reference);
        // A travel path gives the pose, the keys correct it.
        if (group == "Position") return AnimatedObjectManual(entry, group, _time) + world.Origin - entry.Node.GlobalPosition;
        var travel = entry.Node.RotationDegrees - AnimatedObjectManual(entry, group, _time);
        return MotionKeys.EulerNear(world.Basis, reference + travel) - travel;
    }

    ScalarAnimationCurve[] PoseCurves(Entry entry, string group)
    {
        var curves = AnimationBindings(entry.Data.Id).Where(b => b.Path.StartsWith("Transform." + group + ".", StringComparison.Ordinal)).Select(b => b.EnsureCurve()).ToArray();
        TransformLayerRuntime.Channel(entry.Data.TransformAnimation, group).Clear();
        return curves;
    }
    Vector3 PoseBase(Entry entry, string group) => group == "Position" ? Vector(entry.Data.Path.Enabled ? entry.Data.PathOffset : entry.Data.Position) : group == "Rotation" ? Vector(entry.Data.Rotation) : Vector(entry.Data.Scale, Vector3.One);
    static Vector3 CurveValue(ScalarAnimationCurve[] curves, double time, Vector3 fallback)
    { for (int i = 0; i < 3; i++) fallback[i] = (float)PropertyCurveRuntime.Evaluate(curves[i], time, fallback[i]); return fallback; }
    static void KeyPose(ScalarAnimationCurve[] curves, double time, Vector3 value, string interpolation = "Linear")
    { for (int i = 0; i < 3; i++) PropertyCurveRuntime.Upsert(curves[i], time, value[i]).Interpolation = interpolation; }

    /// <summary>Evaluates the scene at many times without refreshing the interface, and returns to the playhead.</summary>
    void WithoutRefresh(Action work)
    {
        bool rendering = _renderingFrames; double time = _time; _renderingFrames = true;
        try { work(); }
        finally { _renderingFrames = rendering; SceneAt(time); }
    }
    /// <summary>The scene at a time while keys are being written; the changes are not taken for values typed in the inspector.</summary>
    void SceneAt(double time) { _propertyEditBefore = null; SetTime(time); }

    /// <summary>Adds straight-line keys, leaving out those that a line between the others already gives.</summary>
    static int AddKeys(ScalarAnimationCurve[] curves, IReadOnlyList<double> times, IReadOnlyList<Vector3> values, double tolerance, string interpolation = "Linear")
    {
        var needed = interpolation == "Linear" ? MotionKeys.Needed(times, values, tolerance) : Enumerable.Range(0, times.Count).ToList();
        for (int axis = 0; axis < 3; axis++)
        {
            var added = needed.Select(i => new ScalarKeyData { Time = times[i], Value = values[i][axis], Interpolation = interpolation == "Auto" ? "Bezier" : interpolation }).ToList();
            curves[axis].Keys.AddRange(added); curves[axis].Keys.Sort((a, b) => a.Time.CompareTo(b.Time));
            if (interpolation == "Auto") foreach (var key in added) PropertyCurveRuntime.ApplyPreset(curves[axis], key.Id, "Auto");
        }
        return needed.Count;
    }

    /// <summary>Keys of two spaces are never blended: the last key before a hand-over holds.</summary>
    static void HoldBeforeHandOvers(ObjectData data)
    {
        if (data.Attachments.Count < 2) return;
        foreach (var pair in data.PropertyAnimation.Channels)
        {
            if (!pair.Key.StartsWith("Transform.", StringComparison.Ordinal)) continue;
            foreach (var attachment in data.Attachments)
            {
                ScalarKeyData? last = null;
                foreach (var key in pair.Value.Keys) if (key.Time < attachment.Time && (last == null || key.Time >= last.Time)) last = key;
                if (last != null && last.Interpolation != "Hold") last.Interpolation = "Hold";
            }
        }
    }

    /// <summary>Turns the attachment of the whole shot into one that starts at the beginning and can end later.</summary>
    void PrepareHandOvers(Entry entry)
    {
        if (entry.Data.Attachments.Count > 0) return;
        if (entry.Data.Parent is not { TargetId.Length: > 0 } parent) { entry.Data.Attachments.Add(new AttachmentKeyData()); entry.Data.Parent = null; return; }
        var offset = Vector(parent.OffsetPosition); var offsetBasis = Basis.FromEuler(Vector(parent.OffsetRotation) * Mathf.Pi / 180f);
        Vector3 basePosition = PoseBase(entry, "Position"), baseRotation = PoseBase(entry, "Rotation");
        var position = PoseCurves(entry, "Position"); var rotation = PoseCurves(entry, "Rotation");
        for (int i = 0; i < 3; i++) foreach (var key in position[i].Keys) key.Value += offset[i] - basePosition[i];
        Vector3 Turned(Vector3 euler, Vector3 near) => MotionKeys.EulerNear(offsetBasis * Basis.FromEuler((euler - baseRotation) * Mathf.Pi / 180f), near);
        var times = rotation.SelectMany(c => c.Keys).Select(k => k.Time).Distinct().OrderBy(t => t).ToList();
        if (times.Count > 0)
        {
            var old = rotation.Select(PropertyCurveRuntime.Copy).ToArray(); var near = Vector(parent.OffsetRotation);
            if (offsetBasis.IsEqualApprox(Basis.Identity)) for (int i = 0; i < 3; i++) foreach (var key in rotation[i].Keys) key.Value -= baseRotation[i];
            else
            {
                for (double t = FrameTime(times[0]); t < times[^1]; t = (Math.Round(t * _fps) + 1) / _fps) times.Add(t);
                foreach (var curve in rotation) curve.Keys.Clear();
                foreach (double t in times.Distinct().OrderBy(t => t)) KeyPose(rotation, t, near = Turned(CurveValue(old, t, baseRotation), near));
            }
        }
        entry.Data.Position = Array3(offset); entry.Data.PathOffset = Array3(offset); entry.Data.Rotation = parent.OffsetRotation.ToArray();
        entry.Data.Attachments.Add(new AttachmentKeyData { TargetId = parent.TargetId, BoneName = parent.BoneName, InheritRotation = parent.InheritRotation });
        entry.Data.Parent = null;
    }

    static void RemovePoseKeys(Entry entry, double from, double to, Func<ScalarKeyData, bool>? except = null)
    {
        foreach (var pair in entry.Data.PropertyAnimation.Channels)
            if (pair.Key.StartsWith("Transform.", StringComparison.Ordinal)) pair.Value.Keys.RemoveAll(k => k.Time >= from && k.Time < to && except?.Invoke(k) != true);
    }

    /// <summary>
    /// From a time on, something else holds the object. It keeps its world pose, unless a pose in the new space is given.
    /// Motion before the time is unchanged; "following" decides about the keys between it and the next hand-over.
    /// </summary>
    void HandOver(Entry entry, double time, AttachmentKeyData to, FollowingKeys following, Vector3? position = null, Vector3? rotation = null, double dropUntil = double.NaN, Func<ScalarKeyData, bool>? stale = null)
    {
        time = FrameTime(time); if (time < 0 || time > _duration + 1e-6) throw new ArgumentException(FormattableString.Invariant($"The hand-over time {time:0.###} s is outside the shot (0–{_duration:0.###} s)."));
        if (to.TargetId != "" && _entries.All(e => e.Data.Id != to.TargetId)) throw new ArgumentException("Unknown object to attach to: " + to.TargetId);
        PrepareHandOvers(entry); double end = AttachmentKeyData.NextTime(entry.Data.Attachments, time);
        if (WouldCreateParentCycle(entry.Data.Id, to.TargetId, time, end)) throw new ArgumentException(entry.Data.Name + " cannot be held by itself or by something it holds.");
        WithoutRefresh(() =>
        {
            SceneAt(time); var world = entry.Node.GlobalTransform;
            var curves = PoseGroups.ToDictionary(group => group, group => PoseCurves(entry, group));
            Vector3 oldScale = CurveValue(curves["Scale"], time, PoseBase(entry, "Scale"));
            // World poses of the motion that is to be kept, before anything changes.
            var kept = new List<(double Time, Transform3D World)>();
            if (following is FollowingKeys.KeepWorldPose or FollowingKeys.BakeWorldPose)
            {
                var times = curves.Values.SelectMany(c => c).SelectMany(c => c.Keys).Select(k => k.Time).Where(t => t > time && t < end).Distinct().ToList();
                double last = following == FollowingKeys.BakeWorldPose ? Math.Min(end - .5 / _fps, _duration) : times.DefaultIfEmpty(time).Max();
                if (following == FollowingKeys.BakeWorldPose || curves.Values.SelectMany(c => c).SelectMany(c => c.Keys).Any(k => k.Time >= time && k.Time < end && k.Interpolation is not ("Linear" or "Hold")))
                    for (double t = (Math.Floor(time * _fps + 1e-6) + 1) / _fps; t <= last + 1e-9; t = (Math.Round(t * _fps) + 1) / _fps) times.Add(t);
                foreach (double t in times.Distinct().OrderBy(t => t)) { SceneAt(t); kept.Add((t, entry.Node.GlobalTransform)); }
            }
            foreach (string group in PoseGroups)
            {
                var start = PoseBase(entry, group); if (group == "Scale" && curves[group].All(c => c.Keys.Count == 0)) continue;
                for (int i = 0; i < 3; i++) MotionKeys.Isolate(curves[group][i], time, double.PositiveInfinity, _fps, start[i]);
            }
            if (following != FollowingKeys.KeepValues) RemovePoseKeys(entry, time, double.IsNaN(dropUntil) ? end : dropUntil);
            else { RemovePoseKeys(entry, time, BitUp(time)); if (stale != null) RemovePoseKeys(entry, time, double.PositiveInfinity, key => !stale(key)); }
            entry.Data.Attachments.RemoveAll(k => Math.Abs(k.Time - time) <= PropertyCurveRuntime.TimeTolerance); to.Time = time; entry.Data.Attachments.Add(to); entry.Data.Attachments.Sort((a, b) => a.Time.CompareTo(b.Time));

            SceneAt(time);
            Vector3 turn = rotation ?? ManualForWorld(entry, "Rotation", world, CurveValue(curves["Rotation"], Math.Max(0, time - .5 / _fps), PoseBase(entry, "Rotation"))), size = ManualForWorld(entry, "Scale", world, default);
            KeyPose(curves["Position"], time, position ?? ManualForWorld(entry, "Position", world, default)); KeyPose(curves["Rotation"], time, turn);
            var sizes = new List<Vector3> { size }; var places = new List<Vector3>(); var turns = new List<Vector3>();
            foreach (var (t, pose) in kept)
            { SceneAt(t); places.Add(ManualForWorld(entry, "Position", pose, default)); turns.Add(turn = ManualForWorld(entry, "Rotation", pose, turn)); sizes.Add(ManualForWorld(entry, "Scale", pose, default)); }
            var later = kept.Select(k => k.Time).ToArray(); AddKeys(curves["Position"], later, places, 1e-5); AddKeys(curves["Rotation"], later, turns, 1e-3);
            if (curves["Scale"].Any(c => c.Keys.Count > 0) || sizes.Any(s => (s - oldScale).Length() > 1e-4f * oldScale.Length()))
            {
                if (curves["Scale"].All(c => c.Keys.Count == 0) && time > 0) KeyPose(curves["Scale"], 0, oldScale, "Hold");
                KeyPose(curves["Scale"], time, size); AddKeys(curves["Scale"], later, sizes.Skip(1).ToArray(), 1e-5);
            }
            HoldBeforeHandOvers(entry.Data); TidyHandOvers(entry.Data);
        });
    }
    static double BitUp(double time) => time + 1e-6;

    /// <summary>A hand-over to the same holder says nothing, and an object only ever in the world has none.</summary>
    static void TidyHandOvers(ObjectData data)
    {
        for (int i = data.Attachments.Count - 1; i > 0; i--) if (data.Attachments[i].SameSpace(data.Attachments[i - 1])) data.Attachments.RemoveAt(i);
        if (data.Attachments.Count == 1 && data.Attachments[0].TargetId == "") data.Attachments.Clear();
    }

    /// <summary>
    /// Takes hold of an object at a time, until another time when it returns to what held it before.
    /// Its own motion in between is dropped, because it follows the holder now; with keepMotion it is converted.
    /// </summary>
    void AttachAt(Entry entry, double time, AttachmentKeyData to, double? until = null, Vector3? position = null, Vector3? rotation = null, bool keepMotion = false)
    {
        time = FrameTime(time); PrepareHandOvers(entry);
        if (until is not { } finish) { HandOver(entry, time, to, keepMotion ? FollowingKeys.BakeWorldPose : FollowingKeys.Drop, position, rotation); return; }
        finish = FrameTime(finish); if (finish <= time) throw new ArgumentException("The object must be released after it is attached.");
        var before = AttachmentAt(entry.Data, finish)!.Copy(); before.Id = Guid.NewGuid().ToString("N");
        if (keepMotion) { HandOver(entry, time, to, FollowingKeys.BakeWorldPose, position, rotation); HandOver(entry, finish, before, FollowingKeys.KeepWorldPose); return; }
        // What follows the release is already in the space the object returns to, so its values stay.
        entry.Data.Attachments.RemoveAll(k => k.Time > time && k.Time <= finish);
        HandOver(entry, time, to, FollowingKeys.Drop, position, rotation, finish);
        HoldUntil(entry, finish); HandOver(entry, finish, before, FollowingKeys.KeepValues);
    }

    void ReleaseAt(Entry entry, double time)
    {
        time = FrameTime(time);
        if (string.IsNullOrEmpty(ParentIdAt(entry.Data, time))) throw new ArgumentException(FormattableString.Invariant($"{entry.Data.Name} is not attached to anything at {time:0.###} s."));
        HandOver(entry, time, new AttachmentKeyData(), FollowingKeys.KeepWorldPose);
    }

    AttachmentKeyData HandOverNear(Entry entry, double time) => entry.Data.Attachments.Where(k => k.Time > 0 && Math.Abs(k.Time - time) < .75 / _fps).MinBy(k => Math.Abs(k.Time - time))
        ?? throw new ArgumentException(FormattableString.Invariant($"{entry.Data.Name} has no hand-over at {time:0.###} s."));

    /// <summary>
    /// Moves a hand-over in time. The holder before it holds the object until the new time, the object continues from there
    /// without a jump, and the keys after it stay. Keys in between that were moved along with it are kept out of it.
    /// </summary>
    void MoveHandOver(Entry entry, AttachmentKeyData key, double to)
    {
        double from = key.Time, low = entry.Data.Attachments.Where(k => k.Time < from).Select(k => k.Time).DefaultIfEmpty(0).Max(), next = AttachmentKeyData.NextTime(entry.Data.Attachments, from);
        double first = low + 1 / _fps, last = Math.Min(next - 1 / _fps, _duration); if (first > last) return;
        to = FrameTime(Math.Clamp(FrameTime(to), first, last)); if (to == from) return;
        entry.Data.Attachments.Remove(key);
        // Later: the previous holder keeps the object longer. Earlier: its motion ends sooner.
        if (to > from) { RemovePoseKeys(entry, from, BitUp(to)); HoldUntil(entry, to); } else RemovePoseKeys(entry, from, BitUp(from));
        HandOver(entry, to, key, FollowingKeys.KeepValues, stale: k => k.Time < from); SettleHandOver(entry, next);
    }

    /// <summary>What comes after this time is in another space: the pose before it lasts until then, and no key is left on it.</summary>
    void HoldUntil(Entry entry, double time)
    {
        RemovePoseKeys(entry, time - 1e-6, BitUp(time));
        foreach (string group in PoseGroups) foreach (var curve in PoseCurves(entry, group)) if (curve.Keys.Where(k => k.Time < time).MaxBy(k => k.Time) is { } last) last.Interpolation = "Hold";
    }

    /// <summary>Removes the jump that a change before a hand-over leaves at it.</summary>
    void SettleHandOver(Entry entry, double time)
    {
        if (double.IsInfinity(time) || entry.Data.Attachments.FirstOrDefault(k => k.Time == time) is not { } key) return;
        entry.Data.Attachments.Remove(key); HoldUntil(entry, time); HandOver(entry, time, key, FollowingKeys.KeepValues);
    }

    /// <summary>Removes a hand-over: what held the object before it keeps holding it.</summary>
    void RemoveHandOver(Entry entry, AttachmentKeyData key)
    {
        double time = key.Time, next = AttachmentKeyData.NextTime(entry.Data.Attachments, time);
        if (time <= 0) { if (key.TargetId != "") HandOver(entry, 0, new AttachmentKeyData(), FollowingKeys.BakeWorldPose); return; }
        entry.Data.Attachments.Remove(key); RemovePoseKeys(entry, time, next); SettleHandOver(entry, next); TidyHandOvers(entry.Data); SceneAt(_time);
    }

    /// <summary>Objects held by one that is deleted stay where it carried them.</summary>
    void ReleaseFromDeleted(string deletedId)
    {
        foreach (var entry in _entries.Where(e => e.Data.Id != deletedId && e.Data.Attachments.Any(k => k.TargetId == deletedId)).ToArray())
            foreach (var key in entry.Data.Attachments.Where(k => k.TargetId == deletedId).ToArray()) HandOver(entry, key.Time, new AttachmentKeyData(), FollowingKeys.BakeWorldPose);
    }

    // ---- Keys moved in the dope sheet or the graph take their hand-over along ----
    readonly List<(string Object, string HandOver, double Time, HashSet<string> Pose, HashSet<string> Following)> _trackedHandOvers = new();
    static IEnumerable<ScalarKeyData> PoseKeys(ObjectData data) => data.PropertyAnimation.Channels.Where(c => c.Key.StartsWith("Transform.", StringComparison.Ordinal)).SelectMany(c => c.Value.Keys);
    void TrackHandOvers()
    {
        _trackedHandOvers.Clear();
        foreach (var entry in _entries) foreach (var key in entry.Data.Attachments.Where(k => k.Time > 0))
            _trackedHandOvers.Add((entry.Data.Id, key.Id, key.Time, PoseKeys(entry.Data).Where(k => Math.Abs(k.Time - key.Time) < 1e-6).Select(k => k.Id).ToHashSet(), PoseKeys(entry.Data).Where(k => k.Time > key.Time - 1e-6).Select(k => k.Id).ToHashSet()));
    }
    void FollowMovedKeys()
    {
        var tracked = _trackedHandOvers.ToArray(); _trackedHandOvers.Clear(); bool changed = false;
        foreach (var group in tracked.GroupBy(t => t.Object))
        {
            if (_entries.FirstOrDefault(e => e.Data.Id == group.Key) is not { } entry) continue;
            var moved = new List<(AttachmentKeyData Key, double To, HashSet<string> Following)>();
            foreach (var item in group)
            {
                var times = PoseKeys(entry.Data).Where(k => item.Pose.Contains(k.Id)).Select(k => k.Time).Distinct().ToArray();
                if (times.Length == 1 && Math.Abs(times[0] - item.Time) > 1e-6 && entry.Data.Attachments.FirstOrDefault(k => k.Id == item.HandOver) is { } key) moved.Add((key, times[0], item.Following));
            }
            foreach (var item in moved) entry.Data.Attachments.Remove(item.Key);
            foreach (var (key, to, following) in moved.OrderBy(m => m.To))
            {
                // Its own keys that were left before the new time, and keys of the previous holder after it, are in the wrong space.
                RemovePoseKeys(entry, to - 1e-6, BitUp(to)); RemovePoseKeys(entry, 0, to, k => !following.Contains(k.Id));
                foreach (string name in PoseGroups) foreach (var curve in PoseCurves(entry, name))
                    if (curve.Keys.Where(k => k.Time < to).MaxBy(k => k.Time) is { } last && (curve.Keys.Where(k => k.Time >= to).MinBy(k => k.Time) is not { } next || following.Contains(next.Id))) last.Interpolation = "Hold";
                HandOver(entry, to, key, FollowingKeys.KeepValues, stale: k => !following.Contains(k.Id)); changed = true;
            }
        }
        if (changed) { SceneAt(_time); RefreshAnimatedProperties(); RefreshAnimationWorkspace(); RefreshTimelineSize(); RefreshProjectDirtyState(); }
    }

    // ---- For agents ----
    JsonObject? McpHandOver(string kind, string id, JsonObject op)
    {
        var entry = _entries.FirstOrDefault(e => e.Data.Id == id) ?? throw new ArgumentException("Unknown object for " + kind + ": " + id);
        double time = McpNumber(op, "time"); double? until = op.ContainsKey("until") ? McpNumber(op, "until") : null;
        Vector3? Given(string key) => op[key] is JsonArray array ? array.Count == 3 ? new Vector3((float)array[0]!.GetValue<double>(), (float)array[1]!.GetValue<double>(), (float)array[2]!.GetValue<double>()) : throw new ArgumentException(key + " needs three numbers.") : null;
        if (kind == "attach_object")
        {
            string targetId = McpText(op, "targetId"), bone = op["bone"]?.GetValue<string>() ?? "", part = op["part"]?.GetValue<string>() ?? "";
            var target = _entries.FirstOrDefault(e => e.Data.Id == targetId) ?? throw new ArgumentException("Unknown object to attach to: " + targetId);
            var bones = target.Node is RiggedActor human ? human.PoseBoneNames : target.NativeTrack?.PoseBoneNames;
            if (bone != "" && bones?.Contains(bone) != true) throw new ArgumentException($"{target.Data.Name} has no bone {bone}." + (bones?.Count > 0 ? " Its bones: " + string.Join(", ", bones) : " It has no skeleton; use part or no bone."));
            if (part != "" && target.Node.GetNodeOrNull<Node3D>(part) == null) throw new ArgumentException($"{target.Data.Name} has no part {part}. Use a path returned by inspect_object.");
            AttachAt(entry, time, new AttachmentKeyData { TargetId = targetId, BoneName = bone, PartPath = part, InheritRotation = op["inheritRotation"]?.GetValue<bool>() ?? true }, until, Given("position"), Given("rotation"), op["keepMotion"]?.GetValue<bool>() ?? false);
        }
        else if (kind == "release_object") ReleaseAt(entry, time);
        else if (kind == "move_hand_over") MoveHandOver(entry, HandOverNear(entry, time), McpNumber(op, "to"));
        else RemoveHandOver(entry, HandOverNear(entry, time));
        return new JsonObject { ["op"] = kind, ["id"] = id, ["attachments"] = DescribeAttachments(entry) };
    }
    JsonArray DescribeAttachments(Entry entry) => new(entry.Data.Attachments.Select(k => (JsonNode)new JsonObject { ["time"] = k.Time, ["frame"] = Math.Round(k.Time * _fps, 3), ["targetId"] = k.TargetId, ["bone"] = k.BoneName, ["part"] = k.PartPath, ["inheritRotation"] = k.InheritRotation }).ToArray());
}
