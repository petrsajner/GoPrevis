using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis;

/// <summary>
/// GP-001: Production batch render service shared by MCP (render_batch / get_render_batch_status / cancel_render_batch)
/// and integration tests. Validates all jobs, revisions, cameras, dimensions and file collisions upfront, renders
/// selected passes and frames/intervals without mutating or saving the active project, preserves completed outputs on
/// cancellation, and writes a structured manifest with exact camera projection samples and depth unit formulas.
/// </summary>
public partial class GoPrevisApp
{
    sealed class BatchRenderItemSpec
    {
        public required string Id { get; init; }
        public required string CameraId { get; init; }
        public required string CameraName { get; init; }
        public required string StateId { get; init; }
        public required HashSet<string>? Hidden { get; init; }
        public required string OutputDirectory { get; init; }
        public required int Width { get; init; }
        public required int Height { get; init; }
        public required double Fps { get; init; }
        public required string AspectFit { get; init; }
        public required List<string> Passes { get; init; }
        public required bool Depth16Bit { get; init; }
        public required bool AutoFitDepth { get; init; }
        public required float DepthNear { get; init; }
        public required float DepthFar { get; init; }
        public required float PoseOcclusionTolerance { get; init; }
        public required bool IncludeNativeRigs { get; init; }
        public required bool ExportPng { get; init; }
        public required bool ExportMp4 { get; init; }
        public required bool CameraSamples { get; init; }
        public required List<(int FrameIndex, double TimeSeconds)> Samples { get; init; }
        public required List<string> ExpectedFiles { get; init; }
    }

    sealed class BatchRenderFileRecord
    {
        public required string Path { get; init; }
        public required string Pass { get; init; }
        public required string Format { get; init; }
        public required int Width { get; init; }
        public required int Height { get; init; }
        public int? FrameIndex { get; init; }
        public double? TimeSeconds { get; init; }
        public required string CameraId { get; init; }
        public string? Error { get; init; }
    }

    /// <summary>1 (no number in the manifest): GoPrevis 0.33.0 to 0.34.6 drew depth, masks and pose black where a point light casts shadows. 2: they are right.</summary>
    const int BatchDataPassVersion = 2;

    /// <summary>True when a finished job may hold the black data passes of an older version.</summary>
    bool HasBlackDataPasses(JsonObject manifest, JsonObject job) =>
        (manifest["dataPassVersion"]?.GetValue<int>() ?? 1) < BatchDataPassVersion && _entries.Any(e => e.Data.Kind == "point_light" && e.Data.Light?.Shadows == true) &&
        (job["files"] as JsonArray ?? new()).OfType<JsonObject>().Any(f => (f["pass"] ?? f["Pass"])?.GetValue<string>() is "depth" or "segmentation" or "pose");

    sealed record BatchViewRecord(int FrameIndex, double TimeSeconds, string Fingerprint);

    sealed class BatchRenderItemResult
    {
        public required string Id { get; init; }
        public required string CameraId { get; init; }
        public required string CameraName { get; init; }
        public string StateId { get; init; } = "";
        public List<string> Hidden { get; init; } = new();
        /// <summary>What the camera saw in every picture, so find_outdated_renders can tell later whether it changed.</summary>
        public List<BatchViewRecord> Views { get; } = new();
        public required string OutputDirectory { get; init; }
        public string State { get; set; } = "pending";
        public string? Error { get; set; }
        public int RequestedFrames { get; init; }
        public int CompletedFrames { get; set; }
        public int Width { get; init; }
        public int Height { get; init; }
        public double Fps { get; init; }
        public string AspectFit { get; init; } = "keep_width";
        public float DepthNearMetres { get; set; }
        public float DepthFarMetres { get; set; }
        public int? DepthBitDepth { get; set; }
        public string? DepthConversion { get; set; }
        public List<BatchRenderFileRecord> Files { get; } = new();
        public List<object> CameraSamples { get; } = new();
        public double ElapsedSeconds { get; set; }
    }

    sealed class BatchRenderJobState
    {
        public string JobId { get; } = Guid.NewGuid().ToString("N");
        public required string ProjectPath { get; init; }
        public required string SourceRevision { get; init; }
        public required string SourceContentRevision { get; init; }
        public required string OutputDirectory { get; init; }
        public required string ManifestPath { get; init; }
        public required bool Overwrite { get; init; }
        public required bool SkipCompleted { get; init; }
        public DateTime CreatedUtc { get; } = DateTime.UtcNow;
        public DateTime? FinishedUtc { get; set; }
        public string State { get; set; } = "running";
        public string Message { get; set; } = "Preparing batch render";
        public int Progress { get; set; }
        public List<BatchRenderItemResult> Items { get; } = new();
        public List<object>? SegmentationLegend { get; set; }
        /// <summary>Fingerprint to what it consists of, kept beside the manifest.</summary>
        public Dictionary<string, Dictionary<string, string>> Contents { get; } = new(StringComparer.Ordinal);

        public object Describe(bool includeSamples = false) => new
        {
            jobId = JobId,
            state = State,
            progress = Progress,
            message = Message,
            projectPath = ProjectPath,
            sourceRevision = SourceRevision,
            outputDirectory = OutputDirectory,
            manifestPath = ManifestPath,
            createdUtc = CreatedUtc,
            finishedUtc = FinishedUtc,
            conventions = CameraProjectionMath.Conventions,
            dataPassVersion = BatchDataPassVersion,
            totalJobs = Items.Count,
            completedJobs = Items.Count(i => i.State is "completed" or "skipped_completed"),
            failedJobs = Items.Count(i => i.State == "failed"),
            cancelledJobs = Items.Count(i => i.State is "cancelled" or "aborted_revision_changed"),
            pendingJobs = Items.Count(i => i.State is "pending" or "running"),
            segmentationLegend = SegmentationLegend,
            jobs = Items.Select(i => new
            {
                id = i.Id,
                cameraId = i.CameraId,
                cameraName = i.CameraName,
                stateId = i.StateId == "" ? "scene" : i.StateId,
                hidden = i.Hidden.Count == 0 ? null : i.Hidden,
                outputDirectory = i.OutputDirectory,
                state = i.State,
                error = i.Error,
                requestedFrames = i.RequestedFrames,
                completedFrames = i.CompletedFrames,
                width = i.Width,
                height = i.Height,
                fps = i.Fps,
                aspectFit = i.AspectFit,
                depthNearMetres = i.DepthNearMetres,
                depthFarMetres = i.DepthFarMetres,
                depthBitDepth = i.DepthBitDepth,
                depthConversion = i.DepthConversion,
                elapsedSeconds = Math.Round(i.ElapsedSeconds, 3),
                files = i.Files,
                views = includeSamples ? i.Views : null,
                cameraSamples = includeSamples ? i.CameraSamples : null
            }).ToArray()
        };
    }

    BatchRenderJobState? _batchRenderJob;
    CancellationTokenSource? _batchRenderCancellation;

    static string RequireAbsoluteLocalDirectory(string input, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(input) || !Path.IsPathFullyQualified(input) ||
            input.StartsWith(@"\\", StringComparison.Ordinal) || input.StartsWith("//", StringComparison.Ordinal) ||
            (OperatingSystem.IsWindows() && input.AsSpan(2).Contains(':')))
            throw new ArgumentException(fieldName + " must be an absolute local directory path.");
        return Path.GetFullPath(input);
    }

    static string SafeBatchJobSlug(string id)
    {
        string clean = (id ?? "").Trim();
        if (string.IsNullOrEmpty(clean) || clean.Length > 80 || clean is "." or "..")
            throw new ArgumentException("Each batch job needs a non-empty safe id (1–80 chars).");
        if (clean.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || clean.Contains('/') || clean.Contains('\\'))
            throw new ArgumentException($"Batch job id '{id}' contains invalid path characters.");
        return clean;
    }

    static (List<string> Passes, bool Depth16) ParseBatchPasses(JsonNode? node, bool explicitDepth16)
    {
        var passes = new List<string>();
        bool depth16 = explicitDepth16;
        if (node == null)
        {
            passes.Add("color");
            return (passes, depth16);
        }
        if (node is not JsonArray arr || arr.Count == 0)
            throw new ArgumentException("passes must be a non-empty array of pass names.");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in arr)
        {
            string raw = (entry?.GetValue<string>() ?? "").Trim().ToLowerInvariant();
            if (raw == "depth16")
            {
                depth16 = true;
                raw = "depth";
            }
            if (raw is not ("color" or "depth" or "normal" or "segmentation" or "pose"))
                throw new ArgumentException($"Unknown render pass '{raw}'. Allowed: color, depth, depth16, normal, segmentation, pose.");
            if (seen.Add(raw)) passes.Add(raw);
        }
        return (passes, depth16);
    }

    List<(int FrameIndex, double TimeSeconds)> ResolveBatchJobSamples(JsonObject job, double fps)
    {
        bool hasFrames = job["frames"] != null;
        bool hasTimes = job["times"] != null;
        bool hasRange = job["start"] != null || job["end"] != null;
        int modeCount = (hasFrames ? 1 : 0) + (hasTimes ? 1 : 0) + (hasRange ? 1 : 0);
        if (modeCount > 1)
            throw new ArgumentException("Specify only one of 'frames', 'times', or 'start'/'end' per batch job.");

        var samples = new List<(int FrameIndex, double TimeSeconds)>();
        if (hasFrames)
        {
            if (job["frames"] is not JsonArray arr || arr.Count == 0)
                throw new ArgumentException("Job 'frames' must be a non-empty array of non-negative frame indices.");
            var usedFrames = new HashSet<int>();
            foreach (var n in arr)
            {
                int frame = n?.GetValue<int>() ?? throw new ArgumentException("Frame index must be an integer.");
                if (frame < 0) throw new ArgumentException("Frame indices must be non-negative.");
                if (!usedFrames.Add(frame)) throw new ArgumentException($"Duplicate frame index {frame} in job.");
                double t = frame / fps;
                if (t > _duration + 1e-7)
                    throw new ArgumentException($"Frame {frame} ({t:0.###} s at {fps} fps) exceeds shot duration ({_duration:0.###} s).");
                samples.Add((frame, Math.Min(t, _duration)));
            }
        }
        else if (hasTimes)
        {
            if (job["times"] is not JsonArray arr || arr.Count == 0)
                throw new ArgumentException("Job 'times' must be a non-empty array of times in seconds.");
            for (int i = 0; i < arr.Count; i++)
            {
                double t = arr[i]?.GetValue<double>() ?? throw new ArgumentException("Time must be a finite number.");
                if (!double.IsFinite(t) || t < 0 || t > _duration + 1e-7)
                    throw new ArgumentException($"Time {t} s is outside [0, {_duration:0.###}].");
                samples.Add((i, Math.Min(t, _duration)));
            }
        }
        else if (hasRange)
        {
            double start = job["start"]?.GetValue<double>() ?? 0;
            double end = job["end"]?.GetValue<double>() ?? _duration;
            if (!double.IsFinite(start) || !double.IsFinite(end) || start < 0 || end <= start || end > _duration + 1e-7)
                throw new ArgumentException($"Invalid job range [{start}, {end}] for duration {_duration:0.###} s.");
            int count = checked((int)Math.Ceiling((end - start) * fps - 1e-8));
            if (count < 1)
                throw new ArgumentException("The job range contains no frame.");
            for (int i = 0; i < count; i++)
                samples.Add((i, start + i / fps));
        }
        else
        {
            // Default to frame 0 when omitted.
            samples.Add((0, 0));
        }

        return samples;
    }

    (BatchRenderJobState State, List<BatchRenderItemSpec> Specs) PlanBatchRender(JsonObject args)
    {
        if (DisplayServer.GetName() == "headless")
            throw new InvalidOperationException("Batch rendering needs the graphics renderer.");

        string outputRoot = RequireAbsoluteLocalDirectory(McpText(args, "outputDirectory"), "outputDirectory");
        if (File.Exists(outputRoot))
            throw new IOException("outputDirectory points to an existing file.");

        int defaultWidth = args["width"]?.GetValue<int>() ?? ProjectResolution.X;
        int defaultHeight = args["height"]?.GetValue<int>() ?? ProjectResolution.Y;
        double defaultFps = McpRate(args, "fps") ?? _fps;
        string defaultAspectFit = CameraProjectionMath.NormalizeAspectFit(args["aspectFit"]?.GetValue<string>());
        bool defaultDepth16 = args["depth16Bit"]?.GetValue<bool>() ?? false;
        var (defaultPasses, resolvedDefaultDepth16) = ParseBatchPasses(args["passes"], defaultDepth16);
        bool defaultAutoFitDepth = args["autoFitDepth"]?.GetValue<bool>() ?? false;
        float defaultDepthNear = (float)(args["depthNear"]?.GetValue<double>() ?? 0.05);
        float defaultDepthFar = (float)(args["depthFar"]?.GetValue<double>() ?? 30.0);
        float defaultPoseTol = (float)(args["poseOcclusionTolerance"]?.GetValue<double>() ?? 0.18);
        bool defaultNativeRigs = args["includeNativeRigs"]?.GetValue<bool>() ?? true;
        bool defaultExportPng = args["exportPng"]?.GetValue<bool>() ?? true;
        bool? defaultExportMp4 = args["exportMp4"] == null ? null : args["exportMp4"]!.GetValue<bool>();
        bool defaultCameraSamples = args["cameraSamples"]?.GetValue<bool>() ?? true;
        bool overwrite = args["overwrite"]?.GetValue<bool>() ?? false;
        bool skipCompleted = args["skipCompleted"]?.GetValue<bool>() ?? false;

        if (args["jobs"] is not JsonArray { Count: >= 1 } jobsArray)
            throw new ArgumentException("Provide at least one job in 'jobs'.");

        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        string manifestPath = Path.Combine(outputRoot, "batch-manifest.json");

        // Load previously completed and resumable incomplete jobs if skipCompleted is requested.
        var previouslyCompleted = new Dictionary<string, BatchRenderItemResult>(comparer);
        var previouslyIncomplete = new HashSet<string>(comparer);
        if (skipCompleted && File.Exists(manifestPath))
        {
            try
            {
                if (JsonNode.Parse(File.ReadAllText(manifestPath)) is JsonObject prevRoot &&
                    prevRoot["jobs"] is JsonArray prevJobs)
                {
                    foreach (var pj in prevJobs.OfType<JsonObject>())
                    {
                        string pid = pj["id"]?.GetValue<string>() ?? "";
                        string pstate = pj["state"]?.GetValue<string>() ?? "";
                        if (string.IsNullOrEmpty(pid)) continue;
                        if (pstate is "cancelled" or "failed" or "running" or "pending" or "aborted_revision_changed" || HasBlackDataPasses(prevRoot, pj))
                        {
                            previouslyIncomplete.Add(pid);
                            continue;
                        }
                        if (pstate is not ("completed" or "skipped_completed")) continue;
                        var files = new List<BatchRenderFileRecord>();
                        bool allPresent = true;
                        if (pj["files"] is JsonArray pfiles && pfiles.Count > 0)
                        {
                            foreach (var pf in pfiles.OfType<JsonObject>())
                            {
                                string fpath = (pf["path"] ?? pf["Path"])?.GetValue<string>() ?? "";
                                if (string.IsNullOrEmpty(fpath) || !File.Exists(fpath)) { allPresent = false; break; }
                                files.Add(new BatchRenderFileRecord
                                {
                                    Path = fpath,
                                    Pass = (pf["pass"] ?? pf["Pass"])?.GetValue<string>() ?? "",
                                    Format = (pf["format"] ?? pf["Format"])?.GetValue<string>() ?? "",
                                    Width = (pf["width"] ?? pf["Width"])?.GetValue<int>() ?? 0,
                                    Height = (pf["height"] ?? pf["Height"])?.GetValue<int>() ?? 0,
                                    FrameIndex = (pf["frameIndex"] ?? pf["FrameIndex"])?.GetValue<int?>(),
                                    TimeSeconds = (pf["timeSeconds"] ?? pf["TimeSeconds"])?.GetValue<double?>(),
                                    CameraId = (pf["cameraId"] ?? pf["CameraId"])?.GetValue<string>() ?? ""
                                });
                            }
                        }
                        else allPresent = false;

                        if (allPresent)
                        {
                            var restored = new BatchRenderItemResult
                            {
                                Id = pid,
                                CameraId = pj["cameraId"]?.GetValue<string>() ?? "",
                                CameraName = pj["cameraName"]?.GetValue<string>() ?? "",
                                StateId = pj["stateId"]?.GetValue<string>() is { } was && was != "scene" ? was : "",
                                Hidden = pj["hidden"]?.Deserialize<List<string>>() ?? new(),
                                OutputDirectory = pj["outputDirectory"]?.GetValue<string>() ?? "",
                                State = "skipped_completed",
                                RequestedFrames = pj["requestedFrames"]?.GetValue<int>() ?? files.Count,
                                CompletedFrames = pj["completedFrames"]?.GetValue<int>() ?? files.Count,
                                Width = pj["width"]?.GetValue<int>() ?? 0,
                                Height = pj["height"]?.GetValue<int>() ?? 0,
                                Fps = McpRate(pj, "fps") ?? defaultFps,
                                AspectFit = pj["aspectFit"]?.GetValue<string>() ?? defaultAspectFit,
                                DepthNearMetres = (float)(pj["depthNearMetres"]?.GetValue<double>() ?? defaultDepthNear),
                                DepthFarMetres = (float)(pj["depthFarMetres"]?.GetValue<double>() ?? defaultDepthFar),
                                DepthBitDepth = pj["depthBitDepth"]?.GetValue<int?>(),
                                DepthConversion = pj["depthConversion"]?.GetValue<string>()
                            };
                            restored.Files.AddRange(files); restored.Views.AddRange(pj["views"]?.Deserialize<List<BatchViewRecord>>(BatchManifestJson) ?? new());
                            previouslyCompleted[pid] = restored;
                        }
                    }
                }
            }
            catch (Exception ex) { GD.PushWarning("Could not read previous batch manifest for resume: " + ex.Message); }
        }

        var jobIds = new HashSet<string>(comparer);
        var plannedPaths = new HashSet<string>(comparer);
        var specs = new List<BatchRenderItemSpec>();
        var state = new BatchRenderJobState
        {
            ProjectPath = _projectPath,
            SourceRevision = McpDocumentRevision(),
            SourceContentRevision = McpContentRevision(),
            OutputDirectory = outputRoot,
            ManifestPath = manifestPath,
            Overwrite = overwrite,
            SkipCompleted = skipCompleted
        };

        if (!overwrite && !skipCompleted && File.Exists(manifestPath))
            throw new IOException($"Output collision: '{manifestPath}' already exists. Choose a new outputDirectory, or pass overwrite=true or skipCompleted=true.");

        for (int idx = 0; idx < jobsArray.Count; idx++)
        {
            var job = jobsArray[idx] as JsonObject ?? throw new ArgumentException($"jobs[{idx}] must be an object.");
            string id = SafeBatchJobSlug(McpText(job, "id"));
            if (!jobIds.Add(id)) throw new ArgumentException($"Duplicate batch job id '{id}'.");

            var shot = job["shotId"] == null ? null : McpShot(new JsonObject { ["shotId"] = job["shotId"]!.DeepClone() })?.Shot;
            if (shot is { } part && job["frames"] == null && job["times"] == null)
            {
                job["start"] ??= part.Start; job["end"] ??= part.End;
            }
            string cameraId = shot != null && job["cameraId"] == null ? ShotCamera(shot.Value.Shot).Id : McpText(job, "cameraId");
            var camEntry = _cameras.FirstOrDefault(c => c.Id == cameraId)
                ?? throw new ArgumentException($"Batch job '{id}' references unknown cameraId '{cameraId}'.");

            string jobState = McpStateId(job) ?? shot?.Shot.StateId ?? McpStateId(args) ?? _workingStateId; var hidden = McpHidden(job) ?? McpHidden(args);

            int width = job["width"]?.GetValue<int>() ?? defaultWidth;
            int height = job["height"]?.GetValue<int>() ?? defaultHeight;
            double fps = McpRate(job, "fps") ?? defaultFps;
            if (width < 2 || height < 2)
                throw new ArgumentException($"Batch job '{id}' dimensions ({width}x{height}) must be positive.");

            string aspectFit = job["aspectFit"] != null
                ? CameraProjectionMath.NormalizeAspectFit(job["aspectFit"]?.GetValue<string>())
                : defaultAspectFit;

            bool jobDepth16Flag = job["depth16Bit"]?.GetValue<bool>() ?? resolvedDefaultDepth16;
            var (passes, depth16) = job["passes"] != null
                ? ParseBatchPasses(job["passes"], jobDepth16Flag)
                : (new List<string>(defaultPasses), jobDepth16Flag);

            bool exportPng = job["exportPng"]?.GetValue<bool>() ?? defaultExportPng;
            bool exportMp4 = job["exportMp4"] != null
                ? job["exportMp4"]!.GetValue<bool>()
                : (defaultExportMp4 ?? false);
            if (!exportPng && !exportMp4)
                throw new ArgumentException($"Batch job '{id}' must enable exportPng, exportMp4, or both.");
            if (exportMp4 && (width % 2 != 0 || height % 2 != 0))
                throw new ArgumentException($"Batch job '{id}' requests MP4, which requires even width and height (got {width}x{height}).");

            float depthNear = (float)(job["depthNear"]?.GetValue<double>() ?? defaultDepthNear);
            float depthFar = (float)(job["depthFar"]?.GetValue<double>() ?? defaultDepthFar);
            bool autoFitDepth = job["autoFitDepth"]?.GetValue<bool>() ?? defaultAutoFitDepth;
            if (!float.IsFinite(depthNear) || !float.IsFinite(depthFar) || depthNear < 0 || depthFar <= depthNear)
                throw new ArgumentException($"Batch job '{id}' has invalid depthNear/depthFar ({depthNear}..{depthFar}).");

            float poseTol = (float)(job["poseOcclusionTolerance"]?.GetValue<double>() ?? defaultPoseTol);
            if (!float.IsFinite(poseTol) || poseTol < 0 || poseTol > 10)
                throw new ArgumentException($"Batch job '{id}' poseOcclusionTolerance must be 0..10.");

            bool includeNativeRigs = job["includeNativeRigs"]?.GetValue<bool>() ?? defaultNativeRigs;
            bool cameraSamples = job["cameraSamples"]?.GetValue<bool>() ?? defaultCameraSamples;

            var samples = ResolveBatchJobSamples(job, fps);

            string jobOutputDir;
            if (job["outputDirectory"]?.GetValue<string>() is { Length: > 0 } customDir)
            {
                jobOutputDir = Path.IsPathFullyQualified(customDir)
                    ? RequireAbsoluteLocalDirectory(customDir, $"jobs[{id}].outputDirectory")
                    : Path.GetFullPath(customDir, outputRoot);
            }
            else
            {
                jobOutputDir = Path.Combine(outputRoot, id);
            }

            if (File.Exists(jobOutputDir))
                throw new IOException($"Batch job '{id}' outputDirectory collides with existing file '{jobOutputDir}'.");

            var expectedFiles = new List<string>();
            bool canSkip = skipCompleted && previouslyCompleted.TryGetValue(id, out var prevItem) &&
                           prevItem.CameraId == cameraId && prevItem.StateId == jobState && prevItem.Hidden.ToHashSet().SetEquals(hidden ?? new()) && prevItem.Width == width && prevItem.Height == height &&
                           prevItem.RequestedFrames == samples.Count;

            foreach (string pass in passes)
            {
                if (exportPng)
                {
                    foreach (var (frameIndex, _) in samples)
                        expectedFiles.Add(Path.GetFullPath(Path.Combine(jobOutputDir, pass, frameIndex.ToString("D6") + ".png")));
                }
                if (pass == "pose")
                {
                    foreach (var (frameIndex, _) in samples)
                        expectedFiles.Add(Path.GetFullPath(Path.Combine(jobOutputDir, "pose", frameIndex.ToString("D6") + ".json")));
                }
                if (exportMp4)
                {
                    expectedFiles.Add(Path.GetFullPath(Path.Combine(jobOutputDir, pass + ".mp4")));
                }
            }

            bool canRetryIncomplete = skipCompleted && previouslyIncomplete.Contains(id);
            foreach (string file in expectedFiles)
            {
                if (!plannedPaths.Add(file))
                    throw new IOException($"Internal path collision in batch plan: '{file}' is targeted by multiple jobs.");
                if (!overwrite && !canSkip && !canRetryIncomplete && File.Exists(file))
                    throw new IOException($"Output collision: '{file}' already exists. Refusing to overwrite without overwrite=true.");
            }

            if (exportMp4)
            {
                _ = ShotVideoEncoder.FindBinary("ffmpeg");
                _ = ShotVideoEncoder.FindBinary("ffprobe");
            }

            specs.Add(new BatchRenderItemSpec
            {
                Id = id,
                CameraId = cameraId,
                CameraName = camEntry.Name,
                StateId = jobState,
                Hidden = hidden,
                OutputDirectory = jobOutputDir,
                Width = width,
                Height = height,
                Fps = fps,
                AspectFit = aspectFit,
                Passes = passes,
                Depth16Bit = depth16,
                AutoFitDepth = autoFitDepth,
                DepthNear = depthNear,
                DepthFar = depthFar,
                PoseOcclusionTolerance = poseTol,
                IncludeNativeRigs = includeNativeRigs,
                ExportPng = exportPng,
                ExportMp4 = exportMp4,
                CameraSamples = cameraSamples,
                Samples = samples,
                ExpectedFiles = expectedFiles
            });

            if (canSkip)
            {
                state.Items.Add(previouslyCompleted[id]);
            }
            else
            {
                state.Items.Add(new BatchRenderItemResult
                {
                    Id = id,
                    CameraId = cameraId,
                    CameraName = camEntry.Name,
                    StateId = jobState,
                    Hidden = hidden?.OrderBy(h => h, StringComparer.Ordinal).ToList() ?? new(),
                    OutputDirectory = jobOutputDir,
                    State = "pending",
                    RequestedFrames = samples.Count,
                    Width = width,
                    Height = height,
                    Fps = fps,
                    AspectFit = aspectFit,
                    DepthNearMetres = depthNear,
                    DepthFarMetres = depthFar
                });
            }
        }

        return (state, specs);
    }

    static readonly JsonSerializerOptions BatchManifestJson = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    static void WriteBatchManifest(BatchRenderJobState state)
    {
        Directory.CreateDirectory(state.OutputDirectory);
        string tmp = state.ManifestPath + ".tmp";
        string json = JsonSerializer.Serialize(state.Describe(includeSamples: true), BatchManifestJson);
        File.WriteAllText(tmp, json);
        File.Move(tmp, state.ManifestPath, true);
        if (state.Contents.Count == 0) return;
        string views = Path.Combine(state.OutputDirectory, BatchViewsFile);
        File.WriteAllText(views + ".tmp", JsonSerializer.Serialize(state.Contents)); File.Move(views + ".tmp", views, true);
    }

    async Task ExecuteBatchRenderAsync(BatchRenderJobState state, List<BatchRenderItemSpec> specs, CancellationToken cancellation)
    {
        ReleasePoseViewportDrag();
        ReleaseObjectGizmoDrag();
        EndArrangeDrag();
        bool wasPlaying = _playing;
        double originalTime = _time;
        string? selectedObject = _selected?.Data.Id, selectedCamera = _selectedCamera?.Id;
        string originalActiveCamera = ActiveCameraId;
        string inspectorSection = _inspectorSection;

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        _batchRenderCancellation = linked;
        _exportBusy = true;
        _dirtyTrackingSuspended++;

        try
        {
            SetPlaying(false);
            await FinishShotPicturesAsync();
            RefreshHistoryControls();
            Directory.CreateDirectory(state.OutputDirectory);

            // Build shared deterministic segmentation legend if any job uses segmentation.
            var segObjects = new List<(Node Root, Color Color)>();
            if (specs.Any(s => s.Passes.Contains("segmentation")))
            {
                (segObjects, var legend) = SegmentationColors();
                state.SegmentationLegend = legend;
            }

            // Jobs taken over from an earlier run keep the record of what they show.
            string viewsPath = Path.Combine(state.OutputDirectory, BatchViewsFile);
            if (state.Items.Any(i => i.State == "skipped_completed") && File.Exists(viewsPath))
                try { foreach (var (key, content) in JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(File.ReadAllText(viewsPath)) ?? new()) state.Contents[key] = content; }
                catch (Exception error) when (error is IOException or JsonException) { GD.PushWarning("The record of earlier pictures cannot be read: " + error.Message); }
            WriteBatchManifest(state);

            int totalFrames = Math.Max(1, specs.Sum(s => s.Samples.Count));
            int processedFrames = 0;
            bool revisionChanged = false;

            // Comparing the whole document takes longer than rendering a small frame, so it happens once a second and around every job.
            var compared = Stopwatch.StartNew(); long historyRevision = _documentStore.Revision;
            void RequireUnchangedProject(bool now)
            {
                if (!now && _documentStore.Revision == historyRevision && compared.Elapsed.TotalSeconds < 1) return;
                if (McpContentRevision() != state.SourceContentRevision)
                {
                    revisionChanged = true;
                    throw new InvalidOperationException("The live project changed while the batch render was running.");
                }
                historyRevision = _documentStore.Revision; compared.Restart();
            }

            for (int jobIndex = 0; jobIndex < specs.Count; jobIndex++)
            {
                var spec = specs[jobIndex];
                var item = state.Items[jobIndex];
                if (item.State == "skipped_completed")
                {
                    processedFrames += spec.Samples.Count;
                    state.Progress = Math.Min(99, processedFrames * 100 / totalFrames);
                    continue;
                }

                if (linked.Token.IsCancellationRequested)
                {
                    item.State = "cancelled";
                    item.Error = "Batch render was cancelled before this job started.";
                    continue;
                }

                if (McpContentRevision() != state.SourceContentRevision)
                {
                    revisionChanged = true;
                    item.State = "aborted_revision_changed";
                    item.Error = "The live project changed while the batch render was running; remaining jobs were aborted to prevent mixing revisions.";
                    continue;
                }

                item.State = "running";
                state.Message = $"Rendering job '{spec.Id}' ({jobIndex + 1}/{specs.Count})";
                var watch = Stopwatch.StartNew();
                FrameRenderer? renderer = null;

                try
                {
                    Directory.CreateDirectory(spec.OutputDirectory);
                    float depthNear = spec.DepthNear, depthFar = spec.DepthFar;
                    if (spec.AutoFitDepth && spec.Passes.Contains("depth"))
                    {
                        double minT = spec.Samples.Min(s => s.TimeSeconds);
                        double maxT = spec.Samples.Max(s => s.TimeSeconds);
                        (depthNear, depthFar) = ComputeAutoFitDepthRange(spec.CameraId, minT, maxT, spec.StateId, spec.Hidden);
                    }
                    item.DepthNearMetres = depthNear;
                    item.DepthFarMetres = depthFar;
                    if (spec.Passes.Contains("depth"))
                    {
                        bool png16 = spec.Depth16Bit && spec.ExportPng;
                        item.DepthBitDepth = png16 ? 16 : 8;
                        item.DepthConversion = png16
                            ? FormattableString.Invariant($"16-bit unsigned grayscale PNG (65535=near {depthNear:0.###} m, 0=far/background {depthFar:0.###} m): camera_z_metres = {depthFar:0.###} - (pixel / 65535.0) * {(depthFar - depthNear):0.###}")
                            : FormattableString.Invariant($"8-bit grayscale RGB8 PNG (255=near {depthNear:0.###} m, 0=far/background {depthFar:0.###} m): camera_z_metres = {depthFar:0.###} - (pixel / 255.0) * {(depthFar - depthNear):0.###}");
                    }

                    var camEntry = _cameras.Single(c => c.Id == spec.CameraId);
                    _sceneView = new(spec.StateId, spec.CameraId, spec.Hidden); SetTime(spec.Samples[0].TimeSeconds); var still = ShotStillBounds();
                    renderer = new FrameRenderer(this, new FrameRenderPlan
                    {
                        StateId = spec.StateId, Hidden = spec.Hidden,
                        Directory = spec.OutputDirectory, Width = spec.Width, Height = spec.Height, Fps = spec.Fps, Passes = spec.Passes, Png = spec.ExportPng, Mp4 = spec.ExportMp4,
                        Depth16 = spec.Depth16Bit, DepthNear = depthNear, DepthFar = depthFar, NativeRigs = spec.IncludeNativeRigs, PoseTolerance = spec.PoseOcclusionTolerance,
                        AspectFit = spec.AspectFit, MaskObjects = segObjects
                    });

                    for (int s = 0; s < spec.Samples.Count; s++)
                    {
                        linked.Token.ThrowIfCancellationRequested();
                        RequireUnchangedProject(s == 0);
                        var (frameIndex, sampleTime) = spec.Samples[s];
                        foreach (var file in await renderer.RenderAsync(sampleTime, frameIndex, camEntry, linked.Token))
                            item.Files.Add(new BatchRenderFileRecord { Path = file.Path, Pass = file.Pass, Format = file.Format, Width = file.Width, Height = file.Height, FrameIndex = frameIndex, TimeSeconds = sampleTime, CameraId = spec.CameraId });

                        var content = ViewContent(camEntry, spec.Width, spec.Height, still); string fingerprint = Fingerprint(content); state.Contents[fingerprint] = content;
                        item.Views.Add(new(frameIndex, sampleTime, fingerprint));
                        if (spec.CameraSamples)
                            item.CameraSamples.Add(CameraProjectionMath.DescribeCameraSample(spec.CameraId, spec.CameraName, sampleTime, renderer.Setup));

                        item.CompletedFrames = s + 1;
                        processedFrames++;
                        state.Progress = Math.Min(99, processedFrames * 100 / totalFrames);
                    }

                    RequireUnchangedProject(true);
                    foreach (string pass in (await renderer.FinishAsync(linked.Token)).Keys)
                        item.Files.Add(new BatchRenderFileRecord { Path = Path.Combine(spec.OutputDirectory, pass + ".mp4"), Pass = pass, Format = "mp4", Width = spec.Width, Height = spec.Height, CameraId = spec.CameraId });

                    item.State = "completed";
                    item.ElapsedSeconds = watch.Elapsed.TotalSeconds;
                }
                catch (OperationCanceledException)
                {
                    item.State = "cancelled";
                    item.Error = "Batch render cancelled.";
                    item.ElapsedSeconds = watch.Elapsed.TotalSeconds;
                }
                catch (Exception ex)
                {
                    item.State = revisionChanged ? "aborted_revision_changed" : "failed";
                    item.Error = ex.Message;
                    item.ElapsedSeconds = watch.Elapsed.TotalSeconds;
                }
                finally
                {
                    if (renderer != null) await renderer.DisposeAsync();
                    _sceneView = null;
                    WriteBatchManifest(state);
                }
            }

            bool anyCancelled = state.Items.Any(i => i.State == "cancelled");
            bool anyAborted = state.Items.Any(i => i.State == "aborted_revision_changed");
            bool anyFailed = state.Items.Any(i => i.State == "failed");
            string finalState = anyAborted ? "failed" : anyCancelled ? "cancelled" : anyFailed ? "failed" : "completed";
            state.Progress = finalState == "completed" ? 100 : state.Progress;
            state.Message = finalState switch
            {
                "completed" => $"Batch render complete ({state.Items.Count} jobs).",
                "cancelled" => "Batch render cancelled. Completed files were preserved.",
                _ when anyAborted => "Batch render aborted because the scene revision changed mid-run.",
                _ => $"Batch render finished with {state.Items.Count(i => i.State == "failed")} failed job(s)."
            };
            state.FinishedUtc = DateTime.UtcNow;
            // Restore editor state and clear _exportBusy BEFORE publishing terminal state so the very next MCP call succeeds immediately.
            RestoreAfterBatch();
            state.State = finalState;
            WriteBatchManifest(state);
            Status(state.Message);
        }
        finally
        {
            RestoreAfterBatch();
        }
        void RestoreAfterBatch()
        {
            if (!_exportBusy) return;
            try
            {
                if (IsInsideTree())
                {
                    if (!string.IsNullOrEmpty(originalActiveCamera) && _cameras.Any(c => c.Id == originalActiveCamera))
                    {
                        var prevCam = _cameras.First(c => c.Id == originalActiveCamera);
                        if (ActiveCameraId != originalActiveCamera) SelectCamera(prevCam);
                    }
                    SetTime(originalTime);
                    RestoreInteractionSelection(selectedObject, selectedCamera);
                    ShowInspectorSection(inspectorSection);
                    SetPlaying(wasPlaying);
                }
            }
            finally
            {
                _exportBusy = false;
                _batchRenderCancellation = null;
                _dirtyTrackingSuspended--;
                RefreshHistoryControls();
            }
        }
    }

    JsonObject McpStartBatchRender(JsonObject args)
    {
        RequireMcpProjectRevision(args);
        if (IsBusy || _projectTransitionActive || _propertyEditBefore != null)
            throw new InvalidOperationException("Finish the current operation or property edit before starting a batch render.");
        var (state, specs) = PlanBatchRender(args);
        _batchRenderJob = state;
        Task task = ExecuteBatchRenderAsync(state, specs, CancellationToken.None);
        _ = ReportMcpBatchRenderFailure(task);
        return McpResult(state.Describe(includeSamples: false));
    }

    async Task ReportMcpBatchRenderFailure(Task task)
    {
        try { await task; }
        catch (Exception ex) { Status("Batch render failed: " + ex.Message); }
    }

    JsonObject McpBatchRenderStatus(JsonObject args, bool cancel)
    {
        if (_batchRenderJob == null || McpText(args, "jobId") != _batchRenderJob.JobId)
            throw new ArgumentException("Unknown batch render job. Use the jobId returned by render_batch.");
        if (cancel && _batchRenderJob.State == "running") _batchRenderCancellation?.Cancel();
        bool includeSamples = args["includeCameraSamples"]?.GetValue<bool>() ?? false;
        return McpResult(_batchRenderJob.Describe(includeSamples));
    }
}
