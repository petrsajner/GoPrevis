using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace GoPrevis;

public partial class GoPrevisApp
{
    // The generated asset is an ordinary portable model. Save As, recovery, Undo and
    // scene archives all use the existing imported-model path and asset bundling.
    string AgentStoreGeometry(Node3D assetRoot)
    {
        using var document = new GltfDocument { ImageFormat = "PNG" };
        using var state = new GltfState();
        var result = document.AppendFromScene(assetRoot, state);
        if (result != Godot.Error.Ok) throw new InvalidDataException("Could not encode this geometry: " + result);
        byte[] bytes = document.GenerateBuffer(state);
        if (bytes.Length is < 20 or > 256 * 1024 * 1024)
            throw new InvalidDataException("The generated GLB must fit within the 256 MiB model limit.");

        string folder = ProjectSettings.GlobalizePath(DiagnosticRun
            ? "res://output/test-settings/agent-geometry" : "user://agent-geometry");
        Directory.CreateDirectory(folder);
        string digest = Convert.ToHexStringLower(SHA256.HashData(bytes));
        string model = Path.Combine(folder, digest + ".glb");
        if (File.Exists(model) && AssetMatches(model, digest, bytes.Length)) return model;
        string staging = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllBytes(staging, bytes);
            PortableGltf.ValidatePortable(staging);
            try { File.Move(staging, model, true); }
            catch (IOException) when (File.Exists(model) && AssetMatches(model, digest, bytes.Length)) { }
            return model;
        }
        finally { File.Delete(staging); }

        static bool AssetMatches(string file, string expectedDigest, int expectedSize)
        {
            using var stream = new FileStream(file, FileMode.Open, System.IO.FileAccess.Read, FileShare.Read | FileShare.Delete);
            return stream.Length == expectedSize && Convert.ToHexStringLower(SHA256.HashData(stream)) == expectedDigest;
        }
    }

    ObjectData AgentCopyGeometry(string id, string name, string sourceObjectId, string sourcePart)
    {
        var source = _entries.FirstOrDefault(e => e.Data.Id == sourceObjectId)
            ?? throw new ArgumentException("Choose a source object from the current scene.");
        var part = string.IsNullOrEmpty(sourcePart) ? null : AgentMeshPart(source, sourcePart);
        var meshes = part == null ? AgentMeshes(source).Where(m => m.IsVisibleInTree()).ToArray()
            : part.IsVisibleInTree() ? new[] { part } : Array.Empty<MeshInstance3D>();
        if (meshes.Length == 0) throw new ArgumentException("The source has no visible geometry at the current playhead.");
        var pivot = (part ?? source.Node).GlobalTransform;
        var scale = pivot.Basis.Scale.Abs();
        if (!pivot.IsFinite() || Math.Min(scale.X, Math.Min(scale.Y, scale.Z)) < 0.000001f)
            throw new ArgumentException("The source has a zero or invalid world scale at the current playhead.");
        var rotation = new Basis(pivot.Basis.GetRotationQuaternion());
        var placement = new Transform3D(rotation.ScaledLocal(scale), pivot.Origin);
        var inverse = placement.AffineInverse();
        var root = new Node3D { Name = "Geometry" };
        try
        {
            // Ordinary parts need one mesh. For a rotated child of a non-uniformly
            // scaled assembly the relative basis may contain shear. Preserve the
            // original transform chain, since glTF node TRS cannot encode shear.
            var hierarchy = new Dictionary<Node3D,Node3D>();
            Node3D? toLocal = null;
            Node3D Ancestor(Node3D original)
            {
                if (hierarchy.TryGetValue(original, out var existing)) return existing;
                var parent = original.TopLevel ? null : original.GetParentNode3D();
                Node3D parentCopy;
                if (parent == null)
                {
                    if (toLocal == null)
                    {
                        var undoScale = Attach(root, new Node3D(), "LocalUnits",
                            new Transform3D(Basis.FromScale(Vector3.One / scale), Vector3.Zero), root);
                        var invRigid = new Transform3D(rotation, pivot.Origin).AffineInverse();
                        toLocal = Attach(undoScale, new Node3D(), "LocalFrame", invRigid, root);
                    }
                    parentCopy = toLocal;
                }
                else parentCopy = Ancestor(parent);
                var clone = Attach(parentCopy, new Node3D(), "Frame", original.Transform, root);
                hierarchy.Add(original, clone);
                return clone;
            }
            int index = 0;
            foreach (var mesh in meshes)
            {
                var relative = inverse * mesh.GlobalTransform;
                var parent = root;
                if (HasShear(relative.Basis))
                {
                    parent = Ancestor(mesh);
                    relative = Transform3D.Identity;
                }
                string label = mesh.Name.ToString();
                if (label.StartsWith('@')) label = "Part" + (index + 1);
                var clone = CaptureStaticMesh(mesh);
                Attach(parent, clone, label, relative, root);
                index++;
            }
            return new ObjectData {
                Id=id, Name=string.IsNullOrWhiteSpace(name) ? source.Data.Name + " copy" : name,
                Kind="imported", ModelPath=AgentStoreGeometry(root), ModelAnimation="",
                Position=Array3(pivot.Origin), Rotation=Array3(rotation.GetEuler() * 180 / Mathf.Pi), Scale=Array3(scale)
            };
        }
        finally { root.Free(); }
    }

    static bool HasShear(Basis basis)
    {
        var x = basis.X.Normalized();
        var y = basis.Y.Normalized();
        var z = basis.Z.Normalized();
        return Math.Abs(x.Dot(y)) > 0.00001f || Math.Abs(y.Dot(z)) > 0.00001f || Math.Abs(z.Dot(x)) > 0.00001f;
    }

    static Node3D Attach(Node3D parent, Node3D child, string label, Transform3D transform, Node3D owner)
    {
        child.Name = label.ValidateNodeName();
        child.Transform = transform;
        parent.AddChild(child, true);
        child.Owner = owner;
        return child;
    }

    static MeshInstance3D CaptureStaticMesh(MeshInstance3D source)
    {
        var mesh = source.Mesh ?? throw new InvalidDataException("The source mesh is empty.");
        bool activeMorph = Enumerable.Range(0, source.GetBlendShapeCount()).Any(i => Math.Abs(source.GetBlendShapeValue(i)) > 0.000001f);
        var skeleton = source.GetNodeOrNull<Skeleton3D>(source.Skeleton);
        bool skinned = source.Skin != null || (skeleton != null && HasSkinWeights(mesh));
        if (skinned && (activeMorph || skeleton == null))
            throw new InvalidDataException("This posed mesh cannot be frozen accurately. Choose a rigid part or a mesh with a bound skeleton and no active morphs.");
        if (skinned)
            mesh = source.BakeMeshFromCurrentSkeletonPose() ?? throw new InvalidDataException("Could not bake the current skeleton pose.");
        else if (activeMorph)
            mesh = source.BakeMeshFromCurrentBlendShapeMix() ?? throw new InvalidDataException("Could not bake the current blend shapes.");
        return StaticMeshWithMaterials(source, mesh);

        static bool HasSkinWeights(Mesh original)
        {
            for (int i = 0; i < original.GetSurfaceCount(); i++)
                if (original.SurfaceGetArrays(i)[(int)Mesh.ArrayType.Bones].VariantType != Variant.Type.Nil) return true;
            return false;
        }
    }
}
