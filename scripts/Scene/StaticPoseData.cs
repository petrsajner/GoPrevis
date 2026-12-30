using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace GoPrevis;

/// <summary>
/// A self-contained prepared-humanoid pose. The hip offset is relative to the
/// rig's rest hip position; rotations are local bone quaternions in XYZW order.
/// No motion file, source skeleton or scene-world transform is stored here.
/// </summary>
public sealed class StaticPoseData
{
    /// <summary>The pose is of a figure whose left side is on its left. Catalog poses and older projects have the sides swapped.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool TrueSides { get; set; }
    public int NativeHierarchyVersion { get; set; }
    public Dictionary<string,float[]> NativeBonePositions { get; set; } = new();
    public Dictionary<string,float[]> NativeBoneScales { get; set; } = new();
    /// <summary>Null for the prepared human rig; native poses are restricted to this catalog model.</summary>
    public string? RigModelId { get; set; }
    public string? CatalogId { get; set; }
    public string Name { get; set; } = "Custom pose";
    public float[] RootPosition { get; set; } = new float[3];
    public float[] Forward { get; set; } = new float[] { 0, 0, -1 };
    public Dictionary<string, float[]> BoneRotations { get; set; } = new();

    /// <summary>The same pose of a human figure with the other placement of sides: the right hand does what the right hand did.</summary>
    public StaticPoseData WithSides(bool trueSides)
    {
        if (TrueSides == trueSides || RigModelId != null) return this;
        return new StaticPoseData
        {
            TrueSides = trueSides, CatalogId = CatalogId, Name = Name,
            RootPosition = new[] { -RootPosition[0], RootPosition[1], RootPosition[2] }, Forward = new[] { -Forward[0], Forward[1], Forward[2] },
            BoneRotations = BoneRotations.ToDictionary(item => item.Key, item => SwapSides(item.Value), BoneRotations.Comparer)
        };
    }
    public static float[] SwapSides(float[] rotation) => new[] { rotation[0], -rotation[1], -rotation[2], rotation[3] };
}
