using System;
using System.Linq;

namespace GoPrevis;

/// <summary>
/// Attaches a scene object to another scene object or a specific skeletal bone on a
/// humanoid or native animal rig. Evaluated deterministically at every timeline frame.
/// </summary>
public sealed class ObjectParentData
{
    public string TargetId { get; set; } = "";
    public string BoneName { get; set; } = "";
    public float[] OffsetPosition { get; set; } = new float[3];
    public float[] OffsetRotation { get; set; } = new float[3];
    public bool InheritRotation { get; set; } = true;

    public ObjectParentData ValidatedCopy()
    {
        if (string.IsNullOrWhiteSpace(TargetId))
            throw new ArgumentException("Parent attachment requires a target object ID.");
        if (OffsetPosition == null || OffsetPosition.Length != 3 || OffsetPosition.Any(v => !float.IsFinite(v)))
            throw new ArgumentException("Parent offset position must contain three finite numbers.");
        if (OffsetRotation == null || OffsetRotation.Length != 3 || OffsetRotation.Any(v => !float.IsFinite(v)))
            throw new ArgumentException("Parent offset rotation must contain three finite numbers.");
        return new ObjectParentData
        {
            TargetId = TargetId.Trim(),
            BoneName = (BoneName ?? "").Trim(),
            OffsetPosition = OffsetPosition.ToArray(),
            OffsetRotation = OffsetRotation.ToArray(),
            InheritRotation = InheritRotation
        };
    }
}
