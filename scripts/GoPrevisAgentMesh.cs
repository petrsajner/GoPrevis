using Godot;
using System;
using System.Linq;

namespace GoPrevis;

public sealed class AiMeshGeometry
{
    public float[][] Vertices { get; set; } = Array.Empty<float[]>();
    public int[] Triangles { get; set; } = Array.Empty<int>();
    public float[][] Uvs { get; set; } = Array.Empty<float[]>();
    public string? MaterialObjectId { get; set; }
    public string? MaterialPart { get; set; }
    public int? MaterialSurface { get; set; }
}

public partial class GoPrevisApp
{
    ObjectData AgentBuildMesh(string id, string name, AiMeshGeometry geometry)
    {
        if (geometry.Vertices is not { Length: >= 3 and <= 4096 } ||
            geometry.Triangles is not { Length: >= 3 and <= 24576 } || geometry.Triangles.Length % 3 != 0)
            throw new ArgumentException("Provide 3–4,096 vertices and 1–8,192 triangles as triples of vertex indices.");
        if (geometry.Uvs == null || (geometry.Uvs.Length != 0 && geometry.Uvs.Length != geometry.Vertices.Length))
            throw new ArgumentException("Provide one UV pair per vertex, or an empty UV array for automatic texture coordinates.");
        var vertices = geometry.Vertices.Select(v => ValidCoordinates(v, 3) ? new Vector3(v[0], v[1], v[2])
            : throw new ArgumentException("Vertices must be finite local XYZ coordinates within ±10,000 metres.")).ToArray();
        var uvs = geometry.Uvs.Select(uv => ValidCoordinates(uv, 2) ? new Vector2(uv[0], uv[1])
            : throw new ArgumentException("UV coordinates must be finite pairs within ±10,000.")).ToArray();
        Material? material = AgentSurfaceMaterial(geometry.MaterialObjectId, geometry.MaterialPart, geometry.MaterialSurface);

        using var surface = new SurfaceTool();
        surface.Begin(Mesh.PrimitiveType.Triangles);
        surface.SetMaterial(material ?? new StandardMaterial3D { ResourceName = "Mesh finish" });
        for (int i = 0; i < geometry.Triangles.Length; i += 3)
        {
            int a = geometry.Triangles[i], b = geometry.Triangles[i + 1], c = geometry.Triangles[i + 2];
            if ((uint)a >= vertices.Length || (uint)b >= vertices.Length || (uint)c >= vertices.Length)
                throw new ArgumentException($"Triangle {i / 3} contains an index outside the supplied vertices.");
            var first = vertices[b] - vertices[a];
            var second = vertices[c] - vertices[a];
            var cross = first.Cross(second);
            if (cross.LengthSquared() <= 1e-12 * (double)first.LengthSquared() * second.LengthSquared())
                throw new ArgumentException($"Triangle {i / 3} has coincident or collinear vertices.");
            var normal = cross.Normalized();
            // The API uses counterclockwise outward faces. Godot's front faces are clockwise.
            AddVertex(a, normal);
            AddVertex(c, normal);
            AddVertex(b, normal);
        }
        surface.Index();
        surface.GenerateTangents();
        var root = new Node3D { Name = "Geometry" };
        try
        {
            var part = new MeshInstance3D { Name = "Surface", Mesh = surface.Commit() };
            root.AddChild(part);
            part.Owner = root;
            return new ObjectData { Id = id, Name = string.IsNullOrWhiteSpace(name) ? id : name,
                Kind = "imported", ModelPath = AgentStoreGeometry(root), ModelAnimation = "" };
        }
        finally { root.Free(); }

        void AddVertex(int index, Vector3 normal)
        {
            Vector3 point = vertices[index];
            surface.SetNormal(normal);
            surface.SetUV(uvs.Length > 0 ? uvs[index] : ProjectUv(point, normal));
            surface.AddVertex(point);
        }
    }

    static bool ValidCoordinates(float[]? values, int length) =>
        values != null && values.Length == length && values.All(x => float.IsFinite(x) && Math.Abs(x) <= 10000);

    static Vector2 ProjectUv(Vector3 point, Vector3 normal)
    {
        // Metre-scaled planar mapping on the dominant face axis. Per-face projection
        // creates texture seams at corners without requiring a separate UV index list.
        var axes = normal.Abs();
        if (axes.X >= axes.Y && axes.X >= axes.Z) return new Vector2(-Math.Sign(normal.X) * point.Z, point.Y);
        if (axes.Y >= axes.Z) return new Vector2(point.X, -Math.Sign(normal.Y) * point.Z);
        return new Vector2(Math.Sign(normal.Z) * point.X, point.Y);
    }
}
