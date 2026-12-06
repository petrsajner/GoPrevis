using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    async Task RunFeaturesChecksAndQuit()
    {
        try { await RunFeaturesChecks(); GetTree().Quit(0); }
        catch (Exception ex) { GD.PushError("FEATURES_FAILED " + ex); GetTree().Quit(1); }
    }

    public async Task<int> RunFeaturesChecks()
    {
        var original = Snapshot(); string originalPath = _projectPath; double originalTime = _time;
        var undo = _undo.ToArray(); var redo = _redo.ToArray(); bool wasPilot = _pilot;
        string folder = Path.GetFullPath(ProjectSettings.GlobalizePath("res://output/features-checks/run-" + Guid.NewGuid().ToString("N")[..10]));
        Directory.CreateDirectory(folder);
        int checks = 0; bool passed = false; string? failure = null;
        void Check(bool ok, string msg) { Require(ok, "Features: " + msg); checks++; }
        try
        {
            // 1. Work Area (In/Out loop, Undo, persistence, export dialog defaults)
            SetTime(1.5); SetWorkAreaIn(1.5);
            SetTime(4.0); SetWorkAreaOut(4.0);
            Check(_workArea.Enabled && Math.Abs(_workArea.Start - 1.5) < 0.05 && Math.Abs(_workArea.End - 4.0) < 0.05, "Work area In/Out enables and snaps range");
            SetPlaying(true);
            SetTime(3.95); _Process(0.2);
            Check(_playing && _time >= _workArea.Start - 0.01 && _time < _workArea.End, "playback loops seamlessly inside the active Work Area");
            SetPlaying(false);
            string waFile = Path.Combine(folder, "workarea.goprevis"); SaveTo(waFile); LoadProjectFromPath(waFile);
            Check(_workArea.Enabled && Math.Abs(_workArea.Start - 1.5) < 0.05 && Math.Abs(_workArea.End - 4.0) < 0.05, "Work Area persists through Save/Load");
            await OpenShotExportAsync();
            Check(_shotExportRange.Selected == 1 && _shotExportCamera.ItemCount >= _cameras.Count + 1, "Export dialog defaults to active Work Area and offers camera selector + All cameras");
            _shotExportDialog!.Hide();

            // 2. Object & Bone Parenting (bone attachment, chain, cycle guard, delete detach, roundtrip)
            var actor = _entries.First(e => e.Node is RiggedActor);
            var suitcase = AddObject("box", new Vector3(0.5f, 1.0f, 0.2f), "Suitcase");
            var tag = AddObject("box", new Vector3(0.5f, 1.25f, 0.2f), "Luggage tag");
            SetTime(0);
            var suitcaseBefore = suitcase.Node.GlobalPosition;
            AttachObjectParent(suitcase, actor.Data.Id, "RightHand", keepWorldPose: true);
            Check(suitcase.Node.GlobalPosition.DistanceTo(suitcaseBefore) < 0.01f, "attaching to a rig bone preserves current world position");
            AttachObjectParent(tag, suitcase.Data.Id, "", keepWorldPose: true);
            Check(WouldCreateParentCycle(actor.Data.Id, tag.Data.Id), "cycle detector prevents indirect ancestor-descendant cycles");
            Check(WouldCreateParentCycle(suitcase.Data.Id, suitcase.Data.Id), "cycle detector prevents self-parenting");

            SetTime(0); var p0 = suitcase.Node.GlobalPosition; var t0 = tag.Node.GlobalPosition;
            SetTime(0.8); var p1 = suitcase.Node.GlobalPosition; var t1 = tag.Node.GlobalPosition;
            Check(p1.DistanceTo(p0) > 0.02f && t1.DistanceTo(t0) > 0.02f, "bone-attached prop and nested child follow animated hand motion");
            SetTime(0);
            Check(suitcase.Node.GlobalPosition.DistanceTo(p0) < 0.002f && tag.Node.GlobalPosition.DistanceTo(t0) < 0.002f, "parented chain evaluates deterministically after reverse scrubbing");
            Check(!ShotStill(suitcase) && !ShotStill(tag), "ShotStill treats parented objects as dynamic");
            string parentJson = JsonSerializer.Serialize(ShotContent(Snapshot(), _cameras[0].Id, new ShotFrameTracker(), _duration));
            Check(parentJson.Contains("\"bone\":\"RightHand\"", StringComparison.Ordinal), "ShotContent exports parent target and bone metadata");

            string parentFile = Path.Combine(folder, "parenting.goprevis"); SaveTo(parentFile); LoadProjectFromPath(parentFile);
            var loadedSuitcase = _entries.Single(e => e.Data.Name == "Suitcase");
            var loadedTag = _entries.Single(e => e.Data.Name == "Luggage tag");
            Check(loadedSuitcase.Data.Parent?.BoneName == "RightHand" && loadedTag.Data.Parent?.TargetId == loadedSuitcase.Data.Id, "parenting hierarchy survives project save/reopen");
            Select(loadedSuitcase); DeleteSelected();
            Check(_entries.Single(e => e.Data.Name == "Luggage tag").Data.Parent == null, "deleting a parent object cleanly detaches its children");

            // 3. Auto-fit Depth & 16-bit Depth Unpack
            var testCamera = _shot.ShotCamera;
            AddObject("box", testCamera.GlobalPosition - testCamera.GlobalBasis.Orthonormalized().Z * 1200f, "Distant landmark");
            var (near, far) = ComputeAutoFitDepthRange(ActiveCameraId, _time, _time);
            Check(near >= 0.05f && far > 1200f && far <= testCamera.Far && testCamera.Far == _previewCamera.Far && testCamera.Far == _editorCamera.Far, "Auto-fit depth measures visible scene geometry and returns a valid Near/Far range");
            using (var packed = Image.CreateEmpty(2, 1, false, Image.Format.Rgb8))
            {
                packed.SetPixel(0, 0, new Color(1f, 1f, 0f)); // 0xFFFF
                packed.SetPixel(1, 0, new Color(128f / 255f, 1f / 255f, 0f)); // (128<<8)|1 = 32769
                ControlPassRenderer.UnpackDepth16(packed, out var u16, out var preview8);
                using (preview8)
                {
                    Check(u16[0] == 65535 && u16[1] == 32769 && preview8.GetPixel(1, 0).R8 == 128, "UnpackDepth16 extracts exact 16-bit unsigned depth and 8-bit preview");
                }
            }

            // 4. Safe Frames / Rule of Thirds & Quick Orthographic Views
            ChangeSceneSetting(s => { s.ShowRuleOfThirds = true; s.ShowSafeFrames = true; });
            Check(_sceneSettings.ShowRuleOfThirds && _sceneSettings.ShowSafeFrames, "Rule of thirds and Safe frames update scene display settings");
            Undo(); Check(!_sceneSettings.ShowRuleOfThirds && !_sceneSettings.ShowSafeFrames, "Undo reverts composition guide settings");
            Redo(); Check(_sceneSettings.ShowRuleOfThirds && _sceneSettings.ShowSafeFrames, "Redo reapplies composition guide settings");
            SetEditorAxisView("Top");
            Check(_editorCamera.Projection == Camera3D.ProjectionType.Orthogonal && EditorViewPreset == "Top", "Top quick view switches editor camera to orthographic");
            SetEditorAxisView("Front");
            Check(_editorCamera.Projection == Camera3D.ProjectionType.Orthogonal && EditorViewPreset == "Front", "Front quick view updates orthographic axis");
            SetEditorAxisView("Perspective");
            Check(_editorCamera.Projection == Camera3D.ProjectionType.Perspective && EditorViewPreset == "Perspective", "Perspective restores perspective projection");

            // 5. AI Director PropertyKeys & Parenting + Cycle Rejection
            var aiPlan = new AiScenePlan
            {
                Summary = "Fade-in box parented to actor",
                Duration = 6,
                Fps = 24,
                ScenePropertyKeys = new() { new() { Path = "Scene.Brightness", Time = 0, Value = 0.5 }, new() { Path = "Scene.Brightness", Time = 4, Value = 1.5 } },
                Objects = new()
                {
                    new() { Id = "ai-parent", AssetId = "box", Name = "Carrier", Position = new[] { 0f, 0f, 0f } },
                    new()
                    {
                        Id = "ai-child", AssetId = "box", Name = "Payload", Position = new[] { 0f, 1f, 0f },
                        Parent = new ObjectParentData { TargetId = "ai-parent", OffsetPosition = new[] { 0f, 1f, 0f } },
                        PropertyKeys = new() { new() { Path = "Opacity", Time = 0, Value = 0.2 }, new() { Path = "Opacity", Time = 4, Value = 1.0 } }
                    }
                },
                Cameras = new() { new() { Id = "ai-cam", Name = "Main", Position = new[] { 4f, 2f, 6f }, LookAtPoint = new[] { 0f, 0.5f, 0f }, PropertyKeys = new() { new() { Path = "Lens", Time = 0, Value = 35 }, new() { Path = "Lens", Time = 4, Value = 70 } } } },
                ActiveCameraId = "ai-cam"
            };
            await ApplyAiPlan(aiPlan, true);
            SetTime(2);
            Check(Math.Abs(_lighting.Brightness - 1.0) < 0.05, "AI ScenePropertyKeys animates Scene.Brightness");
            Check(Math.Abs(_cameras.Single(c => c.Id == "ai-cam").Rig.FocalLengthMm - 52.5f) < 1.0f, "AI Camera.PropertyKeys animates Lens");
            Check(_entries.Single(e => e.Data.Id == "ai-child").Data.Parent?.TargetId == "ai-parent", "AI Object.Parent attaches child to parent");
            var cyclicPlan = new AiScenePlan
            {
                Summary = "Invalid cycle",
                Objects = new()
                {
                    new() { Id = "cyc-a", AssetId = "box", Parent = new ObjectParentData { TargetId = "cyc-b" } },
                    new() { Id = "cyc-b", AssetId = "box", Parent = new ObjectParentData { TargetId = "cyc-a" } }
                }
            };
            bool cycleRejected = false;
            try { _ = CompileAiPlan(cyclicPlan, true); } catch (ArgumentException) { cycleRejected = true; }
            Check(cycleRejected, "CompileAiPlan rejects cyclic object parenting");

            // 6. Wave A UX: Transform tools (Q/W/E/R), World/Local, Snap, Reset, Navigation presets, Compass
            SetTransformTool(TransformToolMode.Move);
            Check(_transformTool == TransformToolMode.Move && ObjectGizmoVisible, "Move mode exposes persistent 3D gizmo without holding Shift");
            ToggleGizmoSpace(); Check(_gizmoLocalSpace && (_gizmoSpaceButton.Text == "Local" || _gizmoSpaceButton.Text == "Loc"), "World/Local toggle switches gizmo coordinate space");
            ToggleGizmoSpace();
            ToggleGizmoSnap(); Check(_gizmoSnapEnabled && _gizmoSnapButton.ButtonPressed, "Snap magnet toggle updates gizmo snap state");
            ToggleGizmoSnap();
            SetTransformTool(TransformToolMode.Arrange);
            var resetBox = AddObject("box", new Vector3(3, 2, 1), "ResetTest");
            Select(resetBox); ResetSelectedTransformGroup("Position");
            Check(resetBox.Node.Position.Length() < 0.001f, "Inspector group Reset zeros Position cleanly");
            SetNavigationPreset("Maya"); Check(NavigationPreset == "Maya", "Navigation preset switches to Maya");
            SetNavigationPreset("GoPrevis");

            // 7. Wave B UX: Hierarchical Outliner, Visibility/Lock protection, Scene tab & Compact Library Filters
            var lockWall = AddObject("wall", new Vector3(0, 0, -5), "Back Wall");
            var childProp = AddObject("box", new Vector3(0, 1, -5), "Poster");
            AttachObjectParent(childProp, lockWall.Data.Id, "", keepWorldPose: true);
            Check(_outlinerItems.TryGetValue("obj:" + childProp.Data.Id, out var childTreeItem) && childTreeItem.GetParent()?.GetMetadata(0).AsString() == "obj:" + lockWall.Data.Id, "Outliner nests parented children under their parent");
            ToggleObjectLocked(lockWall);
            Select(lockWall);
            Check(lockWall.Data.Locked && !ObjectGizmoAvailable, "Locking an object disables viewport gizmo manipulation");
            int countBeforeLockedDelete = _entries.Count;
            DeleteSelected();
            Check(_entries.Count == countBeforeLockedDelete, "Locked objects are protected from accidental Delete");
            UnlockAllSceneItems();
            Check(!lockWall.Data.Locked, "Unlock all scene items unlocks locked objects");
            ToggleObjectVisibility(childProp);
            Check(!childProp.Data.Visible && !childProp.Node.Visible, "Outliner visibility toggle hides 3D node");
            ShowAllHiddenObjects();
            Check(childProp.Data.Visible && childProp.Node.Visible, "Show all hidden objects restores visibility");
            ShowCategory("Scene");
            Check(_tabs.ContainsKey("Scene") && _sceneBackground != null && _sceneBrightnessSlider != null, "Dedicated Scene left-rail tab exposes lighting and background directly");
            ShowCategory("Models");

            // 8. Wave C UX: Pro Transport, Command Palette, Export Presets, Multi-Select, Workspaces & Pose helpers
            SetAutoKey(true); Check(_autoKey && _autoKeyButton!.ButtonPressed, "Pro Transport Auto key toggles red recording state");
            SetAutoKey(false);
            SetTime(0); StepFrame(2); Check(Math.Abs(_time - 2.0 / _fps) < 0.002, "StepFrame advances exactly by frame increments");
            ToggleTimeDisplayFormat(); Check(_showFrameCounter && _timeDisplayButton!.Text.StartsWith("F ", StringComparison.Ordinal), "Clickable time display switches between Timecode and Frame counter");
            ToggleTimeDisplayFormat();
            var m1 = AddObject("box", new Vector3(-2, 0, 0), "MultiA");
            var m2 = AddObject("box", new Vector3(-1, 0, 0), "MultiB");
            _multiSelectedIds.Clear(); _multiSelectedIds.Add(m1.Data.Id); _multiSelectedIds.Add(m2.Data.Id);
            Select(m2, keepMultiSelection: true);
            Check(SelectedEntries().Count == 2, "Multi-selection tracks multiple scene objects simultaneously");
            int beforeMultiDup = _entries.Count;
            DuplicateSelected();
            Check(_entries.Count == beforeMultiDup + 2, "Multi-select Duplicate clones all selected objects in one action");
            DeleteSelected();
            Check(_entries.Count == beforeMultiDup, "Multi-select Delete removes all duplicated objects cleanly");
            await OpenShotExportAsync();
            ApplyShotExportPreset("QuickPreview");
            Check(_shotExportColor.ButtonPressed && !_shotExportDepth.ButtonPressed && !_shotExportPose.ButtonPressed, "Quick Preview preset enables Color-only MP4 export");
            ApplyShotExportPreset("FullFivePass");
            Check(_shotExportColor.ButtonPressed && _shotExportDepth.ButtonPressed && _shotExportNormal.ButtonPressed && _shotExportSegmentation.ButtonPressed && _shotExportDepth16.ButtonPressed, "Full 5-Pass Pro preset enables all five control passes + 16-bit depth");
            _shotExportDialog!.Hide();
            ApplyWorkspacePreset("Animate"); Check(_workspacePreset == "Animate", "Workspace preset switches to Animate layout");
            ApplyWorkspacePreset("Camera"); Check(_workspacePreset == "Camera", "Workspace preset switches to Camera Dual-View layout");
            ApplyWorkspacePreset("Layout");
            var cmdList = BuildCommandPaletteEntries();
            Check(cmdList.Count >= 35 && cmdList.Any(c => c.Label.Contains("Move gizmo")) && cmdList.Any(c => c.Category == "Camera"), "Command Palette indexes tools, workspaces, cameras and live scene objects");
            var poseActor = _entries.FirstOrDefault(e => e.Node is RiggedActor);
            if (poseActor != null)
            {
                Select(poseActor); SetTime(0.5); StartPoseEditing(); SelectPoseBone("LeftUpperArm");
                UpdatePoseBoneRotation(new Vector3(20, 15, -10));
                MirrorSelectedPoseLeftRight();
                Check(poseActor.Data.PoseCorrections.Bones.ContainsKey("RightUpperArm"), "Mirror L/R transfers pose correction to opposite limb");
                SelectPoseBone("RightUpperArm"); ResetSelectedPoseJoint();
                Check(PoseCorrectionRuntime.EvaluateRotation(poseActor.Data.PoseCorrections.Bones["RightUpperArm"], _time).AngleTo(Quaternion.Identity) < 0.01f, "Reset joint restores only the selected bone to neutral");
                StopPoseEditing();
            }

            // 9. Responsive Layout Check still passes with complete Wave A + B + C UI
            int layoutChecks = await RunResponsiveLayoutChecks();
            Check(layoutChecks >= 24, "responsive desktop layout remains valid at all resolutions with new controls");

            passed = true;
            GD.Print($"FEATURES_OK checks={checks} layout={layoutChecks} output={folder}");
            return checks;
        }
        catch (Exception ex) { failure = ex.ToString(); throw; }
        finally
        {
            if (_pilot != wasPilot) TogglePilot();
            SetEditorAxisView("Perspective");
            Restore(original, ""); _projectPath = originalPath; SetTime(originalTime);
            _undo.Clear(); _redo.Clear(); foreach (var item in undo.Reverse()) _undo.Push(item); foreach (var item in redo.Reverse()) _redo.Push(item);
            RefreshHistoryControls();
            File.WriteAllText(Path.Combine(folder, "report.json"), JsonSerializer.Serialize(new { status = passed ? "passed" : "failed", checks, failure }, _json));
        }
    }
}
