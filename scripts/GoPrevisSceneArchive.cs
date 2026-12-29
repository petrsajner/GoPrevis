using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace GoPrevis;

public partial class GoPrevisApp
{
    void ExportSceneArchive()
    {
        if(OperationRunning())return;
        ChooseFile("Export portable scene archive", FileDialog.FileModeEnum.SaveFile,
            new[] { "*.goprevispack ; GoPrevis scene archive" }, selected =>
            {
                string path = SceneArchive.IsArchive(selected) ? selected : selected + SceneArchive.Extension;
                SaveSceneArchive(path, string.Equals(Path.GetFullPath(path), _projectPath,
                    OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));
            });
        if (!string.IsNullOrEmpty(_projectPath)) _fileDialog.CurrentDir = Path.GetDirectoryName(Path.GetFullPath(_projectPath))!;
        _fileDialog.CurrentFile = ProjectDisplayName + SceneArchive.Extension;
        _fileDialog.GetLineEdit().SelectAll();
    }

    void SaveSceneArchive(string path, bool makeCurrent)
    {
        StopHistoryPlayback();
        var missing = new List<string>();
        var text = WriteSceneArchive(path, missing, out var packed);
        RememberPackedAssets(path, packed);
        if (makeCurrent)
        {
            string saved = Path.GetFullPath(path);
            RebindSavedProjectHistory(_projectPath, saved);
            _projectPath = saved;
            MarkProjectClean(text);
        }
        Status("Saved portable scene archive: " + Path.GetFileName(path) + MissingFilesNote(missing));
    }

    static string ArchiveCache => ProjectSettings.GlobalizePath(DiagnosticRun ? "res://output/archive-cache" : "user://archive-cache");

    string WriteSceneArchive(string path, List<string> missing, out Dictionary<string, string> packed)
    {
        string baseDirectory = string.IsNullOrEmpty(_projectPath) ? Directory.GetCurrentDirectory() : Path.GetDirectoryName(Path.GetFullPath(_projectPath))!;
        packed = new(AssetLocator.Paths);
        return SceneArchive.Write(path, Snapshot(), baseDirectory, _time, WriteSceneInterchange, ConvertFbxToPortableModel, missing, packed);
    }

    // A source deleted after saving is unpacked from the archive when the scene needs it again.
    static void RememberPackedAssets(string archive, Dictionary<string, string> packed)
    {
        string file = Path.GetFullPath(archive), cache = ArchiveCache;
        foreach (var (source, member) in packed)
            if (!AssetLocator.Paths.Equals(source, Path.GetFullPath(Path.Combine(cache, member))))
                AssetLocator.Remember(source, () => SceneArchive.Unpack(file, member, cache));
    }

    void OpenSceneArchive(string path)
    {
        string fullPath = Path.GetFullPath(path);
        var archive = SceneArchive.Open(fullPath, ArchiveCache);
        var before = Snapshot();
        string? objectId = _selected?.Data.Id, cameraId = _selectedCamera?.Id;
        double time = _time;
        try
        {
            Restore(archive.Document, archive.BaseDirectory);
            PushUndoSnapshot(before);
            _projectPath = fullPath;
            MarkProjectClean(archive.DocumentText);
            Status("Opened " + Path.GetFileName(path) + " · Save updates this archive.");
        }
        catch
        {
            Restore(before, "");
            SetTime(time);
            RestoreInteractionSelection(objectId, cameraId);
            throw;
        }
        ReportMissingFiles();
    }

    static string ConvertFbxToPortableModel(string source, string output)
    {
        using var importer = new FbxDocument();
        using var inputState = new FbxState { HandleBinaryImageMode = GltfState.HandleBinaryImageModeEnum.EmbedAsUncompressed };
        var result = importer.AppendFromFile(source, inputState);
        if (result != Godot.Error.Ok) throw new InvalidDataException("Cannot read FBX model: " + Path.GetFileName(source));
        var images = inputState.GetImages();
        if (images.Any(image => image == null) || inputState.GetTextures().Any(texture =>
            texture == null || texture.SrcImage < 0 || texture.SrcImage >= images.Count))
            throw new InvalidDataException("An FBX texture could not be loaded. Restore the model's textures before archiving.");
        var model = importer.GenerateScene(inputState) ?? throw new InvalidDataException("The FBX contains no importable scene.");
        try { WriteGlb(model, output); }
        finally { model.Free(); }
        PortableGltf.ValidatePortable(output);
        return output;
    }

    static void WriteGlb(Node root, string path)
    {
        using var document = new GltfDocument { ImageFormat = "PNG" };
        using var state = new GltfState();
        var error = document.AppendFromScene(root, state);
        if (error == Godot.Error.Ok) error = document.WriteToFilesystem(state, path);
        if (error != Godot.Error.Ok) throw new IOException("Could not create the interchange GLB (" + error + ").");
    }

    static MeshInstance3D StaticMeshWithMaterials(MeshInstance3D source, Mesh geometry)
    {
        var copy = new MeshInstance3D { Mesh = geometry, Skeleton = new NodePath("") };
        for (int i = 0; i < source.Mesh.GetSurfaceCount(); i++)
            copy.SetSurfaceOverrideMaterial(i, source.GetActiveMaterial(i));
        return copy;
    }

    // The native document owns editable motion. This second representation is
    // a standard posed scene that other 3D applications can open immediately.
    void WriteSceneInterchange(string file)
    {
        var scene = new Node3D { Name="GoPrevis Scene" };
        try
        {
            void Attach(Node parent, Node3D child, string name, Transform3D transform)
            {
                child.Name = string.IsNullOrWhiteSpace(name) ? "Object" : name.ValidateNodeName();
                child.Transform = transform;
                parent.AddChild(child, true);
                child.Owner = scene;
            }
            void CopyMesh(Node3D parent, MeshInstance3D original, Transform3D relative)
            {
                if (!original.IsVisibleInTree() || original.Mesh == null || (original.Layers & 1u) == 0) return;
                var mesh = original.Mesh;
                if (original.Skin != null && original.GetNodeOrNull<Skeleton3D>(original.Skeleton) != null)
                    mesh = original.BakeMeshFromCurrentSkeletonPose() ?? throw new InvalidDataException("Cannot capture the posed mesh: " + original.Name);
                var copy = StaticMeshWithMaterials(original, mesh);
                Attach(parent, copy, original.Name, relative);
            }
            foreach (var entry in _entries.Where(e=>e.Node.IsVisibleInTree()))
            {
                var parent = new Node3D();
                var origin = entry.Node.GlobalTransform;
                Attach(scene, parent, entry.Data.Name, origin);
                var inverse = origin.AffineInverse();
                foreach (var node in Descendants(entry.Node))
                {
                    if (node is MeshInstance3D mesh) CopyMesh(parent, mesh, inverse * mesh.GlobalTransform);
                    else if (node is Light3D light && light.IsVisibleInTree() && light.Duplicate() is Light3D copy)
                        Attach(parent, copy, light.Name, inverse * light.GlobalTransform);
                }
            }
            if (_sceneGround is {} ground) CopyMesh(scene, ground, ground.GlobalTransform);
            float aspect = ProjectResolution.X / (float)ProjectResolution.Y;
            foreach (var camera in _cameras)
            {
                var source = camera.Rig.ShotCamera;
                var copy = new Camera3D { Near=source.Near, Far=source.Far, KeepAspect=Camera3D.KeepAspectEnum.Height,
                    Fov=Mathf.RadToDeg(2 * Mathf.Atan(Mathf.Tan(Mathf.DegToRad(source.Fov)/2)/aspect)) };
                Attach(scene, copy, camera.Name, source.GlobalTransform);
            }
            WriteGlb(scene,file);
        }
        finally { scene.Free(); }
    }
}
