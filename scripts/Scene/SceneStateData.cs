using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace GoPrevis;

/// <summary>A named variant of the one shared scene, for example "Scene 7". What differs is kept in the state changes; everything else is shared.</summary>
public sealed class SceneStateData
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "State";
    public string Notes { get; set; } = "";
    public SceneStateData Copy() => (SceneStateData)MemberwiseClone();
}

/// <summary>
/// What one object, one part of its model or the scene settings look like in one state, for one camera, or both.
/// It wins over keys and over the shared setting. The keys stay, so turning it off brings them back.
/// </summary>
public sealed class StateChangeData
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    /// <summary>Empty: in every state.</summary>
    public string StateId { get; set; } = "";
    /// <summary>Empty: for every camera.</summary>
    public string CameraId { get; set; } = "";
    /// <summary>An object, or "scene" for the scene settings.</summary>
    public string TargetId { get; set; } = "";
    /// <summary>A mesh part inside the target model, as inspect_object returns it. A part only knows the value Visible.</summary>
    public string Part { get; set; } = "";
    public bool Enabled { get; set; } = true;
    Dictionary<string, double> _values = new(StringComparer.Ordinal);
    /// <summary>Property paths as get_properties lists them, with the value they have here.</summary>
    public Dictionary<string, double> Values { get => _values; set => _values = value ?? new(StringComparer.Ordinal); }
    /// <summary>Another model in the place of the object's own one.</summary>
    public string? ModelPath { get; set; }
    public ModelSourceData? ModelSource { get; set; }

    public StateChangeData Copy()
    {
        var copy = (StateChangeData)MemberwiseClone();
        copy._values = new(_values, StringComparer.Ordinal); copy.ModelSource = ModelSource?.Copy();
        return copy;
    }
    public bool IsEmpty => _values.Count == 0 && string.IsNullOrEmpty(ModelPath);
    public bool Applies(string stateId, string cameraId) => Enabled && (StateId == "" || StateId == stateId) && (CameraId == "" || CameraId == cameraId);
    /// <summary>A camera's own exception wins over the state, and one for this camera in this state wins over both.</summary>
    public int Rank => (CameraId == "" ? 0 : 2) + (StateId == "" ? 0 : 1);
}

/// <summary>The file a model was imported from and its content then, so a newer version of the file can be recognised.</summary>
public sealed class ModelSourceData
{
    public string Path { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public ModelSourceData Copy() => (ModelSourceData)MemberwiseClone();
}

public readonly record struct StateDifference(string TargetId, string Part, string Property, string? First, string? Second);

public static class SceneStates
{
    /// <summary>The changes in force for a state and a camera, by target. A later one in a list wins over the ones before it.</summary>
    public static Dictionary<string, List<StateChangeData>> InForce(IReadOnlyList<StateChangeData> changes, string stateId, string cameraId)
    {
        var found = new Dictionary<string, List<StateChangeData>>(StringComparer.Ordinal);
        for (int rank = 0; rank < 4; rank++)
            foreach (var change in changes)
            {
                if (change.Rank != rank || !change.Applies(stateId, cameraId)) continue;
                if (!found.TryGetValue(change.TargetId, out var list)) found[change.TargetId] = list = new();
                list.Add(change);
            }
        return found;
    }

    /// <summary>Every value that differs between two views of the scene. Null stands for the shared setting.</summary>
    public static List<StateDifference> Compare(IReadOnlyList<StateChangeData> changes, (string State, string Camera) first, (string State, string Camera) second)
    {
        var a = Flatten(InForce(changes, first.State, first.Camera)); var b = Flatten(InForce(changes, second.State, second.Camera));
        return a.Keys.Union(b.Keys).OrderBy(k => k.Target, StringComparer.Ordinal).ThenBy(k => k.Part, StringComparer.Ordinal).ThenBy(k => k.Property, StringComparer.Ordinal)
            .Select(k => new StateDifference(k.Target, k.Part, k.Property, a.GetValueOrDefault(k), b.GetValueOrDefault(k))).Where(d => d.First != d.Second).ToList();
    }

    static Dictionary<(string Target, string Part, string Property), string> Flatten(Dictionary<string, List<StateChangeData>> inForce)
    {
        var values = new Dictionary<(string, string, string), string>();
        foreach (var (target, list) in inForce)
            foreach (var change in list)
            {
                foreach (var (path, value) in change.Values) values[(target, change.Part, path)] = Text(path, value);
                if (!string.IsNullOrEmpty(change.ModelPath)) values[(target, "", "Model")] = change.ModelSource is { Path.Length: > 0 } source ? System.IO.Path.GetFileName(source.Path) : System.IO.Path.GetFileName(change.ModelPath);
            }
        return values;
    }

    public static string Text(string path, double value) => path == "Visible" ? value >= .5 ? "shown" : "hidden" : value.ToString("0.####", CultureInfo.InvariantCulture);

    /// <summary>What a change does, in a few words.</summary>
    public static string Describe(StateChangeData change)
    {
        var parts = new List<string>();
        if (change.Values.TryGetValue("Visible", out double visible)) parts.Add(visible >= .5 ? "shown" : "hidden");
        if (!string.IsNullOrEmpty(change.ModelPath)) parts.Add("other model");
        foreach (var (prefix, label) in new[] { ("Transform.Position.", "position"), ("Transform.Rotation.", "rotation"), ("Transform.Scale.", "scale"), ("Light.", "light"), ("Color", "color"), ("Scene.", "scene settings") })
            if (change.Values.Keys.Any(k => k.StartsWith(prefix, StringComparison.Ordinal))) parts.Add(label);
        foreach (var (path, value) in change.Values)
            if (path != "Visible" && !path.StartsWith("Transform.", StringComparison.Ordinal) && !path.StartsWith("Light.", StringComparison.Ordinal) && !path.StartsWith("Color", StringComparison.Ordinal) && !path.StartsWith("Scene.", StringComparison.Ordinal))
                parts.Add(path.ToLowerInvariant() + " " + Text(path, value));
        return parts.Count == 0 ? "no change" : string.Join(", ", parts);
    }
}
