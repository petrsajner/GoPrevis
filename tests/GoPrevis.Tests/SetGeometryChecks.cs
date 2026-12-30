using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace GoPrevis.Tests;

/// <summary>Editable shapes, mesh problems, overlaps, distances and the width of a way.</summary>
internal static class SetGeometryChecks
{
    static readonly int[] BoxTriangles = { 0, 1, 2, 0, 2, 3, 5, 4, 7, 5, 7, 6, 4, 0, 3, 4, 3, 7, 1, 5, 6, 1, 6, 2, 3, 2, 6, 3, 6, 7, 4, 5, 1, 4, 1, 0 };
    static Vector3[] BoxPoints(Vector3 at, Vector3 size) => new[] { (0, 0, 1), (1, 0, 1), (1, 1, 1), (0, 1, 1), (0, 0, 0), (1, 0, 0), (1, 1, 0), (0, 1, 0) }.Select(p => at + new Vector3((p.Item1 - .5f) * size.X, p.Item2 * size.Y, (p.Item3 - .5f) * size.Z)).ToArray();
    static Shell Box(string name, Vector3 at, Vector3 size) { var points = BoxPoints(at, size); return Shell.Split(name, name, BoxTriangles.Select(i => points[i]).ToArray()).Single(); }
    static Shell Sheet(string name, params Vector3[] corners) => Shell.Split(name, name, new[] { corners[0], corners[1], corners[2], corners[0], corners[2], corners[3] }).Single();

    public static void Run(Action<string, Action> run, Action<bool, string> check)
    {
        run("ParametricShapes", () => Shapes(check)); run("MeshChecks", () => Meshes(check)); run("SolidGeometry", () => Solids(check)); run("BuiltPartData", () => Built(check));
    }

    static void Shapes(Action<bool, string> check)
    {
        var none = new Dictionary<string, double>();
        foreach (var values in new[] { none, new() { ["thickness"] = .1 }, new() { ["ribs"] = 24, ["sides"] = 30, ["thickness"] = .05 }, new() { ["sides"] = 3, ["rings"] = 1 } })
        {
            var shape = ParametricShapes.With("dome", null, values); var mesh = ParametricShapes.Build(shape); string name = string.Join(" ", values.Select(v => v.Key + " " + v.Value));
            check(MeshChecks.Problems(mesh).Count == 0, $"a dome ({name}) is a clean mesh that faces outwards: {string.Join(" ", MeshChecks.Problems(mesh))}");
            check(Shell.Split("d", "d", mesh.Triangles.Select(i => new Vector3(mesh.Vertices[i][0], mesh.Vertices[i][1], mesh.Vertices[i][2])).ToArray()) is [{ Closed: true } only] && Math.Abs(only.Min.Y) < 1e-6 && Math.Abs(only.Max.Y - 1.5) < 1e-5, $"and one closed body from its ring to the top ({name})");
        }
        var low = ParametricShapes.With("dome", null, new Dictionary<string, double> { ["ribs"] = 24 }); var high = ParametricShapes.With("dome", low, new Dictionary<string, double> { ["height"] = 1.85 });
        var ring = (AiMeshGeometry g) => g.Vertices.Where(v => v[1] == 0).Select(v => (v[0], v[2])).ToList();
        check(high.Values["ribs"] == 24 && high.Values["height"] == 1.85 && ring(ParametricShapes.Build(low)).SequenceEqual(ring(ParametricShapes.Build(high))), "a new height keeps the other values and the lower ring");
        foreach (var (values, word) in new[] { (new Dictionary<string, double> { ["radius"] = 0 }, "radius"), (new() { ["width"] = 1 }, "width"), (new() { ["height"] = double.NaN }, "height") })
        {
            string message = ""; try { ParametricShapes.With("dome", null, values); } catch (ArgumentException error) { message = error.Message; }
            check(message.Contains(word, StringComparison.Ordinal), "a value that makes no dome is named: " + message);
        }
        check(ParametricShapes.Known(low) && !ParametricShapes.Known(new ShapeData { Version = ParametricShapes.Version + 1 }) && !ParametricShapes.Known(new ShapeData { Type = "spire" }), "a newer shape is recognised as unknown");
    }

    static void Meshes(Action<bool, string> check)
    {
        var points = BoxPoints(Vector3.Zero, Vector3.One); string Kinds(int[] triangles) => string.Join(" ", MeshChecks.Problems(points, triangles).Select(p => p.Kind));
        check(Kinds(BoxTriangles) == "", "a box is fine"); check(Kinds(BoxTriangles.Take(30).ToArray()) == "", "an open box as well");
        var turned = BoxTriangles.ToArray(); (turned[1], turned[2]) = (turned[2], turned[1]); var found = MeshChecks.Problems(points, turned).Single();
        check(found.Kind == "orientation" && found.Count == 3 && found.At != null, "one turned triangle disagrees along its three edges");
        check(Kinds(BoxTriangles.Chunk(3).SelectMany(t => t.Reverse()).ToArray()) == "inside_out", "a box can be inside out");
        check(Kinds(BoxTriangles.Concat(new[] { 0, 0, 1 }).ToArray()) == "zero_triangles" && Kinds(BoxTriangles.Concat(new[] { 0, 1, 99 }).ToArray()) == "indices", "triangles without area and wrong indices");
        var split = BoxTriangles.Select(i => points[i]).ToArray(); check(MeshChecks.Problems(split, Enumerable.Range(0, 36).ToArray()).Count == 0, "faces with their own corners still count as neighbours");
        check(MeshChecks.Place(new(-.0001f, 1.23456f, -2)) == "[0, 1.235, -2]", "a place reads well");
    }

    static void Solids(Action<bool, string> check)
    {
        bool Near(double a, double b) => Math.Abs(a - b) < 1e-4;
        var table = Box("table", Vector3.Zero, new(2, 1, 2));
        check(SolidGeometry.Meet(table, Box("cup", new(0, 1, 0), new(.1f, .1f, .1f))) is null or { Depth: < 1e-4 }, "a cup on a table only touches it");
        var sunk = SolidGeometry.Meet(table, Box("leg", new(.5f, .98f, 0), new(.2f, 3, .2f)));
        check(sunk is { } s && Near(s.Depth, .02) && Near(s.At.X, .5) && s.At.Y is > .98f and < 1, "a post that stands 2 cm in a table: " + sunk);
        check(SolidGeometry.Meet(table, Box("nail", new(0, -1, 0), new(.1f, 5, .1f))) is { } nail && Near(nail.Depth, .1), "a nail right through is as deep as it is thick");
        check(SolidGeometry.Meet(table, Box("inside", new(0, .4f, 0), new(.2f, .2f, .2f))) is { Crossing: false } inside && Near(inside.Depth, .2), "a body hidden inside another");
        check(SolidGeometry.Meet(table, Box("beside", new(1.2f, 0, 0), new(.3f, 1, .3f))) == null, "a chair beside it has nothing in common");
        var cloth = Sheet("cloth", new(-2, .5f, -2), new(2, .5f, -2), new(2, .5f, 2), new(-2, .5f, 2));
        check(!cloth.Closed && SolidGeometry.Meet(table, cloth) is { Depth: > .3 }, "a cloth through a table is no contact");
        check(SolidGeometry.Meet(table, Sheet("on top", new(-2, 1, -2), new(2, 1, -2), new(2, 1, 2), new(-2, 1, 2))) is null or { Depth: < 1e-4 }, "a cloth lying on it is one");
        check(SolidGeometry.Distance(table, Box("lamp", new(1.5f, 2, 0), new(.4f, .4f, .4f)), 100) is { } gap && Near(gap.Distance, Math.Sqrt(1 + .09)), "the distance from edge to edge");
        check(SolidGeometry.Distance(table, Box("far", new(9, 0, 0), Vector3.One), .1f) == null, "further than asked");
        check(table.Contains(new(0, .5f, 0)) && table.Contains(new(.9f, .01f, .9f)) && !table.Contains(new(0, 1.01f, 0)) && !table.Contains(new(1.01f, .5f, 0)), "inside and outside");
        check(table.Tree.Below(new(0, 3, 0)) is { } top && Near(top, 1) && table.Tree.Below(new(3, 3, 0)) == null, "the first surface below");

        var set = new List<Shell> { Box("floor", new(0, -.1f, 0), new(10, .1f, 10)), Box("left", new(-1, 0, 0), new(.5f, 2.5f, .5f)), Box("right", new(.9f, 0, 0), new(.4f, 2.5f, .4f)), Box("threshold", new(0, 0, 0), new(3, .05f, .1f)), Box("beam", new(0, 2.2f, 0), new(3, .2f, .3f)) };
        var way = SolidGeometry.Way(set, new Vector3[] { new(0, 0, 3), new(0, 0, -3) }, 2, .2); var narrow = way.Where(w => w.Width != null).MinBy(w => w.Width)!;
        check(way.All(w => w.Blocker == null) && Near(narrow.Width!.Value, .75 + .7) && narrow.Left!.What.ObjectId == "left" && narrow.Right!.What.ObjectId == "right" && Math.Abs(narrow.At.Z) < .3, "the narrowest place lies between the posts: " + narrow.Width);
        check(way.Where(w => w.Headroom != null).MinBy(w => w.Headroom) is { Above.ObjectId: "beam" } low && Near(low.Headroom!.Value, 2.2), "the beam above it is measured, the threshold is stepped over");
        set.Add(Box("chair", new(.1f, 0, 1.5f), new(.5f, .9f, .5f))); check(SolidGeometry.Way(set, new Vector3[] { new(0, 0, 3), new(0, 0, -3) }, 2, .2).Where(w => w.Blocker != null).Select(w => w.Blocker!.ObjectId).Distinct().Single() == "chair", "a chair in the way");
        check(SolidGeometry.Way(set, new Vector3[] { new(3, 0, 0), new(3, 0, 3), new(-3, 0, 3) }, 2, .2).All(w => w.Blocker == null), "a way around it is free");
    }

    static void Built(Action<bool, string> check)
    {
        check(BuiltPartData.Same(new[] { 1f, 2, 3 }, new[] { 1.00005f, 2, 3 }) && !BuiltPartData.Same(new[] { 1f, 2, 3 }, new[] { 1.01f, 2, 3 }) && !BuiltPartData.Same(null, new[] { 1f }), "stored numbers are compared with their rounding");
        check(BuiltPartData.SameTurn(new[] { 0f, 180, 0 }, new[] { 0f, -180, 0 }) && !BuiltPartData.SameTurn(new[] { 0f, 90, 0 }, new[] { 0f, -90, 0 }), "a full turn is no change");
        var data = new BuiltPartData { ItemId = "a", Shape = new() { ["height"] = 1 }, Parts = new() { "x" } }; var copy = data.Copy(); copy.Shape!["height"] = 2; copy.Parts!.Clear();
        check(data.Shape["height"] == 1 && data.Parts.Count == 1, "a copy is independent");
    }
}
