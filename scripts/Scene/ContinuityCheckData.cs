using System;
using System.Collections.Generic;
using System.Linq;

namespace GoPrevis;

/// <summary>Points that have to stay visible from one camera during a part of the shot.</summary>
public sealed class ContinuityCheckData
{
    /// <summary>The point is in the picture and nothing covers it.</summary>
    public const string Visible = "visible";
    /// <summary>The point is in the picture; it may be covered.</summary>
    public const string InFrame = "in_frame";
    /// <summary>The point must not be seen.</summary>
    public const string Hidden = "hidden";
    public static readonly string[] Expectations = { Visible, InFrame, Hidden };

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Check";
    public string CameraId { get; set; } = "";
    public string StateId { get; set; } = "";
    public double Start { get; set; }
    /// <summary>The last moment that is checked. Equal to Start for a single picture.</summary>
    public double End { get; set; }
    public string Expect { get; set; } = Visible;
    List<CheckPointData> _points = new();
    public List<CheckPointData> Points { get => _points; set => _points = value ?? new(); }
    List<string> _allowed = new();
    /// <summary>Objects that may cover the points on purpose.</summary>
    public List<string> AllowedBlockers { get => _allowed; set => _allowed = value ?? new(); }
    public ContinuityResultData? Result { get; set; }

    public ContinuityCheckData Copy()
    {
        var copy = (ContinuityCheckData)MemberwiseClone();
        copy._points = _points.Select(p => p.Copy()).ToList(); copy._allowed = _allowed.ToList(); copy.Result = Result?.Copy();
        return copy;
    }
}

public sealed class CheckPointData
{
    public string Name { get; set; } = "";
    public string ObjectId { get; set; } = "";
    public string Part { get; set; } = "";
    public string Bone { get; set; } = "";
    /// <summary>Point in the object's own space. Without it the middle of the object, part or bone is used.</summary>
    public float[]? Local { get; set; }
    public CheckPointData Copy() { var copy = (CheckPointData)MemberwiseClone(); copy.Local = Local?.ToArray(); return copy; }
}

/// <summary>The outcome of a check and a fingerprint of what the camera saw, so a later change of the scene is recognised.</summary>
public sealed class ContinuityResultData
{
    public bool Passed { get; set; }
    public string Fingerprint { get; set; } = "";
    public string CheckedUtc { get; set; } = "";
    public int Frames { get; set; }
    public int FailedFrames { get; set; }
    public ContinuityFailureData? First { get; set; }
    public ContinuityResultData Copy() { var copy = (ContinuityResultData)MemberwiseClone(); copy.First = First?.Copy(); return copy; }
}

public sealed class ContinuityFailureData
{
    public double Time { get; set; }
    public int Frame { get; set; }
    public string Point { get; set; } = "";
    /// <summary>covered, out_of_frame, behind_camera, hidden, visible or missing.</summary>
    public string Reason { get; set; } = "";
    public string BlockerId { get; set; } = "";
    public string BlockerName { get; set; } = "";
    public string BlockerPart { get; set; } = "";
    public double[]? Pixel { get; set; }
    public double DepthMetres { get; set; }
    public double BlockerDistanceMetres { get; set; }
    public ContinuityFailureData Copy() => (ContinuityFailureData)MemberwiseClone();
}
