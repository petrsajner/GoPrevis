using Godot;
using System;
using System.Linq;

namespace GoPrevis;

public sealed class AiExtrusionProfile
{
    public float[][] Outline { get; set; } = Array.Empty<float[]>();
    public float Depth { get; set; }
    public string? MaterialObjectId { get; set; }
    public string? MaterialPart { get; set; }
    public int? MaterialSurface { get; set; }
}

public partial class GoPrevisApp
{
    Material? AgentSurfaceMaterial(string? objectId, string? meshPath, int? surfaceIndex)
    {
        if (string.IsNullOrEmpty(objectId))
        {
            if (!string.IsNullOrEmpty(meshPath) || surfaceIndex.HasValue)
                throw new ArgumentException("Provide materialObjectId when borrowing a surface material.");
            return null;
        }
        var donor = _entries.FirstOrDefault(e => e.Data.Id == objectId)
            ?? throw new ArgumentException("Unknown material object. Inspect a scene object first.");
        if (string.IsNullOrEmpty(meshPath))
            throw new ArgumentException("Provide the materialPart path from inspect_object.");
        var part = AgentMeshPart(donor, meshPath);
        int surface = surfaceIndex ?? 0;
        if (surface < 0 || surface >= part.Mesh.GetSurfaceCount())
            throw new ArgumentException("The material surface index is outside this mesh.");
        return part.GetActiveMaterial(surface);
    }

    ObjectData AgentExtrudeProfile(string id, string name, AiExtrusionProfile profile)
    {
        Material? material = AgentSurfaceMaterial(profile.MaterialObjectId, profile.MaterialPart, profile.MaterialSurface);
        var mesh = BuildAgentProfileMesh(profile);
        mesh.SurfaceSetMaterial(0, material ?? new StandardMaterial3D { ResourceName = "Profile finish" });
        var root = new Node3D { Name = "Profile" };
        try
        {
            var part = new MeshInstance3D { Name = "Extrusion", Mesh = mesh };
            root.AddChild(part);
            part.Owner = root;
            return new ObjectData { Id = id, Name = string.IsNullOrWhiteSpace(name) ? id : name,
                Kind = "imported", ModelPath = AgentStoreGeometry(root), ModelAnimation = "" };
        }
        finally { root.Free(); }
    }

    static ArrayMesh BuildAgentProfileMesh(AiExtrusionProfile profile)
    {
        if (profile.Outline is not { Length: >= 3 and <= 128 } || !float.IsFinite(profile.Depth) ||
            profile.Depth <= 0 || profile.Depth > 10000)
            throw new ArgumentException("Use 3–128 outline vertices and a positive depth up to 10,000 metres.");
        var points = profile.Outline.Select(p => p is { Length: 2 } && p.All(v => float.IsFinite(v) && Math.Abs(v) <= 10000)
            ? new Vector2(p[0], p[1]) : throw new ArgumentException("Outline points must be finite local XY pairs in metres (±10,000).")).ToArray();
        int n = points.Length;
        for (int i = 0; i < n; i++)
        {
            var a = points[i];
            var b = points[(i + 1) % n];
            if (a.DistanceSquaredTo(b) < 1e-10f) throw new ArgumentException("Remove repeated or coincident outline vertices. The outline closes automatically.");
            var previous = points[(i + n - 1) % n];
            if (Math.Abs(ProfileCross(previous, a, b)) < 1e-8 && (previous - a).Dot(b - a) > 0)
                throw new ArgumentException("The outline doubles back on an edge.");
            for (int j = i + 2; j < n; j++)
            {
                if (i == 0 && j == n - 1) continue;
                if (ProfileIntersects(a, b, points[j], points[(j + 1) % n]))
                    throw new ArgumentException("Use a simple outline without overlapping or crossing edges.");
            }
        }
        if (Geometry2D.IsPolygonClockwise(points)) Array.Reverse(points);
        var indices = Geometry2D.TriangulatePolygon(points);
        if (indices.Length < 3) throw new ArgumentException("The outline has no triangulable area.");

        using var surface = new SurfaceTool();
        surface.Begin(Mesh.PrimitiveType.Triangles);
        void Vertex(Vector2 xy, float z, Vector3 normal, Vector2 uv)
        {
            surface.SetNormal(normal);
            surface.SetUV(uv);
            surface.AddVertex(new Vector3(xy.X, xy.Y, z));
        }
        void Cap(Vector2 a, Vector2 b, Vector2 c, float z, Vector3 normal)
        {
            Vertex(a, z, normal, a);
            Vertex(b, z, normal, b);
            Vertex(c, z, normal, c);
        }
        for (int i = 0; i < indices.Length; i += 3)
        {
            var a = points[indices[i]];
            var b = points[indices[i + 1]];
            var c = points[indices[i + 2]];
            if (ProfileCross(a, b, c) < 0) (b, c) = (c, b);
            // Godot front faces use clockwise winding when viewed from outside.
            Cap(a, b, c, 0, Vector3.Forward);
            Cap(a, c, b, profile.Depth, Vector3.Back);
        }
        float u = 0;
        for (int i = 0; i < n; i++)
        {
            Vector2 a = points[i], b = points[(i + 1) % n], edge = b - a;
            float next = u + edge.Length(), depth = profile.Depth;
            var normal = new Vector3(edge.Y, -edge.X, 0).Normalized();
            Vertex(a, 0, normal, new Vector2(u, 0));
            Vertex(b, depth, normal, new Vector2(next, depth));
            Vertex(b, 0, normal, new Vector2(next, 0));
            Vertex(a, 0, normal, new Vector2(u, 0));
            Vertex(a, depth, normal, new Vector2(u, depth));
            Vertex(b, depth, normal, new Vector2(next, depth));
            u = next;
        }
        surface.Index();
        surface.GenerateTangents();
        return surface.Commit();
    }

    static double ProfileCross(Vector2 a, Vector2 b, Vector2 c) =>
        ((double)b.X - a.X) * ((double)c.Y - a.Y) - ((double)b.Y - a.Y) * ((double)c.X - a.X);

    static bool ProfileIntersects(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        if (Math.Max(a.X, b.X) < Math.Min(c.X, d.X) || Math.Max(c.X, d.X) < Math.Min(a.X, b.X) ||
            Math.Max(a.Y, b.Y) < Math.Min(c.Y, d.Y) || Math.Max(c.Y, d.Y) < Math.Min(a.Y, b.Y)) return false;
        return Math.Sign(ProfileCross(a,b,c)) * Math.Sign(ProfileCross(a,b,d)) <= 0 &&
               Math.Sign(ProfileCross(c,d,a)) * Math.Sign(ProfileCross(c,d,b)) <= 0;
    }
}
