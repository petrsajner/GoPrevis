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

public partial class GoPrevisApp
{
    /// <summary>
    /// Without GOPREVIS_TEST_PROJECT: proves that scene, plan, edit-batch and animation sizes
    /// far beyond the former fixed counts are accepted. With it: opens that project and prints
    /// SCALE_BENCH timings for open, edit, history, MCP calls, save, frames and memory.
    /// </summary>
    async Task RunSceneScaleChecksAndQuit()
    {
        try
        {
            for (int i = 0; i < 5; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            string? project = System.Environment.GetEnvironmentVariable("GOPREVIS_TEST_PROJECT");
            if (string.IsNullOrWhiteSpace(project)) await RunSceneSizeChecks();
            else await RunSceneScaleBench(project);
            GetTree().Quit(0);
        }
        catch (Exception ex) { GD.PushError("SCENE_SCALE_FAILED " + ex); GetTree().Quit(1); }
    }

    static JsonArray ScaleXyz(float x, float y, float z) => new() { x, y, z };

    async Task RunSceneSizeChecks()
    {
        int checks = 0;
        void Check(bool condition, string label) { Require(condition, "Scene size: " + label); checks++; }
        string folder = Path.GetFullPath(ProjectSettings.GlobalizePath("res://output/limit-test/checks/run-" + Guid.NewGuid().ToString("N")[..10]));
        Directory.CreateDirectory(folder);
        JsonObject Edit(JsonArray operations) =>
            McpEdit(new JsonObject { ["expectedRevision"] = McpDocumentRevision(), ["operations"] = operations }, CancellationToken.None);

        // A document far beyond the former 500 object / 100 camera counts restores, saves and reopens.
        NewSceneCore();
        var large = new ProjectData();
        for (int i = 0; i < 1200; i++)
            large.Objects.Add(new ObjectData { Id = "box-" + i, Kind = "box", Name = "Box " + i, Position = new float[] { i % 40 * 3 - 60, 0, i / 40 * 3 - 45 } });
        for (int i = 0; i < 130; i++)
            large.Cameras.Add(new CameraTrackData { Id = "cam-" + i, Name = "Camera " + i, Position = new float[] { i - 65, 3, 60 } });
        large.ActiveCameraId = "cam-7";
        var openTimer = Stopwatch.StartNew();
        Restore(large, "");
        GD.Print($"SCENE_SIZE restore_1200_boxes_130_cameras_ms={openTimer.ElapsedMilliseconds}");
        Check(_entries.Count == 1200 && _cameras.Count == 130 && ActiveCameraId == "cam-7", "1,200 objects and 130 cameras restore");
        string projectFile = Path.Combine(folder, "large.goprevis");
        openTimer.Restart();
        SaveTo(projectFile);
        GD.Print($"SCENE_SIZE save_ms={openTimer.ElapsedMilliseconds}");
        NewSceneCore();
        openTimer.Restart();
        LoadProjectFromPath(projectFile);
        GD.Print($"SCENE_SIZE reopen_ms={openTimer.ElapsedMilliseconds}");
        Check(_entries.Count == 1200 && _cameras.Count == 130 && string.Equals(Path.GetFullPath(_projectPath), projectFile, StringComparison.OrdinalIgnoreCase),
            "the 1,200 object project saves and reopens");
        var moved = _entries[777];
        var origin = Vector(moved.Data.Position);
        Select(moved); PushUndo(); moved.Data.Position = Array3(origin + Vector3.Up * 2); SetTime(_time);
        openTimer.Restart();
        Undo();
        GD.Print($"SCENE_SIZE undo_ms={openTimer.ElapsedMilliseconds}");
        Check(_entries.Count == 1200 && Vector(_entries.Single(e => e.Data.Id == "box-777").Data.Position).IsEqualApprox(origin), "Undo restores an edit in the large scene");
        Redo();
        Check(_entries.Count == 1200 && Vector(_entries.Single(e => e.Data.Id == "box-777").Data.Position).IsEqualApprox(origin + Vector3.Up * 2), "Redo reapplies it");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        // One apply_edits batch beyond the former 128 operations, on a scene beyond the former 500 objects.
        var adds = new JsonArray();
        for (int i = 0; i < 600; i++)
            adds.Add(new JsonObject { ["op"] = "add_object", ["id"] = "mcp-box-" + i, ["assetId"] = "box", ["position"] = ScaleXyz(i % 30 * 2 - 30, 6, i / 30 * 2 - 20) });
        var batchTimer = Stopwatch.StartNew();
        Edit(adds);
        GD.Print($"SCENE_SIZE batch_600_ops_ms={batchTimer.ElapsedMilliseconds}");
        Check(_entries.Count == 1800 && _entries.Any(e => e.Data.Id == "mcp-box-599"), "one apply_edits batch of 600 operations grows the scene to 1,800 objects");

        // Long paths, a dense mesh, a detailed outline and a long name in one batch.
        JsonArray Points(int count, Func<int, Vector3> at)
        {
            var points = new JsonArray();
            for (int i = 0; i < count; i++) { var p = at(i); points.Add(new JsonObject { ["time"] = i * .02, ["position"] = ScaleXyz(p.X, p.Y, p.Z) }); }
            return points;
        }
        const int side = 71;
        var vertices = new JsonArray();
        var triangles = new JsonArray();
        for (int z = 0; z < side; z++) for (int x = 0; x < side; x++) vertices.Add(ScaleXyz(x * .1f, 0, z * .1f));
        for (int z = 0; z < side - 1; z++)
            for (int x = 0; x < side - 1; x++)
            {
                int a = z * side + x, b = a + 1, c = a + side, d = c + 1;
                foreach (int index in new[] { a, c, b, b, c, d }) triangles.Add(index);
            }
        var outline = new JsonArray();
        for (int i = 0; i < 200; i++) outline.Add(new JsonArray { MathF.Cos(i * MathF.Tau / 200) * 2, MathF.Sin(i * MathF.Tau / 200) * 2 });
        string longName = new string('n', 200);
        Edit(new JsonArray
        {
            new JsonObject { ["op"] = "set_path", ["id"] = "mcp-box-0", ["points"] = Points(300, i => new Vector3(i * .1f, 0, MathF.Sin(i * .1f))), ["timing"] = "Authored" },
            new JsonObject { ["op"] = "add_camera", ["id"] = "mcp-cam", ["name"] = "Long travel", ["position"] = ScaleXyz(0, 2, 10) },
            new JsonObject { ["op"] = "camera_path", ["id"] = "mcp-cam", ["points"] = Points(300, i => new Vector3(i * .1f, 2, 10)), ["aimPoints"] = Points(300, i => new Vector3(i * .1f, 1, 0)), ["timing"] = "Authored" },
            new JsonObject { ["op"] = "create_mesh", ["id"] = "mcp-mesh", ["geometry"] = new JsonObject { ["vertices"] = vertices, ["triangles"] = triangles } },
            new JsonObject { ["op"] = "extrude_profile", ["id"] = "mcp-profile", ["profile"] = new JsonObject { ["outline"] = outline, ["depth"] = .2 } },
            new JsonObject { ["op"] = "add_object", ["id"] = "mcp-named", ["assetId"] = "box", ["name"] = longName }
        });
        var travel = _cameras.Single(c => c.Id == "mcp-cam").Movement;
        Check(_entries.Single(e => e.Data.Id == "mcp-box-0").Data.Path.Points.Count == 300, "an object path keeps 300 points");
        Check(travel.Mode == "Path" && travel.Path.Points.Count == 300 && travel.AimPathEnabled && travel.AimPath.Points.Count == 300, "a camera path and its aim path keep 300 points each");
        var travelCamera = _cameras.Single(c => c.Id == "mcp-cam");
        double travelTime = travel.Start + travel.Duration * .5;
        var travelAim = (CameraAimCenter(travelCamera, travelTime) - CameraBasePosition(travelCamera, travelTime)).Normalized();
        Check((CameraBaseRotation(travelCamera, travelTime) * Vector3.Forward).Dot(travelAim) > .9999f, "a camera path looks at its aim path");
        Check(_entries.Any(e => e.Data.Id == "mcp-mesh" && e.Data.Kind == "imported") && vertices.Count == 5041 && triangles.Count == 29400, "a mesh of 5,041 vertices and 9,800 triangles is built");
        Check(_entries.Any(e => e.Data.Id == "mcp-profile" && e.Data.Kind == "imported"), "a 200 point outline is extruded");
        Check(_entries.Single(e => e.Data.Id == "mcp-named").Data.Name == longName, "a 200 character object name is kept");

        // import_glb into a scene that already holds far more than 500 objects.
        var glbRoot = new Node3D { Name = "Extra" };
        try
        {
            var part = new MeshInstance3D { Name = "Part", Mesh = new BoxMesh { Size = new Vector3(1, 2, 1) } };
            glbRoot.AddChild(part); part.Owner = glbRoot;
            WriteGlb(glbRoot, Path.Combine(folder, "extra.glb"));
        }
        finally { glbRoot.Free(); }
        Edit(new JsonArray { new JsonObject { ["op"] = "import_glb", ["id"] = "mcp-glb", ["file"] = "extra.glb", ["name"] = "Imported into a large scene", ["position"] = ScaleXyz(70, 0, 0) } });
        Check(_entries.Count == 1804 && _entries.Any(e => e.Data.Id == "mcp-glb" && e.Data.Kind == "imported"), "import_glb adds a model to a scene of 1,803 objects");

        // An AI Director plan beyond the former 500 changes / 100 cameras / 500 removals / 1,000 keys.
        var plan = new AiScenePlan { Summary = new string('s', 5000) };
        for (int i = 0; i < 700; i++) plan.Objects.Add(new AiObject { Id = "box-" + i, Position = new[] { i * .5f - 175, 1f, -80f } });
        for (int i = 0; i < 560; i++) plan.RemoveIds.Add("mcp-box-" + i);
        for (int i = 0; i < 110; i++) plan.Cameras.Add(new AiCamera { Id = "plan-cam-" + i, Position = new[] { i - 55f, 4f, 70f } });
        string longPath = "Custom." + new string('p', 150);
        for (int i = 0; i < 1100; i++)
        {
            plan.Objects[0].Keys.Add(new AiKey { Channel = "Position", Time = i * .007, Value = new[] { i * .01f, 1f, -80f } });
            plan.Cameras[0].Keys.Add(new AiKey { Channel = "Position", Time = i * .007, Value = new[] { i * .01f, 4f, 70f } });
        }
        for (int i = 0; i < 600; i++) plan.Objects[1].PropertyKeys.Add(new AiPropertyKey { Path = longPath, Time = i * .01, Value = i });
        var planTimer = Stopwatch.StartNew();
        var compiled = CompileAiPlan(plan, false);
        GD.Print($"SCENE_SIZE plan_compile_ms={planTimer.ElapsedMilliseconds}");
        Check(compiled.Objects.Count == 1804 - 560 && compiled.Cameras.Count == 131 + 110, "a plan of 700 object changes, 110 cameras and 560 removals compiles");
        Check(compiled.Objects.Single(o => o.Id == "box-0").TransformAnimation.Position.Count == 1100 &&
            compiled.Cameras.Single(c => c.Id == "plan-cam-0").TransformAnimation.Position.Count == 1100 &&
            compiled.Objects.Single(o => o.Id == "box-1").PropertyAnimation.Channels[longPath].Keys.Count == 600,
            "1,100 transform keys per item and 600 keys on a 157 character property path are kept");

        // A single legacy camera with more than 10,000 keys.
        var legacy = new ProjectData { Duration = 600 };
        legacy.Objects.Add(new ObjectData { Id = "legacy-box", Kind = "box" });
        for (int i = 0; i < 10500; i++) legacy.CameraKeys.Add(new CameraData { Time = i / 24.0, Position = new float[] { i * .01f, 2, 8 } });
        var stageTimer = Stopwatch.StartNew();
        Restore(legacy, "");
        GD.Print($"SCENE_SIZE restore_10500_camera_keys_ms={stageTimer.ElapsedMilliseconds}");
        Check(_cameras.Count == 1 && _shot.Keys.Count == 10500, "a camera track of 10,500 keys restores");

        // Camera travel beyond the former 256 point count.
        var movement = new CameraMovementData { Mode = "Path", Duration = 6 };
        for (int i = 0; i < 300; i++) { movement.Path.Points.Add(new float[] { i * .1f, 2, 0 }); movement.Path.PointTimes.Add(i * .02); }
        Check(movement.ValidatedCopy().Path.Points.Count == 300, "CameraMovementData accepts a 300 point path");

        // A saved animation beyond the former 120 character name, 4,096 channels, 100,000 keys, 256 path points, 1,000 clips and 16 MiB file.
        string library = Path.Combine(folder, "animations");
        var preset = new SavedAnimationPreset { Name = new string('a', 150), Duration = 8, Object = new ObjectData { Kind = "box" } };
        for (int channel = 0; channel < 4200; channel++)
        {
            var curve = preset.Object.PropertyAnimation.Channels["Custom.Channel" + channel] = new();
            for (int key = 0; key < 25; key++) PropertyCurveRuntime.Upsert(curve, key * .3, key);
        }
        for (int i = 0; i < 300; i++) { preset.Object.Path.Points.Add(new float[] { i * .1f, 0, 0 }); preset.Object.Path.PointTimes.Add(i * .02); }
        for (int i = 0; i < 1100; i++) preset.Object.MotionClips.Add(new MotionClipData { Name = "Clip " + i, Start = i * .005, Duration = 1 });
        stageTimer.Restart();
        SavedAnimationLibrary.Save(preset, library);
        GD.Print($"SCENE_SIZE saved_animation_save_ms={stageTimer.ElapsedMilliseconds}");
        stageTimer.Restart();
        var stored = SavedAnimationLibrary.Find(preset.Id, library);
        GD.Print($"SCENE_SIZE saved_animation_load_ms={stageTimer.ElapsedMilliseconds}");
        long presetBytes = new FileInfo(Path.Combine(library, preset.Id + ".json")).Length;
        Check(stored != null && stored.Name.Length == 150 && stored.Object!.PropertyAnimation.Channels.Count == 4200 &&
            stored.Object.PropertyAnimation.Channels.Values.Sum(c => c.Keys.Count) == 105000 && stored.Object.Path.Points.Count == 300 &&
            stored.Object.MotionClips.Count == 1100 && presetBytes > 16 * 1024 * 1024,
            "a saved animation of 4,200 channels, 105,000 keys, 300 path points and 1,100 clips (" + presetBytes / (1024 * 1024) + " MiB) saves and loads");
        SavedAnimationLibrary.Delete(preset.Id, library);

        NewSceneCore();
        GD.Print("SCENE_SIZE_OK checks=" + checks);
    }

    async Task RunSceneScaleBench(string project)
    {
        static void Out(string key, object value) => GD.Print(FormattableString.Invariant($"SCALE_BENCH {key}={value}"));
        static string Ms(double value) => value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        static long Mb(long bytes) => bytes / (1024 * 1024);
        static double Time(Action action, int repeats = 1)
        {
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < repeats; i++) action();
            return Stopwatch.GetElapsedTime(start).TotalMilliseconds / repeats;
        }
        void Memory(string stage)
        {
            using var process = Process.GetCurrentProcess();
            Out("memory_" + stage, $"working_mb:{Mb(process.WorkingSet64)} private_mb:{Mb(process.PrivateMemorySize64)} peak_working_mb:{Mb(process.PeakWorkingSet64)} peak_private_mb:{Mb(process.PeakPagedMemorySize64)} managed_mb:{Mb(GC.GetTotalMemory(false))} godot_static_mb:{Mb((long)OS.GetStaticMemoryUsage())} video_mb:{Mb((long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.VideoMemUsed))} texture_mb:{Mb((long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TextureMemUsed))} buffer_mb:{Mb((long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.BufferMemUsed))}");
        }
        async Task Frames(string view, double seconds)
        {
            for (int i = 0; i < 10; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var samples = new List<double>();
            long start = Stopwatch.GetTimestamp(), last = start;
            while (samples.Count < 60 || Stopwatch.GetElapsedTime(start).TotalSeconds < seconds)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                long now = Stopwatch.GetTimestamp();
                samples.Add((now - last) * 1000.0 / Stopwatch.Frequency);
                last = now;
                if (Stopwatch.GetElapsedTime(start).TotalSeconds > 90) break;
            }
            var scene = _sceneViewport.GetViewportRid();
            long Info(RenderingServer.ViewportRenderInfoType pass, RenderingServer.ViewportRenderInfo what) => RenderingServer.ViewportGetRenderInfo(scene, pass, what);
            string render = $"draws:{Info(RenderingServer.ViewportRenderInfoType.Visible, RenderingServer.ViewportRenderInfo.DrawCallsInFrame)} objects:{Info(RenderingServer.ViewportRenderInfoType.Visible, RenderingServer.ViewportRenderInfo.ObjectsInFrame)} primitives:{Info(RenderingServer.ViewportRenderInfoType.Visible, RenderingServer.ViewportRenderInfo.PrimitivesInFrame)} shadow_draws:{Info(RenderingServer.ViewportRenderInfoType.Shadow, RenderingServer.ViewportRenderInfo.DrawCallsInFrame)} total_draws:{RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame)} total_primitives:{RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalPrimitivesInFrame)}";
            string times = $"viewport_cpu_ms:{Ms(RenderingServer.ViewportGetMeasuredRenderTimeCpu(scene))} viewport_gpu_ms:{Ms(RenderingServer.ViewportGetMeasuredRenderTimeGpu(scene))} setup_cpu_ms:{Ms(RenderingServer.GetFrameSetupTimeCpu())} process_ms:{Ms(Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000)}";
            samples.Sort();
            double P(double q) => samples[Math.Min(samples.Count - 1, (int)(q * samples.Count))];
            Out("frames_" + view, $"count:{samples.Count} median_ms:{Ms(P(.5))} p95_ms:{Ms(P(.95))} p99_ms:{Ms(P(.99))} max_ms:{Ms(samples[^1])} mean_ms:{Ms(samples.Average())} {render} {times}");
        }
        bool Flag(string name, bool fallback) => System.Environment.GetEnvironmentVariable(name) is { Length: > 0 } text ? text != "0" : fallback;

        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        Engine.MaxFps = 0;
        RenderingServer.ViewportSetMeasureRenderTime(_sceneViewport.GetViewportRid(), true);
        bool rendering = DisplayServer.GetName() != "headless";
        Out("display", $"{DisplayServer.GetName()} window:{GetWindow().Size.X}x{GetWindow().Size.Y} scene_viewport:{_sceneViewport.Size.X}x{_sceneViewport.Size.Y} preview_viewport:{_previewViewport.Size.X}x{_previewViewport.Size.Y}");
        Out("project_json_mb", Ms(new FileInfo(project).Length / 1048576.0));
        Memory("before_open");

        var timer = Stopwatch.StartNew();
        LoadProjectFromPath(project);
        double open = timer.Elapsed.TotalMilliseconds;
        timer.Restart();
        for (int i = 0; i < 3; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Out("open_ms", Ms(open));
        Out("first_frames_ms", Ms(timer.Elapsed.TotalMilliseconds));
        Out("objects", _entries.Count);
        Out("cameras", _cameras.Count);
        Out("models", $"imported:{_entries.Count(e => !string.IsNullOrEmpty(e.Data.ModelPath))} distinct_files:{_entries.Where(e => !string.IsNullOrEmpty(e.Data.ModelPath)).Select(e => e.Data.ModelPath!).Distinct(StringComparer.OrdinalIgnoreCase).Count()} visible:{_entries.Count(e => e.Node.Visible)}");
        Out("nodes", $"total:{Performance.GetMonitor(Performance.Monitor.ObjectNodeCount)} meshes:{Descendants(_world).OfType<MeshInstance3D>().Count()}");
        Memory("after_open");

        // World extent of everything that is shown: also the camera for the "all objects in view" frames.
        Aabb? extent = null;
        double boundsMs = Time(() =>
        {
            foreach (var entry in _entries.Where(e => e.Node.Visible && !IsSceneLightKind(e.Data.Kind)))
            {
                var box = PlacementWorldBounds(entry);
                if (!box.Position.IsFinite() || !box.Size.IsFinite()) continue;
                extent = extent is { } current ? current.Merge(box) : box;
            }
        });
        Out("world_bounds_ms", Ms(boundsMs));
        if (extent is { } world) Out("world_bounds", $"min:{world.Position.X:0},{world.Position.Y:0},{world.Position.Z:0} max:{world.End.X:0},{world.End.Y:0},{world.End.Z:0}");

        if (rendering)
        {
            await Frames("editor_default", 4);
            if (!_pilot) TogglePilot();
            await Frames("shot_camera", 4);
            if (_pilot) TogglePilot();
            if (extent is { } everything)
            {
                float far = _editorCamera.Far, radius = everything.Size.Length() * .5f;
                float distance = radius / MathF.Sin(Mathf.DegToRad(_editorCamera.Fov * .5f));
                var center = everything.GetCenter();
                _editorCamera.Far = distance + radius * 1.2f;
                _editorCamera.GlobalTransform = new Transform3D(Basis.Identity, center + new Vector3(0, distance * .6f, distance * .8f)).LookingAt(center, Vector3.Up);
                await Frames("all_in_view", 4);
                _editorCamera.Far = far;
                UpdateOrbit();
            }
            Memory("after_frames");
        }

        // What the editor runs on its own: once a second, on each history step, on each playhead move.
        Out("content_hash_ms", Ms(Time(() => ProjectContentHash(), 5)));
        ProjectData? copy = null;
        Out("snapshot_ms", Ms(Time(() => copy = Snapshot(), 5)));
        Out("snapshot_json_mb", Ms(JsonSerializer.SerializeToUtf8Bytes(copy).Length / 1048576.0));
        Out("refresh_outliner_ms", Ms(Time(RefreshObjects, 5)));
        Out("refresh_history_controls_ms", Ms(Time(RefreshHistoryControls, 20)));
        Out("update_preview_ms", Ms(Time(UpdatePreview, 20)));
        double held = _time;
        Out("set_time_same_ms", Ms(Time(() => SetTime(held), 10)));
        int step = 0;
        Out("set_time_scrub_ms", Ms(Time(() => SetTime(++step % 48 / (double)_fps), 48)));
        SetTime(held);
        var models = _entries.Where(e => !string.IsNullOrEmpty(e.Data.ModelPath)).ToArray();
        var moving = models.Length > 0 ? models[0] : _entries[0];
        var other = models.Length > 1 ? models[^1] : _entries[^1];
        int pick = 0;
        Out("select_ms", Ms(Time(() => Select(++pick % 2 == 0 ? moving : other), 10)));

        // Where a playhead move and a selection spend their time.
        void Part(string group, string name, Action action) => Out(group + "_part_" + name, Ms(Time(action, 5)));
        Part("set_time", "property_state", () => { using var state = EvaluatePropertyState(_time, true); });
        Part("set_time", "entry_paths", () => { foreach (var entry in _entries) ApplyEntryPath(entry); });
        Part("set_time", "parents", UpdateObjectParents);
        Part("set_time", "links", UpdateObjectLinks);
        Part("set_time", "cameras", () => { foreach (var camera in _cameras) EvaluateCamera(camera, _time); });
        Part("set_time", "transform_fields", UpdateTransformFields);
        Part("set_time", "selection_box", UpdateSelection);
        Part("set_time", "preview", UpdatePreview);
        Part("set_time", "draw_paths", DrawPaths);
        Part("set_time", "pose_inspector", UpdatePoseInspector);
        Part("set_time", "object_labels", RefreshAllObjectLabels);
        Part("set_time", "light_inspector", RefreshLightInspector);
        Part("set_time", "appearance_inspector", UpdateObjectAppearanceInspector);
        Part("set_time", "tracking_inspector", RefreshCameraTrackingInspector);
        Part("set_time", "movement_inspector", RefreshCameraMovementInspector);
        Part("set_time", "background_controls", RefreshCameraBackgroundControls);
        Part("set_time", "animated_properties", () => RefreshAnimatedProperties());
        Part("animated", "workspace", RefreshAnimationWorkspace);
        Part("animated", "workspace_rebuild", () => { _animationStructureHash = 0; RefreshAnimationWorkspace(); });
        Part("animated", "property_inspector", () => RefreshAnimatedPropertyInspector());
        Part("animated", "key_buttons", RefreshAnimatedParameterKeyButtons);
        int bindingCount = 0;
        Part("animated", "all_bindings", () => bindingCount = AnimationBindings().Count);
        Out("animation_bindings", bindingCount);
        Part("select", "outliner_sync", () => SyncOutlinerSelection());
        Part("select", "pose_editor_sync", SyncPoseEditorSelection);
        Part("select", "inspector_section", () => ShowInspectorSection("Object"));
        Part("select", "sequence_inspector", RefreshSequenceInspector);
        Part("select", "placement_inspector", UpdatePlacementInspector);
        Part("select", "parenting_inspector", UpdateParentingInspector);
        Part("history", "interaction_selection", () => RestoreInteractionSelection(moving.Data.Id, null));
        Part("history", "camera_choices", RefreshCameraChoices);
        Part("history", "timeline_size", RefreshTimelineSize);
        Part("frame", "compact_chrome", UpdateCompactChrome);

        // A simple edit and its history.
        string id = moving.Data.Id;
        var instance = moving.Node.GetInstanceId();
        var before = Vector(moving.Data.Position);
        Out("edit_ms", Ms(Time(() => { Select(moving); PushUndo(); moving.Data.Position = Array3(before + Vector3.Up); SetTime(_time); })));
        Out("undo_ms", Ms(Time(Undo)));
        if (!Vector(_entries.Single(e => e.Data.Id == id).Data.Position).IsEqualApprox(before)) throw new InvalidOperationException("Undo did not restore the transform.");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Out("redo_ms", Ms(Time(Redo)));
        if (!Vector(_entries.Single(e => e.Data.Id == id).Data.Position).IsEqualApprox(before + Vector3.Up)) throw new InvalidOperationException("Redo did not restore the transform.");
        Out("history_kept_models", _entries.Single(e => e.Data.Id == id).Node.GetInstanceId() == instance);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        // The same calls an MCP client makes.
        Out("mcp_revision_ms", Ms(Time(() => McpDocumentRevision(), 5)));
        int listed = 0, total = 0, pages = 0;
        double paging = Time(() =>
        {
            do
            {
                var page = JsonNode.Parse(McpScene(new JsonObject { ["offset"] = listed, ["limit"] = 200 })["content"]![0]!["text"]!.GetValue<string>())!;
                total = page["totalObjects"]!.GetValue<int>();
                listed += page["objects"]!.AsArray().Count;
                pages++;
            } while (listed < total && pages < 100000);
        });
        Out("mcp_get_scene_all_pages_ms", Ms(paging) + $" pages:{pages} listed:{listed} total:{total}");
        if (listed != _entries.Count) throw new InvalidOperationException("get_scene paging did not reach every object.");
        string target = _entries.Single(e => e.Data.Id == id).Data.Id;
        JsonObject Edit(params JsonObject[] operations) =>
            McpEdit(new JsonObject { ["expectedRevision"] = McpDocumentRevision(), ["operations"] = new JsonArray(operations) }, CancellationToken.None);
        Out("mcp_set_property_ms", Ms(Time(() => Edit(new JsonObject { ["op"] = "set_property", ["id"] = target, ["path"] = "Transform.Rotation.Y", ["value"] = 15.0 }))));
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (Flag("GOPREVIS_SCALE_STRUCTURAL", true))
        {
            Out("mcp_add_object_ms", Ms(Time(() => Edit(new JsonObject { ["op"] = "add_object", ["id"] = "scale-bench-box", ["assetId"] = "box", ["position"] = ScaleXyz(0, 2, 0) }))));
            if (!_entries.Any(e => e.Data.Id == "scale-bench-box")) throw new InvalidOperationException("apply_edits did not add the object.");
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Out("mcp_add_object_undo_ms", Ms(Time(Undo)));
            if (_entries.Any(e => e.Data.Id == "scale-bench-box")) throw new InvalidOperationException("Undo did not remove the added object.");
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        Memory("after_edits");
        // Godot resources still referenced by managed wrappers are released only by a .NET collection.
        async Task Collect()
        {
            for (int i = 0; i < 5; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            for (int i = 0; i < 5; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        await Collect();
        Memory("after_edits_collected");

        string? save = System.Environment.GetEnvironmentVariable("GOPREVIS_SCALE_SAVE");
        if (!string.IsNullOrWhiteSpace(save))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(save))!);
            Out("save_first_ms", Ms(Time(() => SaveTo(save))));
            string assets = Path.Combine(Path.GetDirectoryName(_projectPath)!, Path.GetFileNameWithoutExtension(_projectPath) + ".assets");
            var files = Directory.Exists(assets) ? new DirectoryInfo(assets).GetFiles() : Array.Empty<FileInfo>();
            Out("saved", $"json_mb:{Ms(new FileInfo(_projectPath).Length / 1048576.0)} asset_files:{files.Length} assets_mb:{Mb(files.Sum(f => f.Length))}");
            Out("save_second_ms", Ms(Time(() => SaveTo(_projectPath))));
            if (Flag("GOPREVIS_SCALE_REOPEN", false))
            {
                string saved = _projectPath;
                Out("reopen_saved_ms", Ms(Time(() => LoadProjectFromPath(saved))));
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                Out("save_after_reopen_ms", Ms(Time(() => SaveTo(saved))));
            }
        }
        Memory("end");
        await Collect();
        Memory("end_collected");
        Out("undo_steps", _undo.Count);
        GD.Print("SCALE_BENCH_OK objects=" + _entries.Count);
    }
}
