using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis;

/// <summary>
/// GP-003: Batch world-point projection, exact triangle raycasting against evaluated/posed scene geometry
/// (including alpha-card texture sampling and skinned meshes), and optional pixel-exact ID-pass object visibility.
/// </summary>
public partial class GoPrevisApp
{
    sealed class RaycastSurfaceData
    {
        public required string ObjectId { get; init; }
        public required string ObjectName { get; init; }
        public required string PartPath { get; init; }
        public required int SurfaceIndex { get; init; }
        public required Aabb WorldBounds { get; init; }
        public required Vector3[] Vertices { get; init; }
        public required Vector2[]? Uvs { get; init; }
        public required int[] Indices { get; init; }
        public required bool DoubleSided { get; init; }
        public required bool CullFront { get; init; }
        /// <summary>An uneven number of negative scales turns the order of the corners.</summary>
        public bool Mirrored { get; init; }
        public required bool IsTransparentCard { get; init; }
        public required bool IsTranslucentGlass { get; init; }
        public required float AlphaThreshold { get; init; }
        public required float MaterialAlpha { get; init; }
        public Image? AlphaTextureImage { get; init; }

        /// <summary>Triangles one ray test can skip together.</summary>
        public const int BlockTriangles = 64;
        Aabb[]? _blocks;
        /// <summary>World bounds of every run of triangles, made when the first ray reaches the surface.</summary>
        public Aabb[] Blocks
        {
            get
            {
                if (_blocks != null) return _blocks;
                var blocks = new Aabb[(Indices.Length / 3 + BlockTriangles - 1) / BlockTriangles];
                for (int b = 0; b < blocks.Length; b++)
                {
                    Vector3 min = new(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity), max = -min;
                    for (int i = b * BlockTriangles * 3, end = Math.Min(Indices.Length / 3 * 3, i + BlockTriangles * 3); i < end; i++)
                        if ((uint)Indices[i] < Vertices.Length) { var v = Vertices[Indices[i]]; min = min.Min(v); max = max.Max(v); }
                    // Wider than the tolerance of the triangle test, so a skipped run could not have been hit.
                    blocks[b] = min.X <= max.X ? new Aabb(min, max - min).Grow(.001f + (max - min).Length() * 1e-4f) : new Aabb(new Vector3(float.NaN, 0, 0), Vector3.Zero);
                }
                return _blocks = blocks;
            }
        }
    }

    sealed class RaycastSceneSnapshot : IDisposable
    {
        public List<RaycastSurfaceData> Surfaces { get; } = new();
        public Dictionary<ulong, (Transform3D Place, int Look, List<RaycastSurfaceData> Surfaces)> Kept { get; } = new();
        readonly List<Image> _ownedImages = new();
        readonly Dictionary<Texture2D, Image?> _textureCache = new();

        public Image? GetTextureImage(Texture2D? tex)
        {
            if (tex == null) return null;
            if (_textureCache.TryGetValue(tex, out var cached)) return cached;
            Image? img = null;
            try
            {
                img = tex.GetImage();
                if (img != null && !img.IsEmpty())
                {
                    if (img.IsCompressed()) img.Decompress();
                    _ownedImages.Add(img);
                }
                else
                {
                    img?.Dispose();
                    img = null;
                }
            }
            catch { img = null; }
            _textureCache[tex] = img;
            return img;
        }

        public void Dispose()
        {
            foreach (var img in _ownedImages) img.Dispose();
            _ownedImages.Clear();
            _textureCache.Clear();
        }
    }

    readonly record struct RayHitResult(
        string ObjectId,
        string ObjectName,
        string PartPath,
        int SurfaceIndex,
        Vector3 Point,
        Vector3 Normal,
        double Distance,
        bool Translucent);

    /// <param name="near">Leaves out objects and meshes that cannot matter, by their world bounds.</param>
    /// <param name="reuse">A snapshot of the frame before; meshes that did not move are taken over from it.</param>
    RaycastSceneSnapshot BuildRaycastSceneSnapshot(bool includeTransparent, Func<Entry, bool>? wanted = null, Func<Aabb, bool>? near = null, RaycastSceneSnapshot? reuse = null)
    {
        var snapshot = reuse ?? new RaycastSceneSnapshot(); snapshot.Surfaces.Clear();
        foreach (var entry in _entries)
        {
            if (entry.Data.Light != null || IsNullHelperKind(entry.Data.Kind) || !entry.Shown || wanted?.Invoke(entry) == false)
                continue;

            foreach (var instance in AgentMeshes(entry))
            {
                if (!instance.IsVisibleInTree() || instance.Mesh == null) continue;
                bool moves = instance.Skin != null || instance.GetBlendShapeCount() > 0; ulong instanceId = instance.GetInstanceId(); int first = snapshot.Surfaces.Count, look = 0;
                if (!moves)
                {
                    if (near?.Invoke(instance.GlobalTransform * instance.GetAabb()) == false) continue;
                    if (reuse != null)
                    {
                        look = SurfaceLook(instance);
                        if (reuse.Kept.TryGetValue(instanceId, out var kept) && kept.Place == instance.GlobalTransform && kept.Look == look) { snapshot.Surfaces.AddRange(kept.Surfaces); continue; }
                    }
                }
                string partPath = entry.Node.GetPathTo(instance).ToString();

                Mesh sourceMesh = instance.Mesh;
                ArrayMesh? bakedMesh = null;
                Transform3D meshWorld = instance.GlobalTransform;

                // Evaluate skinned/blendshape meshes into their current posed world-ready vertex positions.
                if (instance.Skin != null || instance.GetBlendShapeCount() > 0)
                {
                    try
                    {
                        bakedMesh = instance.BakeMeshFromCurrentBlendShapeMix();
                        if (instance.Skin != null)
                        {
                            var skelBaked = instance.BakeMeshFromCurrentSkeletonPose();
                            if (skelBaked != null && skelBaked.GetSurfaceCount() > 0)
                            {
                                bakedMesh?.Dispose();
                                bakedMesh = skelBaked;
                            }
                            else skelBaked?.Dispose();
                        }
                        if (bakedMesh != null && bakedMesh.GetSurfaceCount() > 0)
                            sourceMesh = bakedMesh;
                    }
                    catch
                    {
                        bakedMesh?.Dispose();
                        bakedMesh = null;
                    }
                }

                try
                {
                    int surfCount = sourceMesh.GetSurfaceCount();
                    for (int s = 0; s < surfCount; s++)
                    {
                        var mat = instance.GetActiveMaterial(s);
                        bool doubleSided = false, cullFront = false;
                        bool isAlphaCard = false, isGlass = false;
                        float alphaThreshold = 0.5f, matAlpha = 1f;
                        Image? alphaTex = null;

                        if (mat is BaseMaterial3D bm)
                        {
                            doubleSided = bm.CullMode == BaseMaterial3D.CullModeEnum.Disabled;
                            cullFront = bm.CullMode == BaseMaterial3D.CullModeEnum.Front;
                            matAlpha = bm.AlbedoColor.A;
                            if (bm.Transparency == BaseMaterial3D.TransparencyEnum.AlphaScissor ||
                                bm.Transparency == BaseMaterial3D.TransparencyEnum.AlphaHash ||
                                bm.Transparency == BaseMaterial3D.TransparencyEnum.AlphaDepthPrePass)
                            {
                                isAlphaCard = true;
                                alphaThreshold = bm.Transparency == BaseMaterial3D.TransparencyEnum.AlphaScissor
                                    ? bm.AlphaScissorThreshold : 0.5f;
                                alphaTex = snapshot.GetTextureImage(bm.AlbedoTexture);
                            }
                            else if (bm.Transparency == BaseMaterial3D.TransparencyEnum.Alpha)
                            {
                                if (bm.AlbedoTexture != null)
                                {
                                    isAlphaCard = true;
                                    alphaThreshold = 0.15f;
                                    alphaTex = snapshot.GetTextureImage(bm.AlbedoTexture);
                                }
                                if (matAlpha < 0.92f)
                                    isGlass = true;
                            }
                        }

                        if (!includeTransparent && isGlass && !isAlphaCard) continue;

                        using var arrays = sourceMesh.SurfaceGetArrays(s);
                        if (arrays.Count <= (int)Mesh.ArrayType.Vertex) continue;
                        var vVar = arrays[(int)Mesh.ArrayType.Vertex];
                        if (vVar.VariantType != Variant.Type.PackedVector3Array) continue;
                        var localVerts = vVar.AsVector3Array();
                        if (localVerts.Length < 3) continue;

                        int[] indices;
                        var iVar = arrays.Count > (int)Mesh.ArrayType.Index ? arrays[(int)Mesh.ArrayType.Index] : default;
                        if (iVar.VariantType == Variant.Type.PackedInt32Array)
                        {
                            indices = iVar.AsInt32Array();
                        }
                        else
                        {
                            indices = new int[localVerts.Length];
                            for (int i = 0; i < indices.Length; i++) indices[i] = i;
                        }
                        if (indices.Length < 3) continue;

                        Vector2[]? uvs = null;
                        if (alphaTex != null && arrays.Count > (int)Mesh.ArrayType.TexUV)
                        {
                            var uvVar = arrays[(int)Mesh.ArrayType.TexUV];
                            if (uvVar.VariantType == Variant.Type.PackedVector2Array)
                            {
                                var rawUvs = uvVar.AsVector2Array();
                                if (rawUvs.Length == localVerts.Length) uvs = rawUvs;
                            }
                        }

                        var worldVerts = new Vector3[localVerts.Length];
                        Vector3 min = new(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
                        Vector3 max = new(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
                        for (int i = 0; i < localVerts.Length; i++)
                        {
                            var wp = meshWorld * localVerts[i];
                            worldVerts[i] = wp;
                            min = min.Min(wp);
                            max = max.Max(wp);
                        }

                        snapshot.Surfaces.Add(new RaycastSurfaceData
                        {
                            ObjectId = entry.Data.Id,
                            ObjectName = entry.Data.Name,
                            PartPath = partPath,
                            SurfaceIndex = s,
                            WorldBounds = new Aabb(min, max - min + new Vector3(1e-4f, 1e-4f, 1e-4f)),
                            Vertices = worldVerts,
                            Uvs = uvs,
                            Indices = indices,
                            DoubleSided = doubleSided,
                            CullFront = cullFront,
                            Mirrored = meshWorld.Basis.Determinant() < 0,
                            IsTransparentCard = isAlphaCard,
                            IsTranslucentGlass = isGlass,
                            AlphaThreshold = alphaThreshold,
                            MaterialAlpha = matAlpha,
                            AlphaTextureImage = alphaTex
                        });
                    }
                }
                finally
                {
                    bakedMesh?.Dispose();
                }
                if (reuse != null && !moves) reuse.Kept[instanceId] = (instance.GlobalTransform, look, snapshot.Surfaces.GetRange(first, snapshot.Surfaces.Count - first));
            }
        }
        return snapshot;
    }
    /// <summary>What a mesh and its materials let through.</summary>
    static int SurfaceLook(MeshInstance3D instance)
    {
        var hash = new HashCode(); hash.Add(instance.Mesh.GetInstanceId());
        for (int s = 0; s < instance.Mesh.GetSurfaceCount(); s++)
            if (instance.GetActiveMaterial(s) is BaseMaterial3D material) { hash.Add(material.AlbedoColor.A); hash.Add(material.Transparency); hash.Add(material.CullMode); hash.Add(material.AlbedoTexture?.GetInstanceId() ?? 0); }
        return hash.ToHashCode();
    }

    static bool RayIntersectsAabb(Vector3 origin, Vector3 invDir, Aabb box, double minT, double maxT)
    {
        double t1 = (box.Position.X - origin.X) * invDir.X;
        double t2 = (box.End.X - origin.X) * invDir.X;
        double tmin = Math.Min(t1, t2);
        double tmax = Math.Max(t1, t2);

        double ty1 = (box.Position.Y - origin.Y) * invDir.Y;
        double ty2 = (box.End.Y - origin.Y) * invDir.Y;
        tmin = Math.Max(tmin, Math.Min(ty1, ty2));
        tmax = Math.Min(tmax, Math.Max(ty1, ty2));

        double tz1 = (box.Position.Z - origin.Z) * invDir.Z;
        double tz2 = (box.End.Z - origin.Z) * invDir.Z;
        tmin = Math.Max(tmin, Math.Min(tz1, tz2));
        tmax = Math.Min(tmax, Math.Max(tz1, tz2));

        return tmax >= Math.Max(tmin, minT) && tmin <= maxT;
    }

    static float SampleSurfaceAlpha(RaycastSurfaceData surf, int ia, int ib, int ic, float u, float v)
    {
        float alpha = surf.MaterialAlpha;
        if (surf.AlphaTextureImage == null || surf.Uvs == null) return alpha;
        float w = 1f - u - v;
        Vector2 uv = surf.Uvs[ia] * w + surf.Uvs[ib] * u + surf.Uvs[ic] * v;
        int tw = surf.AlphaTextureImage.GetWidth();
        int th = surf.AlphaTextureImage.GetHeight();
        if (tw <= 0 || th <= 0) return alpha;
        float ux = uv.X - Mathf.Floor(uv.X);
        float uy = uv.Y - Mathf.Floor(uv.Y);
        int px = Math.Clamp((int)(ux * tw), 0, tw - 1);
        int py = Math.Clamp((int)(uy * th), 0, th - 1);
        return alpha * surf.AlphaTextureImage.GetPixel(px, py).A;
    }

    static (RayHitResult? OpaqueHit, List<RayHitResult> TranslucentHits) TraceGeometryRay(
        RaycastSceneSnapshot scene,
        Vector3 origin,
        Vector3 direction,
        double minDist,
        double maxDist,
        HashSet<string>? ignoreObjectIds,
        bool treatGlassAsOpaque)
    {
        var dir = direction.Normalized();
        var invDir = new Vector3(
            Math.Abs(dir.X) > 1e-12f ? 1f / dir.X : float.PositiveInfinity,
            Math.Abs(dir.Y) > 1e-12f ? 1f / dir.Y : float.PositiveInfinity,
            Math.Abs(dir.Z) > 1e-12f ? 1f / dir.Z : float.PositiveInfinity);

        double bestDist = maxDist;
        RayHitResult? bestHit = null;
        var glassHits = new List<RayHitResult>();

        foreach (var surf in scene.Surfaces)
        {
            if (ignoreObjectIds != null && ignoreObjectIds.Contains(surf.ObjectId)) continue;
            if (!RayIntersectsAabb(origin, invDir, surf.WorldBounds, minDist, bestDist)) continue;

            var verts = surf.Vertices;
            var indices = surf.Indices;
            int triCount = indices.Length / 3; var blocks = surf.Blocks;
            for (int t = 0; t < triCount; t++)
            {
                if (t % RaycastSurfaceData.BlockTriangles == 0 && !RayIntersectsAabb(origin, invDir, blocks[t / RaycastSurfaceData.BlockTriangles], minDist, bestDist)) { t += RaycastSurfaceData.BlockTriangles - 1; continue; }
                int ia = indices[t * 3], ib = indices[t * 3 + 1], ic = indices[t * 3 + 2];
                if ((uint)ia >= verts.Length || (uint)ib >= verts.Length || (uint)ic >= verts.Length) continue;
                Vector3 v0 = verts[ia], v1 = verts[ib], v2 = verts[ic];
                Vector3 e1 = v1 - v0;
                Vector3 e2 = v2 - v0;
                Vector3 pvec = dir.Cross(e2);
                float det = e1.Dot(pvec);

                // Godot front faces are clockwise (e1 x e2 points opposite to outward normal in RH);
                // outward normal is (v2 - v0) x (v1 - v0) = e2 x e1.
                // det = dir . (e1 x e2) = -(dir . outwardNormal).
                // So front-facing ray hitting outward face has det > 0!
                if (!surf.DoubleSided)
                {
                    if (!surf.CullFront && det < 1e-8f) continue;
                    if (surf.CullFront && det > -1e-8f) continue;
                }
                else if (Math.Abs(det) < 1e-8f) continue;

                float invDet = 1f / det;
                Vector3 tvec = origin - v0;
                float u = tvec.Dot(pvec) * invDet;
                if (u < -1e-5f || u > 1f + 1e-5f) continue;
                Vector3 qvec = tvec.Cross(e1);
                float v = dir.Dot(qvec) * invDet;
                if (v < -1e-5f || u + v > 1f + 1e-5f) continue;

                double dist = e2.Dot(qvec) * invDet;
                if (dist < minDist || dist > bestDist) continue;

                if (surf.IsTransparentCard)
                {
                    float alpha = SampleSurfaceAlpha(surf, ia, ib, ic, Math.Clamp(u, 0f, 1f), Math.Clamp(v, 0f, 1f));
                    if (alpha < surf.AlphaThreshold) continue;
                }

                Vector3 normal = e2.Cross(e1);
                normal = normal.LengthSquared() > 1e-12f ? normal.Normalized() : -dir;
                if (normal.Dot(dir) > 0) normal = -normal;
                var hit = new RayHitResult(
                    surf.ObjectId, surf.ObjectName, surf.PartPath, surf.SurfaceIndex,
                    origin + dir * (float)dist, normal, dist, surf.IsTranslucentGlass && !surf.IsTransparentCard);

                if (hit.Translucent && !treatGlassAsOpaque)
                {
                    glassHits.Add(hit);
                }
                else
                {
                    bestDist = dist;
                    bestHit = hit;
                }
            }
        }

        glassHits.RemoveAll(g => g.Distance > bestDist);
        glassHits.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        return (bestHit, glassHits);
    }

    async Task<Dictionary<string, (int VisiblePixels, int[]? ScreenBounds, int TotalPixels)>> MeasurePixelVisibilityAsync(
        CameraEntry camEntry,
        CameraProjectionMath.CameraSetup setup,
        IReadOnlyList<string> targetObjectIds,
        CancellationToken cancellation)
    {
        var results = new Dictionary<string, (int, int[]?, int)>(StringComparer.Ordinal);
        if (DisplayServer.GetName() == "headless" || targetObjectIds.Count == 0) return results;

        // Encode up to 511 unique object IDs on an 8-level per-channel grid (step ~36.4, margin ±18 per channel)
        // so renderer sRGB/linear polynomial rounding never misclassifies a single pixel.
        byte[] levels = { 0, 36, 73, 109, 146, 182, 219, 255 };
        int QuantizeLevel(byte v)
        {
            int best = 0, bestDist = Math.Abs(v - levels[0]);
            for (int i = 1; i < levels.Length; i++)
            {
                int d = Math.Abs(v - levels[i]);
                if (d < bestDist) { bestDist = d; best = i; }
            }
            return best;
        }

        var segObjects = new List<(Node Root, Color Color)>();
        var codeToId = new Dictionary<int, string>();
        int code = 1;
        foreach (var entry in _entries)
        {
            if (entry.Data.Light != null || IsNullHelperKind(entry.Data.Kind) || !entry.Shown) continue;
            if (code >= 512) break;
            int ri = (code >> 6) & 7;
            int gi = (code >> 3) & 7;
            int bi = code & 7;
            codeToId[code] = entry.Data.Id;
            segObjects.Add((entry.Node, new Color(levels[ri] / 255f, levels[gi] / 255f, levels[bi] / 255f, 1f)));
            code++;
        }

        var targetSet = targetObjectIds.ToHashSet(StringComparer.Ordinal);
        var pixelCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        var minX = new Dictionary<string, int>(StringComparer.Ordinal);
        var minY = new Dictionary<string, int>(StringComparer.Ordinal);
        var maxX = new Dictionary<string, int>(StringComparer.Ordinal);
        var maxY = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (string id in targetSet) pixelCounts[id] = 0;

        SubViewport? view = null;
        ControlPassRenderer? controls = null;
        try
        {
            view = new SubViewport
            {
                Size = new Vector2I(setup.RenderWidth, setup.RenderHeight),
                World3D = _sceneViewport.World3D,
                RenderTargetUpdateMode = SubViewport.UpdateMode.Once,
                Msaa3D = Viewport.Msaa.Disabled
            };
            AddChild(view);
            var captureCam = new Camera3D { Current = true, CullMask = 1 };
            view.AddChild(captureCam);
            CameraProjectionMath.ApplyToCaptureCamera(captureCam, setup);
            controls = new ControlPassRenderer(_world, captureCam, setup.Near, setup.Far);
            controls.BeginSegmentationPass(segObjects);
            Image raw;
            try { raw = await CaptureShotImage(view, cancellation); }
            finally { controls.EndSegmentationPass(); }

            using (raw)
            {
                int w = raw.GetWidth(), h = raw.GetHeight();
                byte[] bytes = raw.GetData();
                int totalPixels = setup.OutputWidth * setup.OutputHeight;
                for (int y = 0; y < h; y++)
                {
                    int rowOffset = y * w * 3;
                    for (int x = 0; x < w; x++)
                    {
                        int p = rowOffset + x * 3;
                        int key = (QuantizeLevel(bytes[p]) << 6) | (QuantizeLevel(bytes[p + 1]) << 3) | QuantizeLevel(bytes[p + 2]);
                        if (key == 0 || !codeToId.TryGetValue(key, out string? oid) || !targetSet.Contains(oid))
                            continue;
                        int ox = x + setup.OffsetX, oy = y + setup.OffsetY;
                        int prev = pixelCounts[oid];
                        pixelCounts[oid] = prev + 1;
                        if (prev == 0)
                        {
                            minX[oid] = maxX[oid] = ox;
                            minY[oid] = maxY[oid] = oy;
                        }
                        else
                        {
                            if (ox < minX[oid]) minX[oid] = ox;
                            if (ox > maxX[oid]) maxX[oid] = ox;
                            if (oy < minY[oid]) minY[oid] = oy;
                            if (oy > maxY[oid]) maxY[oid] = oy;
                        }
                    }
                }
                foreach (string id in targetSet)
                {
                    int count = pixelCounts[id];
                    int[]? rect = count > 0 ? new[] { minX[id], minY[id], maxX[id] - minX[id] + 1, maxY[id] - minY[id] + 1 } : null;
                    results[id] = (count, rect, totalPixels);
                }
            }
        }
        finally
        {
            controls?.Dispose();
            view?.QueueFree();
        }
        return results;
    }

    async Task<JsonObject> McpQueryVisibility(JsonObject args, CancellationToken cancellation)
    {
        if (_propertyEditBefore != null)
            throw new InvalidOperationException("Finish the current property edit before querying visibility.");

        var times = new List<double>();
        if (args["times"] is JsonArray tArr && tArr.Count > 0)
        {
            foreach (var n in tArr)
            {
                double t = n?.GetValue<double>() ?? throw new ArgumentException("times entries must be numeric.");
                AiTime(t, _duration, "Visibility query time");
                times.Add(t);
            }
        }
        else if (args["time"] != null)
        {
            double t = McpNumber(args, "time");
            AiTime(t, _duration, "Visibility query time");
            times.Add(t);
        }
        else
        {
            times.Add(_time);
        }
        if (times.Count > 1000) throw new ArgumentException("query_visibility supports up to 1000 timestamps per call.");

        var cameras = new List<CameraEntry>();
        if (args["cameraIds"] is JsonArray cArr && cArr.Count > 0)
        {
            foreach (var n in cArr)
            {
                string cid = n?.GetValue<string>() ?? "";
                if (cid == "active") cid = ActiveCameraId;
                cameras.Add(_cameras.FirstOrDefault(c => c.Id == cid) ?? throw new ArgumentException($"Unknown cameraId '{cid}'."));
            }
        }
        else if (args["cameraId"]?.GetValue<string>() is { Length: > 0 } singleCam)
        {
            string cid = singleCam == "active" ? ActiveCameraId : singleCam;
            cameras.Add(_cameras.FirstOrDefault(c => c.Id == cid) ?? throw new ArgumentException($"Unknown cameraId '{cid}'."));
        }
        else
        {
            cameras.Add(_cameras.First(c => c.Id == ActiveCameraId));
        }

        int width = args["width"]?.GetValue<int>() ?? ProjectResolution.X;
        int height = args["height"]?.GetValue<int>() ?? ProjectResolution.Y;
        if (width < 16 || height < 16 || width > 8192 || height > 8192)
            throw new ArgumentException("width and height must be within 16–8192.");
        string aspectFit = CameraProjectionMath.NormalizeAspectFit(args["aspectFit"]?.GetValue<string>());
        bool includePixelCoverage = args["includePixelCoverage"]?.GetValue<bool>() ?? false;
        bool treatGlassAsOpaque = args["treatGlassAsOpaque"]?.GetValue<bool>() ?? false;
        double selfTolerance = args["selfToleranceMetres"]?.GetValue<double>() ?? 0.015;
        if (!double.IsFinite(selfTolerance) || selfTolerance < 0 || selfTolerance > 5)
            throw new ArgumentException("selfToleranceMetres must be within 0..5.");

        // Parse point targets
        var pointSpecs = new List<(string Name, Vector3? WorldPos, string? ObjectId, Vector3? LocalPos, string? BoneName, string? PartPath, HashSet<string>? IgnoreIds)>();
        if (args["points"] is JsonArray pArr)
        {
            for (int i = 0; i < pArr.Count; i++)
            {
                var pObj = pArr[i] as JsonObject ?? throw new ArgumentException($"points[{i}] must be an object.");
                string name = pObj["name"]?.GetValue<string>() ?? $"point_{i}";
                string? oid = pObj["objectId"]?.GetValue<string>();
                string? bone = pObj["boneName"]?.GetValue<string>();
                string? part = pObj["partPath"]?.GetValue<string>();
                var worldPos = InspectionPoint(pObj, "position") ?? InspectionPoint(pObj, "worldPosition");
                var localPos = InspectionPoint(pObj, "localPosition");
                if (worldPos == null && string.IsNullOrEmpty(oid))
                    throw new ArgumentException($"points[{i}] requires 'position' (world XYZ) or 'objectId'.");
                if (!string.IsNullOrEmpty(oid) && _entries.All(e => e.Data.Id != oid))
                    throw new ArgumentException($"points[{i}] references unknown objectId '{oid}'.");
                HashSet<string>? ignore = null;
                if (pObj["ignoreObjectIds"] is JsonArray igArr && igArr.Count > 0)
                    ignore = igArr.Select(x => x?.GetValue<string>() ?? "").Where(s => s.Length > 0).ToHashSet(StringComparer.Ordinal);
                pointSpecs.Add((name, worldPos, oid, localPos, bone, part, ignore));
            }
        }

        // Parse explicit ray queries
        var raySpecs = new List<(string Name, Vector3 Origin, Vector3 Direction, double MaxDistance, HashSet<string>? IgnoreIds)>();
        if (args["rays"] is JsonArray rArr)
        {
            for (int i = 0; i < rArr.Count; i++)
            {
                var rObj = rArr[i] as JsonObject ?? throw new ArgumentException($"rays[{i}] must be an object.");
                string name = rObj["name"]?.GetValue<string>() ?? $"ray_{i}";
                var origin = InspectionPoint(rObj, "origin") ?? throw new ArgumentException($"rays[{i}] requires 'origin'.");
                var dir = InspectionPoint(rObj, "direction");
                var target = InspectionPoint(rObj, "target");
                double maxDist = rObj["maxDistance"]?.GetValue<double>() ?? 4000.0;
                if (dir == null && target == null)
                    throw new ArgumentException($"rays[{i}] requires 'direction' or 'target'.");
                if (dir == null && target != null)
                {
                    var delta = target.Value - origin;
                    if (delta.LengthSquared() < 1e-10f) throw new ArgumentException($"rays[{i}] origin and target coincide.");
                    if (rObj["maxDistance"] == null) maxDist = delta.Length();
                    dir = delta.Normalized();
                }
                else if (dir!.Value.LengthSquared() < 1e-10f)
                    throw new ArgumentException($"rays[{i}] direction must be non-zero.");
                HashSet<string>? ignore = null;
                if (rObj["ignoreObjectIds"] is JsonArray igArr && igArr.Count > 0)
                    ignore = igArr.Select(x => x?.GetValue<string>() ?? "").Where(s => s.Length > 0).ToHashSet(StringComparer.Ordinal);
                raySpecs.Add((name, origin, dir!.Value.Normalized(), maxDist, ignore));
            }
        }

        // Parse whole-object visibility queries
        var targetObjects = new List<Entry>();
        if (args["objectIds"] is JsonArray oArr)
        {
            foreach (var n in oArr)
            {
                string oid = n?.GetValue<string>() ?? "";
                if (oid == "selected") oid = _selected?.Data.Id ?? throw new ArgumentException("No scene object selected.");
                targetObjects.Add(_entries.FirstOrDefault(e => e.Data.Id == oid) ?? throw new ArgumentException($"Unknown objectId '{oid}'."));
            }
        }

        string? stateId = McpStateId(args); var hidden = McpHidden(args); bool each = CamerasDiffer && cameras.Count > 1;
        double originalTime = _time;
        bool wasPlaying = _playing;
        string revision = McpDocumentRevision();
        var frameResults = new List<object>();

        try
        {
            _mcpPreviewBusy = true;
            if (wasPlaying) StopHistoryPlayback();

            foreach (double t in times)
            {
                cancellation.ThrowIfCancellationRequested();
                // Rays without a camera see the scene of the first one.
                _sceneView = ViewFor(stateId, cameras[0].Id, hidden); SetTime(t);
                using var sceneGeom = BuildRaycastSceneSnapshot(includeTransparent: true);

                // Evaluate explicit rays once per timestamp.
                var raysOut = new List<object>(raySpecs.Count);
                foreach (var r in raySpecs)
                {
                    var (hit, glassHits) = TraceGeometryRay(sceneGeom, r.Origin, r.Direction, 1e-4, r.MaxDistance, r.IgnoreIds, treatGlassAsOpaque);
                    raysOut.Add(new
                    {
                        name = r.Name,
                        origin = new double[] { r.Origin.X, r.Origin.Y, r.Origin.Z },
                        direction = new double[] { r.Direction.X, r.Direction.Y, r.Direction.Z },
                        hit = hit != null,
                        objectId = hit?.ObjectId,
                        objectName = hit?.ObjectName,
                        partPath = hit?.PartPath,
                        surfaceIndex = hit?.SurfaceIndex,
                        hitPoint = hit is { } h ? new double[] { h.Point.X, h.Point.Y, h.Point.Z } : null,
                        hitNormal = hit is { } hn ? new double[] { hn.Normal.X, hn.Normal.Y, hn.Normal.Z } : null,
                        hitDistance = hit is { } hd ? Math.Round(hd.Distance, 6) : (double?)null,
                        transparentHits = glassHits.Select(g => new { objectId = g.ObjectId, partPath = g.PartPath, hitDistance = Math.Round(g.Distance, 6) }).ToArray()
                    });
                }

                // Evaluate per camera.
                var cameraResults = new List<object>(cameras.Count);
                foreach (var cam in cameras)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (each && cam != cameras[0]) { _sceneView = new(stateId, cam.Id, hidden); SetTime(t); BuildRaycastSceneSnapshot(true, reuse: sceneGeom); }
                    var setup = CameraProjectionMath.ResolveCameraSetup(
                        cam.Rig.ShotCamera, cam.Rig.FocalLengthMm, width, height, ProjectAspect, aspectFit, cam.Rig.SensorWidthMm, cam.Rig.Shift);
                    Vector3 camOrigin = setup.CameraWorld.Origin;

                    // Point projections & raycast occlusion
                    var pointsOut = new List<object>(pointSpecs.Count);
                    foreach (var ps in pointSpecs)
                    {
                        Vector3 wp;
                        if (ps.WorldPos is { } explicitPos) wp = explicitPos;
                        else
                        {
                            var entry = _entries.First(e => e.Data.Id == ps.ObjectId);
                            if (!string.IsNullOrEmpty(ps.BoneName))
                            {
                                if (entry.Node is RiggedActor actor)
                                    wp = actor.GlobalTransform * actor.GetPoseJointPosition(ps.BoneName);
                                else
                                {
                                    var skel = Descendants(entry.Node).OfType<Skeleton3D>().FirstOrDefault()
                                        ?? throw new ArgumentException($"Object '{entry.Data.Id}' has no skeleton for bone '{ps.BoneName}'.");
                                    int bi = skel.FindBone(ps.BoneName);
                                    if (bi < 0) throw new ArgumentException($"Bone '{ps.BoneName}' not found on '{entry.Data.Id}'.");
                                    wp = (skel.GlobalTransform * skel.GetBoneGlobalPose(bi)).Origin;
                                }
                            }
                            else if (!string.IsNullOrEmpty(ps.PartPath))
                            {
                                var part = AgentMeshPart(entry, ps.PartPath);
                                wp = ps.LocalPos is { } inPart ? part.GlobalTransform * inPart : (part.GlobalTransform * part.GetAabb()).GetCenter();
                            }
                            else if (ps.LocalPos is { } lp)
                            {
                                wp = entry.Node.GlobalTransform * lp;
                            }
                            else
                            {
                                wp = PlacementWorldBounds(entry).GetCenter();
                            }
                        }

                        var proj = CameraProjectionMath.ProjectWorldPoint(setup, wp);
                        Vector3 delta = wp - camOrigin;
                        double distToPoint = delta.Length();
                        RayHitResult? blocker = null;
                        List<RayHitResult> glassHits = new();
                        bool occluded = false;

                        if (!proj.BehindCamera && distToPoint > 1e-5)
                        {
                            var (hit, trans) = TraceGeometryRay(
                                sceneGeom, camOrigin, delta / (float)distToPoint,
                                Math.Max(1e-4, setup.Near * 0.5),
                                Math.Max(1e-4, distToPoint - selfTolerance),
                                ps.IgnoreIds, treatGlassAsOpaque);
                            glassHits = trans;
                            if (hit is { } h)
                            {
                                // Self-hit is still reported as blocker if it's clearly in front of the target point,
                                // except when hitting the target object itself within selfTolerance.
                                bool isSelf = ps.ObjectId != null && h.ObjectId == ps.ObjectId && (distToPoint - h.Distance) <= selfTolerance * 2.0;
                                if (!isSelf)
                                {
                                    blocker = h;
                                    occluded = true;
                                }
                            }
                        }

                        pointsOut.Add(new
                        {
                            name = ps.Name,
                            objectId = ps.ObjectId,
                            worldPosition = new double[] { wp.X, wp.Y, wp.Z },
                            pixel = proj.BehindCamera ? null : new double[] { Math.Round(proj.PixelX, 3), Math.Round(proj.PixelY, 3) },
                            ndc = proj.BehindCamera ? null : new double[] { Math.Round(proj.NdcX, 6), Math.Round(proj.NdcY, 6) },
                            cameraDepthMetres = Math.Round(proj.CameraDepthMetres, 6),
                            distanceMetres = Math.Round(distToPoint, 6),
                            behindCamera = proj.BehindCamera,
                            insideFrame = proj.InsideFrame,
                            outOfFrame = !proj.InsideFrame,
                            occluded,
                            visible = proj.InsideFrame && !occluded,
                            blockerObjectId = blocker?.ObjectId,
                            blockerObjectName = blocker?.ObjectName,
                            blockerPart = blocker?.PartPath,
                            blockerSurfaceIndex = blocker?.SurfaceIndex,
                            hitPoint = blocker is { } bh ? new double[] { bh.Point.X, bh.Point.Y, bh.Point.Z } : null,
                            hitDistance = blocker is { } bd ? Math.Round(bd.Distance, 6) : (double?)null,
                            transparentHits = glassHits.Select(g => new { objectId = g.ObjectId, partPath = g.PartPath, hitDistance = Math.Round(g.Distance, 6) }).ToArray()
                        });
                    }

                    // Optional pixel-exact ID pass coverage for whole objects
                    Dictionary<string, (int VisiblePixels, int[]? ScreenBounds, int TotalPixels)>? pixelCov = null;
                    if (includePixelCoverage && targetObjects.Count > 0)
                    {
                        pixelCov = await MeasurePixelVisibilityAsync(cam, setup, targetObjects.Select(o => o.Data.Id).ToArray(), cancellation);
                    }

                    // Whole-object visibility evaluation (geometry probe points + optional ID-pass pixel count)
                    var objectsOut = new List<object>(targetObjects.Count);
                    foreach (var entry in targetObjects)
                    {
                        bool effVisible = entry.Shown;
                        var bounds = PlacementWorldBounds(entry);
                        var probePoints = new List<Vector3> { bounds.GetCenter() };
                        for (int c = 0; c < 8; c++) probePoints.Add(bounds.GetEndpoint(c));
                        if (entry.Node is RiggedActor actor)
                        {
                            foreach (string bone in actor.PoseBoneNames)
                                probePoints.Add(actor.GlobalTransform * actor.GetPoseJointPosition(bone));
                        }
                        else
                        {
                            var skel = Descendants(entry.Node).OfType<Skeleton3D>().FirstOrDefault();
                            if (skel != null)
                            {
                                int bc = Math.Min(skel.GetBoneCount(), 24);
                                for (int bi = 0; bi < bc; bi++)
                                    probePoints.Add((skel.GlobalTransform * skel.GetBoneGlobalPose(bi)).Origin);
                            }
                        }

                        int insideCount = 0, unoccludedCount = 0;
                        double minPx = double.PositiveInfinity, minPy = double.PositiveInfinity;
                        double maxPx = double.NegativeInfinity, maxPy = double.NegativeInfinity;
                        var blockerCounts = new Dictionary<string, (string Name, string Part, int Count)>(StringComparer.Ordinal);
                        var ignoreSelf = new HashSet<string>(StringComparer.Ordinal) { entry.Data.Id };

                        foreach (var pt in probePoints)
                        {
                            var pr = CameraProjectionMath.ProjectWorldPoint(setup, pt);
                            if (pr.BehindCamera) continue;
                            minPx = Math.Min(minPx, pr.PixelX); maxPx = Math.Max(maxPx, pr.PixelX);
                            minPy = Math.Min(minPy, pr.PixelY); maxPy = Math.Max(maxPy, pr.PixelY);
                            if (!pr.InsideFrame) continue;
                            insideCount++;
                            Vector3 delta = pt - camOrigin;
                            double dist = delta.Length();
                            if (dist <= 1e-5) { unoccludedCount++; continue; }
                            var (hit, _) = TraceGeometryRay(sceneGeom, camOrigin, delta / (float)dist,
                                Math.Max(1e-4, setup.Near * 0.5), Math.Max(1e-4, dist - selfTolerance), ignoreSelf, treatGlassAsOpaque);
                            if (hit == null) unoccludedCount++;
                            else if (blockerCounts.TryGetValue(hit.Value.ObjectId, out var cur))
                                blockerCounts[hit.Value.ObjectId] = (cur.Name, cur.Part, cur.Count + 1);
                            else
                                blockerCounts[hit.Value.ObjectId] = (hit.Value.ObjectName, hit.Value.PartPath, 1);
                        }

                        double[]? projectedBounds = double.IsFinite(minPx)
                            ? new[] { Math.Round(minPx, 2), Math.Round(minPy, 2), Math.Round(maxPx - minPx, 2), Math.Round(maxPy - minPy, 2) }
                            : null;

                        int? visiblePixels = null, totalPixels = null;
                        int[]? pixelBounds = null;
                        double? pixelCoverageFraction = null;
                        if (pixelCov != null && pixelCov.TryGetValue(entry.Data.Id, out var pc))
                        {
                            visiblePixels = pc.VisiblePixels;
                            pixelBounds = pc.ScreenBounds;
                            totalPixels = pc.TotalPixels;
                            pixelCoverageFraction = pc.TotalPixels > 0 ? Math.Round(pc.VisiblePixels / (double)pc.TotalPixels, 6) : 0;
                        }

                        bool objectVisible = effVisible && (visiblePixels.HasValue ? visiblePixels.Value > 0 : unoccludedCount > 0);
                        objectsOut.Add(new
                        {
                            objectId = entry.Data.Id,
                            name = entry.Data.Name,
                            effectivelyVisible = effVisible,
                            visible = objectVisible,
                            probesTotal = probePoints.Count,
                            probesInsideFrame = insideCount,
                            probesUnoccluded = unoccludedCount,
                            projectedBoundsRect = projectedBounds,
                            visiblePixels,
                            totalPixels,
                            pixelCoverageFraction,
                            pixelBoundsRect = pixelBounds,
                            blockers = blockerCounts.OrderByDescending(kv => kv.Value.Count)
                                .Select(kv => new { objectId = kv.Key, name = kv.Value.Name, part = kv.Value.Part, blockedProbes = kv.Value.Count }).ToArray()
                        });
                    }

                    cameraResults.Add(new
                    {
                        camera = CameraProjectionMath.DescribeCameraSample(cam.Id, cam.Name, t, setup),
                        points = pointsOut,
                        objects = objectsOut
                    });
                }

                frameResults.Add(new
                {
                    timeSeconds = t,
                    rays = raysOut,
                    cameras = cameraResults
                });
            }

            return McpResult(new
            {
                revision,
                width,
                height,
                aspectFit,
                conventions = CameraProjectionMath.Conventions,
                limitations = new
                {
                    glass = treatGlassAsOpaque
                        ? "Translucent alpha-blended glass surfaces are treated as opaque blockers (treatGlassAsOpaque=true)."
                        : "Translucent alpha-blended glass (alpha < 0.92 without alpha-cutout texture) does not block rays by default and is reported separately in transparentHits.",
                    alphaCards = "Alpha-scissor / alpha-hash / textured alpha cards sample the albedo texture alpha at the hit barycentric UV against the material's alpha scissor threshold (or 0.15 for alpha-blended textures). Soft feathered edges below threshold are treated as transparent; the optional pixel ID pass (includePixelCoverage=true) uses opaque instance shaders and therefore treats alpha cards as solid quads.",
                    doubleSided = "Back-face culling follows each surface's material CullMode (Disabled = double-sided, Back = front faces only, Front = back faces only).",
                    skinnedMeshes = "Skinned and blend-shape meshes are baked from the current evaluated skeleton pose at each timestamp before triangle raycasting."
                },
                results = frameResults
            });
        }
        finally
        {
            _sceneView = null; SetTime(originalTime);
            _mcpPreviewBusy = false;
            if (wasPlaying) SetPlaying(true);
        }
    }
}
