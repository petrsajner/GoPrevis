using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace GoPrevis;

public partial class GoPrevisApp
{
    const string PropertyPoseBonePrefix = "Pose.Bones.";
    readonly Dictionary<string, (int Signature, ScalarAnimationCurve[] Curves)> _poseMigrationCache = new(StringComparer.Ordinal);
    readonly Dictionary<string, PropertyAnimationData> _propertyPoseBaselines = new(StringComparer.Ordinal);

    void CapturePropertyPoseBaseline(Entry entry)
    {
        _propertyPoseBaselines[entry.Data.Id] = new PropertyAnimationData
        { Channels = entry.Data.PropertyAnimation.Channels.Where(p => p.Key.StartsWith("Pose.", StringComparison.Ordinal))
            .ToDictionary(p => p.Key, p => PropertyCurveRuntime.Copy(p.Value), StringComparer.Ordinal) };
    }
    void ClearPropertyPoseChannels(Entry entry)
    {
        foreach (string path in entry.Data.PropertyAnimation.Channels.Keys.Where(p => p.StartsWith("Pose.", StringComparison.Ordinal)).ToArray())
            entry.Data.PropertyAnimation.Channels.Remove(path);
    }
    void RestorePropertyPoseBaseline(Entry entry)
    {
        if (!_propertyPoseBaselines.TryGetValue(entry.Data.Id, out var saved)) return;
        ClearPropertyPoseChannels(entry);
        foreach (var pair in saved.Channels) entry.Data.PropertyAnimation.Channels[pair.Key] = PropertyCurveRuntime.Copy(pair.Value);
    }

    IEnumerable<AnimationChannelBinding> PoseAnimationBindings(Entry entry)
    {
        for (int component = 0; component < 3; component++)
        {
            int axis = component;
            string path = "Pose.Root." + "XYZ"[axis];
            yield return BindProperty(entry.Data.Id, entry.Data.Name, "Pose corrections/Pelvis offset", path,
                "XYZ"[axis].ToString(), "m", entry.Data.PropertyAnimation,
                () => PoseAxisBase(entry, path, axis, null, _time),
                value => WritePropertyPoseBase(entry, null, axis, value), -10000, 10000,
                migrate: () => LegacyPoseCurves(entry, null)[axis]);
        }
        IEnumerable<string> names = entry.Node is RiggedActor actor ? actor.PoseBoneNames
            : entry.NativeTrack != null ? entry.NativeTrack.PoseBoneNames : Array.Empty<string>();
        foreach (string name in names.Distinct(StringComparer.Ordinal))
        {
            string bone = name;
            string label = entry.NativeTrack?.PoseBoneDisplayName(bone) ?? PoseBoneLabel(bone);
            for (int component = 0; component < 3; component++)
            {
                int axis = component;
                string path = PoseBonePropertyPath(bone, axis);
                yield return BindProperty(entry.Data.Id, entry.Data.Name, "Pose corrections/" + label + "/Rotation", path,
                    "XYZ"[axis].ToString(), "°", entry.Data.PropertyAnimation,
                    () => PoseAxisBase(entry, path, axis, bone, _time),
                    value => WritePropertyPoseBase(entry, bone, axis, value), -100000, 100000,
                    migrate: () => LegacyPoseCurves(entry, bone)[axis]);
            }
        }
    }

    static string PoseBonePropertyPath(string bone, int axis) => PropertyPoseBonePrefix + bone + ".Rotation." + "XYZ"[axis];
    static bool TryPoseBoneProperty(string path, out string bone, out int axis)
    {
        bone = ""; axis = -1;
        if (!path.StartsWith(PropertyPoseBonePrefix, StringComparison.Ordinal)) return false;
        int suffix = path.LastIndexOf(".Rotation.", StringComparison.Ordinal);
        if (suffix <= PropertyPoseBonePrefix.Length || path.Length != suffix + 11) return false;
        axis = "XYZ".IndexOf(path[^1]);
        if (axis < 0) return false;
        bone = path[PropertyPoseBonePrefix.Length..suffix];
        return true;
    }
    static Vector3 LegacyPoseEuler(Entry entry, string bone, double time)
    {
        entry.Data.PoseCorrections.Bones.TryGetValue(bone, out var keys);
        return PoseCorrectionRuntime.EvaluateRotation(keys, time).GetEuler() * (180f / Mathf.Pi);
    }
    static double PoseAxisBase(Entry entry, string path, int axis, string? bone, double time)
    {
        // A deliberately emptied split channel suppresses that legacy component.
        if (entry.Data.PropertyAnimation.Channels.ContainsKey(path)) return 0;
        return bone == null ? PoseCorrectionRuntime.EvaluateRoot(entry.Data.PoseCorrections, time)[axis]
            : LegacyPoseEuler(entry, bone, time)[axis];
    }
    void WritePropertyPoseBase(Entry entry, string? bone, int axis, double value)
    {
        var data = entry.Data.PoseCorrections;
        if (bone == null)
        {
            var root = PoseCorrectionRuntime.EvaluateRoot(data, _time); root[axis] = (float)value;
            if (_time > 0 && data.Root.Count == 0) TransformLayerRuntime.Upsert(data.Root, 0, Vector3.Zero);
            TransformLayerRuntime.Upsert(data.Root, _time, root);
            string path = "Pose.Root." + "XYZ"[axis];
            if (entry.Data.PropertyAnimation.Channels.TryGetValue(path, out var curve)) PropertyCurveRuntime.Upsert(curve, _time, value);
        }
        else
        {
            var angles = LegacyPoseEuler(entry, bone, _time); angles[axis] = (float)value;
            if (!data.Bones.TryGetValue(bone, out var keys)) data.Bones[bone] = keys = new();
            if (_time > 0 && keys.Count == 0) PoseCorrectionRuntime.UpsertRotation(keys, 0, Quaternion.Identity);
            PoseCorrectionRuntime.UpsertRotation(keys, _time, Quaternion.FromEuler(angles * (Mathf.Pi / 180f)));
            string path = PoseBonePropertyPath(bone, axis);
            if (entry.Data.PropertyAnimation.Channels.TryGetValue(path, out var curve)) PropertyCurveRuntime.Upsert(curve, _time, value);
        }
    }

    ScalarAnimationCurve[] LegacyPoseCurves(Entry entry, string? bone)
    {
        var data = entry.Data.PoseCorrections;
        var hash = new HashCode(); hash.Add(_fps);
        var authored = new List<(double Time, Vector3 Value, KeyInterpolationData? Interp)>(); var reached = new HashSet<double>();
        if (bone == null)
        {
            foreach (var key in data.Root.Where(k => double.IsFinite(k.Time) && k.Time >= 0).OrderBy(k => k.Time))
            {
                hash.Add(key.Time); foreach (float value in key.Value ?? Array.Empty<float>()) hash.Add(value);
                PoseInterpolationHash(ref hash, key.Interpolation);
                authored.Add((key.Time, Vector(key.Value ?? Array.Empty<float>()), key.Interpolation));
            }
        }
        else
        {
            data.Bones.TryGetValue(bone, out var keys);
            foreach (var key in (keys ?? new()).Where(PoseCorrectionRuntime.ValidRotation).OrderBy(k => k.Time))
            {
                hash.Add(key.Time); foreach (float value in key.Rotation ?? Array.Empty<float>()) hash.Add(value);
                PoseInterpolationHash(ref hash, key.Interpolation);
                var r = key.Rotation!;
                var q = new Quaternion(r[0], r[1], r[2], r[3]).Normalized();
                var deg = q.GetEuler() * (180f / Mathf.Pi);
                authored.Add((key.Time, deg, key.Interpolation)); if (OfReach(key.Id)) { reached.Add(key.Time); hash.Add(key.Time); }
            }
        }
        string cacheId = entry.Data.Id + "/" + (bone == null ? "root-offset" : "bone/" + bone);
        int signature = hash.ToHashCode();
        if (_poseMigrationCache.TryGetValue(cacheId, out var cached) && cached.Signature == signature) return cached.Curves;
        var curves = new[] { new ScalarAnimationCurve(), new ScalarAnimationCurve(), new ScalarAnimationCurve() };
        if (authored.Count > 0)
        {
            // Keep ONLY the user's authored pose keyframe times (never bake every frame into the Dope sheet / Graph!).
            var unwrapped = new List<(double Time, double[] Value, KeyInterpolationData? Interp)>(authored.Count);
            double[]? previous = null;
            foreach (var item in authored)
            {
                var xyz = new[] { (double)item.Value.X, item.Value.Y, item.Value.Z };
                if (bone != null && previous != null)
                    for (int axis = 0; axis < 3; axis++) xyz[axis] = previous[axis] + WrapPoseDegrees(xyz[axis] - previous[axis]);
                unwrapped.Add((item.Time, xyz, item.Interp));
                previous = xyz;
            }
            for (int axis = 0; axis < 3; axis++)
            {
                for (int i = 0; i < unwrapped.Count; i++)
                {
                    var sample = unwrapped[i];
                    var key = PropertyCurveRuntime.Upsert(curves[axis], sample.Time, sample.Value[axis]);
                    key.Id = (reached.Contains(sample.Time) ? ReachKeyId : "") + "legacy-pose:" + (bone ?? "Root offset") + ":" + axis + ":" + sample.Time.ToString("R", CultureInfo.InvariantCulture);
                    string mode = sample.Interp?.Mode ?? "Linear";
                    key.Interpolation = mode == "Curved" ? "Bezier" : mode;
                    if (key.Interpolation == "Bezier" && i + 1 < unwrapped.Count && sample.Interp != null)
                    {
                        var nextSample = unwrapped[i + 1];
                        double dt = nextSample.Time - sample.Time;
                        double dy = nextSample.Value[axis] - sample.Value[axis];
                        var c1 = sample.Interp.Control1 ?? new[] { 0.33f, 0.33f };
                        var c2 = sample.Interp.Control2 ?? new[] { 0.67f, 0.67f };
                        double w1 = Math.Clamp(c1[0], 1e-3, 1), w2 = Math.Clamp(1 - c2[0], 1e-3, 1);
                        key.OutWeight = w1;
                        key.OutSlope = dt > 1e-6 ? dy * c1[1] / (dt * w1) : 0;
                        var nextKey = PropertyCurveRuntime.Upsert(curves[axis], nextSample.Time, nextSample.Value[axis]);
                        nextKey.Id = (reached.Contains(nextSample.Time) ? ReachKeyId : "") + "legacy-pose:" + (bone ?? "Root offset") + ":" + axis + ":" + nextSample.Time.ToString("R", CultureInfo.InvariantCulture);
                        nextKey.InWeight = w2;
                        nextKey.InSlope = dt > 1e-6 ? dy * (1 - c2[1]) / (dt * w2) : 0;
                    }
                }
            }
        }
        _poseMigrationCache[cacheId] = (signature, curves);
        return curves;
    }
    static void PoseInterpolationHash(ref HashCode hash, KeyInterpolationData? interpolation)
    {
        if (interpolation == null) return;
        hash.Add(interpolation.Mode);
        foreach (float value in interpolation.Control1 ?? Array.Empty<float>()) hash.Add(value);
        foreach (float value in interpolation.Control2 ?? Array.Empty<float>()) hash.Add(value);
    }
    static double WrapPoseDegrees(double value) => value - 360 * Math.Floor((value + 180) / 360);

    PoseCorrectionAnimationData EvaluatedPropertyPose(Entry entry, double time)
    {
        var original = entry.Data.PoseCorrections;
        var channels = entry.Data.PropertyAnimation.Channels;
        var rotations = channels.Keys.Where(path => TryPoseBoneProperty(path, out _, out _))
            .Select(path => { TryPoseBoneProperty(path, out string name, out _); return name; }).Distinct(StringComparer.Ordinal).ToArray();
        bool root = channels.Keys.Any(path => path is "Pose.Root.X" or "Pose.Root.Y" or "Pose.Root.Z");
        if (!root && rotations.Length == 0) return original;
        var evaluated = new PoseCorrectionAnimationData
        { Bones = new Dictionary<string, List<PoseCorrectionKeyData>>(original.Bones, StringComparer.Ordinal), Root = original.Root };
        if (root)
        {
            Vector3 offset = PoseCorrectionRuntime.EvaluateRoot(original, time);
            for (int axis = 0; axis < 3; axis++)
                if (channels.TryGetValue("Pose.Root." + "XYZ"[axis], out var curve)) offset[axis] = (float)PropertyCurveRuntime.Evaluate(curve, time, 0);
            evaluated.Root = new() { new TransformKeyData { Id = "property-pose-root", Time = time, Value = new[] { offset.X, offset.Y, offset.Z } } };
        }
        foreach (string bone in rotations)
        {
            Vector3 angles = LegacyPoseEuler(entry, bone, time);
            for (int axis = 0; axis < 3; axis++)
                if (channels.TryGetValue(PoseBonePropertyPath(bone, axis), out var curve)) angles[axis] = (float)PropertyCurveRuntime.Evaluate(curve, time, 0);
            Quaternion delta = Quaternion.FromEuler(angles * (Mathf.Pi / 180f)).Normalized();
            evaluated.Bones[bone] = new() { new PoseCorrectionKeyData { Id = "property-pose:" + bone, Time = time, Rotation = PoseCorrectionRuntime.Values(delta) } };
        }
        return evaluated;
    }

    /// <summary>Call after legacy IK/pose writes, before SetTime reevaluates the figure.</summary>
    void SyncPropertyPoseEdits(Entry entry, IEnumerable<string>? bones = null, bool includeRoot = true)
    {
        var channels = entry.Data.PropertyAnimation.Channels;
        if (includeRoot)
        {
            Vector3 value = PoseCorrectionRuntime.EvaluateRoot(entry.Data.PoseCorrections, _time);
            for (int axis = 0; axis < 3; axis++)
                if (channels.TryGetValue("Pose.Root." + "XYZ"[axis], out var curve)) PropertyCurveRuntime.Upsert(curve, _time, value[axis]);
        }
        foreach (string bone in bones ?? entry.Data.PoseCorrections.Bones.Keys)
        {
            Vector3 angles = LegacyPoseEuler(entry, bone, _time);
            for (int axis = 0; axis < 3; axis++)
            {
                if (!channels.TryGetValue(PoseBonePropertyPath(bone, axis), out var curve)) continue;
                double previous = PropertyCurveRuntime.Evaluate(curve, _time, angles[axis]);
                double value = previous + WrapPoseDegrees(angles[axis] - previous);
                PropertyCurveRuntime.Upsert(curve, _time, value);
            }
        }
    }
}
