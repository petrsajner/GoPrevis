using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

namespace GoPrevis;

/// <summary>Writes calculated motion from a file into the transform keys of objects and cameras, one section and channel at a time.</summary>
public partial class GoPrevisApp
{
    sealed class MotionImportOptions
    {
        /// <summary>Section of the shot to replace, in seconds; without it the time the samples cover.</summary>
        public double? Start, End;
        /// <summary>Seconds added to the times of the file.</summary>
        public double Offset;
        public HashSet<string> Channels = new(PoseGroups);
        /// <summary>Largest deviation in metres and degrees when keys on a straight line are left out; 0 keeps every sample.</summary>
        public double Tolerance = 1e-5, ToleranceDegrees = 1e-3;
    }

    /// <summary>The track of an object: by its ID, or by a name that only one item has.</summary>
    string? MotionTargetId(string track)
    {
        if (_entries.Any(e => e.Data.Id == track) || _cameras.Any(c => c.Id == track)) return track;
        var named = _entries.Where(e => e.Data.Name == track).Select(e => e.Data.Id).Concat(_cameras.Where(c => c.Name == track).Select(c => c.Id)).ToArray();
        return named.Length == 1 ? named[0] : null;
    }

    JsonArray ImportMotionFile(string path, string? onlyId, string? trackId, MotionImportOptions options)
    {
        var file = MotionFile.Load(path, _fps); var work = new List<(MotionTrack Track, string Id)>();
        if (onlyId != null)
        {
            var track = trackId != null ? file.Tracks.FirstOrDefault(t => t.Id == trackId) ?? throw new ArgumentException($"The file has no track {trackId}. Its tracks: {string.Join(", ", file.Tracks.Select(t => t.Id))}")
                : file.Tracks.FirstOrDefault(t => MotionTargetId(t.Id) == onlyId) ?? (file.Tracks.Count == 1 ? file.Tracks[0] : throw new ArgumentException($"No track of the file belongs to {onlyId}. Name one with track: {string.Join(", ", file.Tracks.Select(t => t.Id))}"));
            work.Add((track, onlyId));
        }
        else
        {
            var unknown = file.Tracks.Where(t => MotionTargetId(t.Id) == null).Select(t => t.Id).ToArray();
            if (unknown.Length > 0) throw new ArgumentException("No single object or camera has the ID or name of these tracks: " + string.Join(", ", unknown));
            work.AddRange(file.Tracks.Select(t => (t, MotionTargetId(t.Id)!)));
        }
        // World motion of a held object depends on its holder, so holders come first.
        int Depth(string id, HashSet<string> seen) => !seen.Add(id) || _entries.FirstOrDefault(e => e.Data.Id == id) is not { } entry ? 0
            : 1 + entry.Data.Attachments.Select(k => k.TargetId).Append(entry.Data.Parent?.TargetId ?? "").Where(t => t != "").Select(t => Depth(t, new HashSet<string>(seen))).DefaultIfEmpty(0).Max();
        var report = new JsonArray();
        foreach (var (track, id) in work.OrderBy(w => Depth(w.Id, new HashSet<string>()))) report.Add(ImportTrack(track, id, file, options));
        return report;
    }

    JsonObject ImportTrack(MotionTrack track, string id, MotionFile file, MotionImportOptions options)
    {
        var entry = _entries.FirstOrDefault(e => e.Data.Id == id); var camera = _cameras.FirstOrDefault(c => c.Id == id);
        if (entry == null && camera == null) throw new ArgumentException("Unknown object or camera for import_motion: " + id);
        string name = entry?.Data.Name ?? camera!.Name; bool looks = camera != null || entry!.Data.Light != null;
        var all = track.Times.Select(t => FrameTime(t + options.Offset)).ToArray();
        double from = options.Start is { } s ? FrameTime(s) : Math.Max(0, all[0]), to = options.End is { } e2 ? FrameTime(e2) : all[^1];
        if (to < from) throw new ArgumentException("The end of the section is before its start.");
        int[] used = Enumerable.Range(0, all.Length).Where(i => all[i] >= from - 1e-6 && all[i] <= to + 1e-6).ToArray();
        if (used.Length == 0) throw new ArgumentException(FormattableString.Invariant($"{name}: the file has samples from {all[0]:0.###} to {all[^1]:0.###} s, none of them between {from:0.###} and {to:0.###} s."));
        double[] times = used.Select(i => all[i]).ToArray(); var rotations = looks ? track.LookRotations : track.Rotations;
        var groups = PoseGroups.Where(g => options.Channels.Contains(g) && (g == "Position" ? track.Positions != null : g == "Rotation" ? rotations != null : track.Scales != null)).ToArray();
        if (groups.Length == 0) throw new ArgumentException($"{name}: the track has none of the requested channels.");
        if (entry?.Data.Parent != null) PrepareHandOvers(entry);
        if (camera != null) EnsureCameraAnimation(camera);

        ScalarAnimationCurve[] Curves(string group)
        {
            if (entry != null) return PoseCurves(entry, group);
            var curves = AnimationBindings(id).Where(b => b.Path.StartsWith("Transform." + group + ".", StringComparison.Ordinal)).Select(b => b.EnsureCurve()).ToArray();
            TransformLayerRuntime.Channel(camera!.Animation, group).Clear(); return curves;
        }
        Vector3 Base(string group) => entry != null ? PoseBase(entry, group) : group == "Position" ? camera!.BasePosition : group == "Rotation" ? camera!.BaseRotation : camera!.BaseScale;
        var values = groups.ToDictionary(g => g, _ => new Vector3[times.Length]); var turnCurves = groups.Contains("Rotation") ? Curves("Rotation") : null;
        Vector3 near = turnCurves == null ? default : CurveValue(turnCurves, from, Base("Rotation"));
        bool convert = track.World && entry != null && (entry.Data.Path.Enabled || entry.Data.Attachments.Any(k => k.TargetId != ""));
        void Fill()
        {
            for (int n = 0; n < used.Length; n++)
            {
                int i = used[n]; var turn = rotations == null ? Basis.Identity : new Basis(rotations[i]);
                if (convert) SceneAt(times[n]);
                var world = convert ? new Transform3D(turn.ScaledLocal(track.Scales?[i] ?? Vector3.One), track.Positions?[i] ?? Vector3.Zero) : default;
                foreach (string group in groups)
                {
                    values[group][n] = convert ? ManualForWorld(entry!, group, world, near) : group == "Position" ? track.Positions![i] : group == "Scale" ? track.Scales![i] : MotionKeys.EulerNear(turn, near);
                    if (group == "Rotation") near = values[group][n];
                }
            }
        }
        if (convert) WithoutRefresh(Fill); else Fill();

        var result = new JsonObject { ["op"] = "import_motion", ["id"] = id, ["track"] = track.Id, ["start"] = from, ["end"] = to, ["samples"] = times.Length };
        var keys = new JsonObject();
        foreach (string group in groups)
        {
            var curves = Curves(group); var old = curves.Select(PropertyCurveRuntime.Copy).ToArray(); var fallback = Base(group);
            var (keyTimes, keyValues) = group == "Rotation" && track.Interpolation == "Linear" ? TurnsOnFrames(times, values[group]) : (times, values[group]);
            for (int axis = 0; axis < 3; axis++) { MotionKeys.Isolate(curves[axis], from, to, _fps, fallback[axis]); curves[axis].Keys.RemoveAll(k => k.Time >= from - 1e-6 && k.Time <= to + 1e-6); }
            keys[group.ToLowerInvariant()] = AddKeys(curves, keyTimes, keyValues, group == "Rotation" ? options.ToleranceDegrees : options.Tolerance, track.Interpolation);
            // How far the new section is from the motion around it, at its two ends.
            double Step(double time, Vector3 value) => group == "Rotation" ? Mathf.RadToDeg(new Quaternion(Basis.FromEuler(CurveValue(old, time, fallback) * Mathf.Pi / 180)).AngleTo(new Quaternion(Basis.FromEuler(value * Mathf.Pi / 180)))) : CurveValue(old, time, fallback).DistanceTo(value);
            if (group == "Position") result["jumpMetres"] = new JsonArray(Math.Round(Step(times[0], keyValues[0]), 5), Math.Round(Step(times[^1], keyValues[^1]), 5));
            if (group == "Rotation") result["jumpDegrees"] = new JsonArray(Math.Round(Step(times[0], keyValues[0]), 3), Math.Round(Step(times[^1], keyValues[^1]), 3));
        }
        result["keys"] = keys;
        result["readAs"] = FormattableString.Invariant($"{file.MetresPerUnit} m per unit, {(file.ZUp ? "z-up" : "y-up")}, {file.Fps:0.###} fps, {(track.World ? "world" : "local")} space, {track.Interpolation.ToLowerInvariant()}, quaternions {(file.ScalarFirst ? "wxyz" : "xyzw")}");
        if (camera != null && (CameraPositionControlled(camera) || CameraRotationControlled(camera))) result["note"] = "A camera movement or tracking controls this camera; the imported keys apply once it is turned off.";
        if (entry != null) HoldBeforeHandOvers(entry.Data);
        SceneAt(_time); return result;
    }

    /// <summary>
    /// Between two rotations the shortest turn is meant, which Euler keys follow only approximately.
    /// Where they would differ, the frames in between get keys of their own.
    /// </summary>
    (double[] Times, Vector3[] Values) TurnsOnFrames(double[] times, Vector3[] turns)
    {
        var outTimes = new List<double> { times[0] }; var outTurns = new List<Vector3> { turns[0] };
        static Quaternion Q(Vector3 euler) => new(Basis.FromEuler(euler * Mathf.Pi / 180f));
        for (int i = 1; i < times.Length; i++)
        {
            Vector3 last = outTurns[^1], next = MotionKeys.EulerNear(Basis.FromEuler(turns[i] * Mathf.Pi / 180f), last);
            Quaternion a = Q(last), b = Q(next); double length = times[i] - times[i - 1];
            if (length > 1 / _fps + 1e-6 && new[] { .25f, .5f, .75f }.Any(w => a.Slerp(b, w).AngleTo(Q(last.Lerp(next, w))) > .001f))
                for (double t = (Math.Floor(times[i - 1] * _fps + 1e-6) + 1) / _fps; t < times[i] - 1e-6; t = (Math.Round(t * _fps) + 1) / _fps)
                { outTimes.Add(t); outTurns.Add(MotionKeys.EulerNear(new Basis(a.Slerp(b, (float)((t - times[i - 1]) / length))), outTurns[^1])); }
            outTimes.Add(times[i]); outTurns.Add(MotionKeys.EulerNear(new Basis(b), outTurns[^1]));
        }
        return (outTimes.ToArray(), outTurns.ToArray());
    }

    JsonArray McpImportMotion(string id, JsonObject op)
    {
        string path = McpText(op, "file");
        if (!Path.IsPathRooted(path) && !string.IsNullOrEmpty(_projectPath)) path = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_projectPath))!, path);
        if (!File.Exists(path)) throw new FileNotFoundException("Motion file not found: " + path);
        var options = new MotionImportOptions();
        if (op.ContainsKey("start")) options.Start = McpNumber(op, "start"); if (op.ContainsKey("end")) options.End = McpNumber(op, "end"); if (op.ContainsKey("timeOffset")) options.Offset = McpNumber(op, "timeOffset");
        if (op.ContainsKey("tolerance")) options.Tolerance = McpNumber(op, "tolerance"); if (op.ContainsKey("toleranceDegrees")) options.ToleranceDegrees = McpNumber(op, "toleranceDegrees");
        if (op["channels"] is JsonArray channels)
            options.Channels = channels.Select(c => PoseGroups.FirstOrDefault(g => g.Equals(c!.GetValue<string>(), StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException("Channels are position, rotation and scale.")).ToHashSet();
        return ImportMotionFile(path, id == "scene" ? null : id, op["track"]?.GetValue<string>(), options);
    }

    /// <summary>File › Import object motion: one track goes to the selected item, more go to the items they name.</summary>
    void ImportObjectMotion()
    {
        if (OperationRunning()) return;
        ChooseFile("Import object motion", FileDialog.FileModeEnum.OpenFile, new[] { "*.json ; Object motion" }, path =>
        {
            var file = MotionFile.Load(path, _fps); string? selected = _selected?.Data.Id ?? _selectedCamera?.Id;
            string? only = file.Tracks.Count == 1 && MotionTargetId(file.Tracks[0].Id) == null ? selected ?? throw new ArgumentException("Select the object that should get the motion.") : null;
            var before = Snapshot(); string? camera = _selectedCamera?.Id;
            try { StopHistoryPlayback(); ImportMotionFile(path, only, null, new MotionImportOptions()); }
            catch { Restore(before, "", true); RestoreInteractionSelection(selected, camera); throw; }
            PushUndoSnapshot(before); RefreshAnimatedProperties(); RefreshAnimationWorkspace(); RefreshTimelineSize(); RefreshProjectDirtyState();
            Status($"Imported motion of {file.Tracks.Count} item(s) from {Path.GetFileName(path)} · Ctrl+Z restores the previous keys.");
        }, purpose: "motion");
    }
}
