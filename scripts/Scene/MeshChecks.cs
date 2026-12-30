using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace GoPrevis;

/// <summary>What is wrong with a triangle mesh, in sentences with a place. An open sheet, a seam or a loose part is fine.</summary>
public static class MeshChecks
{
    public sealed record Finding(string Kind, int Count, string Text, Vector3? At);

    public static List<string> Problems(AiMeshGeometry geometry) =>
        geometry.Vertices.All(v => v is { Length: 3 }) ? Problems(geometry.Vertices.Select(v => new Vector3(v[0], v[1], v[2])).ToArray(), geometry.Triangles).Select(p => p.Text).ToList() : new() { "Every vertex needs X, Y and Z." };

    /// <summary>Counterclockwise triangles seen from outside, like in create_mesh.</summary>
    public static List<Finding> Problems(Vector3[] vertices, int[] triangles)
    {
        var found = new List<Finding>();
        if (triangles.Length % 3 != 0) found.Add(new("indices", 1, "The number of indices is not a multiple of three.", null));
        int count = triangles.Length / 3; var wrong = Enumerable.Range(0, count).Where(t => Corners(t).Any(i => (uint)i >= vertices.Length)).ToHashSet();
        if (wrong.Count > 0) found.Add(new("indices", wrong.Count, $"{Triangles(wrong.Count)} point outside the {vertices.Length} vertices, first triangle {wrong.Min()}.", null));
        if (vertices.Length == 0) return found;
        var places = MeshSmoothing.Places(vertices); var empty = new List<int>(); var edges = new Dictionary<(int, int), (int Same, int Turned, int First)>(); double volume = 0;
        for (int t = 0; t < count; t++)
        {
            if (wrong.Contains(t)) continue;
            Vector3 a = vertices[triangles[t * 3]], b = vertices[triangles[t * 3 + 1]], c = vertices[triangles[t * 3 + 2]]; var cross = (b - a).Cross(c - a);
            if (cross.LengthSquared() <= 1e-12 * (double)(b - a).LengthSquared() * (c - a).LengthSquared()) { empty.Add(t); continue; }
            volume += (a - vertices[0]).Dot((b - vertices[0]).Cross(c - vertices[0]));
            for (int i = 0; i < 3; i++)
            {
                int from = places[triangles[t * 3 + i]], to = places[triangles[t * 3 + (i + 1) % 3]]; var edge = from < to ? (from, to) : (to, from);
                var sides = edges.GetValueOrDefault(edge, (0, 0, t)); edges[edge] = from < to ? (sides.Item1 + 1, sides.Item2, sides.Item3) : (sides.Item1, sides.Item2 + 1, sides.Item3);
            }
        }
        if (empty.Count > 0) found.Add(new("zero_triangles", empty.Count, $"{Triangles(empty.Count)} without area, first triangle {empty[0]} at {Place(vertices[triangles[empty[0] * 3]])}.", vertices[triangles[empty[0] * 3]]));
        // Two faces run along the edge they share in opposite directions. Edges of more faces, as where two parts touch, say nothing.
        var turned = edges.Where(e => e.Value.Same + e.Value.Turned == 2 && e.Value.Same != 1).ToList();
        if (turned.Count > 0)
        {
            var at = (vertices[turned[0].Key.Item1] + vertices[turned[0].Key.Item2]) / 2;
            found.Add(new("orientation", turned.Count, $"Neighbouring faces look to opposite sides along {turned.Count} {(turned.Count == 1 ? "edge" : "edges")}, first at {Place(at)}, triangle {turned[0].Value.First}. Reverse the order of the vertices in the turned triangles.", at));
        }
        else if (edges.Count > 0 && volume < 0 && edges.Values.All(e => e.Same == e.Turned)) found.Add(new("inside_out", count, "The closed surface is inside out: its faces look inwards. Reverse the order of the vertices in every triangle.", null));
        return found;

        IEnumerable<int> Corners(int t) => Enumerable.Range(t * 3, 3).Select(i => triangles[i]);
        static string Triangles(int n) => n == 1 ? "1 triangle" : n + " triangles";
    }

    public static string Place(Vector3 at) => "[" + Number(at.X) + ", " + Number(at.Y) + ", " + Number(at.Z) + "]";
    /// <summary>Up to millimetres, and never "-0".</summary>
    public static string Number(double value) => (Math.Round(value, 3) + 0.0).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
}
