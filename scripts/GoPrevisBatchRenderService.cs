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
        public required string OutputDirectory { get; init; }
        public required int Width { get; init; }
        public required int Height { get; init; }
        public required int Fps { get; init; }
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

    sealed class BatchRenderItemResult
    {
        public required string Id { get; init; }
        public required string CameraId { get; init; }
        public required string CameraName { get; init; }
        public required string OutputDirectory { get; init; }
        public string State { get; set; } = "pending";
        public string? Error { get; set; }
        public int RequestedFrames { get; init; }
        public int CompletedFrames { get; set; }
        public int Width { get; init; }
        public int Height { get; init; }
        public int Fps { get; init; }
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

    List<(int FrameIndex, double TimeSeconds)> ResolveBatchJobSamples(JsonObject job, int fps)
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
                double t = frame / (double)fps;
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
            if (count < 1 || count > 72000)
                throw new ArgumentException("Job frame count must be between 1 and 72000.");
            for (int i = 0; i < count; i++)
                samples.Add((i, start + i / (double)fps));
        }
        else
        {
            // Default to frame 0 when omitted.
            samples.Add((0, 0));
        }

        if (samples.Count > 72000)
            throw new ArgumentException("Job exceeds maximum of 72000 frames.");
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
        int defaultFps = args["fps"]?.GetValue<int>() ?? _fps;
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
        if (jobsArray.Count > 256)
            throw new ArgumentException("A batch may contain at most 256 jobs.");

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
                        if (pstate is "cancelled" or "failed" or "running" or "pending" or "aborted_revision_changed")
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
                                OutputDirectory = pj["outputDirectory"]?.GetValue<string>() ?? "",
                                State = "skipped_completed",
                                RequestedFrames = pj["requestedFrames"]?.GetValue<int>() ?? files.Count,
                                CompletedFrames = pj["completedFrames"]?.GetValue<int>() ?? files.Count,
                                Width = pj["width"]?.GetValue<int>() ?? 0,
                                Height = pj["height"]?.GetValue<int>() ?? 0,
                                Fps = pj["fps"]?.GetValue<int>() ?? defaultFps,
                                AspectFit = pj["aspectFit"]?.GetValue<string>() ?? defaultAspectFit,
                                DepthNearMetres = (float)(pj["depthNearMetres"]?.GetValue<double>() ?? defaultDepthNear),
                                DepthFarMetres = (float)(pj["depthFarMetres"]?.GetValue<double>() ?? defaultDepthFar),
                                DepthBitDepth = pj["depthBitDepth"]?.GetValue<int?>(),
                                DepthConversion = pj["depthConversion"]?.GetValue<string>()
                            };
                            restored.Files.AddRange(files);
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

            string cameraId = McpText(job, "cameraId");
            var camEntry = _cameras.FirstOrDefault(c => c.Id == cameraId)
                ?? throw new ArgumentException($"Batch job '{id}' references unknown cameraId '{cameraId}'.");

            int width = job["width"]?.GetValue<int>() ?? defaultWidth;
            int height = job["height"]?.GetValue<int>() ?? defaultHeight;
            int fps = job["fps"]?.GetValue<int>() ?? defaultFps;
            if (width < 64 || height < 64 || width > 8192 || height > 8192)
                throw new ArgumentException($"Batch job '{id}' dimensions ({width}x{height}) must be within 64–8192.");
            if (fps < 1 || fps > 120)
                throw new ArgumentException($"Batch job '{id}' fps ({fps}) must be within 1–120.");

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
                           prevItem.CameraId == cameraId && prevItem.Width == width && prevItem.Height == height &&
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
            RefreshHistoryControls();
            Directory.CreateDirectory(state.OutputDirectory);

            // Build shared deterministic segmentation legend if any job uses segmentation.
            var segObjects = new List<(Node Root, Color Color)>();
            if (specs.Any(s => s.Passes.Contains("segmentation")))
            {
                var legend = new List<object>();
                int segIdx = 0;
                foreach (var entry in _entries)
                {
                    if (entry.Data.Light != null || IsNullHelperKind(entry.Data.Kind)) continue;
                    var col = ControlPassRenderer.InstanceColor(segIdx++);
                    segObjects.Add((entry.Node, col));
                    legend.Add(new
                    {
                        id = entry.Data.Id,
                        name = entry.Data.Name,
                        kind = entry.Data.Kind,
                        hex = "#" + col.ToHtml(false).ToUpperInvariant(),
                        rgb = new[] { (int)Math.Round(col.R * 255), (int)Math.Round(col.G * 255), (int)Math.Round(col.B * 255) }
                    });
                }
                state.SegmentationLegend = legend;
            }

            WriteBatchManifest(state);

            int totalFrames = Math.Max(1, specs.Sum(s => s.Samples.Count));
            int processedFrames = 0;
            bool revisionChanged = false;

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
                string scratch = Path.Combine(spec.OutputDirectory, ".batch-frames-" + Guid.NewGuid().ToString("N")[..8]);
                SubViewport? view = null;
                ControlPassRenderer? controls = null;

                try
                {
                    Directory.CreateDirectory(spec.OutputDirectory);
                    float depthNear = spec.DepthNear, depthFar = spec.DepthFar;
                    if (spec.AutoFitDepth && spec.Passes.Contains("depth"))
                    {
                        double minT = spec.Samples.Min(s => s.TimeSeconds);
                        double maxT = spec.Samples.Max(s => s.TimeSeconds);
                        (depthNear, depthFar) = ComputeAutoFitDepthRange(spec.CameraId, minT, maxT);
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

                    var passDirs = new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach (string pass in spec.Passes)
                    {
                        string dir = Path.Combine(spec.ExportPng ? spec.OutputDirectory : scratch, pass);
                        Directory.CreateDirectory(dir);
                        passDirs[pass] = dir;
                    }
                    string depthVideoDir = spec.Passes.Contains("depth") && spec.Depth16Bit && spec.ExportPng && spec.ExportMp4
                        ? Path.Combine(scratch, "depth8")
                        : passDirs.GetValueOrDefault("depth", "");
                    if (spec.Passes.Contains("depth") && spec.Depth16Bit && spec.ExportPng && spec.ExportMp4)
                        Directory.CreateDirectory(depthVideoDir);
                    string poseJsonDir = Path.Combine(spec.OutputDirectory, "pose");
                    if (spec.Passes.Contains("pose")) Directory.CreateDirectory(poseJsonDir);

                    var camEntry = _cameras.Single(c => c.Id == spec.CameraId);
                    var initialSetup = CameraProjectionMath.ResolveCameraSetup(
                        camEntry.Rig.ShotCamera, camEntry.Rig.FocalLengthMm, spec.Width, spec.Height, ProjectAspect, spec.AspectFit);

                    view = new SubViewport
                    {
                        Size = new Vector2I(initialSetup.RenderWidth, initialSetup.RenderHeight),
                        World3D = _sceneViewport.World3D,
                        RenderTargetUpdateMode = SubViewport.UpdateMode.Once,
                        PositionalShadowAtlasSize = 2048,
                        Msaa3D = Viewport.Msaa.Msaa4X
                    };
                    AddChild(view);
                    var captureCam = new Camera3D { Current = true, CullMask = 1 };
                    view.AddChild(captureCam);
                    controls = new ControlPassRenderer(_world, captureCam, depthNear, depthFar);

                    var humans = _entries.Where(e => e.Node is RiggedActor).Select(e => new PoseActorSample(e.Data.Id, e.Data.Name, (RiggedActor)e.Node)).ToArray();
                    var native = spec.IncludeNativeRigs
                        ? _entries.Where(e => e.NativeTrack != null).Select(e => new NativePoseActorSample(e.Data.Id, e.Data.Name, e.NativeTrack!.ModelRoot as Node3D ?? e.Node)).ToArray()
                        : Array.Empty<NativePoseActorSample>();

                    bool needDepthBuffer = spec.Passes.Contains("depth") || spec.Passes.Contains("pose");

                    for (int s = 0; s < spec.Samples.Count; s++)
                    {
                        linked.Token.ThrowIfCancellationRequested();
                        if (McpContentRevision() != state.SourceContentRevision)
                        {
                            revisionChanged = true;
                            throw new InvalidOperationException("The live project changed while the batch render was running.");
                        }

                        var (frameIndex, sampleTime) = spec.Samples[s];
                        SetTime(sampleTime);
                        var setup = CameraProjectionMath.ResolveCameraSetup(
                            camEntry.Rig.ShotCamera, camEntry.Rig.FocalLengthMm, spec.Width, spec.Height, ProjectAspect, spec.AspectFit);
                        CameraProjectionMath.ApplyToCaptureCamera(captureCam, setup);

                        string pngName = frameIndex.ToString("D6") + ".png";
                        string mp4SeqName = s.ToString("D6") + ".png";

                        if (spec.Passes.Contains("color"))
                        {
                            view.Msaa3D = Viewport.Msaa.Msaa4X;
                            using var raw = await CaptureShotImage(view, linked.Token);
                            using var finalImg = CameraProjectionMath.ApplyLetterboxIfNeeded(raw, setup);
                            string filePath = Path.Combine(passDirs["color"], spec.ExportPng ? pngName : mp4SeqName);
                            SaveShotPng(finalImg, filePath);
                            if (spec.ExportPng)
                                item.Files.Add(new BatchRenderFileRecord { Path = filePath, Pass = "color", Format = "png", Width = finalImg.GetWidth(), Height = finalImg.GetHeight(), FrameIndex = frameIndex, TimeSeconds = Math.Round(sampleTime, 6), CameraId = spec.CameraId });
                        }

                        if (spec.Passes.Contains("normal"))
                        {
                            view.Msaa3D = Viewport.Msaa.Msaa4X;
                            controls.BeginNormalPass();
                            Image raw;
                            try { raw = await CaptureShotImage(view, linked.Token); }
                            finally { controls.EndNormalPass(); }
                            using var finalImg = CameraProjectionMath.ApplyLetterboxIfNeeded(raw, setup);
                            string filePath = Path.Combine(passDirs["normal"], spec.ExportPng ? pngName : mp4SeqName);
                            SaveShotPng(finalImg, filePath);
                            if (spec.ExportPng)
                                item.Files.Add(new BatchRenderFileRecord { Path = filePath, Pass = "normal", Format = "png", Width = finalImg.GetWidth(), Height = finalImg.GetHeight(), FrameIndex = frameIndex, TimeSeconds = Math.Round(sampleTime, 6), CameraId = spec.CameraId });
                        }

                        if (spec.Passes.Contains("segmentation"))
                        {
                            view.Msaa3D = Viewport.Msaa.Disabled;
                            controls.BeginSegmentationPass(segObjects);
                            Image raw;
                            try { raw = await CaptureShotImage(view, linked.Token); }
                            finally { controls.EndSegmentationPass(); }
                            using var finalImg = CameraProjectionMath.ApplyLetterboxIfNeeded(raw, setup);
                            string filePath = Path.Combine(passDirs["segmentation"], spec.ExportPng ? pngName : mp4SeqName);
                            SaveShotPng(finalImg, filePath);
                            if (spec.ExportPng)
                                item.Files.Add(new BatchRenderFileRecord { Path = filePath, Pass = "segmentation", Format = "png", Width = finalImg.GetWidth(), Height = finalImg.GetHeight(), FrameIndex = frameIndex, TimeSeconds = Math.Round(sampleTime, 6), CameraId = spec.CameraId });
                        }

                        if (needDepthBuffer)
                        {
                            view.Msaa3D = Viewport.Msaa.Disabled;
                            Image? depth8 = null;
                            try
                            {
                                if (spec.Passes.Contains("depth") && spec.Depth16Bit && spec.ExportPng)
                                {
                                    controls.BeginDepth16Pass();
                                    Image encoded;
                                    try { encoded = await CaptureShotImage(view, linked.Token); }
                                    finally { controls.EndDepthPass(); }
                                    using (encoded)
                                    {
                                        ControlPassRenderer.UnpackDepth16(encoded, out var pixels16, out depth8);
                                        var framed16 = CameraProjectionMath.ApplyLetterbox16IfNeeded(pixels16, setup);
                                        string filePath = Path.Combine(passDirs["depth"], pngName);
                                        Png16BitWriter.WriteGrayscale16(filePath, setup.OutputWidth, setup.OutputHeight, framed16);
                                        item.Files.Add(new BatchRenderFileRecord { Path = filePath, Pass = "depth", Format = "png16", Width = setup.OutputWidth, Height = setup.OutputHeight, FrameIndex = frameIndex, TimeSeconds = Math.Round(sampleTime, 6), CameraId = spec.CameraId });
                                        if (spec.ExportMp4)
                                        {
                                            using var framed8 = CameraProjectionMath.ApplyLetterboxIfNeeded((Image)depth8.Duplicate(), setup);
                                            SaveShotPng(framed8, Path.Combine(depthVideoDir, mp4SeqName));
                                        }
                                    }
                                }
                                else
                                {
                                    controls.BeginDepthPass();
                                    try { depth8 = await CaptureShotImage(view, linked.Token); }
                                    finally { controls.EndDepthPass(); }
                                    if (spec.Passes.Contains("depth"))
                                    {
                                        using var framed8 = CameraProjectionMath.ApplyLetterboxIfNeeded((Image)depth8.Duplicate(), setup);
                                        string filePath = Path.Combine(passDirs["depth"], spec.ExportPng ? pngName : mp4SeqName);
                                        SaveShotPng(framed8, filePath);
                                        if (spec.ExportPng)
                                            item.Files.Add(new BatchRenderFileRecord { Path = filePath, Pass = "depth", Format = "png", Width = framed8.GetWidth(), Height = framed8.GetHeight(), FrameIndex = frameIndex, TimeSeconds = Math.Round(sampleTime, 6), CameraId = spec.CameraId });
                                    }
                                }

                                if (spec.Passes.Contains("pose"))
                                {
                                    var pose = controls.RenderPose(humans, depth8, sampleTime, native, spec.PoseOcclusionTolerance);
                                    using var framedPose = CameraProjectionMath.ApplyLetterboxIfNeeded(pose.Image, setup);
                                    string posePngPath = Path.Combine(passDirs["pose"], spec.ExportPng ? pngName : mp4SeqName);
                                    SaveShotPng(framedPose, posePngPath);
                                    string poseJsonPath = Path.Combine(poseJsonDir, frameIndex.ToString("D6") + ".json");
                                    File.WriteAllText(poseJsonPath, JsonSerializer.Serialize(pose.Annotation, _json));
                                    if (spec.ExportPng)
                                        item.Files.Add(new BatchRenderFileRecord { Path = posePngPath, Pass = "pose", Format = "png", Width = framedPose.GetWidth(), Height = framedPose.GetHeight(), FrameIndex = frameIndex, TimeSeconds = Math.Round(sampleTime, 6), CameraId = spec.CameraId });
                                    item.Files.Add(new BatchRenderFileRecord { Path = poseJsonPath, Pass = "pose", Format = "json", Width = setup.OutputWidth, Height = setup.OutputHeight, FrameIndex = frameIndex, TimeSeconds = Math.Round(sampleTime, 6), CameraId = spec.CameraId });
                                }
                            }
                            finally { depth8?.Dispose(); }
                        }

                        if (spec.CameraSamples)
                            item.CameraSamples.Add(CameraProjectionMath.DescribeCameraSample(spec.CameraId, spec.CameraName, sampleTime, setup));

                        item.CompletedFrames = s + 1;
                        processedFrames++;
                        state.Progress = Math.Min(99, processedFrames * 100 / totalFrames);
                    }

                    controls.Dispose();
                    controls = null;
                    view.QueueFree();
                    view = null;

                    if (spec.ExportMp4)
                    {
                        // If ExportPng was true and frame indices aren't 0..N-1 contiguous, stage contiguous symlinks/copies for ffmpeg.
                        bool contiguous = spec.Samples.Select((s, i) => s.FrameIndex == i).All(x => x);
                        foreach (string pass in spec.Passes)
                        {
                            linked.Token.ThrowIfCancellationRequested();
                            string mp4Path = Path.Combine(spec.OutputDirectory, pass + ".mp4");
                            string srcDir;
                            if (pass == "depth" && spec.Depth16Bit && spec.ExportPng) srcDir = depthVideoDir;
                            else if (!spec.ExportPng || contiguous) srcDir = passDirs[pass];
                            else
                            {
                                srcDir = Path.Combine(scratch, "seq-" + pass);
                                Directory.CreateDirectory(srcDir);
                                for (int s = 0; s < spec.Samples.Count; s++)
                                    File.Copy(Path.Combine(passDirs[pass], spec.Samples[s].FrameIndex.ToString("D6") + ".png"), Path.Combine(srcDir, s.ToString("D6") + ".png"), true);
                            }
                            await ShotVideoEncoder.EncodeAsync(srcDir, mp4Path, spec.Fps, spec.Width, spec.Height, _ => { }, linked.Token);
                            item.Files.Add(new BatchRenderFileRecord { Path = mp4Path, Pass = pass, Format = "mp4", Width = spec.Width, Height = spec.Height, CameraId = spec.CameraId });
                        }
                    }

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
                    controls?.Dispose();
                    view?.QueueFree();
                    if (Directory.Exists(scratch))
                    {
                        try { Directory.Delete(scratch, true); }
                        catch (IOException e) { GD.PushWarning("Could not remove batch render scratch: " + e.Message); }
                    }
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
