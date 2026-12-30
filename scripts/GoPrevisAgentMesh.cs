using Godot;
using System;
using System.Linq;

namespace GoPrevis;

public sealed class AiMeshGeometry
{
    public float[][] Vertices { get; set; } = Array.Empty<float[]>();
    public int[] Triangles { get; set; } = Array.Empty<int>();
    public float[][] Uvs { get; set; } = Array.Empty<float[]>();
    /// <summary>Faces that meet at a smaller angle (degrees) share a smooth normal. Zero keeps every face flat.</summary>
    public double SmoothAngle { get; set; }
    /// <summary>Pairs of vertex indices whose edge stays sharp whatever its angle.</summary>
    public int[][] SharpEdges { get; set; } = Array.Empty<int[]>();
    /// <summary>One local normal per vertex. Given normals win over SmoothAngle.</summary>
    public float[][] Normals { get; set; } = Array.Empty<float[]>();
    public string? MaterialObjectId { get; set; }
    public string? MaterialPart { get; set; }
    public int? MaterialSurface { get; set; }
}

public partial class GoPrevisApp
{
    ObjectData AgentBuildMesh(string id, string name, AiMeshGeometry geometry)
    {
        var mesh = AgentMeshSurface(geometry); var root = new Node3D { Name = "Geometry" };
        try
        {
            var part = new MeshInstance3D { Name = "Surface", Mesh = mesh };
            root.AddChild(part);
            part.Owner = root;
            return new ObjectData { Id = id, Name = string.IsNullOrWhiteSpace(name) ? id : name,
                Kind = "imported", ModelPath = AgentStoreGeometry(root), ModelAnimation = "" };
        }
        finally { root.Free(); }
    }

    ArrayMesh AgentMeshSurface(AiMeshGeometry geometry)
    {
        if (geometry.Vertices is not { Length: >= 3 } ||
            geometry.Triangles is not { Length: >= 3 } || geometry.Triangles.Length % 3 != 0)
            throw new ArgumentException("Provide at least 3 vertices and at least 1 triangle as triples of vertex indices.");
        if (geometry.Uvs == null || (geometry.Uvs.Length != 0 && geometry.Uvs.Length != geometry.Vertices.Length))
            throw new ArgumentException("Provide one UV pair per vertex, or an empty UV array for automatic texture coordinates.");
        var vertices = geometry.Vertices.Select(v => ValidCoordinates(v, 3) ? new Vector3(v[0], v[1], v[2])
            : throw new ArgumentException("Vertices must be finite local XYZ coordinates within ±10,000 metres.")).ToArray();
        var uvs = geometry.Uvs.Select(uv => ValidCoordinates(uv, 2) ? new Vector2(uv[0], uv[1])
            : throw new ArgumentException("UV coordinates must be finite pairs within ±10,000.")).ToArray();
        if (geometry.Normals is { Length: > 0 } && geometry.Normals.Length != vertices.Length)
            throw new ArgumentException($"Provide one normal per vertex ({vertices.Length}), not {geometry.Normals.Length}, or leave normals out.");
        var given = (geometry.Normals ?? Array.Empty<float[]>()).Select((n, i) => ValidCoordinates(n, 3) ? new Vector3(n[0], n[1], n[2])
            : throw new ArgumentException($"Normal {i} must be a finite XYZ direction.")).ToArray();
        if (!double.IsFinite(geometry.SmoothAngle)) throw new ArgumentException("smoothAngle must be a number of degrees.");
        foreach (var edge in geometry.SharpEdges ?? Array.Empty<int[]>())
            if (edge is not { Length: 2 } || edge.Any(i => (uint)i >= vertices.Length))
                throw new ArgumentException("Each sharp edge is a pair of vertex indices, e.g. [4, 5].");
        Material? material = AgentSurfaceMaterial(geometry.MaterialObjectId, geometry.MaterialPart, geometry.MaterialSurface);

        var faces = new Vector3[geometry.Triangles.Length / 3];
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
            faces[i / 3] = cross.Normalized();
        }
        var corners = given.Length == 0 && geometry.SmoothAngle > 0
            ? MeshSmoothing.CornerNormals(vertices, geometry.Triangles, faces, geometry.SmoothAngle, geometry.SharpEdges ?? Array.Empty<int[]>()) : null;
        for (int i = 0; i < geometry.Triangles.Length; i += 3)
        {
            // The API uses counterclockwise outward faces. Godot's front faces are clockwise.
            AddVertex(i);
            AddVertex(i + 2);
            AddVertex(i + 1);
        }
        surface.Index();
        surface.GenerateTangents();
        return surface.Commit();

        void AddVertex(int corner)
        {
            int index = geometry.Triangles[corner];
            Vector3 point = vertices[index], face = faces[corner / 3];
            surface.SetNormal(given.Length > 0 && given[index].LengthSquared() > 1e-12f ? given[index].Normalized() : corners?[corner] ?? face);
            surface.SetUV(uvs.Length > 0 ? uvs[index] : ProjectUv(point, face));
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

    /// <summary>GP-005: Builds a self-contained textured image plane GLB with exact metre dimensions, UV rect and lighting mode.</summary>
    ObjectData AgentBuildImagePlane(
        string id,
        string name,
        string imagePath,
        float width,
        float height,
        bool unshaded,
        bool doubleSided,
        string alphaMode,
        float[]? uvRect,
        float roughness,
        float metallic)
    {
        if (!float.IsFinite(width) || !float.IsFinite(height) || width < 0.001f || height < 0.001f || width > 10000f || height > 10000f)
            throw new ArgumentException("Image plane width and height must be between 0.001 and 10,000 metres.");
        if (!float.IsFinite(roughness) || roughness < 0 || roughness > 1 || !float.IsFinite(metallic) || metallic < 0 || metallic > 1)
            throw new ArgumentException("roughness and metallic must be between 0 and 1.");

        float u0 = 0f, v0 = 0f, u1 = 1f, v1 = 1f;
        if (uvRect is { Length: > 0 })
        {
            if (uvRect.Length != 4 || uvRect.Any(x => !float.IsFinite(x) || Math.Abs(x) > 10000f))
                throw new ArgumentException("uvRect must be [u0, v0, u1, v1] of finite UV coordinates.");
            u0 = uvRect[0]; v0 = uvRect[1]; u1 = uvRect[2]; v1 = uvRect[3];
        }

        using var img = Image.LoadFromFile(imagePath);
        if (img == null || img.IsEmpty())
            throw new InvalidOperationException("Could not decode image file: " + System.IO.Path.GetFileName(imagePath));
        var tex = ImageTexture.CreateFromImage(img);

        string mode = string.IsNullOrWhiteSpace(alphaMode) ? "opaque" : alphaMode.Trim().ToLowerInvariant();
        if (mode is not ("opaque" or "alpha" or "scissor"))
            throw new ArgumentException("alphaMode must be 'opaque', 'alpha', or 'scissor'.");

        var mat = new StandardMaterial3D
        {
            ResourceName = "Image plane",
            AlbedoTexture = tex,
            AlbedoColor = Colors.White,
            Roughness = roughness,
            Metallic = metallic,
            ShadingMode = unshaded ? BaseMaterial3D.ShadingModeEnum.Unshaded : BaseMaterial3D.ShadingModeEnum.PerPixel,
            CullMode = doubleSided ? BaseMaterial3D.CullModeEnum.Disabled : BaseMaterial3D.CullModeEnum.Back,
            Transparency = mode switch
            {
                "alpha" => BaseMaterial3D.TransparencyEnum.Alpha,
                "scissor" => BaseMaterial3D.TransparencyEnum.AlphaScissor,
                _ => BaseMaterial3D.TransparencyEnum.Disabled
            }
        };

        float hw = width * 0.5f, hh = height * 0.5f;
        var tl = new Vector3(-hw, hh, 0);
        var tr = new Vector3(hw, hh, 0);
        var br = new Vector3(hw, -hh, 0);
        var bl = new Vector3(-hw, -hh, 0);
        var uvTl = new Vector2(u0, v0);
        var uvTr = new Vector2(u1, v0);
        var uvBr = new Vector2(u1, v1);
        var uvBl = new Vector2(u0, v1);

        using var surface = new SurfaceTool();
        surface.Begin(Mesh.PrimitiveType.Triangles);
        surface.SetMaterial(mat);
        void Emit(Vector3 p, Vector2 uv)
        {
            surface.SetNormal(Vector3.Back);
            surface.SetUV(uv);
            surface.AddVertex(p);
        }
        // Clockwise when viewed from +Z => Godot front face pointing +Z.
        Emit(tl, uvTl); Emit(tr, uvTr); Emit(br, uvBr);
        Emit(tl, uvTl); Emit(br, uvBr); Emit(bl, uvBl);
        surface.Index();
        surface.GenerateTangents();

        var root = new Node3D { Name = "ImagePlane" };
        try
        {
            var part = new MeshInstance3D { Name = "Surface", Mesh = surface.Commit() };
            root.AddChild(part);
            part.Owner = root;
            return new ObjectData
            {
                Id = id,
                Name = string.IsNullOrWhiteSpace(name) ? id : name,
                Kind = "imported",
                ModelPath = AgentStoreGeometry(root),
                ModelAnimation = ""
            };
        }
        finally { root.Free(); }
    }
}
