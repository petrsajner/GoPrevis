using Godot;
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    bool TryRunTestArguments()
    {
        var args = OS.GetCmdlineUserArgs();
        // These work on the time axis, which is open in Animate.
        if (args.Any(a => a is "--time-axis-test" or "--timeline-workflow-test" or "--timeline-delete-test" or "--animation-editing-test" or "--property-animation-test" or "--editor-refinements-test" or "--simple-ui-test" or "--interaction-test" or "--shots-test" or "--sound-test" or "--features-test" or "--smoke-test")) ApplyWorkspacePreset("Animate");
        if (args.Contains("--large-scene-history-test")) _ = RunLargeSceneHistoryCheck();
        else if (args.Contains("--speed-test")) _ = RunSpeedChecksAndQuit();
        else if (args.Contains("--film-camera-test")) _ = RunFilmCameraChecksAndQuit();
        else if (args.Contains("--simple-ui-test")) _ = RunSimpleUiChecksAndQuit();
        else if (args.Contains("--blender-test")) _ = RunBlenderChecksAndQuit();
        else if (args.Contains("--replace-model-test")) _ = RunContinuitySuiteAndQuit("Replace model", RunReplaceModelChecks);
        else if (args.Contains("--states-test")) _ = RunContinuitySuiteAndQuit("States", RunStatesChecks);
        else if (args.Contains("--continuity-test")) _ = RunContinuitySuiteAndQuit("Continuity", RunContinuityChecks);
        else if (args.Contains("--reach-test")) _ = RunReachChecksAndQuit();
        else if (args.Contains("--hand-over-test")) _ = RunHandOverChecksAndQuit();
        else if (args.Contains("--sound-test")) _ = RunSoundChecksAndQuit();
        else if (args.Contains("--controls-test")) _ = RunControlsChecksAndQuit();
        else if (args.Contains("--settings-test")) _ = RunSettingsChecksAndQuit();
        else if (args.Contains("--workspaces-test")) _ = RunWorkspacesChecksAndQuit();
        else if (args.Contains("--shots-test")) _ = RunShotsChecksAndQuit();
        else if (args.Contains("--reliability-test")) _ = RunReliabilityChecksAndQuit();
        else if (args.Contains("--anka-mcp-test")) _ = RunAnkaMcpChecksAndQuit();
        else if (args.Contains("--mcp-busy-test")) _ = RunMcpBusyChecksAndQuit();
        else if (args.Contains("--follow-test")) _ = RunFollowChecksAndQuit();
        else if (args.Contains("--mcp-endpoint-test")) _ = RunMcpEndpointChecksAndQuit();
        else if (args.Contains("--scene-scale-test")) _ = RunSceneScaleChecksAndQuit();
        else if (args.Contains("--python-environment-test")) _ = RunPythonEnvironmentChecksAndQuit();
        else if (args.Contains("--agent-inspection-test")) _ = RunAgentInspectionChecksAndQuit();
        else if (args.Contains("--agent-construction-test")) _ = RunAgentConstructionChecksAndQuit();
        else if (args.Contains("--marvin-live-test")) _ = RunMarvinLiveAndQuit();
        else if (args.Contains("--feet-test")) _ = RunFeetChecksAndQuit();
        else if (args.Contains("--marvin-test")) _ = RunMarvinChecksAndQuit();
        else if (args.Contains("--ai-model-picker-test")) _ = RunAiModelPickerChecksAndQuit();
        else if (args.Contains("--animated-scene-export-test")) _ = RunAnimatedExportChecksAndQuit();
        else if (args.Contains("--scene-archive-test")) _ = RunSceneArchiveChecksAndQuit();
        else if (args.Contains("--timeline-workflow-test")) _ = RunTimelineWorkflowChecksAndQuit();
        else if (args.Contains("--animation-editing-test")) _ = RunAnimationEditingChecksAndQuit();
        else if (args.Contains("--property-animation-test")) _ = RunPropertyAnimationChecksAndQuit();
        else if (args.Contains("--credential-isolation-test")) _ = RunCredentialIsolationChecksAndQuit();
        else if (args.Contains("--vividia-link-test")) _ = RunVividiaLinkChecksAndQuit();
        else if (args.Contains("--release-022-media")) _ = RunRelease022MediaAndQuit();
        else if (args.Contains("--release-media-test")) _ = RunReleaseMediaAndQuit();
        else if (args.Contains("--library-ui-test")) OpenLibraryQa();
        else if (args.Contains("--prepare-library-content-test")) _ = RunContentExpansionChecksAndQuit(true);
        else if (args.Contains("--content-expansion-test")) _ = RunContentExpansionChecksAndQuit(false);
        else if (args.Contains("--library-browser-test")) _ = RunLibraryBrowserChecksAndQuit();
        else if (args.Contains("--timeline-delete-test")) _ = RunTimelineDeletionChecksAndQuit();
        else if (args.Contains("--unsaved-changes-test")) _ = RunUnsavedChangesChecksAndQuit();
        else if (args.Contains("--project-files-test")) _ = RunProjectFileChecksAndQuit();
        else if (args.Contains("--ai-reference-live-test")) _ = RunAiReferenceChecksAndQuit();
        else if (args.Contains("--ai-reliability-test")) _ = RunAiReliabilityChecksAndQuit();
        else if (args.Contains("--ai-city-live-test")) _ = RunAiCityChecksAndQuit();
        else if (args.Contains("--ai-semantic-live-test")) _ = RunAiSemanticChecksAndQuit(true);
        else if (args.Contains("--ai-semantic-test")) _ = RunAiSemanticChecksAndQuit(false);
        else if (args.Contains("--ai-live-test")) _ = RunAiChecksAndQuit(true);
        else if (args.Contains("--ai-grouping-live-test")) _ = RunAiGroupingLiveAndQuit();
        else if (args.Contains("--sides-test")) _ = RunSidesChecksAndQuit();
        else if (args.Contains("--scene-tree-test")) _ = RunSceneTreeChecksAndQuit();
        else if (args.Contains("--time-axis-test")) _ = RunTimeAxisChecksAndQuit();
        else if (args.Contains("--agent-cut-test")) _ = RunAgentCutChecksAndQuit();
        else if (args.Contains("--cut-test")) _ = RunCutChecksAndQuit();
        else if (args.Contains("--ai-grouping-test")) _ = RunAiGroupingChecksAndQuit();
        else if (args.Contains("--ai-test")) _ = RunAiChecksAndQuit(false);
        else if (args.Contains("--editor-refinements-test")) _ = RunEditorRefinementChecksAndQuit();
        else if (args.Contains("--animal-repair-test")) _ = RunAnimalRepairChecksAndQuit();
        else if (args.Contains("--rename-test")) _ = RunRenameChecksAndQuit();
        else if (args.Contains("--camera-tracking-test")) _ = RunCameraTrackingChecksAndQuit();
        else if (args.Contains("--video-playback-test")) _ = RunVideoPlaybackChecksAndQuit();
        else if (args.Contains("--editor-settings-test")) _ = RunEditorSettingsChecksAndQuit();
        else if (args.Contains("--camera-reference-test")) _ = RunCameraReferenceChecksAndQuit();
        else if (args.Contains("--demo-launch-test")) _ = RunDemoLaunchChecksAndQuit();
        else if (args.Contains("--car-demo-test")) _ = RunCarDemoChecksAndQuit();
        else if (args.Contains("--project-workflow-test")) _ = RunProjectWorkflowChecksAndQuit();
        else if (args.Contains("--history-test")) _ = RunHistoryChecksAndQuit();
        else if (args.Contains("--project-setup-test")) _ = RunProjectSetupChecksAndQuit();
        else if (args.Contains("--animal-pose-test")) _ = RunAnimalPoseChecksAndQuit();
        else if (args.Contains("--scene-settings-test")) _ = RunSceneSettingsChecksAndQuit();
        else if (args.Contains("--shot-export-test")) _ = RunShotExportChecksAndQuit();
        else if (args.Contains("--batch-render-test")) _ = RunBatchRenderAndQuit();
        else if (args.Contains("--correction-test")) _ = RunPoseCorrectionChecksAndQuit();
        else if (args.Contains("--interaction-test")) _ = RunInteractionChecksAndQuit();
        else if (args.Contains("--manual-pose-test")) _ = RunManualPoseChecksAndQuit();
        else if (args.Contains("--pose-test")) _ = RunPoseChecksAndQuit();
        else if (args.Contains("--content-test")) _ = RunContentChecksAndQuit();
        else if (args.Contains("--ux-clickthrough")) _ = RunUxClickthroughChecksAndQuit();
        else if (args.Contains("--features-test")) _ = RunFeaturesChecksAndQuit();
        else if (args.Contains("--smoke-test")) _ = RunSmokeChecks();
        else return false;
        // A suite that is not a diagnostic run would read and overwrite the user's own settings.
        if (!DiagnosticRun) { GD.PushError("TEST_SETUP_FAILED this switch does not start a diagnostic run; end its name with -test or add it to DiagnosticRun."); GetTree().Quit(1); }
        return true;
    }

    async Task RunContentChecksAndQuit()
    {
        try { await RunContentLibraryChecks(); GetTree().Quit(0); }
        catch (Exception ex) { GD.PushError("CONTENT_LIBRARY_FAILED " + ex); GetTree().Quit(1); }
    }

    async Task RunInteractionChecksAndQuit()
    {
        try { await RunInteractionChecks(); GetTree().Quit(0); }
        catch (Exception ex) { GD.PushError("INTERACTION_FAILED " + ex); GetTree().Quit(1); }
    }

    async Task RunManualPoseChecksAndQuit()
    {
        try { await RunManualPoseChecks(); GetTree().Quit(0); }
        catch (Exception ex) { GD.PushError("MANUAL_POSE_FAILED " + ex); GetTree().Quit(1); }
    }

    async Task RunPoseCorrectionChecksAndQuit()
    {
        try { await RunPoseCorrectionChecks(); GetTree().Quit(0); }
        catch (Exception ex) { GD.PushError("POSE_CORRECTION_FAILED " + ex); GetTree().Quit(1); }
    }

    async Task RunPoseChecksAndQuit()
    {
        try { await RunPoseLibraryChecks(); GetTree().Quit(0); }
        catch (Exception ex) { GD.PushError("POSE_LIBRARY_FAILED " + ex); GetTree().Quit(1); }
    }

    async Task RunSmokeChecks()
    {
        try
        {
            for (int i = 0; i < 5; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Require(BvhChecks.Run() >= 14, "BVH parser checks");
            Require(_entries.Count >= 7, "Starter scene objects");
            Require(_cameras.Count == 3 && _cameras.Select(c => c.Id).Distinct().Count() == 3, "Three independent cameras");
            Require(!_lighting.DirectionalEnabled && !Descendants(_world).OfType<DirectionalLight3D>().Any(l => l.Visible), "Neutral default without directional light");
            _lighting.DirectionalEnabled = true; _lighting.DirectionalEnabled = false; Require(Descendants(_world).OfType<DirectionalLight3D>().Count() == 1 && !_lighting.DirectionalEnabled, "Optional directional light toggles without accumulation");
            Require(ActorPathProbe.RunChecks() > 1000, "Arc-length character path checks");
            var actor = (RiggedActor)_entries[0].Node; Require(actor.DurationSeconds > 0, "BVH sample loaded");
            actor.ApplyTime(.5, true, false, 1); var sk = Descendants(actor).OfType<Skeleton3D>().First(); int boneCount = sk.GetBoneCount(); var pose = sk.GetBonePoseRotation(Math.Min(5, boneCount - 1)); actor.ApplyTime(2, true, false, 1); actor.ApplyTime(.5, true, false, 1); Require(pose.IsEqualApprox(sk.GetBonePoseRotation(Math.Min(5, boneCount - 1))), "Deterministic BVH scrub");
            var real = SamplePath("samples/real/CMU_02_01_Walk.bvh"); actor.LoadBvh(real, .055f); actor.ApplyTime(.7, false); Require(actor.JointCount > 20 && actor.RootMotionOffset.Length() > .01f, "Real CMU import and root motion"); actor.LoadBvh(SamplePath("samples/synthetic-walk-gesture.bvh"), .01f);
            _shot.Evaluate(1); var cameraPose = _shot.GlobalTransform; _shot.Evaluate(5); _shot.Evaluate(1); Require(cameraPose.IsEqualApprox(_shot.GlobalTransform), "Deterministic camera scrub");
            TogglePilot(); SetTime(1); var pilotStart = _editorCamera.GlobalTransform; SetTime(5); Require(!pilotStart.IsEqualApprox(_editorCamera.GlobalTransform) && _editorCamera.GlobalTransform.IsEqualApprox(_shot.GlobalTransform), "Pilot playback follows camera keys"); Require((_editorCamera.CullMask & StudioCameraRig.EditorLayer) == 0, "Pilot excludes editor helpers"); TogglePilot();
            var originalCamera = ActiveCameraId; SetActiveCamera(_cameras[1].Id); var bPose = _shot.GlobalTransform; SetTime(2); Require(bPose.IsEqualApprox(_shot.GlobalTransform), "Static Camera B independent of Camera A dolly"); SetActiveCamera(originalCamera);
            var trackEntry = _entries[0]; AppendMotion(trackEntry, SamplePath("samples/real/CMU_02_01_Walk.bvh"), .055f); var second = trackEntry.Data.MotionClips[1]; Require(second.Start < trackEntry.Data.MotionClips[0].Duration && second.BlendIn > 0, "Sequential motion clips overlap for crossfade");
            trackEntry.Data.Path = new ActorPathData { Enabled = true, Duration = 8, Points = new() { new float[] { -2, 0, 1 }, new float[] { 0, 0, 2 }, new float[] { 3, 0, 0 } }, OrientToPath = true }; SetTime(4); var pathPosition = trackEntry.Node.Position; var pathRotation = trackEntry.Node.Quaternion; Require(pathPosition.IsEqualApprox(ActorPathRuntime.Evaluate(trackEntry.Data.Path, 4).Position), "Drawn path controls actor position"); Require(Math.Abs(((RiggedActor)trackEntry.Node).RootMotionOffset.X) < .0001 && Math.Abs(((RiggedActor)trackEntry.Node).RootMotionOffset.Z) < .0001, "Path suppresses duplicate mocap translation"); SetTime(7); SetTime(4); Require(pathPosition.IsEqualApprox(trackEntry.Node.Position) && Math.Abs(pathRotation.Dot(trackEntry.Node.Quaternion)) > .99999, "Blended path playback deterministic after reverse seek");
            SetPathKeyTime(trackEntry, 1, 2, false); SetTime(2); Require(trackEntry.Node.Position.DistanceTo(Vector(trackEntry.Data.Path.Points[1])) < .001f, "Path key arrives at its curve point at the edited time"); SetPathKeyTime(trackEntry, 1, 3, false); SetTime(2); Require(trackEntry.Node.Position.DistanceTo(Vector(trackEntry.Data.Path.Points[1])) > .05f, "Moving a path key changes travel timing"); SetTime(3); Require(trackEntry.Node.Position.DistanceTo(Vector(trackEntry.Data.Path.Points[1])) < .001f, "Retimed path key hits the same spatial point");
            AddCameraFromView(false); Require(_cameras.Count == 4 && !_shot.Visible, "Added camera from current view does not occlude working view"); RemoveActiveCamera(); Require(_cameras.Count == 3, "Removing camera retains other tracks");
            var before = Snapshot(); var extra = AddObject("box", new Vector3(2, 0, 2)); Select(extra); Require(_selected == extra, "Object selection"); Restore(before, ""); Require(_entries.Count == before.Objects.Count, "Scene restore");
            string output = ProjectSettings.GlobalizePath("res://output/smoke"); Directory.CreateDirectory(output); SaveTo(Path.Combine(output, "roundtrip.previs")); var data = JsonSerializer.Deserialize<ProjectData>(File.ReadAllText(_projectPath))!; Restore(data, output); Require(_entries.Count == before.Objects.Count, "Project roundtrip");
            Require(data.Version == ProjectData.CurrentVersion && _cameras.Count == 3 && _entries[0].Data.MotionClips.Count == 2 && _entries[0].Data.Path.Points.Count == 3, "Current project roundtrip retains all cameras clips and path");
            Require(_entries[0].Data.Path.PointTimes.Count == 3 && Math.Abs(_entries[0].Data.Path.PointTimes[1] - 3) < .001, "Edited path key times survive save and reopen");
            var savedV2 = Snapshot(); var legacy = JsonSerializer.Deserialize<ProjectData>(JsonSerializer.Serialize(savedV2))!; legacy.Version = 1; legacy.Cameras.Clear(); legacy.ActiveCameraId = ""; foreach (var obj in legacy.Objects) { if (obj.MotionClips.Count > 0) { var clip = obj.MotionClips[0]; obj.MotionPath = clip.MotionPath; obj.MotionName = clip.Name; obj.SourceScale = clip.SourceScale; obj.MotionClips.Clear(); } obj.Path = new(); } Restore(legacy, ""); Require(_cameras.Count == 1 && _entries[0].Data.MotionClips.Count == 1, "Version 1 scene migration"); Restore(savedV2, "");
            var deletionEntry = _entries[0]; deletionEntry.Data.MotionClips.Clear(); RebuildTrack(deletionEntry); var deleted = Snapshot(); Restore(deleted, ""); Require(_entries[0].Data.MotionClips.Count == 0, "Removing last clip survives restore"); Restore(savedV2, "");
            RunLayerWorkflowChecks(); await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); var dropTarget = _entries.First(e => e.Node is RiggedActor); var dropBounds = ProjectedActorBounds(dropTarget); Require(PickMotionTarget(dropBounds.GetCenter()) == dropTarget, "Motion drops resolve the displayed rig rather than creating a duplicate");
            Require(new Vector2(_sceneViewport.Size.X, _sceneViewport.Size.Y).DistanceTo(_sceneContainer.Size) < 2, "Viewport input and render coordinates align under DPI scaling");
            var beforeDrop = Snapshot(); int countBeforeDrop = _entries.Count; int clipsBeforeDrop = dropTarget.Data.MotionClips.Count; var payload = new Godot.Collections.Dictionary { { "goprevis_type", "motion" }, { "id", "human-cmu-walk" } }; var dropSurface = (SceneDropViewport)_sceneContainer; Require(dropSurface._CanDropData(dropBounds.GetCenter(), payload), "Motion library drag accepted for matching actor"); dropSurface._DropData(dropBounds.GetCenter(), payload); Require(_entries.Count == countBeforeDrop && dropTarget.Data.MotionClips.Count == clipsBeforeDrop + 1, "Dropping a motion adds a clip to existing actor"); Restore(beforeDrop, ""); SaveTo(Path.Combine(output, "layered-scene.previs"));
            ShowCategory("Motions"); _timeline.ExpandObject(_entries[0].Data.Id);
            SetTime(1.25); for (int i = 0; i < 4; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (DisplayServer.GetName() != "headless") { await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); GetViewport().GetTexture().GetImage().SavePng(Path.Combine(output, "ui.png")); await RenderFrame(Path.Combine(output, "camera.png")); Require(Image.LoadFromFile(Path.Combine(output, "camera.png")).GetWidth() == 1920, "Full HD camera render"); }
            GD.Print("GOPREVIS_SMOKE_OK objects=" + _entries.Count + " bones=" + boneCount + " keys=" + _shot.Keys.Count); GetTree().Quit(0);
        }
        catch (Exception ex) { GD.PushError("GOPREVIS_SMOKE_FAILED " + ex); GetTree().Quit(1); }
    }

    static void Require(bool condition, string message) { if (!condition) throw new Exception(message); GD.Print("PASS " + message); }
}
