using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using GoPrevis;

namespace GoPrevis.Tests;

internal static class Program
{
    static int _passed;
    static readonly List<string> Failures = new();

    static async Task<int> Main()
    {
        var sw = Stopwatch.StartNew();
        Run("PropertyCurveRuntime", TestPropertyCurveRuntime);
        Run("KeyGroupRetiming", TestKeyGroupRetiming);
        Run("ActorPathRuntime", TestActorPathRuntime);
        Run("TransformLayerRuntime", TestTransformLayerRuntime);
        Run("MotionClipClock", TestMotionClipClock);
        Run("BvhAndAssetRuntimeCache", TestBvhAndAssetRuntimeCache);
        Run("ProjectDocumentStore", TestProjectDocumentStore);
        Run("AnimationChannelPolicy", TestAnimationChannelPolicy);
        Run("AnimationBindingCache", TestAnimationBindingCache);
        Run("EditorSelectionState", TestEditorSelectionState);
        Run("TimelineNavigationAndSetup", TestTimelineNavigationAndSetup);
        Run("WorkAreaAndPng16AndMasks", TestWorkAreaAndPng16AndMasks);
        Run("ParentingAndRecovery", TestParentingAndRecovery);
        Run("RecoveryWithSeveralEditors", TestRecoveryWithSeveralEditors);
        Run("AI model settings", TestDirectorModelSettings);
        ShotAndFilmChecks.Run(Run, Check);MotionFileChecks.Run(Run, Check);ContinuityDataChecks.Run(Run, Check);SetGeometryChecks.Run(Run, Check);
        await RunAsync("AiDirectorClient", TestAiDirectorClientAsync);
        await RunAsync("DirectorModelCatalog", () => DirectorModelCatalogChecks.Run(Check));

        sw.Stop();
        Console.WriteLine($"GOPREVIS_UNIT_TESTS passed={_passed} failed={Failures.Count} elapsedMs={sw.ElapsedMilliseconds}");
        foreach (string failure in Failures)
            Console.Error.WriteLine("FAIL: " + failure);
        return Failures.Count == 0 ? 0 : 1;
    }

    static void Run(string suite, Action action)
    {
        try { action(); }
        catch (Exception ex) { Failures.Add($"{suite}: {ex.Message}"); }
    }

    static async Task RunAsync(string suite, Func<Task> action)
    {
        try { await action(); }
        catch (Exception ex) { Failures.Add($"{suite}: {ex.Message}"); }
    }

    static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
        _passed++;
    }

    static bool Near(double a, double b, double eps = 1e-5) => Math.Abs(a - b) <= eps;

    static void TestPropertyCurveRuntime()
    {
        var curve = new ScalarAnimationCurve();
        var k0 = PropertyCurveRuntime.Upsert(curve, 0, 0);
        var k1 = PropertyCurveRuntime.Upsert(curve, 2, 10);
        k0.Interpolation = "Linear";
        Check(Near(PropertyCurveRuntime.Evaluate(curve, 1, 0), 5), "linear midpoint");
        Check(Near(PropertyCurveRuntime.Velocity(curve, 1), 5), "linear velocity");
        Check(Near(PropertyCurveRuntime.Integrate(curve, 0, 2, 0), 10, 1e-4), "linear integral equals triangle area");

        k0.Interpolation = "Hold";
        Check(Near(PropertyCurveRuntime.Evaluate(curve, 1.999, 0), 0), "hold keeps starting value");
        Check(Near(PropertyCurveRuntime.Evaluate(curve, 2.0, 0), 10), "hold jumps at key");

        k0.Interpolation = "Bezier";
        k0.OutWeight = 0.35;
        k0.OutSlope = 2.0;
        k1.InWeight = 0.4;
        k1.InSlope = -1.5;
        double sampleT = 0.87;
        double v = PropertyCurveRuntime.Evaluate(curve, sampleT, 0);
        double vel = PropertyCurveRuntime.Velocity(curve, sampleT);
        double fd = (PropertyCurveRuntime.Evaluate(curve, sampleT + 1e-5, 0) - PropertyCurveRuntime.Evaluate(curve, sampleT - 1e-5, 0)) / 2e-5;
        Check(double.IsFinite(v) && Near(vel, fd, 1e-3), "Newton-Raphson Bezier derivative matches finite difference");

        // Monotonic Bezier roundtrip at extreme weights
        k0.OutWeight = 0.99;
        k1.InWeight = 0.01;
        Check(double.IsFinite(PropertyCurveRuntime.Evaluate(curve, 1.5, 0)), "extreme Bezier weights evaluate finitely");
        double integral = PropertyCurveRuntime.Integrate(curve, 0, 2, 0);
        Check(double.IsFinite(integral) && integral > 0, "Bezier integral evaluates finitely without allocations");

        PropertyCurveRuntime.ApplyPreset(curve, k0.Id, "Ease in/out");
        Check(k0.Interpolation == "Ease in/out" && Near(k0.OutSlope, 0), "Ease in/out sets zero slopes and Ease in/out mode");
        PropertyCurveRuntime.ApplyPreset(curve, k0.Id, "Flat");
        Check(k0.Interpolation == "Bezier" && Near(k0.OutSlope, 0), "Flat sets Bezier mode with zero slopes");
        PropertyCurveRuntime.Remove(curve, k1.Id);
        Check(curve.Keys.Count == 1, "Remove deletes matching key by ID");
    }

    static void TestKeyGroupRetiming()
    {
        var selected = new[] { new KeyGroupPoint("c1", "a", 1.0), new KeyGroupPoint("c2", "b", 2.0) };
        var all = new[] { new KeyGroupPoint("c1", "a", 1.0), new KeyGroupPoint("c1", "fixed", 2.5), new KeyGroupPoint("c2", "b", 2.0) };
        double collisionAvoided = GroupKeyRetiming.ResolveDelta(selected, all, 1.5, 4.0, 24);
        Check(Math.Abs(1.0 + collisionAvoided - 2.5) > 1e-4, "group delta avoids landing on an occupied frame");

        double clamped = GroupKeyRetiming.ResolveDelta(selected, all, 5.0, 4.0, 24);
        Check(Near(clamped, 2.0) && 2.0 + clamped <= 4.0 + 1e-9, "group delta stops cleanly at duration boundary");

        double neg = GroupKeyRetiming.ResolveDelta(selected, all, -5.0, 4.0, 24);
        Check(Near(neg, -1.0), "negative group delta stops cleanly at t=0");
    }

    static void TestActorPathRuntime()
    {
        var path = new ActorPathData
        {
            Enabled = true,
            Start = 1,
            Duration = 4,
            Points = new() { new[] { 0f, 0f, 0f }, new[] { 4f, 0f, 0f }, new[] { 4f, 0f, 4f } },
            PointTimes = new() { 0, 2, 4 }
        };
        var s0 = ActorPathRuntime.Evaluate(path, 0.5);
        var sMid = ActorPathRuntime.Evaluate(path, 3.0);
        var sEnd = ActorPathRuntime.Evaluate(path, 6.0);
        Check(s0.Position.DistanceTo(new Vector3(0, 0, 0)) < 1e-4f, "path holds start point before start time");
        Check(sMid.Position.DistanceTo(new Vector3(4, 0, 0)) < 1e-3f, "path passes through authored waypoint at arrival time");
        Check(sEnd.Position.DistanceTo(new Vector3(4, 0, 4)) < 1e-4f, "path holds end point after duration");
        var sMidAgain = ActorPathRuntime.Evaluate(path, 3.0);
        Check(sMid.Position.IsEqualApprox(sMidAgain.Position) && sMid.Tangent.IsEqualApprox(sMidAgain.Tangent), "reverse seek is deterministic");
    }

    static void TestTransformLayerRuntime()
    {
        var keys = new List<TransformKeyData>();
        TransformLayerRuntime.Upsert(keys, 0, new Vector3(0, 350, 0));
        TransformLayerRuntime.Upsert(keys, 2, new Vector3(0, 10, 0));
        var mid = TransformLayerRuntime.EvaluateVector(keys, 1, Vector3.Zero, true);
        Check(Math.Abs(Mathf.Wrap(mid.Y, -180, 180)) < 0.01f, "angle interpolation wraps across 350->10 via 0 degrees");
    }

    static void TestMotionClipClock()
    {
        var props = new PropertyAnimationData();
        Check(Near(MotionClipClock.SourceTime(props, 3.0, 1.0, 4.0, 0.5, 2.0), 4.5), "constant speed source time");

        var speedCurve = new ScalarAnimationCurve();
        PropertyCurveRuntime.Upsert(speedCurve, 1.0, 0.0);
        PropertyCurveRuntime.Upsert(speedCurve, 3.0, 2.0);
        speedCurve.Keys[0].Interpolation = "Linear";
        props.Channels["Speed"] = speedCurve;
        // Integral of linear 0->2 over [1,3] is 2.0; plus source offset 0.5 => 2.5
        Check(Near(MotionClipClock.SourceTime(props, 3.0, 1.0, 4.0, 0.5, 1.0), 2.5, 1e-3), "animated speed integrates accurately");
    }

    static void TestBvhAndAssetRuntimeCache()
    {
        const string bvh = """
            HIERARCHY
            ROOT Hips
            {
                OFFSET 0.0 1.0 0.0
                CHANNELS 6 Xposition Yposition Zposition Zrotation Xrotation Yrotation
                End Site
                {
                    OFFSET 0.0 0.5 0.0
                }
            }
            MOTION
            Frames: 2
            Frame Time: 0.04
            0 1 0 0 0 0
            1 1 0 0 45 0
            """;
        string dir = Path.Combine(Path.GetTempPath(), "goprevis-unit-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        string file = Path.Combine(dir, "clip.bvh");
        try
        {
            AssetRuntimeCache.ClearBvhCache();
            File.WriteAllText(file, bvh);
            var first = BvhMotion.FromFile(file);
            var second = BvhMotion.FromFile(file);
            Check(ReferenceEquals(first, second), "AssetRuntimeCache returns same immutable BvhMotion on hit");
            Check(first.FrameCount == 2 && Near(first.DurationSeconds, 0.08), "parsed BVH frame count and duration");
            Check(AssetRuntimeCache.BvhCacheCount == 1, "BVH cache holds one entry");

            // Modify file size to trigger automatic invalidation
            File.WriteAllText(file, bvh.Replace("Frames: 2", "Frames: 3") + "\n2 1 0 0 90 0");
            var third = BvhMotion.FromFile(file);
            Check(!ReferenceEquals(first, third) && third.FrameCount == 3, "modifying file on disk invalidates BVH cache");

            bool rejected = false;
            try { BvhMotion.Parse("HIERARCHY\nINVALID"); }
            catch (FormatException) { rejected = true; }
            Check(rejected, "malformed BVH throws FormatException");
        }
        finally
        {
            AssetRuntimeCache.ClearBvhCache();
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    static void TestProjectDocumentStore()
    {
        var store = new ProjectDocumentStore { MaxUndoSteps = 5 };
        int historyEvents = 0, dirtyEvents = 0, mutateEvents = 0;
        store.HistoryChanged += () => historyEvents++;
        store.DirtyChanged += _ => dirtyEvents++;
        store.DocumentMutated += () => mutateEvents++;

        store.MarkClean("", "hash-clean");
        Check(!store.IsDirty && store.DirtyTrackingReady, "MarkClean establishes clean untitled state");

        store.RefreshDirty("", () => "hash-dirty");
        Check(store.IsDirty && dirtyEvents == 1, "RefreshDirty detects changed content hash");

        store.DirtyTrackingSuspended = 1;
        store.RefreshDirty("", () => "hash-clean");
        Check(store.IsDirty, "DirtyTrackingSuspended defers dirty refresh");
        store.DirtyTrackingSuspended = 0;
        store.RefreshDirty("", () => "hash-clean");
        Check(!store.IsDirty && dirtyEvents == 2, "restoring clean hash clears dirty state");

        for (int i = 0; i < 8; i++)
            store.PushUndo(new ProjectData { Duration = i + 1 }, "shot.goprevis");
        Check(store.UndoCount == 5 && store.RedoCount == 0 && store.Revision == 8, "PushUndo enforces MaxUndoSteps and bumps Revision");
        Check(historyEvents == 8 && mutateEvents == 8, "PushUndo raises HistoryChanged and DocumentMutated");

        Check(store.TryPopUndo(new ProjectData { Duration = 99 }, "shot.goprevis", out var prev) && Near(prev.Document.Duration, 8), "TryPopUndo returns top snapshot");
        Check(store.RedoCount == 1 && store.UndoCount == 4, "TryPopUndo moves current state onto redo stack");
        Check(store.TryPopRedo(new ProjectData { Duration = 8 }, "shot.goprevis", out var next) && Near(next.Document.Duration, 99), "TryPopRedo restores undone state");

        Check(store.DiscardLastUndo() && store.UndoCount == 4, "DiscardLastUndo pops cancelled edit");
        store.RebindPaths("shot.goprevis", "renamed.goprevis");
        Check(store.SnapshotUndo().All(item => item.Path == "renamed.goprevis"), "RebindPaths updates matching history entries");
    }

    static void TestAnimationChannelPolicy()
    {
        var anim = new PropertyAnimationData();
        PropertyCurveRuntime.Upsert(anim.Channels["Transform.Position.X"] = new(), 1.0, 2.0);
        PropertyCurveRuntime.Upsert(anim.Channels["Transform.Rotation.Y"] = new(), 2.0, 45.0);
        PropertyCurveRuntime.Upsert(anim.Channels["Pose.Bones.Head.X"] = new(), 1.0, 15.0);
        PropertyCurveRuntime.Upsert(anim.Channels["Path.Duration"] = new(), 1.0, 5.0);
        PropertyCurveRuntime.Upsert(anim.Channels["Movement.Radius"] = new(), 1.0, 8.0);
        PropertyCurveRuntime.Upsert(anim.Channels["Lens"] = new(), 1.0, 50.0);
        PropertyCurveRuntime.Upsert(anim.Channels["Opacity"] = new(), 1.0, 0.5);

        Check(AnimationChannelPolicy.HasKeyNear(anim, "Position", 1.0, 24), "HasKeyNear detects schema-14 Position key");
        Check(!AnimationChannelPolicy.HasKeyNear(anim, "Position", 2.0, 24), "HasKeyNear ignores distant time");
        Check(AnimationChannelPolicy.IsGeneralPropertyPath("Opacity") && !AnimationChannelPolicy.IsGeneralPropertyPath("Transform.Position.X") && !AnimationChannelPolicy.IsGeneralPropertyPath("Lens"), "IsGeneralPropertyPath excludes transform/pose/motion/correction/lens");

        Check(AnimationChannelPolicy.ClearTransform(anim, "Position"), "ClearTransform Position removes matching keys");
        Check(!anim.Channels.ContainsKey("Transform.Position.X") && anim.Channels.ContainsKey("Transform.Rotation.Y"), "ClearTransform Position preserves Rotation");

        Check(AnimationChannelPolicy.ClearPose(anim, "Head"), "ClearPose Head removes Head keys");
        Check(!anim.Channels.ContainsKey("Pose.Bones.Head.X"), "Head channel removed");

        Check(AnimationChannelPolicy.ClearPath(anim) && !anim.Channels.ContainsKey("Path.Duration"), "ClearPath removes Path.*");
        Check(AnimationChannelPolicy.ClearCameraMovement(anim) && !anim.Channels.ContainsKey("Movement.Radius"), "ClearCameraMovement removes Movement.*");
        Check(AnimationChannelPolicy.ClearCameraSync(anim) && !anim.Channels.ContainsKey("Lens") && !anim.Channels.ContainsKey("Transform.Rotation.Y"), "ClearCameraSync clears Transform.* and Lens");
        Check(anim.Channels.ContainsKey("Opacity"), "unrelated general channels survive targeted clears");
    }

    static void TestAnimationBindingCache()
    {
        var cache = new AnimationBindingCache();
        int builds = 0;
        List<AnimationChannelBinding> Build()
        {
            builds++;
            return new() { new AnimationChannelBinding { TargetId = "o1", Path = "Opacity" } };
        }
        var a = cache.GetOrBuild(100, Build);
        var b = cache.GetOrBuild(100, Build);
        Check(builds == 1 && ReferenceEquals(a, b), "same fingerprint returns cached bindings");

        var c = cache.GetOrBuild(200, Build);
        Check(builds == 2 && !ReferenceEquals(a, c), "changed fingerprint rebuilds bindings");

        cache.Invalidate();
        _ = cache.GetOrBuild(200, Build);
        Check(builds == 3, "Invalidate forces rebuild even for same fingerprint");
    }

    static void TestEditorSelectionState()
    {
        var state = new EditorSelectionState();
        int selEvents = 0, secEvents = 0;
        state.SelectionChanged += () => selEvents++;
        state.InspectorSectionChanged += _ => secEvents++;

        state.SelectObject("obj-1");
        Check(state.SelectedObjectId == "obj-1" && state.SelectedCameraId == null && state.HasSelection && selEvents == 1, "SelectObject sets object and fires event");
        state.SelectObject("obj-1");
        Check(selEvents == 1, "selecting same object does not duplicate event");

        state.SelectCamera("cam-1");
        Check(state.SelectedObjectId == null && state.SelectedCameraId == "cam-1" && selEvents == 2, "SelectCamera clears object selection");

        state.SetInspectorSection("Motion");
        Check(state.ActiveInspectorSection == "Motion" && secEvents == 1, "SetInspectorSection notifies subscribers");

        state.Clear();
        Check(!state.HasSelection && selEvents == 3, "Clear resets selection");
    }

    static void TestTimelineNavigationAndSetup()
    {
        var range = new TimelineNavigationRange();
        range.SetDocument(10, 24);
        Check(Near(range.Start, 0) && Near(range.End, 10), "SetDocument initializes full shot range");
        range.Zoom(0.5, 5.0);
        Check(Near(range.End - range.Start, 5.0), "Zoom narrows visible window");
        range.FitShot();
        Check(Near(range.Start, 0) && Near(range.End, 10), "FitShot restores full duration");
        Check(TimelineTimeText.Label(2.5, 10).Length > 0, "TimelineTimeText formats labels");

        bool oddRejected = false;
        try { _ = new ProjectSetupData { Width = 777, Height = 512 }.ValidatedCopy(); }
        catch (ArgumentException) { oddRejected = true; }
        Check(oddRejected, "ProjectSetupData rejects odd widths");

        var validExport = new ShotExportSettings { OutputDirectory = "out", Width = 1292, Height = 540, Fps = 24, EndSeconds = 8, IncludeColor = true, ExportPngSequence = true };
        validExport.Validate(8);
        Check(validExport.Width == 1292 && validExport.Height == 540, "ShotExportSettings accepts even 2.39:1 half dimensions");
    }

    static void TestWorkAreaAndPng16AndMasks()
    {
        var wa = new WorkAreaData { Enabled = true, Start = 7.9, End = 2.0 }.ValidatedCopy(8.0, 24);
        Check(wa.Enabled && wa.Start >= 0 && wa.End > wa.Start && wa.End <= 8.0, "WorkAreaData clamps inverted bounds safely");

        var normalOnly = new ShotExportSettings { OutputDirectory = "out", Width = 512, Height = 512, Fps = 24, EndSeconds = 4, IncludeColor = false, IncludeDepth = false, IncludePose = false, IncludeNormal = true, ExportMp4 = false, ExportPngSequence = true };
        normalOnly.Validate(4);
        Check(normalOnly.IncludeNormal, "ShotExportSettings allows Normal-only pass export");

        var segOnly = new ShotExportSettings { OutputDirectory = "out", Width = 512, Height = 512, Fps = 24, EndSeconds = 4, IncludeColor = false, IncludeDepth = false, IncludePose = false, IncludeSegmentation = true, ExportMp4 = false, ExportPngSequence = true };
        segOnly.Validate(4);
        Check(segOnly.IncludeSegmentation, "ShotExportSettings allows Segmentation-only pass export");

        var colors = Enumerable.Range(0, 25).Select(ControlPassRenderer.InstanceColor).Select(c => c.ToHtml(false)).ToArray();
        Check(colors.Distinct(StringComparer.OrdinalIgnoreCase).Count() == 25 && colors.All(h => h != "000000"), "InstanceColor generates 25 distinct non-black RGB colors");

        string dir = Path.Combine(Path.GetTempPath(), "goprevis-png16-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        string pngPath = Path.Combine(dir, "depth16.png");
        try
        {
            ushort[] pixels = { 0, 1024, 32768, 65535, 12345, 54321 };
            Png16BitWriter.WriteGrayscale16(pngPath, 3, 2, pixels);
            byte[] raw = File.ReadAllBytes(pngPath);
            Check(raw.Length > 40 && raw[0] == 137 && raw[1] == 80 && raw[2] == 78 && raw[3] == 71, "Png16BitWriter writes valid PNG signature");
            int w = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(raw.AsSpan(16, 4));
            int h = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(raw.AsSpan(20, 4));
            Check(w == 3 && h == 2 && raw[24] == 16 && raw[25] == 0, "Png16BitWriter writes 16-bit grayscale IHDR (bitDepth=16, colorType=0)");
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    static void TestParentingAndRecovery()
    {
        var validParent = new ObjectParentData { TargetId = "actor-1", BoneName = "RightHand", OffsetPosition = new[] { 0.1f, 0f, 0f }, OffsetRotation = new[] { 0f, 90f, 0f } }.ValidatedCopy();
        Check(validParent.TargetId == "actor-1" && validParent.BoneName == "RightHand", "ObjectParentData validates cleanly");

        bool rejected = false;
        try { _ = new ObjectParentData { TargetId = "" }.ValidatedCopy(); } catch (ArgumentException) { rejected = true; }
        Check(rejected, "ObjectParentData rejects empty TargetId");

        var scene = new SceneSettingsData { ShowRuleOfThirds = true, ShowSafeFrames = true }.ValidatedCopy();
        Check(scene.ShowRuleOfThirds && scene.ShowSafeFrames, "SceneSettingsData preserves composition guide flags");

        string dir = Path.Combine(Path.GetTempPath(), "goprevis-rec-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var rec = new RecoveryService(dir) { IntervalSeconds = 10 };
            Check(!rec.HasRecovery, "fresh RecoveryService has no recovery file");
            Check(!rec.Tick(15, isDirty: false, currentRevision: 1), "RecoveryService does not auto-save clean projects");
            Check(!rec.Tick(5, isDirty: true, currentRevision: 1), "RecoveryService waits for full interval");
            Check(rec.Tick(6, isDirty: true, currentRevision: 1), "RecoveryService triggers auto-save once interval elapses");
            rec.SaveRecovery(new ProjectData { Duration = 12, Fps = 30 }, "C:/shots/demo.goprevis", 1);
            Check(rec.HasRecovery, "SaveRecovery persists snapshot and metadata");
            Check(!rec.Tick(30, isDirty: true, currentRevision: 1), "RecoveryService does not re-save unchanged revision");
            var loaded = rec.LoadRecovery();
            Check(loaded != null && Near(loaded.Value.Document.Duration, 12) && loaded.Value.Metadata.OriginalProjectPath == "C:/shots/demo.goprevis", "LoadRecovery restores document and metadata");
            rec.ClearRecovery();
            Check(!rec.HasRecovery, "ClearRecovery deletes recovery files");
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    static void TestRecoveryWithSeveralEditors()
    {
        string shared = Path.Combine(Path.GetTempPath(), "goprevis-rec-shared-" + Guid.NewGuid().ToString("N")[..8]);
        static ProjectData Scene(int duration) => new() { Duration = duration, Fps = 24 };
        static int Held(RecoveryService editor) => (int)Math.Round((double)(editor.LoadRecovery()?.Document.Duration ?? 0));
        static int[] Offered(List<AbandonedRecovery> claimed) => claimed.Select(c => (int)Math.Round((double)c.Document.Duration)).ToArray();
        // Released in the end even after a failed check, so the folder can be deleted and the failure stays readable.
        var open = new List<IDisposable>();
        RecoveryService Editor(string? folder = null) { var editor = folder == null ? RecoveryService.ForRunningEditor(shared) : new RecoveryService(folder); open.Add(editor); return editor; }
        List<AbandonedRecovery> Claim() { var claimed = RecoveryService.ClaimAbandoned(shared); open.AddRange(claimed); return claimed; }
        try
        {
            // Two editors that run side by side.
            var first = Editor();
            var second = Editor();
            first.SaveRecovery(Scene(11), "C:/shots/first.goprevis", 1);
            Check(first.HasRecovery && !second.HasRecovery, "a second running editor does not take the first editor's snapshot for its own");
            Check(Claim().Count == 0 && Held(first) == 11, "a starting editor is not offered the snapshot of an editor that is still running");
            second.ClearRecovery();
            second.Dispose();
            Check(Held(first) == 11, "an editor that saves or closes clean leaves the snapshot of the other editor alone");
            second = Editor();
            second.SaveRecovery(Scene(22), "", 4);
            Check(Held(first) == 11 && Held(second) == 22, "two editors with unsaved work keep separate snapshots");
            first.ClearRecovery();
            Check(!first.HasRecovery && Held(second) == 22, "clearing removes only the editor's own snapshot");

            // The first editor stops without clearing its snapshot: a crash, or an exit with unsaved changes.
            first.SaveRecovery(Scene(13), "C:/shots/first.goprevis", 2);
            first.Dispose();
            var claimed = Claim();
            Check(Offered(claimed).SequenceEqual(new[] { 13 }) && claimed[0].Metadata.OriginalProjectPath == "C:/shots/first.goprevis" && claimed[0].Metadata.DocumentRevision == 2,
                "the snapshot of an editor that stopped is offered to the next editor that starts");
            Check(Claim().Count == 0, "a snapshot that one starting editor offers is not offered by another one at the same time");
            claimed[0].Dispose();
            claimed = Claim();
            Check(Offered(claimed).SequenceEqual(new[] { 13 }), "a snapshot that was not answered is offered again at the next start");
            claimed[0].Discard();
            Check(Claim().Count == 0 && Directory.GetDirectories(shared).Length == 1 && Held(second) == 22, "discarding an abandoned snapshot removes it and nothing else");

            // Several editors stopped. One of them was GoPrevis 0.31.5 or older, which wrote into the shared folder itself.
            second.Dispose();
            Thread.Sleep(30);
            var third = Editor();
            third.SaveRecovery(Scene(33), "C:/shots/third.goprevis", 9);
            third.Dispose();
            Thread.Sleep(30);
            var old = Editor(shared);
            old.SaveRecovery(Scene(44), "C:/shots/old.goprevis", 3);
            old.Dispose();
            File.Delete(Path.Combine(shared, "editor.lock"));
            var running = Editor();
            running.SaveRecovery(Scene(55), "", 1);
            claimed = Claim();
            Check(Offered(claimed).SequenceEqual(new[] { 44, 33, 22 }), "every abandoned snapshot is offered, the newest first, including one in the layout of 0.31.5");
            foreach (var abandoned in claimed) abandoned.Discard();
            Check(!File.Exists(Path.Combine(shared, "autosave.goprevis")) && Directory.GetDirectories(shared).Length == 1 && Held(running) == 55, "discarding them all leaves only the running editor's snapshot");

            // Folders that hold nothing to offer.
            string leftover = Path.Combine(shared, "editor-1-leftover"), unreadable = Path.Combine(shared, "editor-2-unreadable"), partial = Path.Combine(shared, "editor-3-partial");
            foreach (string folder in new[] { leftover, unreadable, partial }) Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(leftover, "editor.lock"), "");
            File.WriteAllText(Path.Combine(unreadable, "autosave.goprevis"), "{ not a project");
            File.WriteAllText(Path.Combine(unreadable, "recovery-meta.json"), "{}");
            File.WriteAllText(Path.Combine(partial, "autosave.goprevis"), JsonSerializer.Serialize(Scene(66)));
            Check(Claim().Count == 0 && !Directory.Exists(leftover) && !Directory.Exists(unreadable),
                "the empty folder of a stopped editor and an unreadable snapshot are removed without an offer");
            Check(File.Exists(Path.Combine(partial, "autosave.goprevis")) && Held(running) == 55, "a snapshot without its description is neither offered nor deleted");
            Directory.Delete(partial, true);
            string kept = Path.Combine(shared, "my copies");
            Directory.CreateDirectory(kept);
            File.Copy(running.SnapshotPath, Path.Combine(kept, "autosave.goprevis"));
            File.Copy(running.MetadataPath, Path.Combine(kept, "recovery-meta.json"));
            Check(Claim().Count == 0 && Directory.GetFiles(kept).Length == 2, "a folder that no editor made is neither offered nor changed");
            Directory.Delete(kept, true);
            running.ClearRecovery();
            Check(!Directory.EnumerateFileSystemEntries(shared).Any(), "an editor that clears its snapshot leaves nothing behind");
        }
        finally { foreach (var item in open) item.Dispose(); if (Directory.Exists(shared)) Directory.Delete(shared, true); }
    }

    static void TestDirectorModelSettings()
    {
        var dir = Directory.CreateTempSubdirectory("goprevis-model-settings-");
        string path = Path.Combine(dir.FullName, "settings.json");
        try
        {
            var defaults = AiConnectionSettings.Load(path);
            Check(defaults.Provider == "openrouter" && defaults.Model == "openai/gpt-6.2-sol", "Fresh Director settings use GPT-6.2 Sol");
            var expected = new[] {
                ("openrouter", "openai/gpt-6-luna"), ("openai", "gpt-6-luna"), ("gemini", "gemini-3.8-flash"),
                ("openrouter", "example/previous-choice"), ("openrouter", "openai/gpt-6.2-sol")
            };
            for (int i = 0; i < expected.Length; i++)
            {
                File.WriteAllText(path, JsonSerializer.Serialize(new { Selection = i, DefaultsRevision = 2,
                    CustomModel = "example/previous-choice", UseVividia = true, MaxRequests = 9, MaxEstimatedUsd = .25m }));
                var migrated = AiConnectionSettings.Load(path);
                migrated.Save(path);
                var saved = AiConnectionSettings.Load(path);
                Check((saved.Provider, saved.Model) == expected[i] && saved.UseVividia && saved.MaxRequests == 9 &&
                    saved.MaxEstimatedUsd == .25m && saved.CustomModel == "example/previous-choice", $"Legacy model choice {i} preserves route and ancillary settings");
            }
            File.WriteAllText(path, """{"Selection":0}""");
            Check(AiConnectionSettings.Load(path).ProfileId == AiConnectionSettings.DefaultProfile, "Pre-revision automatic default upgrades to the current Sol");
            defaults.SelectCustom("example/selected:free", "Example Vision Free");
            defaults.Save(path);
            var custom = AiConnectionSettings.Load(path);
            Check(custom.IsCustom && custom.DisplayName == "Example Vision Free" && custom.Model == "example/selected:free", "Catalog choice retains its friendly name and exact routing ID after restart");
            File.WriteAllText(path, """{"ProfileId":"example/retired:free"}""");
            var retired = AiConnectionSettings.Load(path);
            Check(retired.IsCustom && retired.Model == "example/retired:free", "Retired router presets preserve their exact original model choice");
        }
        finally { dir.Delete(true); }
    }

    sealed class MockHandler : HttpMessageHandler
    {
        public required Func<int, JsonObject> Reply;
        public JsonObject? LastBody;
        public int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastBody = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!.AsObject();
            var payload = Reply(++Calls).ToJsonString();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            };
        }
    }

    static async Task TestAiDirectorClientAsync()
    {
        var stallHandler = new MockHandler
        {
            Reply = round => new JsonObject
            {
                ["choices"] = new JsonArray(new JsonObject
                {
                    ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = "No tool call" }
                }),
                ["usage"] = round == 1
                    ? new JsonObject { ["prompt_tokens"] = 100, ["completion_tokens"] = 50, ["cost"] = 0.002 }
                    : new JsonObject { ["prompt_tokens"] = 100, ["completion_tokens"] = 50 }
            }
        };
        var session = new AiGenerationSession();
        bool stalled = false;
        using (var client = new AiDirectorClient(stallHandler))
        {
            try
            {
                await client.GenerateAsync(
                    new("openrouter", "openai/gpt-6.1-sol", "unit-test-only"),
                    "Test stall", "{}", (_, _) => Task.FromResult("{}"), _ => { }, _ => { },
                    CancellationToken.None, session: session);
            }
            catch (InvalidOperationException) { stalled = true; }
        }
        Check(stalled && stallHandler.Calls == 4, "AiDirectorClient stops after 4 consecutive no-tool turns");
        Check(session.EstimatedUsd is >= 0.002m, "AiDirectorClient preserves accumulated cost across turns missing usage.cost");

        var plan = new AiScenePlan { Summary = "Unit shot", Duration = 4, Fps = 24 };
        var pricingHandler = new MockHandler
        {
            Reply = round => new JsonObject
            {
                ["choices"] = new JsonArray(new JsonObject
                {
                    ["message"] = new JsonObject
                    {
                        ["role"] = "assistant",
                        ["tool_calls"] = new JsonArray(new JsonObject
                        {
                            ["id"] = "call-" + round,
                            ["type"] = "function",
                            ["function"] = new JsonObject
                            {
                                ["name"] = round == 1 ? "inspect_scene_plan" : "apply_scene_plan",
                                ["arguments"] = round == 1 ? JsonSerializer.Serialize(plan, AiDirectorClient.Json) : "{\"planId\":\"review-1\"}"
                            }
                        })
                    }
                }),
                ["usage"] = new JsonObject { ["prompt_tokens"] = 2000, ["completion_tokens"] = 1000 }
            }
        };
        using (var client = new AiDirectorClient(pricingHandler))
        {
            var result = await client.GenerateAsync(
                new("openrouter", "openai/gpt-6.1-sol", "unit-test-only"),
                "Test pricing", "{}", (_, _) => Task.FromResult("{\"valid\":true}"), _ => { }, _ => { },
                CancellationToken.None);
            Check(result.Requests == 2 && result.EstimatedUsd is > 0, "AiDirectorClient calculates fallback pricing for gpt-6.1-sol");
        }

        var routerPresets = AiConnectionSettings.Presets.Where(preset => preset.Provider == "openrouter").ToList();
        Check(routerPresets.Count == 7 && routerPresets.Count(preset => preset.IsBudget) == 3 &&
              routerPresets.Any(preset => preset.IsBudget && preset.Model == "google/gemini-3.8-flash"), "OpenRouter offers four primary and three lower-cost presets, including Gemini 3.8 Flash");
        var modelIds = routerPresets.Select(preset => preset.Model).Append(DirectorModelCatalog.Bundled.First(model => !model.SupportsReasoning).Id);
        foreach (string id in modelIds)
        {
            var metadata = DirectorModelCatalog.Find(id) ?? throw new InvalidOperationException("Missing model in test directory: " + id);
            var handler = new MockHandler { Reply = pricingHandler.Reply };
            using var client = new AiDirectorClient(handler);
            var result = await client.GenerateAsync(new("openrouter", id, "unit-test-only"), "Review a shot", "{}",
                (_, _) => Task.FromResult("""{"valid":true}"""), _ => { }, _ => { }, CancellationToken.None);
            var body = handler.LastBody!;
            var maxField = metadata.SupportsMaxTokens ? "max_tokens" : "max_completion_tokens";
            Check(body["model"]!.GetValue<string>() == id && result.Requests == 2, "Staged tools use the chosen OpenRouter ID: " + id);
            Check(body["reasoning"]?["effort"]?.GetValue<string>() == (metadata.SupportsReasoning ? "high" : null) &&
                (body["tools"]![0]!["function"]!["strict"]?.GetValue<bool>() ?? false) == metadata.SupportsStructuredOutputs,
                "Tool and reasoning parameters follow model capabilities: " + id);
            if (metadata.MaxCompletionTokens.HasValue && (metadata.SupportsMaxTokens || metadata.SupportsMaxCompletionTokens))
                Check(body[maxField]?.GetValue<int>() == metadata.MaxCompletionTokens, "Requests use the provider output maximum: " + id);
            Check(result.EstimatedUsd == (4000m * metadata.InputPerMillionUsd + 2000m * metadata.OutputPerMillionUsd) / 1_000_000m,
                "Missing billed cost uses this model's catalog prices: " + id);
        }
        var unavailable = new MockHandler { Reply = pricingHandler.Reply };
        using (var client = new AiDirectorClient(unavailable))
        {
            bool rejected = false;
            try
            {
                await client.GenerateAsync(new("openrouter", "example/retired-model", "unit-test-only"), "Review a shot", "{}",
                    (_, _) => Task.FromResult("{}"), _ => { }, _ => { }, CancellationToken.None);
            }
            catch (InvalidOperationException e) when (e.Message.Contains("catalog", StringComparison.Ordinal)) { rejected = true; }
            Check(rejected && unavailable.Calls == 0, "Unavailable model offers catalog recovery before a paid request");
        }

        // Soft budget & request limit guards
        var budgetHandler = new MockHandler
        {
            Reply = round => new JsonObject
            {
                ["choices"] = new JsonArray(new JsonObject
                {
                    ["message"] = new JsonObject
                    {
                        ["role"] = "assistant",
                        ["tool_calls"] = new JsonArray(new JsonObject
                        {
                            ["id"] = "call-" + round,
                            ["type"] = "function",
                            ["function"] = new JsonObject { ["name"] = "get_scene", ["arguments"] = "{}" }
                        })
                    }
                }),
                ["usage"] = new JsonObject { ["prompt_tokens"] = 100, ["completion_tokens"] = 100, ["cost"] = 0.01 }
            }
        };
        bool budgetPaused = false;
        var budgetSession = new AiGenerationSession();
        using (var client = new AiDirectorClient(budgetHandler))
        {
            try
            {
                await client.GenerateAsync(
                    new("openrouter", "openai/gpt-6.1-sol", "unit-test-only"),
                    "Test budget", "{}", (_, _) => Task.FromResult("{}"), _ => { }, _ => { },
                    CancellationToken.None, session: budgetSession, maxEstimatedUsd: 0.015m);
            }
            catch (InvalidOperationException ex) when (ex.Message.Contains("soft budget limit", StringComparison.OrdinalIgnoreCase))
            { budgetPaused = true; }
        }
        Check(budgetPaused && budgetHandler.Calls == 2 && budgetSession.EstimatedUsd >= 0.015m, "AiDirectorClient pauses when soft USD budget limit is reached");

        bool reqPaused = false;
        var reqHandler = new MockHandler { Reply = budgetHandler.Reply };
        using (var client = new AiDirectorClient(reqHandler))
        {
            try
            {
                await client.GenerateAsync(
                    new("openrouter", "openai/gpt-6.1-sol", "unit-test-only"),
                    "Test request limit", "{}", (_, _) => Task.FromResult("{}"), _ => { }, _ => { },
                    CancellationToken.None, maxRequests: 2);
            }
            catch (InvalidOperationException ex) when (ex.Message.Contains("provider requests", StringComparison.OrdinalIgnoreCase))
            { reqPaused = true; }
        }
        Check(reqPaused && reqHandler.Calls == 2, "AiDirectorClient pauses when soft maxRequests limit is reached");
    }
}
