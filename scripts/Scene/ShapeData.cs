using System;
using System.Collections.Generic;
using System.Linq;

namespace GoPrevis;

/// <summary>Numbers a model is made from. The finished model is saved as well, so the project also shows without them.</summary>
public sealed class ShapeData
{
    public string Type { get; set; } = "dome";
    public int Version { get; set; } = ParametricShapes.Version;
    public Dictionary<string, double> Values { get; set; } = new(StringComparer.Ordinal);
    public ShapeData Copy() => new() { Type = Type, Version = Version, Values = new(Values, StringComparer.Ordinal) };
}

public sealed record ShapeParameter(string Key, string Label, string Unit, double Default, double Step, double Least, string Tip)
{
    public bool Whole => Step == 1;
}

/// <summary>A place on a shape that keeps its meaning when the values change. Other objects can follow it.</summary>
public sealed record ShapePoint(string Key, string Label, Func<Dictionary<string, double>, double[]> Place);

public static class ParametricShapes
{
    public const int Version = 1;

    static readonly ShapeParameter[] Dome =
    {
        new("radius", "Radius", "m", 2, .01, .001, "Of the lower ring."),
        new("height", "Height", "m", 1.5, .01, .001, "From the lower ring to the top. The ring stays where it is."),
        new("ribs", "Ribs", "", 0, 1, 0, "Around the dome. 0 keeps it plain."),
        new("ribDepth", "Rib depth", "", .03, .005, 0, "As a part of the radius: 0.03 is 3 %."),
        new("thickness", "Thickness", "m", 0, .01, 0, "Of the wall. 0 makes a solid dome with a floor."),
        new("sides", "Sides", "", 64, 1, 3, "Faces around. Ribs get at least six each."),
        new("rings", "Rings", "", 16, 1, 1, "Faces from the lower ring to the top."),
        new("smooth", "Smooth", "°", 40, 1, 0, "Faces meeting at a smaller angle look like one curved surface. 0 shows every face.")
    };

    public static IReadOnlyList<string> Types { get; } = new[] { "dome" };
    public static IReadOnlyList<ShapeParameter> Parameters(string type) => type == "dome" ? Dome : throw new ArgumentException($"Unknown shape {type}. Known shapes: {string.Join(", ", Types)}.");

    static readonly ShapePoint[] DomePoints = { new("top", "Top", v => new[] { 0, v["height"], 0 }) };
    public static IReadOnlyList<ShapePoint> Points(ShapeData? shape) => Known(shape) && shape!.Type == "dome" ? DomePoints : Array.Empty<ShapePoint>();
    /// <summary>Where a named point is, in the space of the object. Null when the shape has none like that.</summary>
    public static double[]? Point(ShapeData? shape, string key) => Points(shape).FirstOrDefault(p => p.Key == key) is { } point ? point.Place(With(shape!.Type, shape, new Dictionary<string, double>()).Values) : null;

    /// <summary>A shape this version can edit. Another one still shows its saved model.</summary>
    public static bool Known(ShapeData? shape) => shape != null && Types.Contains(shape.Type) && shape.Version <= Version;

    /// <summary>All values: the changed ones, then the ones the shape has, then the usual ones.</summary>
    public static ShapeData With(string type, ShapeData? current, IReadOnlyDictionary<string, double> changes)
    {
        var known = Parameters(type);
        if (current != null && current.Version > Version) throw new ArgumentException($"This {type} was made by a newer GoPrevis. Its model shows, but its values cannot be changed here.");
        if (changes.Keys.FirstOrDefault(k => known.All(p => p.Key != k)) is { } wrong) throw new ArgumentException($"A {type} has no value {wrong}. It has: {string.Join(", ", known.Select(p => p.Key))}.");
        var shape = new ShapeData { Type = type };
        foreach (var parameter in known)
        {
            double value = changes.TryGetValue(parameter.Key, out double given) ? given : current?.Values.TryGetValue(parameter.Key, out double own) == true ? own : parameter.Default;
            if (!double.IsFinite(value) || value < parameter.Least) throw new ArgumentException($"{parameter.Key} of a {type} must be {(parameter.Least > 0 && !parameter.Whole ? "more than 0" : "at least " + parameter.Least)}.");
            shape.Values[parameter.Key] = Math.Round(value, parameter.Whole ? 0 : 6);
        }
        return shape;
    }

    public static AiMeshGeometry Build(ShapeData shape) => shape.Type == "dome" ? BuildDome(shape.Values) : throw new ArgumentException("Unknown shape " + shape.Type + ".");

    static AiMeshGeometry BuildDome(Dictionary<string, double> v)
    {
        double radius = v["radius"], height = v["height"], depth = v["ribDepth"], thickness = v["thickness"];
        int ribs = (int)v["ribs"], rings = (int)v["rings"], sides = (int)v["sides"];
        if (ribs > 0) sides = ribs * Math.Max(6, (int)Math.Ceiling(sides / (double)ribs));
        var points = new List<float[]>(); var uvs = new List<float[]>(); var triangles = new List<int>();

        // Rows from the lower ring to the top, with the first column repeated at the seam of the texture.
        void Surface(double wide, double tall, bool inside)
        {
            int first = points.Count, across = sides + 1;
            for (int row = 0; row < rings; row++)
                for (int column = 0; column <= sides; column++)
                {
                    double up = row * Math.PI / 2 / rings, around = column % sides * Math.Tau / sides, wave = ribs > 0 ? 1 + depth * Math.Cos(ribs * around) : 1, flat = wide * Math.Cos(up) * wave;
                    points.Add(new[] { (float)(flat * Math.Sin(around)), (float)(tall * Math.Sin(up)), (float)(flat * Math.Cos(around)) });
                    uvs.Add(new[] { (float)(column * Math.Tau / sides * wide), (float)(up * (wide + tall) / 2) });
                }
            for (int column = 0; column < sides; column++) { points.Add(new[] { 0f, (float)tall, 0 }); uvs.Add(new[] { (float)((column + .5) * Math.Tau / sides * wide), (float)(Math.PI / 4 * (wide + tall)) }); }
            for (int column = 0; column < sides; column++)
            {
                for (int row = 0; row < rings - 1; row++)
                {
                    int a = first + row * across + column, b = a + 1, c = a + across, d = c + 1;
                    Add(a, b, d, inside); Add(a, d, c, inside);
                }
                int last = first + (rings - 1) * across + column; Add(last, last + 1, first + rings * across + column, inside);
            }
        }
        void Add(int a, int b, int c, bool turned) { triangles.Add(a); triangles.Add(turned ? c : b); triangles.Add(turned ? b : c); }
        int Repeat(int index) { points.Add(points[index]); uvs.Add(new[] { points[index][0], points[index][2] }); return points.Count - 1; }

        Surface(radius, height, false);
        bool hollow = thickness > 0 && thickness < radius && thickness < height; int inner = points.Count;
        if (hollow) Surface(radius - thickness, height - thickness, true);
        int rim = points.Count; for (int column = 0; column <= sides; column++) { Repeat(column); if (hollow) Repeat(inner + column); }
        int middle = -1; if (!hollow) { points.Add(new float[3]); uvs.Add(new float[2]); middle = points.Count - 1; }
        for (int column = 0; column < sides; column++)
            if (hollow) { int a = rim + column * 2; Add(a, a + 1, a + 3, false); Add(a, a + 3, a + 2, false); }
            else Add(rim + column, middle, rim + column + 1, false);
        return new AiMeshGeometry { Vertices = points.ToArray(), Uvs = uvs.ToArray(), Triangles = triangles.ToArray(), SmoothAngle = v["smooth"] };
    }
}
