using System;

namespace GoPrevis;

/// <summary>One part of the position of an object that comes from a named point of another object, for example Y from the top of a dome.</summary>
public sealed class PointFollowData
{
    /// <summary>X, Y or Z in the space the object is placed in: its parent, or the world.</summary>
    public string Axis { get; set; } = "Y";
    public string SourceId { get; set; } = "";
    public string Point { get; set; } = "top";
    /// <summary>Metres added to the point along the axis.</summary>
    public double Offset { get; set; }

    public int Index => Axis is { Length: 1 } ? "XYZ".IndexOf(Axis, StringComparison.Ordinal) : -1;
    public PointFollowData Copy() => (PointFollowData)MemberwiseClone();
    public bool SamePoint(PointFollowData other) => SourceId == other.SourceId && Point == other.Point;
}
