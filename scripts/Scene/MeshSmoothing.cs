using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace GoPrevis;

/// <summary>Normals for a triangle mesh in which faces meeting at a small angle look like one curved surface.</summary>
public static class MeshSmoothing
{
    /// <summary>
    /// One normal per triangle corner. Vertices in the same place count as one, so a texture seam does not show in the light.
    /// Faces join across an edge up to the angle, unless the edge is marked sharp or their winding disagrees.
    /// </summary>
    public static Vector3[] CornerNormals(Vector3[] vertices, int[] triangles, Vector3[] faces, double angleDegrees, IEnumerable<int[]> sharpEdges)
    {
        var places = Places(vertices);
        var sharp = sharpEdges.Select(e => Edge(places[e[0]], places[e[1]])).ToHashSet();
        double limit = Math.Cos(Math.Clamp(angleDegrees, 0, 180) * Math.PI / 180) - 1e-6;
        var group = Enumerable.Range(0, triangles.Length).ToArray();
        int Root(int corner) { while (group[corner] != corner) corner = group[corner] = group[group[corner]]; return corner; }

        var edges = new Dictionary<(int, int), List<int>>();
        for (int corner = 0; corner < triangles.Length; corner++)
        {
            var edge = Edge(places[triangles[corner]], places[triangles[Next(corner)]]);
            if (!edges.TryGetValue(edge, out var sides)) edges[edge] = sides = new(2);
            sides.Add(corner);
        }
        foreach (var (edge, sides) in edges)
        {
            if (sides.Count < 2 || sharp.Contains(edge)) continue;
            for (int i = 0; i < sides.Count; i++)
                for (int j = i + 1; j < sides.Count; j++)
                {
                    int first = sides[i], second = sides[j];
                    // Outward faces run along a shared edge in opposite directions.
                    if (places[triangles[first]] == places[triangles[second]] || faces[first / 3].Dot(faces[second / 3]) < limit) continue;
                    group[Root(first)] = Root(Next(second));
                    group[Root(Next(first))] = Root(second);
                }
        }

        var sums = new Vector3[triangles.Length];
        for (int corner = 0; corner < triangles.Length; corner++)
        {
            Vector3 point = vertices[triangles[corner]], along = vertices[triangles[Next(corner)]] - point, back = vertices[triangles[Next(Next(corner))]] - point;
            // Weighted by the angle in the corner, so splitting a face into more triangles changes nothing.
            sums[Root(corner)] += faces[corner / 3] * along.AngleTo(back);
        }
        var normals = new Vector3[triangles.Length];
        for (int corner = 0; corner < triangles.Length; corner++)
        {
            var sum = sums[Root(corner)];
            normals[corner] = sum.LengthSquared() > 1e-12f ? sum.Normalized() : faces[corner / 3];
        }
        return normals;
    }

    static int Next(int corner) => corner % 3 == 2 ? corner - 2 : corner + 1;
    static (int, int) Edge(int a, int b) => a < b ? (a, b) : (b, a);

    internal static int[] Places(Vector3[] vertices)
    {
        float extent = vertices.Max(v => Math.Max(Math.Abs(v.X), Math.Max(Math.Abs(v.Y), Math.Abs(v.Z))));
        double step = Math.Max(1e-5, extent * 2e-6);
        var known = new Dictionary<(long, long, long), int>();
        var places = new int[vertices.Length];
        for (int i = 0; i < vertices.Length; i++)
        {
            var key = ((long)Math.Round(vertices[i].X / step), (long)Math.Round(vertices[i].Y / step), (long)Math.Round(vertices[i].Z / step));
            if (!known.TryGetValue(key, out places[i])) known[key] = places[i] = i;
        }
        return places;
    }
}
