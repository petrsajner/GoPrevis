using System;

namespace GoPrevis;

/// <summary>The film gate behind a lens and the focus of one camera.</summary>
public sealed class CameraOpticsData
{
    /// <summary>Width of the recorded picture on the sensor in millimetres. The angle of view follows from it and the focal length.</summary>
    public float SensorWidth { get; set; } = 36;
    /// <summary>
    /// Lens shift as a part of the picture width, like in Blender: a positive ShiftX shows more on the right and a positive
    /// ShiftY more above, while the camera keeps its position and direction and verticals stay vertical.
    /// </summary>
    public float ShiftX { get; set; }
    public float ShiftY { get; set; }
    public bool DepthOfField { get; set; }
    /// <summary>The f-number: a smaller one gives a shallower depth of field.</summary>
    public float Aperture { get; set; } = 2.8f;
    public float FocusDistance { get; set; } = 5;
    /// <summary>An object the focus stays on. Empty: FocusDistance is used.</summary>
    public string FocusTargetId { get; set; } = "";

    public static readonly (string Name, float Width)[] Sensors =
    {
        ("Full frame", 36), ("Super 35", 24.89f), ("ARRI ALEXA 35", 27.99f), ("ARRI ALEXA Mini LF", 36.7f), ("ARRI ALEXA 65", 54.12f), ("RED V-RAPTOR VV", 40.96f),
        ("Sony VENICE 2 · 8.6K", 35.9f), ("APS-C", 23.5f), ("Micro Four Thirds", 17.3f), ("Super 16", 12.52f), ("65 mm · 5 perf", 52.48f), ("IMAX · 15 perf", 70.41f), ("Phone · 1/1.3 inch", 9.8f)
    };

    /// <summary>A copy in which values that cannot describe a lens are replaced by the defaults.</summary>
    public CameraOpticsData ValidatedCopy()
    {
        static float Positive(float value, float fallback) => float.IsFinite(value) && value > 0 ? value : fallback;
        return new()
        {
            SensorWidth = Positive(SensorWidth, 36), ShiftX = float.IsFinite(ShiftX) ? ShiftX : 0, ShiftY = float.IsFinite(ShiftY) ? ShiftY : 0,
            DepthOfField = DepthOfField, Aperture = Positive(Aperture, 2.8f),
            FocusDistance = Positive(FocusDistance, 5), FocusTargetId = FocusTargetId ?? ""
        };
    }

    /// <summary>Distances between which a picture of this sensor width looks sharp, in metres. The blur limit is the usual 1/1500 of the width.</summary>
    public static (double Near, double Far) SharpRange(double focalMm, double aperture, double focusMetres, double sensorMm)
    {
        double circle = sensorMm / 1500, focus = Math.Max(focusMetres * 1000, focalMm + .001), hyperfocal = focalMm * focalMm / (aperture * circle) + focalMm;
        double near = focus * (hyperfocal - focalMm) / (hyperfocal + focus - 2 * focalMm);
        double far = focus >= hyperfocal ? double.PositiveInfinity : focus * (hyperfocal - focalMm) / (hyperfocal - focus);
        return (near / 1000, far / 1000);
    }
}
