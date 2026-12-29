using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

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
        public required string Key;
        public required PackedScene Scene;
        public required Shape3D?[] TrimeshShapes;
        public LinkedListNode<string>? LruNode;
    }

    static readonly object Sync = new();
    static readonly IEqualityComparer<string> PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    static readonly Dictionary<FileStamp, CachedBvh> BvhCache = new(new FileStampComparer());
    static readonly LinkedList<FileStamp> BvhLru = new();
    static readonly Dictionary<FileStamp, string> ModelStampToKey = new(new FileStampComparer());
    static readonly Dictionary<string, CachedModel> ModelCache = new(StringComparer.Ordinal);
    static readonly LinkedList<string> ModelLru = new();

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
            string fullPath = AssetLocator.Locate(path);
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

    static string ComputeModelCacheKey(string fullPath, FileStamp stamp)
    {
        // Self-contained binary .glb files are uniquely determined by their byte content:
        // deduplicating by SHA-256 lets identical copies in different folders (e.g. after Save As
        // or relocating a project) reuse the exact same PackedScene and GPU RIDs (GP-007).
        if (Path.GetExtension(fullPath).Equals(".glb", StringComparison.OrdinalIgnoreCase) && stamp.Length <= 256L * 1024 * 1024)
        {
            using var stream = File.OpenRead(fullPath);
            return "glb:" + Convert.ToHexStringLower(SHA256.HashData(stream));
        }
        return $"path:{stamp.FullPath}|{stamp.Length}|{stamp.LastWriteUtcTicks}";
    }

    /// <summary>
    /// Instantiates a fresh scene tree from a cached immutable PackedScene template and attaches
    /// cached immutable trimesh collision shapes to its meshes.
    /// </summary>
    public static Node InstantiateModel(string path, Node3D sceneRoot, bool deferStaticCollisions = false) => Instantiate(path, sceneRoot, deferStaticCollisions);

    /// <summary>The model without collision shapes, for reading its parts. The caller frees it.</summary>
    public static Node ReadModel(string path) => Instantiate(path, null, false);

    /// <summary>SHA-256 of a model file. A file is read again only after it changes.</summary>
    public static string ContentKey(string path)
    {
        string fullPath = AssetLocator.Locate(path); var info = new FileInfo(fullPath);
        if (!info.Exists) return "";
        var stamp = new FileStamp(fullPath, info.Length, info.LastWriteTimeUtc.Ticks);
        lock (Sync) if (ContentKeys.TryGetValue(stamp, out var known)) return known;
        using var stream = new FileStream(fullPath, FileMode.Open, System.IO.FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        string key = Convert.ToHexStringLower(SHA256.HashData(stream));
        lock (Sync) ContentKeys[stamp] = key;
        return key;
    }
    static readonly Dictionary<FileStamp, string> ContentKeys = new(new FileStampComparer());

    static Node Instantiate(string path, Node3D? sceneRoot, bool deferStaticCollisions)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new InvalidDataException("The model path is missing.");
        string fullPath = AssetLocator.Locate(path);
        var info = new FileInfo(fullPath);
        if (!info.Exists) throw new InvalidDataException("The model file could not be found: " + Path.GetFileName(fullPath));

        var stamp = new FileStamp(fullPath, info.Length, info.LastWriteTimeUtc.Ticks);
        CachedModel? cached = null;
        string? cacheKey = null;
        lock (Sync)
        {
            if (ModelStampToKey.TryGetValue(stamp, out cacheKey) && ModelCache.TryGetValue(cacheKey, out cached))
                Touch(ModelLru, cached.LruNode!);
        }

        if (cached == null)
        {
            cacheKey ??= ComputeModelCacheKey(fullPath, stamp);
            lock (Sync)
            {
                if (ModelCache.TryGetValue(cacheKey, out cached))
                {
                    ModelStampToKey[stamp] = cacheKey;
                    Touch(ModelLru, cached.LruNode!);
                }
            }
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
            // The importer names the root after the file. Part paths start with it, and the file name differs between an import and a saved project.
            template.Name = "Model";
            var shapes = new Shape3D?[CollectMeshes(template).Count];
            SetRecursiveOwner(template, template);
            var packed = new PackedScene();
            if (packed.Pack(template) != Godot.Error.Ok)
            {
                packed.Dispose();
                if (sceneRoot != null) AttachCachedTrimeshCollisions(template, sceneRoot, shapes, deferStaticCollisions);
                return template;
            }
            template.Free();

            lock (Sync)
            {
                if (ModelCache.TryGetValue(cacheKey!, out var existing))
                {
                    packed.Dispose();
                    ModelStampToKey[stamp] = cacheKey!;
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
                    var node = ModelLru.AddFirst(cacheKey!);
                    cached = new CachedModel { Key = cacheKey!, Scene = packed, TrimeshShapes = shapes, LruNode = node };
                    ModelCache[cacheKey!] = cached;
                    ModelStampToKey[stamp] = cacheKey!;
                }
            }
        }

        var model = cached.Scene.Instantiate()
            ?? throw new InvalidDataException("No scene was found in the model.");
        if (sceneRoot != null) AttachCachedTrimeshCollisions(model, sceneRoot, cached.TrimeshShapes, deferStaticCollisions);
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

    sealed class PendingMesh(int index, Mesh mesh, CollisionShape3D collider, Aabb bounds)
    {
        public int Index { get; } = index;
        public Mesh Mesh { get; } = mesh;
        public CollisionShape3D Collider { get; } = collider;
        public Aabb Bounds { get; } = bounds;
        public ulong? ActivatedFrame { get; set; }
    }
    sealed record PendingModel(Node3D Model, Aabb Bounds, List<PendingMesh> Meshes, Shape3D?[] Cache);

    // Main-thread ownership matches the scene tree. Templates may be evicted while these live instances remain.
    static readonly Dictionary<ulong, PendingModel> PendingCollisions = new();

    static void AttachCachedTrimeshCollisions(Node model, Node3D sceneRoot, Shape3D?[] shapes, bool defer)
    {
        var meshes = CollectMeshes(model);
        bool canDefer = defer && model is Node3D && model.FindChildren("*", "AnimationPlayer", true, false).Count == 0
            && model.FindChildren("*", "Skeleton3D", true, false).Count == 0;
        var pending = new List<PendingMesh>();
        Aabb bounds = default;
        for (int i = 0; i < meshes.Count; i++)
        {
            var instance = meshes[i];
            var body = new StaticBody3D();
            body.SetMeta("scene_root", sceneRoot);
            var collider = new CollisionShape3D();
            body.AddChild(collider);
            instance.AddChild(body);
            if (!canDefer || shapes[i] != null)
            {
                collider.Shape = shapes[i] ??= instance.Mesh.CreateTrimeshShape();
                continue;
            }
            var local = Transform3D.Identity;
            for (Node? node = instance; node != model && node != null; node = node.GetParent())
                if (node is Node3D spatial) local = spatial.Transform * local;
            var box = (local * instance.GetAabb()).Grow(.002f);
            bounds = pending.Count == 0 ? box : bounds.Merge(box);
            pending.Add(new PendingMesh(i, instance.Mesh, collider, box));
        }
        if (pending.Count == 0) return;
        ulong id = model.GetInstanceId();
        PendingCollisions[id] = new PendingModel((Node3D)model, bounds, pending, shapes);
        // A state can take a model out of the scene and bring it back.
        var waiting = PendingCollisions[id];
        model.TreeExiting += () => PendingCollisions.Remove(id);
        model.TreeEntered += () => PendingCollisions[id] = waiting;
    }

    public static Godot.Collections.Dictionary IntersectRay(World3D world, PhysicsRayQueryParameters3D query)
    {
        var nearest = world.DirectSpaceState.IntersectRay(query);
        if (!query.CollideWithBodies || PendingCollisions.Count == 0) return nearest;
        var from = query.From;
        var to = query.To;
        float distance = nearest.Count == 0 ? float.PositiveInfinity : from.DistanceSquaredTo(nearest["position"].AsVector3());
        ulong frame = Engine.GetPhysicsFrames();
        var excluded = query.Exclude;
        foreach (var entry in PendingCollisions.Values)
        {
            if (entry.Meshes.Count == 0 || !entry.Model.IsInsideTree() || entry.Model.GetWorld3D() != world) continue;
            var transform = entry.Model.GlobalTransform;
            if (Mathf.IsZeroApprox(transform.Basis.Determinant())) continue;
            var inverse = transform.AffineInverse();
            var a = inverse * from;
            var b = inverse * to;
            if (!entry.Bounds.IntersectsSegment(a, b)) continue;
            for (int i = entry.Meshes.Count - 1; i >= 0; i--)
            {
                var mesh = entry.Meshes[i];
                if (mesh.ActivatedFrame is ulong activated && frame > activated + 1)
                {
                    entry.Meshes.RemoveAt(i);
                    continue;
                }
                if (!mesh.Bounds.IntersectsSegment(a, b)) continue;
                var body = (StaticBody3D)mesh.Collider.GetParent();
                if ((body.CollisionLayer & query.CollisionMask) == 0 || excluded.Contains(body.GetRid())) continue;
                if (mesh.ActivatedFrame == null)
                {
                    mesh.Collider.Shape = entry.Cache[mesh.Index] ??= mesh.Mesh.CreateTrimeshShape();
                    mesh.ActivatedFrame = frame;
                }
                // Newly attached shapes enter the physics broad phase on its next tick.
                // Answer this click immediately with the same triangles in mesh-local space.
                var triangles = mesh.Mesh.GenerateTriangleMesh();
                if (triangles == null) continue;
                var local = mesh.Collider.GlobalTransform.AffineInverse();
                var result = triangles.IntersectSegment(local * from, local * to);
                if (result.Count == 0) continue;
                var position = mesh.Collider.GlobalTransform * result["position"].AsVector3();
                float hitDistance = from.DistanceSquaredTo(position);
                if (hitDistance >= distance) continue;
                var normal = (local.Basis.Transposed() * result["normal"].AsVector3()).Normalized();
                if (!query.HitBackFaces && normal.Dot(to - from) > 0) continue;
                result["position"] = position;
                result["normal"] = normal;
                result["collider"] = body;
                result["collider_id"] = body.GetInstanceId();
                result["rid"] = body.GetRid();
                result["shape"] = 0;
                nearest = result;
                distance = hitDistance;
            }
        }
        return nearest;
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

    static void Touch<T>(LinkedList<T> lru, LinkedListNode<T> node)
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
            ModelStampToKey.Clear();
            ModelLru.Clear();
        }
    }

    public static void ClearAll()
    {
        ClearBvhCache();
        ClearModelCache();
    }
}
