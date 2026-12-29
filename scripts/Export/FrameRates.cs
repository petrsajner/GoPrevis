using System;
using System.Globalization;

namespace GoPrevis;

/// <summary>Film and broadcast frame rates. Rates such as 23.976 are 24000/1001 exactly, which keeps long shots in sync.</summary>
public static class FrameRates
{
    public static (int Numerator, int Denominator) Rational(double fps)
    {
        int whole = (int)Math.Round(fps);
        if (Math.Abs(fps - whole) < 1e-6) return (whole, 1);
        double ntsc = whole * 1000 / 1001.0;
        if (Math.Abs(fps - ntsc) < .005) return (whole * 1000, 1001);
        return ((int)Math.Round(fps * 1000), 1000);
    }

    /// <summary>The exact value of a rate the user typed or picked: 23.976 becomes 24000/1001.</summary>
    public static double Exact(double fps) { var (n, d) = Rational(fps); return n / (double)d; }

    /// <summary>Frames per second a timecode counts in: 24 for 23.976.</summary>
    public static int Timebase(double fps) => Math.Max(1, (int)Math.Ceiling(fps - .01));

    public static string Argument(double fps)
    {
        var (n, d) = Rational(fps);
        return d == 1 ? n.ToString(CultureInfo.InvariantCulture) : n.ToString(CultureInfo.InvariantCulture) + "/" + d.ToString(CultureInfo.InvariantCulture);
    }

    public static string Number(double fps) => fps.ToString("0.###", CultureInfo.InvariantCulture);
    public static string Label(double fps) => Number(fps) + " fps";
}
