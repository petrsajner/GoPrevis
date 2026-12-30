using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis;

/// <summary>Points that must stay visible from a camera, checked frame by frame, and fingerprints that tell which pictures a change made out of date.</summary>
public partial class GoPrevisApp
{
    // ---- What a camera sees, as a fingerprint ----

    /// <summary>The scene settings as they are shown, with keys and states.</summary>
    SceneSettingsData? _shownSceneSettings;

    /// <summary>
    /// A hash for every object that reaches into the picture and for what every picture depends on: camera, lights, scene settings.
    /// Shadows of objects outside the picture are not part of it.
    /// </summary>
    Dictionary<string, string> ViewContent(CameraEntry camera, int width, int height, Dictionary<string, Aabb>? still = null)
    {
        var content = new Dictionary<string, string>(StringComparer.Ordinal); var text = new StringBuilder();
        void Number(double value) => text.Append(Math.Round(value, 4) + 0.0).Append(' ');
        void Place(Transform3D t) { for (int c = 0; c < 4; c++) for (int r = 0; r < 3; r++) Number(t[c][r]); }
        void Close(string id) { content[id] = ProjectDocumentStore.ComputeSha256Hex(text.ToString())[..16]; text.Clear(); }
        var rig = camera.Rig; var setup = CameraProjectionMath.ResolveCameraSetup(rig.ShotCamera, rig.FocalLengthMm, width, height, ProjectAspect, "keep_width", rig.SensorWidthMm, rig.Shift);
        Place(rig.ShotCamera.GlobalTransform); Number(rig.FocalLengthMm); Number(rig.SensorWidthMm); Number(rig.Shift.X); Number(rig.Shift.Y);
        if (camera.Optics.DepthOfField) text.Append(JsonSerializer.Serialize(camera.Optics)); Close("camera");
        var settings = (_shownSceneSettings ?? _sceneSettings).ValidatedCopy(); settings.ShowRuleOfThirds = settings.ShowSafeFrames = false;
        text.Append(JsonSerializer.Serialize(settings)).Append(_lighting.DirectionalEnabled); Close("scene");
        var size = new Vector2(width, height);
        foreach (var entry in _entries)
        {
            if (IsNullHelperKind(entry.Data.Kind) || !entry.Node.IsVisibleInTree()) continue;
            if (entry.Data.Light != null)
            {
                if (entry.Node.GetNodeOrNull<Light3D>("Light") is not { Visible: true } light) continue;
                Place(entry.Node.GlobalTransform); Number(light.LightEnergy); text.Append(light.LightColor.ToHtml()).Append(light.ShadowEnabled); if (light is OmniLight3D omni) Number(omni.OmniRange); Close(entry.Data.Id); continue;
            }
            if (still == null || !still.TryGetValue(entry.Data.Id, out var box)) try { box = ShotBounds(entry); } catch { continue; }
            if (!ReachesPicture(setup, box)) continue;
            string model = entry.Variants is { Shown.Length: > 0 } other ? other.Shown : entry.Data.Kind == "imported" ? entry.Data.ModelPath ?? "" : "";
            text.Append(entry.Data.Kind).Append(model == "" ? entry.Data.LibraryModelId : AssetLocator.Exists(model) ? AssetRuntimeCache.ContentKey(model) : "missing").Append(' ');
            Place(entry.Node.GlobalTransform);
            // An object that never had its look changed has no state; one that had and got it back is the same picture.
            if (_objectAppearanceStates.TryGetValue(entry.Data.Id, out var look) && (look.AppliedColor != null || look.AppliedOpacity < .9999f || look.AppliedPartOverridesHash != "")) { text.Append(look.AppliedColor == null ? "" : string.Join(",", look.AppliedColor)); Number(look.AppliedOpacity); text.Append(look.AppliedPartOverridesHash); }
            if (entry.Node is RiggedActor actor) foreach (string bone in actor.PoseBoneNames) { var p = actor.GetPoseJointPosition(bone); Number(p.X); Number(p.Y); Number(p.Z); }
            else if (entry.Player != null)
                foreach (var node in Descendants(entry.Node))
                    if (node is Skeleton3D skeleton) for (int i = 0; i < skeleton.GetBoneCount(); i++) Place(skeleton.GetBoneGlobalPose(i));
                    else if (node is MeshInstance3D mesh) { Place(mesh.GlobalTransform); for (int i = 0; i < mesh.GetBlendShapeCount(); i++) Number(mesh.GetBlendShapeValue(i)); }
            if (entry.Data.Link != null) foreach (var mesh in Descendants(entry.Node).OfType<MeshInstance3D>()) Place(mesh.GlobalTransform);
            Close(entry.Data.Id);
        }
        return content;
    }
    static string Fingerprint(Dictionary<string, string> content) => ProjectDocumentStore.ComputeSha256Hex(string.Join("\n", content.OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => c.Key + "=" + c.Value)))[..32];

    static bool ReachesPicture(in CameraProjectionMath.CameraSetup setup, Aabb box)
    {
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue; bool behind = false, front = false;
        for (int i = 0; i < 8; i++)
        {
            var point = CameraProjectionMath.ProjectWorldPoint(setup, box.GetEndpoint(i)); if (point.BehindCamera) { behind = true; continue; }
            front = true; minX = Math.Min(minX, point.NdcX); maxX = Math.Max(maxX, point.NdcX); minY = Math.Min(minY, point.NdcY); maxY = Math.Max(maxY, point.NdcY);
        }
        // A box around the camera reaches both ways; its corners alone do not say where it ends in the picture.
        return front && (behind || maxX >= -1 && minX <= 1 && maxY >= -1 && minY <= 1);
    }

    // ---- Checks ----

    sealed record CheckInterval(string Point, string Reason, string BlockerId, string BlockerName, string BlockerPart, int FromFrame, double From) { public int ToFrame { get; set; } public double To { get; set; } }
    sealed record CheckReport(ContinuityCheckData Check, ContinuityResultData Result, List<CheckInterval> Failures, bool SceneChanged);

    /// <summary>The world position of a point on an object, or null when the object, part or bone is gone.</summary>
    Vector3? CheckPointPosition(CheckPointData point, out Entry? entry)
    {
        entry = point.ObjectId == "" ? null : _entries.FirstOrDefault(e => e.Data.Id == point.ObjectId);
        Vector3? local = point.Local is { Length: 3 } l ? new Vector3(l[0], l[1], l[2]) : null;
        if (point.ObjectId == "") return local; if (entry == null) return null;
        if (point.Bone != "")
        {
            if (entry.Node is RiggedActor actor) return actor.PoseBoneNames.Contains(point.Bone) ? actor.GlobalTransform * actor.GetPoseJointPosition(point.Bone) : null;
            var skeleton = Descendants(entry.Node).OfType<Skeleton3D>().FirstOrDefault(); int bone = skeleton?.FindBone(point.Bone) ?? -1;
            return bone < 0 ? null : (skeleton!.GlobalTransform * skeleton.GetBoneGlobalPose(bone)).Origin;
        }
        if (point.Part != "")
        {
            var node = PartNode(entry, point.Part); if (node == null) return null; if (local is { } inPart) return node.GlobalTransform * inPart;
            return node is MeshInstance3D { Mesh: not null } mesh ? (mesh.GlobalTransform * mesh.GetAabb()).GetCenter() : node.GlobalPosition;
        }
        return local is { } own ? entry.Node.GlobalTransform * own : PlacementWorldBounds(entry).GetCenter();
    }
    string PointLabel(CheckPointData point) => point.Name != "" ? point.Name : TargetName(point.ObjectId) + (point.Part != "" ? " · " + point.Part.Split('/')[^1] : point.Bone != "" ? " · " + point.Bone : "");

    /// <summary>Goes through every frame of the checks. The editor comes back to its state and time.</summary>
    async Task<List<CheckReport>> RunChecksAsync(IReadOnlyList<ContinuityCheckData> checks, CancellationToken cancellation, Action<double, string>? progress = null)
    {
        double original = _time; bool playing = _playing, busyBefore = _mcpPreviewBusy; var reports = new List<CheckReport>(); var pause = Stopwatch.StartNew();
        int total = Math.Max(1, checks.Sum(CheckFrames)), done = 0; _mcpPreviewBusy = true; if (playing) StopHistoryPlayback();
        try
        {
            // The panels follow at the end; until then only the scene is evaluated.
            bool rendering = _renderingFrames; _renderingFrames = true;
            try
            {
                foreach (var check in checks)
                {
                    var camera = _cameras.FirstOrDefault(c => c.Id == check.CameraId); var result = new ContinuityResultData { CheckedUtc = DateTime.UtcNow.ToString("O") }; var failures = new List<CheckInterval>(); var open = new Dictionary<string, CheckInterval>(StringComparer.Ordinal);
                    if (camera == null) { result.First = new() { Time = check.Start, Reason = "missing", Point = "Camera" }; result.FailedFrames = 1; Finish(); continue; }
                    var fingerprints = new List<string>(); int width = ProjectResolution.X, height = ProjectResolution.Y; var allowed = check.AllowedBlockers.ToHashSet(StringComparer.Ordinal); int frames = CheckFrames(check);
                    _sceneView = new(check.StateId, camera.Id); SetTime(check.Start); var still = ShotStillBounds(); using var geometry = new RaycastSceneSnapshot();
                    for (int i = 0; i < frames; i++)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        double time = Math.Min(check.Start + i / _fps, Math.Max(check.Start, check.End)); int frame = (int)Math.Round(time * _fps); SetTime(time);
                        fingerprints.Add(Fingerprint(ViewContent(camera, width, height, still)));
                        var setup = CameraProjectionMath.ResolveCameraSetup(camera.Rig.ShotCamera, camera.Rig.FocalLengthMm, width, height, ProjectAspect, "keep_width", camera.Rig.SensorWidthMm, camera.Rig.Shift);
                        var points = check.Points.Select(p => (Point: p, World: CheckPointPosition(p, out var owner), Entry: owner)).ToList(); var eye = setup.CameraWorld.Origin;
                        // Only what lies between the camera and a point can cover it.
                        var lines = points.Where(p => p.World != null).Select(p => p.World!.Value).ToList();
                        bool Near(Aabb found) { var box = found.Grow(.01f); return lines.Any(to => box.HasPoint(eye) || box.HasPoint(to) || Crosses(box, eye, to)); }
                        bool Between(Entry entry) => Near(still.TryGetValue(entry.Data.Id, out var known) ? known : ShotBounds(entry));
                        if (check.Expect != ContinuityCheckData.InFrame) BuildRaycastSceneSnapshot(true, Between, Near, geometry);
                        bool failed = false;
                        foreach (var (point, world, entry) in points)
                        {
                            var found = JudgePoint(check, point, world, entry, setup, geometry, allowed); string label = PointLabel(point);
                            if (found == null) { open.Remove(label); continue; }
                            failed = true; found.Time = time; found.Frame = frame; found.Point = label; result.First ??= found;
                            if (open.TryGetValue(label, out var last) && last.Reason == found.Reason && last.BlockerId == found.BlockerId && last.BlockerPart == found.BlockerPart) { last.ToFrame = frame; last.To = time; }
                            else failures.Add(open[label] = new(label, found.Reason, found.BlockerId, found.BlockerName, found.BlockerPart, frame, time) { ToFrame = frame, To = time });
                        }
                        if (failed) result.FailedFrames++; result.Frames++; done++;
                        if (pause.ElapsedMilliseconds > 60) { progress?.Invoke(done / (double)total, check.Name); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); pause.Restart(); }
                    }
                    result.Fingerprint = ProjectDocumentStore.ComputeSha256Hex(string.Join("\n", fingerprints))[..32];
                    Finish();
                    void Finish()
                    {
                        result.Passed = result.First == null; bool changed = check.Result is { Fingerprint.Length: > 0 } before && before.Fingerprint != result.Fingerprint;
                        check.Result = result; reports.Add(new(check, result, failures, changed));
                    }
                }
            }
            finally { _renderingFrames = rendering; }
        }
        finally
        {
            _sceneView = null; if (IsInsideTree()) SetTime(original); _mcpPreviewBusy = busyBefore; if (playing) SetPlaying(true);
        }
        return reports;
    }
    static bool Crosses(Aabb box, Vector3 from, Vector3 to)
    {
        var way = to - from; var inverse = new Vector3(Math.Abs(way.X) > 1e-12f ? 1f / way.X : float.PositiveInfinity, Math.Abs(way.Y) > 1e-12f ? 1f / way.Y : float.PositiveInfinity, Math.Abs(way.Z) > 1e-12f ? 1f / way.Z : float.PositiveInfinity);
        return RayIntersectsAabb(from, inverse, box, 0, 1);
    }
    int CheckFrames(ContinuityCheckData check) => Math.Max(1, (int)Math.Floor((check.End - check.Start) * _fps + 1e-6) + 1);

    /// <summary>What is wrong with one point in one frame. Null: it is as the check expects.</summary>
    ContinuityFailureData? JudgePoint(ContinuityCheckData check, CheckPointData point, Vector3? world, Entry? entry, in CameraProjectionMath.CameraSetup setup, RaycastSceneSnapshot geometry, HashSet<string> allowed)
    {
        bool mustHide = check.Expect == ContinuityCheckData.Hidden;
        if (world is not { } position) return new() { Reason = "missing" };
        var seen = CameraProjectionMath.ProjectWorldPoint(setup, position); var failure = new ContinuityFailureData { DepthMetres = Math.Round(seen.CameraDepthMetres, 4), Pixel = seen.BehindCamera ? null : new[] { Math.Round(seen.PixelX, 1), Math.Round(seen.PixelY, 1) } };
        ContinuityFailureData? Fail(string reason) { if (mustHide) return null; failure.Reason = reason; return failure; }
        bool shown = entry == null || entry.Node.IsVisibleInTree() && (point.Part == "" || PartNode(entry, point.Part)?.IsVisibleInTree() == true);
        if (!shown) return Fail("hidden"); if (seen.BehindCamera) return Fail("behind_camera"); if (!seen.InsideFrame) return Fail("out_of_frame");
        if (check.Expect == ContinuityCheckData.InFrame) return null;
        var eye = setup.CameraWorld.Origin; var way = position - eye; double distance = way.Length();
        if (distance > 1e-5)
        {
            // The surface the point lies on, and the body around a bone or a middle point, do not cover it.
            var ignored = allowed; if (entry != null && (point.Bone != "" || point.Local == null)) { ignored = new(allowed, StringComparer.Ordinal) { entry.Data.Id }; }
            var (hit, _) = TraceGeometryRay(geometry, eye, way / (float)distance, Math.Max(1e-4, setup.Near * .5), Math.Max(1e-4, distance - .015), ignored, false);
            if (hit is { } cover) { (failure.BlockerId, failure.BlockerName, failure.BlockerPart, failure.BlockerDistanceMetres) = (cover.ObjectId, cover.ObjectName, cover.PartPath, Math.Round(cover.Distance, 4)); return Fail("covered"); }
        }
        if (!mustHide) return null; failure.Reason = "visible"; return failure;
    }

    static string FailureText(ContinuityFailureData f) => FormattableString.Invariant($"{f.Point} {f.Reason switch { "covered" => "is covered by " + f.BlockerName + (f.BlockerPart.Contains('/') ? " · " + f.BlockerPart.Split('/')[^1] : ""), "out_of_frame" => "is outside the picture", "behind_camera" => "is behind the camera", "hidden" => "is hidden", "visible" => "can be seen", _ => "is no longer in the scene" }} from frame {f.Frame} ({f.Time:0.###} s)");

    object DescribeCheck(ContinuityCheckData c) => new
    {
        id = c.Id, name = c.Name, cameraId = c.CameraId, stateId = c.StateId == "" ? "scene" : c.StateId, start = c.Start, end = c.End, expect = c.Expect, points = c.Points, allowBlockers = c.AllowedBlockers, result = c.Result
    };

    void StageCheck(ProjectData doc, string kind, string id, JsonObject op)
    {
        if (kind == "remove_check") { if (doc.Checks.RemoveAll(c => c.Id == id) == 0) throw new ArgumentException("Unknown check: " + id); return; }
        var check = doc.Checks.FirstOrDefault(c => c.Id == id); bool created = check == null; check ??= new ContinuityCheckData { Id = id, Name = id };
        check.Name = op["name"]?.GetValue<string>() ?? check.Name; check.CameraId = op["cameraId"]?.GetValue<string>() ?? check.CameraId;
        if (doc.Cameras.All(c => c.Id != check.CameraId)) throw new ArgumentException("set_check needs a cameraId of this scene.");
        if (op["stateId"]?.GetValue<string>() is { } state) { state = state == "scene" ? "" : state; if (state != "" && doc.States.All(s => s.Id != state)) throw new ArgumentException("Unknown state: " + state); check.StateId = state; }
        if (op.ContainsKey("start")) check.Start = McpNumber(op, "start"); check.End = op.ContainsKey("end") ? McpNumber(op, "end") : created ? check.Start : Math.Max(check.Start, check.End);
        if (check.Start < 0 || check.End < check.Start || check.End > doc.Duration + 1e-6) throw new ArgumentException("A check lies inside the scene and does not end before it starts.");
        check.Expect = op["expect"]?.GetValue<string>() ?? check.Expect; if (!ContinuityCheckData.Expectations.Contains(check.Expect)) throw new ArgumentException("expect is visible, in_frame or hidden.");
        if (op["points"] is JsonArray points)
            check.Points = points.Select(node =>
            {
                var row = node as JsonObject ?? throw new ArgumentException("Each point is an object."); string target = row["objectId"]?.GetValue<string>() ?? ""; var place = row["position"]?.Deserialize<float[]>();
                if (target != "" && doc.Objects.All(o => o.Id != target)) throw new ArgumentException("Unknown object in a check point: " + target); if (target == "" && place == null) throw new ArgumentException("A check point needs an objectId, or a world position.");
                if (place != null) AiVector(place, "Check point", false);
                return new CheckPointData { Name = row["name"]?.GetValue<string>() ?? "", ObjectId = target, Part = row["part"]?.GetValue<string>() ?? "", Bone = row["bone"]?.GetValue<string>() ?? "", Local = place };
            }).ToList();
        if (check.Points.Count == 0) throw new ArgumentException("set_check needs at least one point.");
        if (op["allowBlockers"]?.Deserialize<List<string>>() is { } allowed) { if (allowed.FirstOrDefault(a => doc.Objects.All(o => o.Id != a)) is { } unknown) throw new ArgumentException("Unknown object in allowBlockers: " + unknown); check.AllowedBlockers = allowed; }
        check.Result = null; if (created) doc.Checks.Add(check);
    }

    async Task<JsonObject> McpCheckContinuity(JsonObject args, CancellationToken cancellation)
    {
        if (_propertyEditBefore != null) throw new InvalidOperationException("Finish the current property edit before checking.");
        var ids = args["ids"]?.Deserialize<string[]>(); if (ids?.FirstOrDefault(i => _checks.All(c => c.Id != i)) is { } unknown) throw new ArgumentException("Unknown check: " + unknown + ". get_states lists them.");
        var checks = ids == null ? _checks.ToList() : _checks.Where(c => ids.Contains(c.Id)).ToList(); if (checks.Count == 0) throw new ArgumentException("The project has no checks. Add one with set_check.");
        var reports = await RunChecksAsync(checks, cancellation);
        return McpResult(new
        {
            revision = McpDocumentRevision(), passed = reports.All(r => r.Result.Passed), checks = reports.Select(r => new
            {
                id = r.Check.Id, name = r.Check.Name, cameraId = r.Check.CameraId, stateId = r.Check.StateId == "" ? "scene" : r.Check.StateId, passed = r.Result.Passed, frames = r.Result.Frames, failedFrames = r.Result.FailedFrames, sceneChangedSinceLastCheck = r.SceneChanged,
                fingerprint = r.Result.Fingerprint, first = r.Result.First, summary = r.Result.First == null ? null : FailureText(r.Result.First), failures = r.Failures.Select(f => new { point = f.Point, reason = f.Reason, blockerId = f.BlockerId == "" ? null : f.BlockerId, blocker = f.BlockerName == "" ? null : f.BlockerName, blockerPart = f.BlockerPart == "" ? null : f.BlockerPart, fromFrame = f.FromFrame, toFrame = f.ToFrame, from = Math.Round(f.From, 6), to = Math.Round(f.To, 6) })
            })
        });
    }

    // ---- Which rendered pictures are out of date ----

    sealed record OutdatedJob(string Id, string Camera, int Checked, List<(int? Frame, double Time)> Frames, List<string> Because, string? Problem);

    /// <summary>Compares the pictures of a render_batch manifest with what their cameras would see now.</summary>
    async Task<List<OutdatedJob>> FindOutdatedAsync(string manifest, CancellationToken cancellation)
    {
        if (Directory.Exists(manifest)) manifest = Path.Combine(manifest, "batch-manifest.json"); if (!File.Exists(manifest)) throw new FileNotFoundException("There is no batch manifest at " + manifest);
        var root = JsonNode.Parse(File.ReadAllText(manifest)) as JsonObject ?? throw new InvalidDataException("The batch manifest cannot be read."); string viewsPath = Path.Combine(Path.GetDirectoryName(manifest)!, BatchViewsFile);
        var views = File.Exists(viewsPath) ? JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(File.ReadAllText(viewsPath)) ?? new() : new();
        double original = _time; bool playing = _playing; _mcpPreviewBusy = true; if (playing) StopHistoryPlayback(); var jobs = new List<OutdatedJob>(); var pause = Stopwatch.StartNew(); bool rendering = _renderingFrames;
        try
        {
            _renderingFrames = true;
            foreach (var job in (root["jobs"] as JsonArray ?? new()).OfType<JsonObject>())
            {
                string id = job["id"]?.GetValue<string>() ?? "", cameraId = job["cameraId"]?.GetValue<string>() ?? ""; var camera = _cameras.FirstOrDefault(c => c.Id == cameraId); var old = new List<(int?, double)>(); var why = new HashSet<string>(StringComparer.Ordinal); int count = 0;
                var pictures = (job["views"] as JsonArray ?? new()).OfType<JsonObject>().ToList(); string state = job["stateId"]?.GetValue<string>() is { } s && s != "scene" ? s : "";
                string? problem = camera == null ? "The camera is no longer in the scene." : pictures.Count == 0 ? "This render has no record of what the camera saw. Render it again to compare it later." : state != "" && _states.All(x => x.Id != state) ? "The state is no longer in the scene." : null;
                bool black = HasBlackDataPasses(root, job); if (black) why.Add("Depth, masks and pose were drawn by an older version, which made them black where a point light casts shadows");
                if (problem == null)
                {
                    _sceneView = new(state, cameraId, job["hidden"]?.Deserialize<string[]>()?.ToHashSet(StringComparer.Ordinal)); int width = job["width"]!.GetValue<int>(), height = job["height"]!.GetValue<int>(); Dictionary<string, Aabb>? still = null;
                    foreach (var picture in pictures)
                    {
                        cancellation.ThrowIfCancellationRequested(); double time = picture["timeSeconds"]!.GetValue<double>(); string before = picture["fingerprint"]!.GetValue<string>(); SetTime(time); still ??= ShotStillBounds(); var now = ViewContent(camera!, width, height, still); count++;
                        if (black || Fingerprint(now) != before) old.Add((picture["frameIndex"]?.GetValue<int>(), time));
                        if (Fingerprint(now) != before)
                        {
                            if (views.TryGetValue(before, out var was)) foreach (string key in was.Keys.Union(now.Keys)) if (was.GetValueOrDefault(key) != now.GetValueOrDefault(key)) why.Add(key == "camera" ? "Camera" : TargetName(key) + (was.ContainsKey(key) ? now.ContainsKey(key) ? "" : " (gone from the picture)" : " (new in the picture)"));
                        }
                        if (pause.ElapsedMilliseconds > 60) { await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); pause.Restart(); }
                    }
                }
                jobs.Add(new(id, camera?.Name ?? cameraId, count, old, why.OrderBy(w => w, StringComparer.Ordinal).ToList(), problem));
            }
        }
        finally { _renderingFrames = rendering; _sceneView = null; if (IsInsideTree()) SetTime(original); _mcpPreviewBusy = false; if (playing) SetPlaying(true); }
        return jobs;
    }
    const string BatchViewsFile = "batch-views.json";

    async Task<JsonObject> McpFindOutdated(JsonObject args, CancellationToken cancellation)
    {
        string manifest = args["manifest"]?.GetValue<string>() is { Length: > 0 } given ? given : _batchRenderJob?.ManifestPath ?? throw new ArgumentException("Give the path of a batch-manifest.json or of its folder.");
        if (!Path.IsPathFullyQualified(manifest)) throw new ArgumentException("Use an absolute path of the manifest.");
        var jobs = await FindOutdatedAsync(manifest, cancellation);
        return McpResult(new { revision = McpDocumentRevision(), manifest, upToDate = jobs.All(j => j.Frames.Count == 0 && j.Problem == null), jobs = jobs.Select(j => new { id = j.Id, camera = j.Camera, picturesChecked = j.Checked, outdated = j.Frames.Select(f => new { frameIndex = f.Frame, timeSeconds = f.Time }), because = j.Because, problem = j.Problem }) });
    }
}
