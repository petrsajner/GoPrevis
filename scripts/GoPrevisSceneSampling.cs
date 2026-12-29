using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace GoPrevis;

/// <summary>
/// GP-002: Evaluates true world transforms (objects, optional bones and mesh parts) and exact camera
/// projection matrices across exact timestamps or end-exclusive [start, end) intervals without rendering video.
/// Shares SetTime(t) with the live renderer so parents, paths, Follow/LookAt smoothing, keys and mocap match identically.
/// </summary>
public partial class GoPrevisApp
{
    List<(int Index, double TimeSeconds)> ResolveSamplingTimes(JsonObject args, out double sampleFps, out string samplingRule)
    {
        bool hasTimes = args["times"] != null;
        bool hasFrames = args["frames"] != null;
        bool hasInterval = args["start"] != null || args["end"] != null || args["fps"] != null;
        int modes = (hasTimes ? 1 : 0) + (hasFrames ? 1 : 0) + (hasInterval && !hasFrames ? 1 : 0);
        if (hasTimes && (hasFrames || args["start"] != null || args["end"] != null))
            throw new ArgumentException("Specify either 'times', 'frames' (with optional fps), or an interval ('start'/'end'/'fps').");

        sampleFps = args["fps"]?.GetValue<double>() ?? _fps;
        if (!double.IsFinite(sampleFps) || sampleFps <= 0 || sampleFps > 1000)
            throw new ArgumentException("fps must be a finite number in (0, 1000].");

        var list = new List<(int Index, double TimeSeconds)>();
        if (hasTimes)
        {
            if (args["times"] is not JsonArray arr || arr.Count == 0)
                throw new ArgumentException("'times' must be a non-empty array of timestamps in seconds.");
            for (int i = 0; i < arr.Count; i++)
            {
                double t = arr[i]?.GetValue<double>() ?? throw new ArgumentException("Each time must be numeric.");
                if (!double.IsFinite(t) || t < 0 || t > _duration + 1e-7)
                    throw new ArgumentException($"Sample time {t} s is outside [0, {_duration:0.###}].");
                list.Add((i, Math.Min(t, _duration)));
            }
            samplingRule = "explicit timestamps in seconds";
        }
        else if (hasFrames)
        {
            if (args["frames"] is not JsonArray arr || arr.Count == 0)
                throw new ArgumentException("'frames' must be a non-empty array of non-negative frame indices.");
            foreach (var n in arr)
            {
                int frame = n?.GetValue<int>() ?? throw new ArgumentException("Frame index must be an integer.");
                if (frame < 0) throw new ArgumentException("Frame indices must be non-negative.");
                double t = frame / sampleFps;
                if (t > _duration + 1e-7)
                    throw new ArgumentException($"Frame {frame} ({t:0.###} s at {sampleFps:0.###} Hz) exceeds duration {_duration:0.###} s.");
                list.Add((frame, Math.Min(t, _duration)));
            }
            samplingRule = FormattableString.Invariant($"explicit frame indices at {sampleFps:0.###} Hz (time = index / fps)");
        }
        else
        {
            double start = args["start"]?.GetValue<double>() ?? 0;
            double end = args["end"]?.GetValue<double>() ?? _duration;
            if (!double.IsFinite(start) || !double.IsFinite(end) || start < 0 || end <= start || end > _duration + 1e-7)
                throw new ArgumentException($"Interval [{start}, {end}] is invalid for shot duration {_duration:0.###} s.");
            int count = checked((int)Math.Ceiling((end - start) * sampleFps - 1e-8));
            if (count < 1 || count > 200_000)
                throw new ArgumentException("Sample count must be between 1 and 200,000.");
            for (int i = 0; i < count; i++)
                list.Add((i, start + i / sampleFps));
            samplingRule = FormattableString.Invariant($"end-exclusive [start, end) at {sampleFps:0.###} Hz (time = start + index / fps)");
        }
        return list;
    }

    static List<object>? SampleObjectBones(Entry entry, HashSet<string>? boneFilter)
    {
        var result = new List<object>();
        if (entry.Node is RiggedActor actor)
        {
            foreach (string joint in actor.PoseBoneNames)
            {
                if (boneFilter != null && !boneFilter.Contains(joint)) continue;
                Vector3 localPos = actor.GetPoseJointPosition(joint);
                Quaternion localRot = actor.GetPoseJointGlobalRotation(joint);
                Vector3 worldPos = actor.GlobalTransform * localPos;
                Basis worldBasis = actor.GlobalBasis.Orthonormalized() * new Basis(localRot);
                var worldTransform = new Transform3D(worldBasis, worldPos);
                result.Add(new
                {
                    name = joint,
                    position = new double[] { worldPos.X, worldPos.Y, worldPos.Z },
                    worldMatrix = CameraProjectionMath.RowMajorMatrix(worldTransform)
                });
            }
            return result;
        }
        var skeleton = Descendants(entry.Node).OfType<Skeleton3D>().FirstOrDefault();
        if (skeleton != null)
        {
            int count = skeleton.GetBoneCount();
            for (int i = 0; i < count; i++)
            {
                string boneName = skeleton.GetBoneName(i);
                if (boneFilter != null && !boneFilter.Contains(boneName)) continue;
                Transform3D world = skeleton.GlobalTransform * skeleton.GetBoneGlobalPose(i);
                result.Add(new
                {
                    name = boneName,
                    index = i,
                    position = new double[] { world.Origin.X, world.Origin.Y, world.Origin.Z },
                    worldMatrix = CameraProjectionMath.RowMajorMatrix(world)
                });
            }
            return result;
        }
        return null;
    }

    static List<object> SampleObjectParts(Entry entry, HashSet<string>? partFilter)
    {
        var parts = new List<object>();
        foreach (var mesh in AgentMeshes(entry))
        {
            string rel = entry.Node.GetPathTo(mesh).ToString();
            if (partFilter != null && !partFilter.Contains(rel) && !partFilter.Contains(mesh.Name.ToString()) && !partFilter.Any(p => SamePart(entry.Data, p, rel))) continue;
            var world = mesh.GlobalTransform;
            var bounds = world * mesh.GetAabb();
            parts.Add(new
            {
                path = rel,
                name = mesh.Name.ToString(),
                visible = mesh.IsVisibleInTree(),
                position = new double[] { world.Origin.X, world.Origin.Y, world.Origin.Z },
                worldMatrix = CameraProjectionMath.RowMajorMatrix(world),
                worldBounds = new
                {
                    min = new double[] { bounds.Position.X, bounds.Position.Y, bounds.Position.Z },
                    max = new double[] { bounds.End.X, bounds.End.Y, bounds.End.Z },
                    size = new double[] { bounds.Size.X, bounds.Size.Y, bounds.Size.Z }
                }
            });
        }
        return parts;
    }

    JsonObject McpSampleScene(JsonObject args)
    {
        if (_propertyEditBefore != null)
            throw new InvalidOperationException("Finish the current property edit before sampling scene times.");

        var samples = ResolveSamplingTimes(args, out double sampleFps, out string samplingRule);
        int width = args["width"]?.GetValue<int>() ?? ProjectResolution.X;
        int height = args["height"]?.GetValue<int>() ?? ProjectResolution.Y;
        if (width < 1 || height < 1)
            throw new ArgumentException("width and height must be positive.");
        string aspectFit = CameraProjectionMath.NormalizeAspectFit(args["aspectFit"]?.GetValue<string>());

        bool includeBounds = args["includeBounds"]?.GetValue<bool>() ?? true;
        bool includeBones = args["includeBones"]?.GetValue<bool>() ?? false;
        bool includeParts = args["includeParts"]?.GetValue<bool>() ?? false;
        bool overwrite = args["overwrite"]?.GetValue<bool>() ?? false;

        HashSet<string>? boneFilter = null;
        if (args["boneNames"] is JsonArray boneArr && boneArr.Count > 0)
            boneFilter = boneArr.Select(x => x?.GetValue<string>() ?? "").Where(s => s.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);

        HashSet<string>? partFilter = null;
        if (args["partPaths"] is JsonArray partArr && partArr.Count > 0)
            partFilter = partArr.Select(x => x?.GetValue<string>() ?? "").Where(s => s.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Resolve requested objects (empty/omitted => empty list if cameras explicitly requested, or all objects if both omitted).
        var selectedEntries = new List<Entry>();
        if (args["objectIds"] is JsonArray objIds)
        {
            foreach (var n in objIds)
            {
                string id = n?.GetValue<string>() ?? "";
                if (id == "selected") id = _selected?.Data.Id ?? throw new ArgumentException("No scene object is selected.");
                var entry = _entries.FirstOrDefault(e => e.Data.Id == id)
                    ?? throw new ArgumentException($"Unknown objectId '{id}'.");
                selectedEntries.Add(entry);
            }
        }
        else if (args["cameraIds"] == null)
        {
            selectedEntries.AddRange(_entries);
        }

        var selectedCameras = new List<CameraEntry>();
        if (args["cameraIds"] is JsonArray camIds)
        {
            foreach (var n in camIds)
            {
                string id = n?.GetValue<string>() ?? "";
                if (id == "active") id = ActiveCameraId;
                var cam = _cameras.FirstOrDefault(c => c.Id == id)
                    ?? throw new ArgumentException($"Unknown cameraId '{id}'.");
                selectedCameras.Add(cam);
            }
        }
        else if (args["objectIds"] == null)
        {
            selectedCameras.AddRange(_cameras);
        }

        // Optional named local/world points attached to objects: [{name, objectId?, localPosition? / worldPosition?}]
        var namedPoints = new List<(string Name, Entry? Parent, Vector3 LocalOrWorld)>();
        if (args["namedPoints"] is JsonArray ptsArr)
        {
            foreach (var node in ptsArr)
            {
                var pObj = node as JsonObject ?? throw new ArgumentException("Each namedPoint must be an object.");
                string ptName = McpText(pObj, "name");
                string? oid = pObj["objectId"]?.GetValue<string>();
                Entry? parent = null;
                if (!string.IsNullOrEmpty(oid))
                    parent = _entries.FirstOrDefault(e => e.Data.Id == oid) ?? throw new ArgumentException($"namedPoint '{ptName}' references unknown objectId '{oid}'.");
                var vec = InspectionPoint(pObj, parent != null ? "localPosition" : "worldPosition")
                    ?? InspectionPoint(pObj, "position")
                    ?? throw new ArgumentException($"namedPoint '{ptName}' requires position/localPosition/worldPosition.");
                namedPoints.Add((ptName, parent, vec));
            }
        }

        string? outputPath = null;
        if (args["outputPath"]?.GetValue<string>() is { Length: > 0 } rawOut)
        {
            if (!Path.IsPathFullyQualified(rawOut) || rawOut.StartsWith(@"\\", StringComparison.Ordinal) ||
                rawOut.StartsWith("//", StringComparison.Ordinal) ||
                (OperatingSystem.IsWindows() && rawOut.AsSpan(2).Contains(':')))
                throw new ArgumentException("outputPath must be an absolute local file path.");
            outputPath = Path.GetFullPath(rawOut);
            if (!overwrite && File.Exists(outputPath))
                throw new IOException($"Output collision: '{outputPath}' already exists. Choose a new path or pass overwrite=true.");
            string? dir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        }
        else if (samples.Count > 2000)
        {
            throw new ArgumentException("Inline responses support up to 2000 samples. Supply 'outputPath' to write a JSONL file for larger time series.");
        }

        // One sample can only show one camera's own exceptions: those of the single camera asked for, or of the active one.
        var view = ViewFor(McpStateId(args), args["cameraIds"] is JsonArray { Count: 1 } && selectedCameras.Count == 1 ? selectedCameras[0].Id : null, McpHidden(args));
        double originalTime = _time;
        bool wasPlaying = _playing;
        string revision = McpDocumentRevision();
        var inlineSamples = outputPath == null ? new List<object>(samples.Count) : null;
        StreamWriter? writer = null;
        string? tempPath = outputPath != null ? outputPath + ".tmp" : null;
        var compactJson = new JsonSerializerOptions { WriteIndented = false };

        try
        {
            if (wasPlaying) StopHistoryPlayback();
            _sceneView = view;
            if (tempPath != null)
            {
                writer = new StreamWriter(tempPath, false, System.Text.Encoding.UTF8);
                writer.WriteLine(JsonSerializer.Serialize(new
                {
                    type = "header",
                    application = "GoPrevis",
                    version = AppVersion,
                    revision,
                    projectPath = _projectPath,
                    durationSeconds = _duration,
                    projectFps = _fps,
                    sampleFps,
                    samplingRule,
                    sampleCount = samples.Count,
                    width,
                    height,
                    aspectFit,
                    conventions = CameraProjectionMath.Conventions
                }, compactJson));
            }

            foreach (var (index, t) in samples)
            {
                SetTime(t);

                var objectsOut = new List<object>(selectedEntries.Count);
                foreach (var entry in selectedEntries)
                {
                    Aabb? bounds = includeBounds ? PlacementWorldBounds(entry) : null;
                    var world = entry.Node.GlobalTransform;
                    var basis = world.Basis;
                    var scale = basis.Scale;
                    var ortho = basis.Orthonormalized();
                    var euler = ortho.GetEuler() * (180f / Mathf.Pi);
                    var quat = ortho.GetRotationQuaternion();
                    objectsOut.Add(new
                    {
                        id = entry.Data.Id,
                        name = entry.Data.Name,
                        kind = entry.Data.Kind,
                        visible = entry.Shown,
                        hiddenBy = VisibilityReason(entry).HiddenBy,
                        position = new double[] { world.Origin.X, world.Origin.Y, world.Origin.Z },
                        rotationDegrees = new double[] { euler.X, euler.Y, euler.Z },
                        quaternion = new double[] { quat.X, quat.Y, quat.Z, quat.W },
                        scale = new double[] { scale.X, scale.Y, scale.Z },
                        worldMatrix = CameraProjectionMath.RowMajorMatrix(world),
                        worldBounds = bounds is { } b ? new
                        {
                            min = new double[] { b.Position.X, b.Position.Y, b.Position.Z },
                            max = new double[] { b.End.X, b.End.Y, b.End.Z },
                            size = new double[] { b.Size.X, b.Size.Y, b.Size.Z }
                        } : null,
                        bones = includeBones ? SampleObjectBones(entry, boneFilter) : null,
                        parts = includeParts ? SampleObjectParts(entry, partFilter) : null
                    });
                }

                var camerasOut = new List<object>(selectedCameras.Count);
                foreach (var cam in selectedCameras)
                {
                    var setup = CameraProjectionMath.ResolveCameraSetup(
                        cam.Rig.ShotCamera, cam.Rig.FocalLengthMm, width, height, ProjectAspect, aspectFit, cam.Rig.SensorWidthMm, cam.Rig.Shift);
                    camerasOut.Add(CameraProjectionMath.DescribeCameraSample(cam.Id, cam.Name, t, setup));
                }

                object? pointsOut = null;
                if (namedPoints.Count > 0)
                {
                    var pts = new List<object>(namedPoints.Count);
                    foreach (var (ptName, parent, localOrWorld) in namedPoints)
                    {
                        Vector3 wp = parent != null ? parent.Node.GlobalTransform * localOrWorld : localOrWorld;
                        pts.Add(new { name = ptName, objectId = parent?.Data.Id, worldPosition = new double[] { wp.X, wp.Y, wp.Z } });
                    }
                    pointsOut = pts;
                }

                var row = new
                {
                    type = "sample",
                    index,
                    timeSeconds = Math.Round(t, 6),
                    objects = objectsOut,
                    cameras = camerasOut,
                    namedPoints = pointsOut
                };

                if (writer != null) writer.WriteLine(JsonSerializer.Serialize(row, compactJson));
                else inlineSamples!.Add(row);
            }

            if (writer != null)
            {
                writer.Dispose();
                writer = null;
                File.Move(tempPath!, outputPath!, true);
                return McpResult(new
                {
                    revision,
                    outputPath,
                    format = "jsonl",
                    sampleCount = samples.Count,
                    sampleFps,
                    samplingRule,
                    firstTimeSeconds = Math.Round(samples[0].TimeSeconds, 6),
                    lastTimeSeconds = Math.Round(samples[^1].TimeSeconds, 6),
                    width,
                    height,
                    aspectFit,
                    conventions = CameraProjectionMath.Conventions
                });
            }

            return McpResult(new
            {
                revision,
                sampleCount = samples.Count,
                sampleFps,
                samplingRule,
                firstTimeSeconds = Math.Round(samples[0].TimeSeconds, 6),
                lastTimeSeconds = Math.Round(samples[^1].TimeSeconds, 6),
                width,
                height,
                aspectFit,
                conventions = CameraProjectionMath.Conventions,
                samples = inlineSamples
            });
        }
        finally
        {
            writer?.Dispose();
            if (tempPath != null && File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { }
            }
            _sceneView = null;
            SetTime(originalTime);
            if (wasPlaying) SetPlaying(true);
        }
    }
}
