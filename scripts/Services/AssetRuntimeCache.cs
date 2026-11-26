using Godot;
using System;
using System.Collections.Generic;
using System.IO;

namespace GoPrevis;

/// <summary>
/// Bounded in-memory LRU cache for parsed BVH motions, packed GLTF/FBX scene templates,
/// and compiled trimesh collision shapes. Invalidates automatically when file size or
/// modification time changes on disk, eliminating repeated disk I/O, glTF parsing, and
/// trimesh builds during Undo/Redo and multi-instance scenes.
/// </summary>
public static class AssetRuntimeCache
{
    public const int MaxBvhEntries = 64;
    public const int MaxModelEntries = 48;

    readonly record struct FileStamp(string FullPath, long Length, long LastWriteUtcTicks);

    sealed class CachedBvh
    {
        public required FileStamp Stamp;
        public required BvhMotion Motion;
        public LinkedListNode<FileStamp>? LruNode;
    }

    sealed class CachedModel
    {
        public required FileStamp Stamp;
        public required PackedScene Scene;
        public required Shape3D?[] TrimeshShapes;
        public LinkedListNode<FileStamp>? LruNode;
    }

    static readonly object Sync = new();
    static readonly IEqualityComparer<string> PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    static readonly Dictionary<FileStamp, CachedBvh> BvhCache = new(new FileStampComparer());
    static readonly LinkedList<FileStamp> BvhLru = new();
    static readonly Dictionary<FileStamp, CachedModel> ModelCache = new(new FileStampComparer());
    static readonly LinkedList<FileStamp> ModelLru = new();

    sealed class FileStampComparer : IEqualityComparer<FileStamp>
    {
        public bool Equals(FileStamp x, FileStamp y) =>
            x.Length == y.Length && x.LastWriteUtcTicks == y.LastWriteUtcTicks && PathComparer.Equals(x.FullPath, y.FullPath);

        public int GetHashCode(FileStamp obj) =>
            HashCode.Combine(PathComparer.GetHashCode(obj.FullPath), obj.Length, obj.LastWriteUtcTicks);
    }

    public static int BvhCacheCount { get { lock (Sync) return BvhCache.Count; } }
    public static int ModelCacheCount { get { lock (Sync) return ModelCache.Count; } }

    public static BvhMotion LoadBvh(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new FormatException("Choose a BVH motion file.");
        try
        {
            string fullPath = Path.GetFullPath(path);
            var info = new FileInfo(fullPath);
            if (!info.Exists) throw new FileNotFoundException("Could not find BVH file.", fullPath);
            if (info.Length > 256L * 1024 * 1024)
                throw new FormatException("This BVH file exceeds the prototype's 256 MB import limit.");

            var stamp = new FileStamp(fullPath, info.Length, info.LastWriteTimeUtc.Ticks);
            lock (Sync)
            {
                if (BvhCache.TryGetValue(stamp, out var hit))
                {
                    Touch(BvhLru, hit.LruNode!);
                    return hit.Motion;
                }
            }

            var parsed = BvhMotion.Parse(File.ReadAllText(fullPath));
            lock (Sync)
            {
                if (BvhCache.TryGetValue(stamp, out var existing))
                {
                    Touch(BvhLru, existing.LruNode!);
                    return existing.Motion;
                }
                while (BvhCache.Count >= MaxBvhEntries && BvhLru.Last != null)
                {
                    BvhCache.Remove(BvhLru.Last.Value);
                    BvhLru.RemoveLast();
                }
                var node = BvhLru.AddFirst(stamp);
                BvhCache[stamp] = new CachedBvh { Stamp = stamp, Motion = parsed, LruNode = node };
            }
            return parsed;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            throw new FormatException($"Could not read BVH file: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Instantiates a fresh scene tree from a cached immutable PackedScene template and attaches
    /// cached immutable trimesh collision shapes to its meshes.
    /// </summary>
    public static Node InstantiateModel(string path, Node3D sceneRoot)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new InvalidDataException("The model path is missing.");
        string fullPath = Path.GetFullPath(path);
        var info = new FileInfo(fullPath);
        if (!info.Exists) throw new InvalidDataException("The model file could not be found: " + Path.GetFileName(fullPath));

        var stamp = new FileStamp(fullPath, info.Length, info.LastWriteTimeUtc.Ticks);
        CachedModel? cached = null;
        lock (Sync)
        {
            if (ModelCache.TryGetValue(stamp, out cached))
                Touch(ModelLru, cached.LruNode!);
        }

        if (cached == null)
        {
            bool fbx = Path.GetExtension(fullPath).Equals(".fbx", StringComparison.OrdinalIgnoreCase);
            using GltfDocument document = fbx ? new FbxDocument() : new GltfDocument();
            using GltfState state = fbx ? new FbxState() : new GltfState();
            var result = document.AppendFromFile(fullPath, state);
            if (result != Godot.Error.Ok)
                throw new InvalidDataException("The model could not be imported: " + result);

            var template = document.GenerateScene(state)
                ?? throw new InvalidDataException("No scene was found in the model.");
            var shapes = BuildTrimeshShapes(template);
            SetRecursiveOwner(template, template);
            var packed = new PackedScene();
            if (packed.Pack(template) != Godot.Error.Ok)
            {
                packed.Dispose();
                AttachCachedTrimeshCollisions(template, sceneRoot, shapes);
                return template;
            }
            template.Free();

            lock (Sync)
            {
                if (ModelCache.TryGetValue(stamp, out var existing))
                {
                    packed.Dispose();
                    Touch(ModelLru, existing.LruNode!);
                    cached = existing;
                }
                else
                {
                    while (ModelCache.Count >= MaxModelEntries && ModelLru.Last != null)
                    {
                        var oldest = ModelLru.Last.Value;
                        if (ModelCache.Remove(oldest, out var evicted))
                            evicted.Scene.Dispose();
                        ModelLru.RemoveLast();
                    }
                    var node = ModelLru.AddFirst(stamp);
                    cached = new CachedModel { Stamp = stamp, Scene = packed, TrimeshShapes = shapes, LruNode = node };
                    ModelCache[stamp] = cached;
                }
            }
        }

        var model = cached.Scene.Instantiate()
            ?? throw new InvalidDataException("No scene was found in the model.");
        AttachCachedTrimeshCollisions(model, sceneRoot, cached.TrimeshShapes);
        return model;
    }

    static void SetRecursiveOwner(Node node, Node owner)
    {
        int count = node.GetChildCount();
        for (int i = 0; i < count; i++)
        {
            var child = node.GetChild(i);
            child.Owner = owner;
            SetRecursiveOwner(child, owner);
        }
    }

    static Shape3D?[] BuildTrimeshShapes(Node model)
    {
        var meshes = CollectMeshes(model);
        var shapes = new Shape3D?[meshes.Count];
        for (int i = 0; i < meshes.Count; i++)
        {
            var mesh = meshes[i].Mesh;
            shapes[i] = mesh != null ? mesh.CreateTrimeshShape() : null;
        }
        return shapes;
    }

    static void AttachCachedTrimeshCollisions(Node model, Node3D sceneRoot, Shape3D?[] shapes)
    {
        var meshes = CollectMeshes(model);
        if (meshes.Count == 0) return;

        for (int i = 0; i < meshes.Count; i++)
        {
            var shape = i < shapes.Length ? shapes[i] : meshes[i].Mesh?.CreateTrimeshShape();
            if (shape == null) continue;
            var body = new StaticBody3D();
            body.SetMeta("scene_root", sceneRoot);
            var collider = new CollisionShape3D { Shape = shape };
            body.AddChild(collider);
            meshes[i].AddChild(body);
        }
    }

    static List<MeshInstance3D> CollectMeshes(Node root)
    {
        var list = new List<MeshInstance3D>();
        var stack = new Stack<Node>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var current = stack.Pop();
            if (current is MeshInstance3D meshInstance && meshInstance.Mesh != null)
                list.Add(meshInstance);
            int count = current.GetChildCount();
            for (int i = count - 1; i >= 0; i--)
                stack.Push(current.GetChild(i));
        }
        return list;
    }

    static void Touch(LinkedList<FileStamp> lru, LinkedListNode<FileStamp> node)
    {
        if (lru.First != node)
        {
            lru.Remove(node);
            lru.AddFirst(node);
        }
    }

    public static void ClearBvhCache()
    {
        lock (Sync)
        {
            BvhCache.Clear();
            BvhLru.Clear();
        }
    }

    public static void ClearModelCache()
    {
        lock (Sync)
        {
            foreach (var entry in ModelCache.Values)
                entry.Scene.Dispose();
            ModelCache.Clear();
            ModelLru.Clear();
        }
    }

    public static void ClearAll()
    {
        ClearBvhCache();
        ClearModelCache();
    }
}
