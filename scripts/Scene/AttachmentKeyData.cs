using System;
using System.Collections.Generic;
using System.Linq;

namespace GoPrevis;

/// <summary>
/// From this time on, until the next one, the object is held by a scene object, a bone or a model part;
/// without a target it is free in the world. The object's transform keys are in the space of what holds it.
/// </summary>
public sealed class AttachmentKeyData
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public double Time { get; set; }
    public string TargetId { get; set; } = "";
    public string BoneName { get; set; } = "";
    /// <summary>Path of a mesh part inside the target model, as inspect_object returns it.</summary>
    public string PartPath { get; set; } = "";
    public bool InheritRotation { get; set; } = true;

    public AttachmentKeyData Copy() => (AttachmentKeyData)MemberwiseClone();
    public bool SameSpace(AttachmentKeyData other) => TargetId == other.TargetId && BoneName == other.BoneName && PartPath == other.PartPath && (TargetId == "" || InheritRotation == other.InheritRotation);

    /// <summary>The attachment in force at a time; before the first one the first applies.</summary>
    public static AttachmentKeyData? At(List<AttachmentKeyData> keys, double time)
    {
        AttachmentKeyData? before = null, first = null;
        foreach (var key in keys)
        {
            if (PropertyCurveRuntime.Reached(key.Time, time) && (before == null || key.Time >= before.Time)) before = key;
            if (first == null || key.Time < first.Time) first = key;
        }
        return before ?? first;
    }
    public static double NextTime(List<AttachmentKeyData> keys, double time) => keys.Where(k => !PropertyCurveRuntime.Reached(k.Time, time)).Select(k => k.Time).DefaultIfEmpty(double.PositiveInfinity).Min();
}
