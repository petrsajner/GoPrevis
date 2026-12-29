using System;

namespace GoPrevis;

/// <summary>
/// Optional In/Out working range for looped playback preview and trimmed shot exports.
/// </summary>
public sealed class WorkAreaData
{
    public bool Enabled { get; set; }
    public double Start { get; set; }
    public double End { get; set; } = 8;

    public WorkAreaData ValidatedCopy(double duration, double fps = 24)
    {
        double max = Math.Max(0.1, double.IsFinite(duration) ? duration : 8);
        double minStep = Math.Min(max, 1.0 / Math.Max(1, fps));
        double start = double.IsFinite(Start) ? Math.Clamp(Start, 0, Math.Max(0, max - minStep)) : 0;
        double end = double.IsFinite(End) ? Math.Clamp(End, start + minStep, max) : max;
        return new WorkAreaData { Enabled = Enabled, Start = start, End = end };
    }
}
