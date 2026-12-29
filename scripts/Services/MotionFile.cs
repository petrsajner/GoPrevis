using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace GoPrevis;

/// <summary>Timed transforms of one object, already in metres, Y up and seconds of the shot.</summary>
public sealed class MotionTrack
{
    public string Id = "";
    public bool World = true;
    public string Interpolation = "Linear";
    public double[] Times = Array.Empty<double>();
    public Vector3[]? Positions, Scales;
    public Quaternion[]? Rotations;
    /// <summary>Cameras and lights look along their own -Z in every convention, so only the world axes are converted for them.</summary>
    public Quaternion[]? LookRotations;
}

/// <summary>
/// Motion calculated elsewhere, for example in Blender: a JSON file that states its units, axes, time base,
/// space and interpolation. The format is described in docs/MCP-AGENT-GUIDE.md.
/// </summary>
public sealed class MotionFile
{
    public double Fps;
    public double MetresPerUnit = 1;
    public bool ZUp, ScalarFirst;
    public List<MotionTrack> Tracks = new();

    public static MotionFile Load(string path, double projectFps)
    {
        try { return Parse(File.ReadAllBytes(path), projectFps); }
        catch (JsonException error) { throw new FormatException($"{Path.GetFileName(path)} is not valid JSON: {error.Message}"); }
        catch (Exception error) when (error is InvalidOperationException or KeyNotFoundException or FormatException) { throw new FormatException($"{Path.GetFileName(path)}: {error.Message}"); }
    }

    public static MotionFile Parse(ReadOnlyMemory<byte> json, double projectFps)
    {
        if (json.Span.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) json = json[3..];
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new FormatException("The file must hold one JSON object with 'tracks'.");
        string Word(JsonElement owner, string key, string fallback) => owner.TryGetProperty(key, out var value) ? value.ToString().Trim().ToLowerInvariant() : fallback;
        double Number(JsonElement owner, string key, double fallback) => owner.TryGetProperty(key, out var value) ? value.GetDouble() : fallback;

        var file = new MotionFile { Fps = Number(root, "fps", projectFps) };
        if (!(file.Fps > 0)) throw new FormatException("fps must be positive.");
        file.Fps = FrameRates.Exact(file.Fps);
        string units = Word(root, "units", "m");
        file.MetresPerUnit = units switch { "m" => 1, "cm" => .01, "mm" => .001, "in" => .0254, "ft" => .3048,
            _ => double.TryParse(units, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double metres) && metres > 0 ? metres : throw new FormatException("units must be m, cm, mm, in, ft or the number of metres in one unit, not '" + units + "'.") };
        file.ZUp = Word(root, "axes", "y-up") switch { "y-up" => false, "z-up" => true, var other => throw new FormatException("axes must be y-up (GoPrevis, glTF) or z-up (Blender), not '" + other + "'.") };
        file.ScalarFirst = Word(root, "quaternionOrder", "xyzw") switch { "xyzw" => false, "wxyz" => true, var other => throw new FormatException("quaternionOrder must be xyzw or wxyz, not '" + other + "'.") };
        double firstFrame = Number(root, "firstFrame", 0), startTime = Number(root, "startTime", 0);
        string space = Word(root, "space", "world"), interpolation = Word(root, "interpolation", "linear");

        if (!root.TryGetProperty("tracks", out var tracks) || tracks.ValueKind != JsonValueKind.Array || tracks.GetArrayLength() == 0) throw new FormatException("The file has no 'tracks'.");
        foreach (var item in tracks.EnumerateArray())
        {
            string id = item.TryGetProperty("id", out var name) ? name.ToString() : throw new FormatException("Every track needs the 'id' of its object.");
            var track = new MotionTrack { Id = id, World = Word(item, "space", space) switch { "world" => true, "local" => false, var other => throw new FormatException($"Track {id}: space must be world or local, not '{other}'.") },
                Interpolation = Mode(Word(item, "interpolation", interpolation)) };
            var rows = item.TryGetProperty("samples", out var samples) ? samples.EnumerateArray().ToArray() : null;
            JsonElement[]? Column(string row, string column)
            {
                if (rows == null) return item.TryGetProperty(column, out var list) ? list.EnumerateArray().ToArray() : null;
                int filled = rows.Count(r => r.TryGetProperty(row, out _));
                if (filled == 0) return null;
                return filled == rows.Length ? rows.Select(r => r.GetProperty(row)).ToArray() : throw new FormatException($"Track {id}: '{row}' is missing in {rows.Length - filled} of {rows.Length} samples.");
            }
            double[]? frames = Column("frame", "frames")?.Select(v => v.GetDouble()).ToArray(), times = Column("time", "times")?.Select(v => v.GetDouble()).ToArray();
            times ??= frames?.Select(f => (f - firstFrame) / file.Fps).ToArray() ?? throw new FormatException($"Track {id} needs a frame or a time for every sample.");
            float[][]? Values(string row, string column, int size) => Column(row, column)?.Select((v, i) =>
            {
                var numbers = v.EnumerateArray().Select(n => (float)n.GetDouble()).ToArray();
                return numbers.Length == size && numbers.All(float.IsFinite) ? numbers : throw new FormatException($"Track {id}, sample {i}: {row} needs {size} finite numbers.");
            }).ToArray();
            var positions = Values("position", "positions", 3); var rotations = Values("rotation", "rotations", 4); var scales = Values("scale", "scales", 3);
            foreach (var (label, count) in new[] { ("positions", positions?.Length), ("rotations", rotations?.Length), ("scales", scales?.Length) })
                if (count.HasValue && count != times.Length) throw new FormatException($"Track {id}: {count} {label} for {times.Length} times.");
            if (positions == null && rotations == null && scales == null) throw new FormatException($"Track {id} has no position, rotation or scale.");

            // Samples may come in any order; of two at one time the later one counts.
            int[] order = Enumerable.Range(0, times.Length).GroupBy(i => times[i]).OrderBy(g => g.Key).Select(g => g.Last()).ToArray();
            track.Times = order.Select(i => startTime + times[i]).ToArray();
            if (track.Times.Any(t => !double.IsFinite(t))) throw new FormatException($"Track {id} has a time that is not a number.");
            track.Positions = positions == null ? null : order.Select(i => Point(positions[i], file.ZUp) * (float)file.MetresPerUnit).ToArray();
            track.Scales = scales == null ? null : order.Select(i => file.ZUp ? new Vector3(scales[i][0], scales[i][2], scales[i][1]) : new Vector3(scales[i][0], scales[i][1], scales[i][2])).ToArray();
            if (rotations != null)
            {
                track.Rotations = order.Select(i => Turn(rotations[i], file.ZUp, file.ScalarFirst)).ToArray();
                track.LookRotations = file.ZUp ? track.Rotations.Select(q => (q * new Quaternion(Vector3.Right, -Mathf.Pi / 2)).Normalized()).ToArray() : track.Rotations;
            }
            file.Tracks.Add(track);
        }
        return file;
    }

    static string Mode(string text) => text switch
    {
        "linear" => "Linear", "step" or "hold" or "constant" => "Hold", "bezier" or "auto" or "smooth" => "Auto", "ease" or "ease in/out" => "Ease in/out",
        _ => throw new FormatException("interpolation must be linear, step, bezier or ease, not '" + text + "'.")
    };
    static Vector3 Point(float[] v, bool zUp) => zUp ? new Vector3(v[0], v[2], -v[1]) : new Vector3(v[0], v[1], v[2]);
    static Quaternion Turn(float[] v, bool zUp, bool scalarFirst)
    {
        var (x, y, z, w) = scalarFirst ? (v[1], v[2], v[3], v[0]) : (v[0], v[1], v[2], v[3]);
        var q = zUp ? new Quaternion(x, z, -y, w) : new Quaternion(x, y, z, w);
        return q.LengthSquared() > 1e-12f ? q.Normalized() : throw new FormatException("A rotation quaternion has zero length.");
    }
}

/// <summary>Euler keys from rotations without needless turns, and the removal of keys a straight line already gives.</summary>
public static class MotionKeys
{
    /// <summary>The Euler degrees (GoPrevis order) of a rotation closest to the previous ones, including turns above 360°.</summary>
    public static Vector3 EulerNear(Basis basis, Vector3 reference)
    {
        var first = basis.Orthonormalized().GetEuler() * (180f / Mathf.Pi);
        var second = new Vector3(180 - first.X, first.Y + 180, first.Z + 180);
        Vector3 Near(Vector3 value) { for (int i = 0; i < 3; i++) value[i] = reference[i] + Mathf.Wrap(value[i] - reference[i], -180f, 180f); return value; }
        first = Near(first); second = Near(second);
        return (second - reference).LengthSquared() < (first - reference).LengthSquared() - 1e-3f ? second : first;
    }

    /// <summary>Indices of the keys needed so that straight lines stay within the tolerance of every sample.</summary>
    public static List<int> Needed(IReadOnlyList<double> times, IReadOnlyList<Vector3> values, double tolerance)
    {
        if (times.Count < 3 || tolerance <= 0) return Enumerable.Range(0, times.Count).ToList();
        var keep = new SortedSet<int> { 0, times.Count - 1 }; var open = new Stack<(int From, int To)>(); open.Push((0, times.Count - 1));
        while (open.Count > 0)
        {
            var (from, to) = open.Pop(); int worst = -1; double error = tolerance;
            for (int i = from + 1; i < to; i++)
            {
                var gap = values[i] - values[from].Lerp(values[to], (float)((times[i] - times[from]) / (times[to] - times[from])));
                double distance = Math.Max(Math.Abs(gap.X), Math.Max(Math.Abs(gap.Y), Math.Abs(gap.Z)));
                if (distance > error) { error = distance; worst = i; }
            }
            if (worst < 0) continue;
            keep.Add(worst); open.Push((from, worst)); open.Push((worst, to));
        }
        return keep.ToList();
    }

    /// <summary>
    /// Keeps the shape of a curve outside a section that is about to be replaced: the segments that reach into it
    /// end one frame before and start one frame after it with the values they had there.
    /// </summary>
    public static void Isolate(ScalarAnimationCurve curve, double from, double to, double fps, double baseValue)
    {
        var old = PropertyCurveRuntime.Copy(curve); double Value(double time) => PropertyCurveRuntime.Evaluate(old, time, baseValue);
        var keys = PropertyCurveRuntime.OrderedKeys(old); double step = 1 / fps; const double Near = 1e-6;
        var before = keys.LastOrDefault(k => k.Time < from - Near); var inside = keys.FirstOrDefault(k => k.Time >= from - Near);
        double Frame(double time, int offset) => Math.Round(time * fps + offset) / fps;
        void Bake(double first, double last) { for (double t = first; t <= last + Near; t = Frame(t, 1)) PropertyCurveRuntime.Upsert(curve, t, Value(t)); }
        bool Straight(ScalarKeyData? key, ScalarKeyData? next) => key == null || next == null || key.Interpolation == "Linear" || key.Interpolation == "Hold" || curve.Discrete;
        double edge = Math.Ceiling(from * fps - 1e-4 - 1) / fps;
        if (from > Near && before?.Interpolation != "Hold" && edge > (before?.Time ?? -1) + Near && edge >= 0)
        {
            if (before != null && Straight(before, inside) && Math.Abs(Value(edge) - before.Value) < 1e-9) curve.Keys.First(k => k.Id == before.Id).Interpolation = "Hold";
            else if (Straight(before, inside)) PropertyCurveRuntime.Upsert(curve, edge, Value(edge));
            else { curve.Keys.First(k => k.Id == before!.Id).Interpolation = "Linear"; Bake(Frame(before!.Time, 1) > before.Time + Near ? Frame(before.Time, 1) : Frame(before.Time, 2), edge); }
        }
        var after = keys.FirstOrDefault(k => k.Time > to + Near); var last = keys.LastOrDefault(k => k.Time <= to + Near);
        if (after == null) return;
        edge = Math.Floor(to * fps + 1e-4 + 1) / fps;
        if (edge >= after.Time - Near) return;
        if (Straight(last, after)) { var key = PropertyCurveRuntime.Upsert(curve, edge, Value(edge)); key.Interpolation = last?.Interpolation ?? "Linear"; }
        else Bake(edge, after.Time - step / 2);
    }
}
