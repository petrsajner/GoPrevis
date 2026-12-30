using System;
using System.Collections.Generic;
using System.Linq;

namespace GoPrevis;

/// <summary>
/// What a script wrote into an object or a camera. A value of the item that differs from the one here was changed by hand.
/// </summary>
public sealed class BuiltPartData
{
    /// <summary>The item this was written for. A copy has another ID, so it belongs to no script.</summary>
    public string ItemId { get; set; } = "";
    /// <summary>The set, for example "Pavilion".</summary>
    public string Build { get; set; } = "";
    /// <summary>The part of the set. Empty for the group that holds the whole set.</summary>
    public string Key { get; set; } = "";
    public string? Name { get; set; }
    public string? Parent { get; set; }
    public float[]? Position { get; set; }
    public float[]? Rotation { get; set; }
    public float[]? Scale { get; set; }
    public float[]? Color { get; set; }
    public float? FocalLength { get; set; }
    /// <summary>Content of the written model, and what the script calls the shape it was made from.</summary>
    public string? Model { get; set; }
    public string? Mesh { get; set; }
    public Dictionary<string, double>? Shape { get; set; }
    /// <summary>The points the script lets the item follow.</summary>
    public List<PointFollowData>? Follows { get; set; }
    /// <summary>Only in the group of the whole set: its parts, so one that somebody deleted is not made again, and scene settings.</summary>
    public List<string>? Parts { get; set; }
    public Dictionary<string, double>? Scene { get; set; }

    public BuiltPartData Copy()
    {
        var copy = (BuiltPartData)MemberwiseClone();
        copy.Shape = Shape == null ? null : new(Shape); copy.Parts = Parts?.ToList(); copy.Follows = Follows?.ConvertAll(f => f.Copy()); copy.Scene = Scene == null ? null : new(Scene);
        return copy;
    }

    public static bool Same(double first, double second) => Math.Abs(first - second) <= 1e-4 + 1e-6 * Math.Abs(second);
    public static bool Same(float[]? first, float[]? second) => first == null || second == null ? first == second : first.Length == second.Length && first.Zip(second).All(p => Same(p.First, p.Second));
    /// <summary>Angles in degrees; a full turn is no difference.</summary>
    public static bool SameTurn(float[]? first, float[]? second) => first == null || second == null ? first == second : first.Length == second.Length && first.Zip(second).All(p => Math.Abs(Math.IEEERemainder(p.First - p.Second, 360)) <= 1e-3);
}
