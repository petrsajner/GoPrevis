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
    async Task RunUxClickthroughChecksAndQuit()
    {
        try { await RunUxClickthroughChecks(); GetTree().Quit(0); }
        catch (Exception ex) { GD.PushError("UX_CLICKTHROUGH_FAILED " + ex); GetTree().Quit(1); }
    }

    public async Task<int> RunUxClickthroughChecks()
    {
        string folder = Path.GetFullPath(ProjectSettings.GlobalizePath("res://output/ux-clickthrough/run-" + Guid.NewGuid().ToString("N")[..10]));
        Directory.CreateDirectory(folder);
        int checks = 0;
        var bugs = new List<string>();
        void Check(bool ok, string msg)
        {
            if (!ok) { bugs.Add(msg); GD.PushError("UX_FAIL: " + msg); }
            else GD.Print("PASS UX: " + msg);
            Require(ok, "UX Clickthrough: " + msg);
            checks++;
        }
        async Task Settle(int frames = 4) { for (int i = 0; i < frames; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        async Task Snap(string fileName)
        {
            await Settle(3);
            if (DisplayServer.GetName() != "headless")
            {
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using var img = GetViewport().GetTexture().GetImage();
                img.SavePng(Path.Combine(folder, fileName));
            }
        }
        // Simulate real Godot event delivery order: _Input runs BEFORE _sceneContainer.GuiInput (ViewportInput)!
        void SendViewportEvent(InputEvent ev)
        {
            _Input(ev);
            ViewportInput(ev);
        }
        void SendKey(Key keycode, bool ctrl = false, bool shift = false, bool alt = false)
        {
            var ev = new InputEventKey { Keycode = keycode, PhysicalKeycode = keycode, Pressed = true, CtrlPressed = ctrl, ShiftPressed = shift, AltPressed = alt };
            _Input(ev);
            if (!GetViewport().IsInputHandled()) _UnhandledInput(ev);
        }
        Vector2 ProjectWorldToViewport(Vector3 world)
        {
            var vp = _editorCamera.UnprojectPosition(world);
            return vp * _sceneContainer.Size / new Vector2(Math.Max(1, _sceneViewport.Size.X), Math.Max(1, _sceneViewport.Size.Y));
        }

        var window = GetWindow();
        window.Mode = Window.ModeEnum.Windowed;
        window.ContentScaleFactor = 1;
        window.Size = new Vector2I(1440, 900);
        ApplyResponsiveLayout();
        await Settle(6);

        // 1. Left Rail tabs + Scene tab + Cameras Storyboard strip + Compact/Expanded Library Filters
        _tabs["Scene"].EmitSignal(BaseButton.SignalName.Pressed);
        await Settle();
        Check(_category == "Scene" && _sceneBackground != null && _sceneBrightnessSlider != null, "Clicking Scene rail tab opens expanded lighting & background panel");
        int beforeLight = _entries.Count;
        var addPointBtn = Descendants(_library).OfType<Button>().First(b => b.Text == "+ Point light");
        addPointBtn.EmitSignal(BaseButton.SignalName.Pressed);
        await Settle();
        Check(_entries.Count == beforeLight + 1 && _selected != null && IsSceneLightKind(_selected.Data.Kind), "Clicking + Point light in Scene tab creates and selects a light");
        await Snap("01-scene-tab.png");

        _tabs["Cameras"].EmitSignal(BaseButton.SignalName.Pressed);
        await Settle();
        Check(_cameraStripButtons.Count == _cameras.Count && _cameras.Count >= 2, "Cameras tab shows live storyboard cards for all scene cameras");
        var camB = _cameras[1];
        var camBCard = _cameraStripButtons.First(x => x.Id == camB.Id).Card;
        camBCard.EmitSignal(BaseButton.SignalName.Pressed);
        await Settle();
        Check(ActiveCameraId == camB.Id && _selectedCamera == camB && camBCard.ButtonPressed, "Clicking a camera card activates it and updates storyboard highlight");
        await Snap("02-cameras-storyboard.png");
        SelectCamera(_cameras[0]);
        Check(_cameraStripButtons.First(x => x.Id == _cameras[0].Id).Card.ButtonPressed && !camBCard.ButtonPressed, "Switching camera externally live-updates Cameras storyboard strip");

        _tabs["Models"].EmitSignal(BaseButton.SignalName.Pressed);
        await Settle();
        Check(_libraryFilterToggle != null && _libraryFilterDrawer != null && !_libraryFilterDrawer.Visible, "Compact library collapses filter drawer by default");
        _libraryFilterToggle!.EmitSignal(BaseButton.SignalName.Pressed);
        await Settle();
        Check(_libraryFilterDrawer!.Visible && _libraryFilterDrawer.GetChildren().OfType<OptionButton>().Count() >= 3, "Clicking Filters opens full-width stacked dropdowns in compact mode");
        ToggleLibrarySize();
        await Settle();
        Check(_libraryExpanded && _libraryFilterDrawer.GetChildren().OfType<HBoxContainer>().Count() == 2, "Expanding library re-layouts filters into 2x2 paired rows cleanly");
        ToggleLibrarySize();
        await Settle();
        Check(!_libraryExpanded && _libraryFilterDrawer.GetChildren().OfType<OptionButton>().Count() >= 3, "Collapsing library restores stacked compact filter rows (no truncation)");
        _libraryFilterToggle.EmitSignal(BaseButton.SignalName.Pressed);
        await Settle();

        // 2. 3D Compass real clicks & Overlays sync & Maya/Blender/GoPrevis mouse navigation
        var axes = ComputeCompassAxes(_sceneContainer.Size);
        var topAxis = axes.First(a => a.Id == "+Y");
        SendViewportEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = topAxis.Screen });
        SendViewportEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = topAxis.Screen });
        await Settle();
        Check(_editorCamera.Projection == Camera3D.ProjectionType.Orthogonal && EditorViewPreset == "Top", "Clicking +Y on 3D Compass switches to Top orthographic view");

        var projPos = CompassProjPillRect(_sceneContainer.Size).GetCenter();
        SendViewportEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = projPos });
        SendViewportEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = projPos });
        await Settle();
        Check(_editorCamera.Projection == Camera3D.ProjectionType.Perspective, "Clicking ORTHO pill under Compass switches in-place to Perspective");

        var camPillPos = CompassCamPillRect(_sceneContainer.Size).GetCenter();
        SendViewportEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = camPillPos });
        SendViewportEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = camPillPos });
        await Settle();
        Check(_pilot && !_viewportCompass!.Visible, "Clicking CAM pill enters camera view and hides 3D Compass");
        SendKey(Key.Kp0);
        await Settle();
        Check(!_pilot && _viewportCompass!.Visible, "Numpad 0 exits camera view and restores 3D Compass");

        // Overlays sync check
        ChangeSceneSetting(s => s.ShowRuleOfThirds = true);
        var ovlPopup = _viewportOverlaysMenu!.GetPopup();
        Check(ovlPopup.IsItemChecked(ovlPopup.GetItemIndex(4)), "Overlays menu checkboxes stay live-synced with scene settings");
        ChangeSceneSetting(s => s.ShowRuleOfThirds = false);

        // Navigation Presets: Maya Alt+LMB orbit, Alt+MMB pan (NOT zoom!), Alt+RMB zoom (NOT context menu!)
        SetEditorAxisView("Perspective");
        SetNavigationPreset("Maya");
        var testBox = AddObject("box", new Vector3(0, 0.5f, 0), "NavTestBox");
        Select(testBox);
        SetTransformTool(TransformToolMode.Move);
        await Settle();
        var boxScreen = ProjectWorldToViewport(testBox.Node.GlobalPosition);
        float yawBefore = _yaw; var boxBefore = testBox.Node.GlobalPosition;
        SendViewportEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, AltPressed = true, Position = boxScreen });
        SendViewportEvent(new InputEventMouseMotion { Position = boxScreen + new Vector2(40, 0), Relative = new Vector2(40, 0), AltPressed = true });
        SendViewportEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, AltPressed = true, Position = boxScreen + new Vector2(40, 0) });
        Check(Math.Abs(_yaw - yawBefore) > 0.1f && testBox.Node.GlobalPosition.DistanceTo(boxBefore) < 0.001f, "Maya Alt+LMB orbits even over active gizmo without moving the object");

        var targetBefore = _orbitTarget; float distBefore = _distance;
        SendViewportEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Middle, Pressed = true, AltPressed = true, Position = new Vector2(300, 300) });
        SendViewportEvent(new InputEventMouseMotion { Position = new Vector2(340, 300), Relative = new Vector2(40, 0), AltPressed = true });
        SendViewportEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Middle, Pressed = false, AltPressed = true, Position = new Vector2(340, 300) });
        Check(_orbitTarget.DistanceTo(targetBefore) > 0.05f && Math.Abs(_distance - distBefore) < 0.001f, "Maya Alt+MMB pans camera instead of zooming");

        distBefore = _distance;
        SendViewportEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = true, AltPressed = true, Position = new Vector2(300, 300) });
        SendViewportEvent(new InputEventMouseMotion { Position = new Vector2(300, 340), Relative = new Vector2(0, 40), AltPressed = true });
        SendViewportEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = false, AltPressed = true, Position = new Vector2(300, 340) });
        Check(Math.Abs(_distance - distBefore) > 0.2f && (_viewportContextMenu == null || !_viewportContextMenu.Visible), "Maya Alt+RMB zooms smoothly without opening context menu");

        SetNavigationPreset("Blender");
        yawBefore = _yaw;
        SendViewportEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Middle, Pressed = true, Position = new Vector2(300, 300) });
        SendViewportEvent(new InputEventMouseMotion { Position = new Vector2(340, 300), Relative = new Vector2(40, 0) });
        SendViewportEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Middle, Pressed = false, Position = new Vector2(340, 300) });
        Check(Math.Abs(_yaw - yawBefore) > 0.1f, "Blender MMB orbits cleanly");

        SetNavigationPreset("GoPrevis");
        SetEditorAxisView("Perspective");
        await Settle();

        // 3. Gizmo W/E/R/Q + World/Local + Snap + Floor Drag + Reset
        Select(testBox);
        SendKey(Key.W);
        await Settle();
        Check(_transformTool == TransformToolMode.Move && ObjectGizmoVisible, "W key switches to Move tool with persistent 3D gizmo");
        await Snap("03-move-gizmo-world-local.png");

        // Test Local X drag on 45-degree rotated object
        testBox.Data.Rotation = new float[] { 0, 45, 0 };
        testBox.Node.RotationDegrees = new Vector3(0, 45, 0);
        if (!_gizmoLocalSpace) _gizmoSpaceButton.EmitSignal(BaseButton.SignalName.Pressed);
        await Settle();
        var originWorld = testBox.Node.GlobalPosition;
        var axisEndWorld = originWorld + ObjectGizmoActiveAxis(testBox.Node, 0) * ObjectGizmoWorldLength(originWorld) * 0.7f;
        var dragFrom = ProjectWorldToViewport(axisEndWorld);
        var dragTo = ProjectWorldToViewport(originWorld + ObjectGizmoActiveAxis(testBox.Node, 0) * (ObjectGizmoWorldLength(originWorld) * 0.7f + 1.2f));
        SendViewportEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = dragFrom });
        SendViewportEvent(new InputEventMouseMotion { Position = dragTo, Relative = dragTo - dragFrom });
        SendViewportEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = dragTo });
        await Settle();
        var movedDelta = testBox.Node.GlobalPosition - originWorld;
        Check(Math.Abs(movedDelta.X) > 0.2f && Math.Abs(movedDelta.Z) > 0.2f, "Local X Move gizmo moves rotated object diagonally along its local X axis");
        _gizmoSpaceButton.EmitSignal(BaseButton.SignalName.Pressed); // back to World

        SendKey(Key.E); Check(_transformTool == TransformToolMode.Rotate, "E key activates Rotate gizmo");
        SendKey(Key.R); Check(_transformTool == TransformToolMode.Scale, "R key activates Scale gizmo");
        SendKey(Key.Q); Check(_transformTool == TransformToolMode.Arrange, "Q key returns to Arrange floor-drag mode");

        // Direct floor drag in Arrange mode (click solid center of box!)
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        var boxCenterWorld = testBox.Node.GlobalPosition + new Vector3(0, 0.5f, 0);
        var arrangeFrom = ProjectWorldToViewport(boxCenterWorld);
        var arrangeTo = arrangeFrom + new Vector2(45, 10);
        var posBeforeFloor = testBox.Node.GlobalPosition;
        SendViewportEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = arrangeFrom });
        SendViewportEvent(new InputEventMouseMotion { Position = arrangeTo, Relative = arrangeTo - arrangeFrom });
        SendViewportEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = arrangeTo });
        await Settle();
        Check(testBox.Node.GlobalPosition.DistanceTo(posBeforeFloor) > 0.1f && Math.Abs(testBox.Node.GlobalPosition.Y - posBeforeFloor.Y) < 0.002f, $"Direct Arrange floor drag translates smoothly across XZ plane keeping Y fixed (sel={_selected?.Data.Name ?? _selectedCamera?.Name ?? "none"}, before={posBeforeFloor}, after={testBox.Node.GlobalPosition})");

        // 4. Short RMB context menu over 3D object (routed through _Input THEN ViewportInput!)
        var rmbPos = ProjectWorldToViewport(testBox.Node.GlobalPosition + new Vector3(0, 0.5f, 0));
        SendViewportEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = true, Position = rmbPos });
        SendViewportEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = false, Position = rmbPos });
        await Settle();
        Check(_viewportContextMenu != null && _viewportContextMenu.Visible, "Short RMB click in 3D viewport opens context menu reliably");
        await Snap("04-viewport-rmb-menu.png");
        _viewportContextMenu!.Hide();

        // Long RMB drag orbits and does NOT open context menu
        yawBefore = _yaw;
        SendViewportEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = true, Position = new Vector2(400, 300) });
        SendViewportEvent(new InputEventMouseMotion { Position = new Vector2(450, 300), Relative = new Vector2(50, 0) });
        SendViewportEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = false, Position = new Vector2(450, 300) });
        await Settle();
        Check(Math.Abs(_yaw - yawBefore) > 0.1f && !_viewportContextMenu.Visible, "Long RMB drag orbits viewport without triggering context menu");

        // 5. Real Shift+Click Multi-Selection + Group Floor Drag with Auto-Key (Schema-14 persistence!)
        SetEditorAxisView("Perspective");
        var mA = AddObject("box", new Vector3(-1.2f, 0.5f, 1.0f), "GroupA");
        var mB = AddObject("box", new Vector3(1.2f, 0.5f, 1.0f), "GroupB");
        await Settle(3);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        Select(mA);
        var posB = ProjectWorldToViewport(mB.Node.GlobalPosition + new Vector3(0, 0.5f, 0));
        SendViewportEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, ShiftPressed = true, Position = posB });
        SendViewportEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, ShiftPressed = true, Position = posB });
        await Settle();
        Check(_multiSelectedIds.Count == 2 && _multiSelectedIds.Contains(mA.Data.Id) && _multiSelectedIds.Contains(mB.Data.Id), "Real Shift+Click in 3D viewport multi-selects two objects");

        // Enable Auto Key via transport button and group-drag both!
        SetTime(1.0);
        _autoKeyButton!.EmitSignal(BaseButton.SignalName.Pressed);
        Check(_autoKey && _autoKeyButton.ButtonPressed, "Clicking Auto key button in transport enables red recording state");
        var mAStart = mA.Node.GlobalPosition;
        var mBStart = mB.Node.GlobalPosition;
        var dragGroupFrom = ProjectWorldToViewport(mB.Node.GlobalPosition + new Vector3(0, 0.5f, 0));
        var dragGroupTo = dragGroupFrom + new Vector2(45, 0);
        SendViewportEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = dragGroupFrom });
        SendViewportEvent(new InputEventMouseMotion { Position = dragGroupTo, Relative = dragGroupTo - dragGroupFrom });
        SendViewportEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = dragGroupTo });
        await Settle();
        var deltaB = mB.Node.GlobalPosition - mBStart;
        var deltaA = mA.Node.GlobalPosition - mAStart;
        Check(deltaB.Length() > 0.1f && (deltaA - deltaB).Length() < 0.05f, "Group Arrange drag translates all multi-selected objects together");
        SetTime(0.0); SetTime(1.0);
        Check(mA.Node.GlobalPosition.DistanceTo(mAStart + deltaA) < 0.05f, "Multi-selected secondary object persists Auto-keyed position across timeline scrub");
        _autoKeyButton.EmitSignal(BaseButton.SignalName.Pressed); // turn off Auto key

        // 6. Outliner Search, Lock Protection against real Viewport click, and Space key while Outliner focused
        _outlinerSearch!.Text = "GroupA";
        _outlinerSearch.EmitSignal(LineEdit.SignalName.TextChanged, "GroupA");
        await Settle();
        Check(OutlinerItemCount == 1, "Outliner search filters scene tree live");
        _outlinerSearch.Text = "";
        _outlinerSearch.EmitSignal(LineEdit.SignalName.TextChanged, "");
        await Settle();

        ToggleObjectLocked(mA);
        Select(null);
        await Settle();
        var lockedScreen = ProjectWorldToViewport(mA.Node.GlobalPosition);
        SendViewportEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = lockedScreen });
        SendViewportEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = lockedScreen });
        await Settle();
        Check(_selected != mA, "Locked object cannot be accidentally selected or dragged in 3D viewport");
        UnlockAllSceneItems();

        _outliner.GrabFocus();
        await Settle();
        _outliner._GuiInput(new InputEventKey { Keycode = Key.Space, Pressed = true });
        Check(_playing, "Pressing Space while Outliner has focus plays timeline instead of being swallowed");
        _outliner._GuiInput(new InputEventKey { Keycode = Key.Space, Pressed = true });
        Check(!_playing, "Pressing Space again pauses timeline cleanly");

        // 7. Transport Frame Step, Key Jump, Timecode <-> Frame toggle, Command Palette (Ctrl+K)
        SetTime(0);
        StepFrame(3);
        Check(Math.Abs(_time - 3.0 / _fps) < 0.002, "StepFrame advances cleanly by frames");
        _timeDisplayButton!.EmitSignal(BaseButton.SignalName.Pressed);
        Check(_showFrameCounter && _timeDisplayButton.Text.Contains("003", StringComparison.Ordinal), "Clicking time display toggles to live frame counter");
        _timeDisplayButton.EmitSignal(BaseButton.SignalName.Pressed);
        Select(mA); SetTime(0); JumpToAdjacentKey(1);
        Check(Math.Abs(_time - 1.0) < 0.02, "Next key button jumps directly to keyed frame at 1.0 s");

        SendKey(Key.K, ctrl: true);
        await Settle();
        Check(_commandPaletteWindow != null && _commandPaletteWindow.Visible, "Ctrl+K opens Command Palette");
        _commandPaletteInput!.Text = "Camera workspace";
        RefreshCommandPaletteList("Camera workspace");
        await Snap("05-command-palette.png");
        ExecuteSelectedPaletteCommand();
        await Settle(4);
        Check(!_commandPaletteWindow!.Visible && _workspacePreset == "Camera", "Running a Command Palette entry switches workspace and closes palette");
        await Snap("06-workspace-camera-dual.png");

        // Verify workspace survives window resize!
        ApplyResponsiveLayout();
        await Settle();
        Check(_workspacePreset == "Camera" && _layoutInspectorDock.CustomMinimumSize.X >= 320, "Camera Dual-View workspace survives responsive resize");

        ApplyWorkspacePreset("Animate");
        await Snap("07-workspace-animate.png");
        ApplyWorkspacePreset("Layout");
        await Settle();

        // 8. Pose Helpers (Mirror L/R + Reset joint + Foot pins visual)
        var actor = _entries.First(e => e.Node is RiggedActor);
        Select(actor); FrameSelected(); SetTime(0.5);
        StartPoseEditing();
        SelectPoseBone("LeftUpperArm");
        EditPoseNumber(() => UpdatePoseBoneRotation(new Vector3(30, 20, -15)));
        _poseViewportHoverBone = "RightHand";
        await Snap("08-pose-helpers.png");
        MirrorSelectedPoseLeftRight();
        Check(actor.Data.PoseCorrections.Bones.ContainsKey("RightUpperArm"), "Mirror L/R mirrors arm pose cleanly");
        SelectPoseBone("RightUpperArm");
        ResetSelectedPoseJoint();
        Check(PoseCorrectionRuntime.EvaluateRotation(actor.Data.PoseCorrections.Bones["RightUpperArm"], _time).AngleTo(Quaternion.Identity) < 0.01f, "Reset joint zeros only selected bone");
        StopPoseEditing();

        // 9. Preferences Dialog open & visual check
        OpenPreferencesDialog();
        await Snap("09-preferences.png");
        foreach (var dlg in GetChildren().OfType<AcceptDialog>().Where(d => d.Title.Contains("Preferences"))) dlg.QueueFree();

        File.WriteAllText(Path.Combine(folder, "report.json"), JsonSerializer.Serialize(new { status = "passed", checks, bugs }, _json));
        GD.Print($"UX_CLICKTHROUGH_OK checks={checks} output={folder}");
        return checks;
    }
}
