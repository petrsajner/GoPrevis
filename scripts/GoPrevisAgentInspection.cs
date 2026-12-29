using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    static IEnumerable<MeshInstance3D> AgentMeshes(Entry entry) =>
        Descendants(entry.Node).OfType<MeshInstance3D>().Where(m => m.Mesh != null && (m.Layers & 1u) != 0 && m.Mesh.GetSurfaceCount() > 0);

    static MeshInstance3D AgentMeshPart(Entry entry, string path) =>
        AgentMeshes(entry).FirstOrDefault(m => entry.Node.GetPathTo(m).ToString() == path)
        ?? AgentMeshes(entry).FirstOrDefault(m => SamePart(entry.Data, entry.Node.GetPathTo(m).ToString(), path))
        ?? throw new ArgumentException("Unknown mesh part. Use a path returned by inspect_object.");

    Entry InspectionEntry(string id)
    {
        if (id == "selected") id = McpSelection ?? throw new ArgumentException("Select a scene object first.");
        return _entries.FirstOrDefault(e => e.Data.Id == id) ?? throw new ArgumentException("Unknown scene object: " + id);
    }

    static object InspectionBounds(Aabb bounds) => new { min = Array3(bounds.Position), max = Array3(bounds.End), size = Array3(bounds.Size) };

    static object InspectionTransform(Transform3D transform) => new
    {
        position = Array3(transform.Origin), rotationDegrees = Array3(transform.Basis.Orthonormalized().GetEuler() * (180f / Mathf.Pi)),
        scale = Array3(transform.Basis.Scale), basisX = Array3(transform.Basis.X), basisY = Array3(transform.Basis.Y), basisZ = Array3(transform.Basis.Z)
    };

    // A resource name may contain an importer filename. Report only its final label.
    static string InspectionLabel(string? name)
    {
        if (string.IsNullOrEmpty(name)) return "";
        string label = name[(Math.Max(name.LastIndexOf('/'), name.LastIndexOf('\\')) + 1)..];
        return label.Length > 128 ? label[..128] : label;
    }

    static object? InspectionTexture(Texture2D? texture) => texture == null ? null :
        new { name = InspectionLabel(texture.ResourceName), width = texture.GetWidth(), height = texture.GetHeight() };

    static object? InspectionMaterial(Material? material)
    {
        if (material == null) return null;
        string name = InspectionLabel(material.ResourceName);
        if (material is not BaseMaterial3D standard) return new { name, type = material.GetClass() };
        var color = standard.AlbedoColor;
        return new { name, type = standard.GetClass(), color = new[] { color.R, color.G, color.B, color.A },
            albedoTexture = InspectionTexture(standard.AlbedoTexture), standard.Roughness, standard.Metallic,
            normalTexture = InspectionTexture(standard.NormalTexture), emissionTexture = InspectionTexture(standard.EmissionTexture),
            metallicTexture = InspectionTexture(standard.MetallicTexture), roughnessTexture = InspectionTexture(standard.RoughnessTexture) };
    }

    static object InspectionSurfaceGeometry(MeshInstance3D instance, int index, ref int verticesRemaining)
    {
        Mesh mesh = instance.Mesh;
        var arrayMesh = mesh as ArrayMesh;
        int? vertexCount = arrayMesh?.SurfaceGetArrayLen(index);
        int? indexCount = arrayMesh?.SurfaceGetArrayIndexLen(index);
        object? worldBounds = null;
        float[][]? sampleWorldVertices = null;
        if (verticesRemaining > 0 && (vertexCount ?? 0) <= verticesRemaining)
        {
            using var arrays = mesh.SurfaceGetArrays(index);
            if (arrays.Count > (int)Mesh.ArrayType.Vertex && arrays[(int)Mesh.ArrayType.Vertex].VariantType == Variant.Type.PackedVector3Array)
            {
                var vertices = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                vertexCount = vertices.Length;
                if (vertices.Length > 0 && vertices.Length <= verticesRemaining)
                {
                    verticesRemaining -= vertices.Length;
                    var world = instance.GlobalTransform;
                    var min = world * vertices[0];
                    var max = min;
                    foreach (var vertex in vertices)
                    {
                        var point = world * vertex;
                        min = min.Min(point); max = max.Max(point);
                    }
                    worldBounds = InspectionBounds(new Aabb(min, max - min));
                    int samples = Math.Min(5, vertices.Length);
                    sampleWorldVertices = Enumerable.Range(0, samples)
                        .Select(i => Array3(world * vertices[(int)((long)i * (vertices.Length - 1) / Math.Max(1, samples - 1))])).ToArray();
                }
            }
        }
        return new { vertexCount, indexCount, worldBounds, sampleWorldVertices };
    }

    JsonObject AgentInspectObject(JsonObject args)
    {
        var entry = InspectionEntry(McpText(args, "id"));
        var (query, offset, limit) = McpPage(args);
        var parts = new List<object>();
        int meshCount = 0, total = 0, verticesRemaining = 100_000;
        foreach (var instance in AgentMeshes(entry))
        {
            meshCount++;
            string path = entry.Node.GetPathTo(instance).ToString();
            var mesh = instance.Mesh;
            for (int index = 0; index < mesh.GetSurfaceCount(); index++)
            {
                var material = instance.GetActiveMaterial(index);
                string surfaceName = mesh is ArrayMesh arrayMesh ? InspectionLabel(arrayMesh.SurfaceGetName(index)) : "";
                string meshName = InspectionLabel(mesh.ResourceName);
                if (!string.IsNullOrEmpty(query) && !(path + " " + meshName + " " + surfaceName + " " + InspectionLabel(material?.ResourceName))
                        .Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
                if (total++ < offset || parts.Count >= limit) continue;
                parts.Add(new { path, name = instance.Name.ToString(), meshName, surfaceIndex = index, surfaceName,
                    surfaceCount = mesh.GetSurfaceCount(), visible = instance.IsVisibleInTree(), skinned = instance.Skin != null,
                    blendShapes = instance.GetBlendShapeCount(), world = InspectionTransform(instance.GlobalTransform),
                    meshWorldBounds = InspectionBounds(instance.GlobalTransform * instance.GetAabb()),
                    material = InspectionMaterial(material), geometry = InspectionSurfaceGeometry(instance, index, ref verticesRemaining) });
            }
        }
        return JsonSerializer.SerializeToNode(new {
            id = entry.Data.Id, entry.Data.Name, time = _time, kind = entry.Data.Kind, meshCount, total, offset,
            nextOffset = offset + parts.Count < total ? (int?)(offset + parts.Count) : null,
            world = InspectionTransform(entry.Node.GlobalTransform), bounds = InspectionBounds(PlacementWorldBounds(entry)),
            notes = "One row per mesh surface. Paths are relative to the object. World coordinates are metres. Sampled vertices and bounds for individual surfaces use the mesh before skin or blend deformation. Missing surface samples exceed the measurement budget.",
            parts
        }, AiDirectorClient.Json)!.AsObject();
    }

    static Vector3? InspectionPoint(JsonObject args, string key)
    {
        if (args[key] == null) return null;
        if (args[key] is not JsonArray { Count: 3 } point) throw new ArgumentException(key + " needs three world coordinates.");
        float Coordinate(int axis) => (float)(point[axis]?.GetValue<double>() ??
            throw new ArgumentException(key + " must contain three numeric coordinates."));
        var value = new Vector3(Coordinate(0), Coordinate(1), Coordinate(2));
        if (!value.IsFinite()) throw new ArgumentException(key + " must contain finite coordinates.");
        return value;
    }

    Aabb InspectionFocus(string? focusId, string? focusPart)
    {
        if (!string.IsNullOrEmpty(focusId))
        {
            var entry = InspectionEntry(focusId);
            if (string.IsNullOrEmpty(focusPart)) return PlacementWorldBounds(entry);
            var part = AgentMeshPart(entry, focusPart);
            return part.GlobalTransform * part.GetAabb();
        }
        if (!string.IsNullOrEmpty(focusPart)) throw new ArgumentException("focusPart needs a focusId from inspect_object.");
        Aabb? all = null;
        foreach (var entry in _entries.Where(e => e.Node.IsVisibleInTree() && e.Data.Light == null))
        {
            var box = PlacementWorldBounds(entry);
            all = all?.Merge(box) ?? box;
        }
        return all ?? new Aabb(new Vector3(-3, 0, -3), new Vector3(6, 3, 6));
    }

    string PositionInspectionCamera(Camera3D camera, JsonObject args, string mode, float aspect)
    {
        string? focusId = args["focusId"]?.GetValue<string>(), focusPart = args["focusPart"]?.GetValue<string>();
        string? cameraId = args["cameraId"]?.GetValue<string>();
        var position = InspectionPoint(args, "position");
        var target = InspectionPoint(args, "target");
        float? cutHeight = args["cutHeight"] == null ? null : (float)McpNumber(args, "cutHeight");
        float? orthoSize = args["orthoSize"] == null ? null : (float)McpNumber(args, "orthoSize");
        bool orthogonal = mode is "top" or "front" or "side";
        if (cutHeight.HasValue && (mode != "top" || !float.IsFinite(cutHeight.Value))) throw new ArgumentException("cutHeight requires a finite world Y and top mode.");
        if (orthoSize.HasValue && (!orthogonal || !float.IsFinite(orthoSize.Value) || orthoSize.Value <= 0))
            throw new ArgumentException("orthoSize is a positive span in metres for top, front or side views.");
        if (position.HasValue && mode != "perspective") throw new ArgumentException("A custom camera position requires perspective mode.");
        if (!string.IsNullOrEmpty(cameraId) && mode != "reverse_camera") throw new ArgumentException("cameraId selects the source for reverse_camera.");
        camera.Near = .025f;
        if (mode == "reverse_camera")
        {
            if (target.HasValue || !string.IsNullOrEmpty(focusId) || !string.IsNullOrEmpty(focusPart))
                throw new ArgumentException("For a reverse view supply just the shot camera. Use perspective to aim at a target.");
            var shot = _cameras.FirstOrDefault(c => c.Id == (string.IsNullOrEmpty(cameraId) ? ActiveCameraId : cameraId))
                ?? throw new ArgumentException("Unknown shot camera.");
            var source = shot.Rig.ShotCamera;
            shot.Rig.CopyLensTo(camera);
            camera.GlobalTransform = new Transform3D(new Basis(Vector3.Up, Mathf.Pi) * source.GlobalBasis.Orthonormalized(), source.GlobalPosition);
            return "turned 180 degrees about world Y at shot camera " + shot.Name;
        }

        var bounds = InspectionFocus(focusId, focusPart);
        var center = target ?? bounds.GetCenter();
        float radius = Math.Max(.05f, bounds.Size.Length() * .5f);
        Vector3 eye, up = Vector3.Up;
        if (orthogonal)
        {
            Vector3 back;
            float span;
            switch (mode)
            {
                case "top": back = Vector3.Up; up = Vector3.Forward; span = Math.Max(bounds.Size.X, bounds.Size.Z); break;
                case "front": back = Vector3.Back; span = Math.Max(bounds.Size.X, bounds.Size.Y); break;
                default: back = Vector3.Right; span = Math.Max(bounds.Size.Z, bounds.Size.Y); break;
            }
            camera.Projection = Camera3D.ProjectionType.Orthogonal;
            camera.Size = orthoSize ?? Math.Max(.25f, span * 1.12f);
            eye = center + back * (radius * 2 + (center - bounds.GetCenter()).Length() + 1);
            if (cutHeight is {} cut)
            {
                eye.Y = Math.Max(eye.Y, cut + 1);
                camera.Near = Math.Max(.025f, eye.Y - cut);
            }
        }
        else
        {
            camera.KeepAspect = Camera3D.KeepAspectEnum.Height;
            camera.Fov = 55;
            float halfFov = Mathf.Atan(Mathf.Tan(Mathf.DegToRad(camera.Fov * .5f)) * Math.Min(1, aspect));
            eye = position ?? center + new Vector3(1, .7f, 1).Normalized() * (radius * 1.12f / Mathf.Sin(halfFov));
        }
        if ((center - eye).LengthSquared() < .000001f) throw new ArgumentException("The inspection position and target must differ.");
        if (Math.Abs((center - eye).Normalized().Dot(up)) > .9999f) up = Vector3.Forward;
        camera.Far = Math.Max(camera.Near + radius * 4 + 20, Math.Max(100, eye.DistanceTo(bounds.GetCenter()) + radius * 2 + 20));
        camera.LookAtFromPosition(eye, center, up);
        return orthogonal ? FormattableString.Invariant($"orthographic span {camera.Size:0.###} m") +
            (cutHeight.HasValue ? FormattableString.Invariant($", clipped above world Y {cutHeight.Value:0.###} m") : "") : "perspective";
    }

    async Task<AiPreviewImage> AgentInspectView(JsonObject args, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (DisplayServer.GetName() == "headless") throw new InvalidOperationException("Spatial inspection needs the graphics renderer.");
        string mode = args["mode"]?.GetValue<string>() ?? "perspective";
        if (mode is not ("top" or "front" or "side" or "perspective" or "reverse_camera")) throw new ArgumentException("Unknown inspection mode.");
        double time = args["time"]?.GetValue<double>() ?? _time;
        AiTime(time, _duration, "Inspection time");
        if (time != _time && _propertyEditBefore != null)
            throw new InvalidOperationException("Finish the current property edit before inspecting a different time.");
        int width = args["width"]?.GetValue<int>() ?? 640;
        if (width is <160 or >1280) throw new ArgumentException("Width must be between 160 and 1280.");
        float aspect = mode is "top" or "front" or "side" ? 1 : ProjectAspect;
        int height = Math.Max(1, (int)Math.Round(width / aspect));
        if (height > 1280) { width = Math.Max(1, (int)Math.Round(width * (1280.0 / height))); height = 1280; }
        var previous = _time;
        bool playing = _playing;
        var view = new SubViewport { Size = new Vector2I(width, height), World3D = _sceneViewport.World3D,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled, PositionalShadowAtlasSize = 2048, Msaa3D = Viewport.Msaa.Msaa2X };
        try
        {
            if (playing) StopHistoryPlayback();
            if (ViewFor(McpStateId(args), args["cameraId"]?.GetValue<string>(), McpHidden(args)) is { } shown) { _sceneView = shown; SetTime(time); }
            else if (time != previous) SetTime(time);
            AddChild(view);
            var camera = new Camera3D { Current = true, CullMask = 1 };
            view.AddChild(camera);
            string framing = PositionInspectionCamera(camera, args, mode, aspect);
            using var image = await CaptureShotImage(view, cancellation);
            string Coords(Vector3 v) => string.Create(CultureInfo.InvariantCulture, $"[{v.X:0.###}, {v.Y:0.###}, {v.Z:0.###}]");
            string caption = FormattableString.Invariant($"{mode} view at {time:0.###} s, {framing}. World eye {Coords(camera.GlobalPosition)}, forward {Coords(-camera.GlobalBasis.Z)}, up {Coords(camera.GlobalBasis.Y)}.");
            return new AiPreviewImage(caption, "data:image/png;base64," + Convert.ToBase64String(image.SavePngToBuffer()));
        }
        finally
        {
            view.QueueFree();
            bool other = _sceneView != null; _sceneView = null;
            if (other || time != previous) SetTime(previous);
            if (playing) SetPlaying(true);
        }
    }
}
