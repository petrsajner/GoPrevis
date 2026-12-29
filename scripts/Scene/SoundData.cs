using System;

namespace GoPrevis;

/// <summary>One sound on the time axis of the scene.</summary>
public sealed class SoundData
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Sound";
    public string Path { get; set; } = "";
    /// <summary>Scene time at which the sound begins, in seconds.</summary>
    public double Start { get; set; }
    /// <summary>The part of the file that is left out at its beginning.</summary>
    public double Offset { get; set; }
    /// <summary>Zero stands for the rest of the file; it becomes the real length once the file has been read.</summary>
    public double Duration { get; set; }
    /// <summary>Loudness change in decibels.</summary>
    public double Volume { get; set; }
    public bool Muted { get; set; }

    public double End => Start + Duration;
    public SoundData Copy() => (SoundData)MemberwiseClone();
}
