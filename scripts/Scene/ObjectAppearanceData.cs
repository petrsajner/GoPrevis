using System.Collections.Generic;

namespace GoPrevis;

/// <summary>Optional sketch color, editor label and per-part visibility/material overrides, independent of source GLB files.</summary>
public sealed class ObjectAppearanceData
{
    /// <summary>Null preserves the authored materials. A value is an opaque RGB color.</summary>
    public float[]? ColorOverride { get; set; }
    public float Opacity { get; set; } = 1;
    public bool ShowLabel { get; set; } = true;
    public List<PartOverrideData>? PartOverrides { get; set; }
}

/// <summary>GP-005: Per-instance part visibility or surface material override stored portably in the project.</summary>
public sealed class PartOverrideData
{
    public string PartPath { get; set; } = "";
    /// <summary>Null applies to all surfaces on the part; non-negative applies only to that surface index.</summary>
    public int? SurfaceIndex { get; set; }
    public bool? Hidden { get; set; }
    public string? AlbedoTexturePath { get; set; }
    public float[]? AlbedoColor { get; set; }
    public bool? Unshaded { get; set; }
    public bool? DoubleSided { get; set; }
    /// <summary>"opaque", "alpha", or "scissor".</summary>
    public string? AlphaMode { get; set; }
    public float? Roughness { get; set; }
    public float? Metallic { get; set; }
    public float[]? UvScale { get; set; }
    public float[]? UvOffset { get; set; }
}
