using System;
using System.Collections.Generic;

namespace GoPrevis;

/// <summary>One shot of the cut: what one camera sees during a part of the scene. The order in the project is the order of the cut.</summary>
public sealed class ShotData
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string CameraId { get; set; } = "";
    /// <summary>The state of the scene the shot is seen in. Empty: the shared scene.</summary>
    public string StateId { get; set; } = "";
    public double Start { get; set; }
    public double End { get; set; } = 8;
    public string Notes { get; set; } = "";

    public ShotData Copy() => (ShotData)MemberwiseClone();
}

/// <summary>A shot placed in the cut. Start and End are scene time, CutStart and CutEnd are time in the edited film.</summary>
public readonly record struct PlacedShot(int Index, ShotData Shot, double Start, double End, double CutStart)
{
    public double Length => End - Start;
    public double CutEnd => CutStart + Length;
}

public static class ShotSequence
{
    /// <summary>Places the shots one after another on whole frames. A shot that reaches past the end of the scene keeps the part that exists, at least one frame.</summary>
    public static List<PlacedShot> Place(IReadOnlyList<ShotData> shots, double duration, double fps)
    {
        var placed = new List<PlacedShot>(shots.Count);
        double cut = 0, frame = 1 / Math.Max(.001, fps);
        for (int i = 0; i < shots.Count; i++)
        {
            double start = Math.Clamp(Math.Round(shots[i].Start / frame) * frame, 0, Math.Max(0, duration - frame));
            double end = Math.Clamp(Math.Round(shots[i].End / frame) * frame, start + frame, Math.Max(start + frame, duration));
            placed.Add(new(i, shots[i], start, end, cut));
            cut += Frames(start, end, fps) * frame;
        }
        return placed;
    }

    public static int Frames(double start, double end, double fps) => Math.Max(1, (int)Math.Ceiling((end - start) * fps - 1e-6));

    public static double Length(IReadOnlyList<PlacedShot> placed) => placed.Count == 0 ? 0 : placed[^1].CutEnd;

    /// <summary>The next free name in steps of ten, as film shots are numbered: SH010, SH020 and so on.</summary>
    public static string NextName(IReadOnlyList<ShotData> shots)
    {
        int highest = 0;
        foreach (var shot in shots)
            if (shot.Name.StartsWith("SH", StringComparison.OrdinalIgnoreCase) && int.TryParse(shot.Name.AsSpan(2), out int number)) highest = Math.Max(highest, number);
        return "SH" + ((highest / 10 + 1) * 10).ToString("D3");
    }
}
