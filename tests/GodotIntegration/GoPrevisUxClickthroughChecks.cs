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
            GetViewport().PushInput(ev);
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

        // 1B. Real GUI Mouse Drag-and-Drop from Library into 3D Viewport
        {
            var gridRect = _libraryGrid!.GetGlobalRect();
            var itemRect = _libraryGrid.GetItemRect(0);
            var startPos = gridRect.Position + itemRect.GetCenter();
            var dropPos = _sceneContainer.GetGlobalRect().GetCenter();
            int beforeDrag = _entries.Count;
            var vp = GetViewport();
            vp.PushInput(new InputEventMouseMotion { Position = startPos, GlobalPosition = startPos });
            await Settle(1);
            vp.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = startPos, GlobalPosition = startPos, ButtonMask = MouseButtonMask.Left });
            await Settle(1);
            bool startedDrag = false;
            for (int step = 1; step <= 8; step++)
            {
                float t = step / 8f;
                var pos = startPos.Lerp(dropPos, t);
                var prev = startPos.Lerp(dropPos, (step - 1) / 8f);
                vp.PushInput(new InputEventMouseMotion { Position = pos, GlobalPosition = pos, Relative = pos - prev, ButtonMask = MouseButtonMask.Left });
                await Settle(1);
                if (vp.GuiIsDragging()) startedDrag = true;
            }
            vp.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = dropPos, GlobalPosition = dropPos });
            await Settle(4);
            Check(startedDrag, "Mouse dragging an item from the Library grid initiates Godot GUI drag");
            Check(_entries.Count == beforeDrag + 1 && _selected != null, "Dropping a dragged Library model onto the 3D viewport spawns and selects it");
            // Clean up dropped model so baseline scene count stays tidy
            if (_entries.Count == beforeDrag + 1) Undo();
            await Settle(2);
            vp.GuiReleaseFocus();
        }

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

        // 6. Outliner full-height tab, Search, Lock Protection against real Viewport click, and Space key while Outliner focused
        _tabs["Outliner"].EmitSignal(BaseButton.SignalName.Pressed);
        await Settle();
        Check(_layoutOutlinerSection.Visible && !_layoutLibrarySection.Visible && _outliner.Size.Y >= 400, $"Outliner opens as dedicated full-height tab (height={_outliner.Size.Y:0})");
        Check(_layoutLibraryDock.Size.X >= 235, $"Left dock starts ~20% wider by default (width={_layoutLibraryDock.Size.X:0})");
        await Snap("10-full-height-outliner.png");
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

        // 10. Viewport Marquee Box Selection, Shared Group Centroid Pivot (Move/Rotate/Scale/AutoKey/Undo), and Group Frame (F)
        SetNavigationPreset("GoPrevis");
        SetTransformTool(TransformToolMode.Arrange);
        // Hide existing scene entries temporarily? No, place 4 test cubes cleanly in an open area and aim working camera straight at them!
        var g1 = AddObject("box", new Vector3(-2f, 0.5f, 12f), "GroupBoxA");
        var g2 = AddObject("box", new Vector3(2f, 0.5f, 12f), "GroupBoxB");
        var g3 = AddObject("box", new Vector3(0f, 0.5f, 14f), "GroupBoxC");
        var gOut = AddObject("box", new Vector3(11f, 0.5f, 12f), "GroupBoxOutside");
        _orbitTarget = new Vector3(0f, 0.5f, 12.5f);
        _yaw = 0f; _pitch = 0.55f; _distance = 13f;
        UpdateOrbit();
        await Settle(4);

        var p1 = ProjectWorldToViewport(g1.Node.GlobalPosition);
        var p2 = ProjectWorldToViewport(g2.Node.GlobalPosition);
        var p3 = ProjectWorldToViewport(g3.Node.GlobalPosition);
        var pOut = ProjectWorldToViewport(gOut.Node.GlobalPosition);
        var boxMin = p1.Min(p2).Min(p3) - new Vector2(36, 36);
        var boxMax = p1.Max(p2).Max(p3) + new Vector2(36, 36);
        // Start drag from empty corner outside all objects
        var marqueeStart = new Vector2(Math.Max(14, boxMin.X), Math.Max(14, boxMin.Y));
        var marqueeEnd = new Vector2(Math.Min(_sceneContainer.Size.X - 14, boxMax.X), Math.Min(_sceneContainer.Size.Y - 14, boxMax.Y));

        Select(null);
        SendViewportEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = marqueeStart });
        SendViewportEvent(new InputEventMouseMotion { Position = marqueeEnd, Relative = marqueeEnd - marqueeStart, ButtonMask = MouseButtonMask.Left });
        await Settle(2);
        Check(_viewportMarqueeActive, "Dragging LMB on empty viewport space activates live marquee box selection");
        await Snap("11-marquee-active.png");
        SendViewportEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = marqueeEnd });
        await Settle(2);
        Check(_multiSelectedIds.Contains(g1.Data.Id) && _multiSelectedIds.Contains(g2.Data.Id) && _multiSelectedIds.Contains(g3.Data.Id) && !_multiSelectedIds.Contains(gOut.Data.Id),
            "Marquee box selects every object inside the viewport rectangle and ignores objects outside");

        // Verify Shift+Marquee adds gOut to the selection
        var addStart = pOut - new Vector2(35, 35);
        var addEnd = pOut + new Vector2(35, 35);
        SendViewportEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, ShiftPressed = true, Position = addStart });
        SendViewportEvent(new InputEventMouseMotion { Position = addEnd, Relative = addEnd - addStart, ShiftPressed = true, ButtonMask = MouseButtonMask.Left });
        SendViewportEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, ShiftPressed = true, Position = addEnd });
        await Settle(2);
        Check(_multiSelectedIds.Contains(g1.Data.Id) && _multiSelectedIds.Contains(gOut.Data.Id), "Shift + Marquee adds newly boxed objects to the existing group selection");

        // Verify temporary group centroid pivot computes and updates immediately when selection changes
        SelectEntries(new[] { g1, g2, g3 });
        await Settle(2);
        var expectedPivot3 = (g1.Node.GlobalTransform * PreparedEntryBounds(g1).GetCenter()
            + g2.Node.GlobalTransform * PreparedEntryBounds(g2).GetCenter()
            + g3.Node.GlobalTransform * PreparedEntryBounds(g3).GetCenter()) / 3f;
        Check(HasMultiObjectSelection && ObjectGizmoPivotWorld().DistanceTo(expectedPivot3) < 0.05f,
            "Selected group creates a temporary shared pivot at the group's centroid");

        SelectEntries(new[] { g1, g2 });
        await Settle(2);
        var expectedPivot2 = (g1.Node.GlobalTransform * PreparedEntryBounds(g1).GetCenter()
            + g2.Node.GlobalTransform * PreparedEntryBounds(g2).GetCenter()) / 2f;
        Check(ObjectGizmoPivotWorld().DistanceTo(expectedPivot2) < 0.05f && expectedPivot2.DistanceTo(expectedPivot3) > 0.4f,
            "Changing group selection immediately recalculates the temporary shared pivot");

        Select(g1);
        await Settle(1);
        Check(!HasMultiObjectSelection && ObjectGizmoPivotWorld().DistanceTo(g1.Node.GlobalPosition) < 0.01f,
            "Selecting a single object removes the temporary group pivot");

        // Re-select symmetric pair (g1 at x=-2, g2 at x=+2, z=12) and test Group Move, Group Rotate, Group Scale + AutoKey + Undo
        SelectEntries(new[] { g1, g2 });
        SetTransformTool(TransformToolMode.Rotate);
        await Settle(2);
        await Snap("12-group-centroid-pivot.png");

        // Group Move (+1.5m along X)
        var g1BeforeMove = g1.Node.GlobalPosition;
        var g2BeforeMove = g2.Node.GlobalPosition;
        BeginSceneTransformGesture(); BeginMultiTransformCapture();
        ApplyMultiGroupTranslation(new Vector3(1.5f, 0f, 0f));
        EndMultiTransformCapture(); EndSceneTransformGesture();
        await Settle(2);
        Check(Math.Abs(g1.Node.GlobalPosition.X - (g1BeforeMove.X + 1.5f)) < 0.02f
            && Math.Abs(g2.Node.GlobalPosition.X - (g2BeforeMove.X + 1.5f)) < 0.02f
            && Math.Abs(g1.Data.Position[0] - (g1BeforeMove.X + 1.5f)) < 0.02f
            && Math.Abs(g2.Data.Position[0] - (g2BeforeMove.X + 1.5f)) < 0.02f,
            "Group Move translates every object and writes individual per-object Position values");

        // Group Rotate (+90° around Y about shared centroid!)
        var pivotBeforeRot = GroupSelectionPivotWorld();
        var g1BeforeRot = g1.Node.GlobalPosition;
        var g2BeforeRot = g2.Node.GlobalPosition;
        BeginSceneTransformGesture(); BeginMultiTransformCapture();
        ApplyMultiGroupRotation(Vector3.Up, Mathf.Pi / 2f);
        EndMultiTransformCapture(); EndSceneTransformGesture();
        await Settle(2);
        // After +90 deg CCW around Y: (-2, 0, 0) -> (0, 0, +2) and (+2, 0, 0) -> (0, 0, -2) relative to pivot!
        Check(Math.Abs(g1.Node.GlobalPosition.X - pivotBeforeRot.X) < 0.05f
            && Math.Abs(g2.Node.GlobalPosition.X - pivotBeforeRot.X) < 0.05f
            && Math.Abs((g1.Node.GlobalPosition.Z - g2.Node.GlobalPosition.Z) - 4f) < 0.08f
            && Math.Abs(Mathf.Wrap(g1.Data.Rotation[1] - 90f, -180f, 180f)) < 1.5f
            && Math.Abs(Mathf.Wrap(g2.Data.Rotation[1] - 90f, -180f, 180f)) < 1.5f,
            "Group Rotate orbits every object around the shared centroid and writes individual Position and Rotation values");

        // Group Scale (uniform 2x around shared centroid!)
        float distBeforeScale = g1.Node.GlobalPosition.DistanceTo(g2.Node.GlobalPosition);
        BeginSceneTransformGesture(); BeginMultiTransformCapture();
        ApplyMultiGroupScale(Vector3.Right, 2.0f, uniform: true);
        EndMultiTransformCapture(); EndSceneTransformGesture();
        await Settle(2);
        float distAfterScale = g1.Node.GlobalPosition.DistanceTo(g2.Node.GlobalPosition);
        Check(Math.Abs(distAfterScale - distBeforeScale * 2f) < 0.1f
            && Math.Abs(g1.Data.Scale[0] - 2f) < 0.05f && Math.Abs(g2.Data.Scale[0] - 2f) < 0.05f,
            "Group Scale expands spacing around the shared centroid and writes individual per-object Scale values");

        // Undo restores group scale in one step AND preserves multi-selection!
        Undo();
        await Settle(2);
        var g1AfterUndo = _entries.First(e => e.Data.Id == g1.Data.Id);
        var g2AfterUndo = _entries.First(e => e.Data.Id == g2.Data.Id);
        Check(Math.Abs(g1AfterUndo.Data.Scale[0] - 1f) < 0.05f && Math.Abs(g2AfterUndo.Data.Scale[0] - 1f) < 0.05f
            && _multiSelectedIds.Contains(g1.Data.Id) && _multiSelectedIds.Contains(g2.Data.Id),
            "Undo reverses group transform cleanly in one step and preserves the group selection");

        // Group AutoKey writes individual PropertyAnimation keys for all objects in the group!
        SetAutoKey(true);
        SetTime(1.5);
        BeginSceneTransformGesture(); BeginMultiTransformCapture();
        ApplyMultiGroupRotation(Vector3.Up, Mathf.DegToRad(30f));
        EndMultiTransformCapture(); EndSceneTransformGesture();
        SetAutoKey(false);
        await Settle(2);
        Check(g1AfterUndo.Data.PropertyAnimation.Channels.ContainsKey("Transform.Rotation.Y")
            && g2AfterUndo.Data.PropertyAnimation.Channels.ContainsKey("Transform.Rotation.Y")
            && g1AfterUndo.Data.PropertyAnimation.Channels["Transform.Rotation.Y"].Keys.Any(k => Math.Abs(k.Time - 1.5) < 0.02)
            && g2AfterUndo.Data.PropertyAnimation.Channels["Transform.Rotation.Y"].Keys.Any(k => Math.Abs(k.Time - 1.5) < 0.02),
            "Group Rotate with Auto Key records individual animation keyframes for every object in the group");

        // Frame Selected Group (F) frames the entire group!
        var fLeft = AddObject("box", new Vector3(-7f, 0.5f, 22f), "FrameLeft");
        var fRight = AddObject("box", new Vector3(7f, 0.5f, 22f), "FrameRight");
        Select(fLeft);
        FrameSelected();
        await Settle(2);
        float singleDist = _distance;
        SelectEntries(new[] { fLeft, fRight });
        FrameSelected();
        await Settle(2);
        var leftProj = ProjectWorldToViewport(fLeft.Node.GlobalPosition);
        var rightProj = ProjectWorldToViewport(fRight.Node.GlobalPosition);
        var vpBounds = new Rect2(Vector2.Zero, _sceneContainer.Size);
        Check(Math.Abs(_orbitTarget.X) < 0.2f && _distance > singleDist + 6f
            && vpBounds.HasPoint(leftProj) && vpBounds.HasPoint(rightProj),
            "Frame (F) on a selected group centers on the full group bounds and fits every selected object inside the viewport");
        SetTransformTool(TransformToolMode.Arrange);

        // 11. Animation Curve & Timeline Pro Workflow: Global U toggle, Strict Graph Selection, Alt+Click on exact curve, Group Bounding-Box Scaling, Cross-Parameter Ctrl+C/V
        {
            var curveBox = AddObject("box", new Vector3(0, 1, 0), "CurveBox");
            string cid = curveBox.Data.Id;
            Select(curveBox);
            SetTime(0);
            var chX = AnimationBindings(cid).Single(b => b.Path == "Transform.Position.X");
            var chY = AnimationBindings(cid).Single(b => b.Path == "Transform.Position.Y");
            var chZ = AnimationBindings(cid).Single(b => b.Path == "Transform.Position.Z");
            var chRotY = AnimationBindings(cid).Single(b => b.Path == "Transform.Rotation.Y");
            var chScaleY = AnimationBindings(cid).Single(b => b.Path == "Transform.Scale.Y");
            // chX: genuinely animated (3 varying keys)
            PropertyCurveRuntime.Upsert(chX.EnsureCurve(), 0, 0);
            PropertyCurveRuntime.Upsert(chX.EnsureCurve(), 2, 4);
            PropertyCurveRuntime.Upsert(chX.EnsureCurve(), 4, 2);
            // chY: 1 static key (changed value only, NOT animated!)
            PropertyCurveRuntime.Upsert(chY.EnsureCurve(), 0, 1.5);
            // chZ: 2 identical flat keys (constant value, NOT animated!)
            PropertyCurveRuntime.Upsert(chZ.EnsureCurve(), 0, 3.0);
            PropertyCurveRuntime.Upsert(chZ.EnsureCurve(), 2, 3.0);
            // chRotY: genuinely animated (well separated from chX vertically!)
            PropertyCurveRuntime.Upsert(chRotY.EnsureCurve(), 0, 20);
            PropertyCurveRuntime.Upsert(chRotY.EnsureCurve(), 2, 40);
            PropertyCurveRuntime.Upsert(chRotY.EnsureCurve(), 4, 30);

            // Global U works from viewport focus (without clicking timeline first!) and reveals ONLY genuinely animated channels
            SetAnimationWorkspaceMode("Dope sheet");
            ClearTimelinePropertyReveal();
            _animationExpanded.Clear();
            _animationSelectedChannels.Clear();
            _animationSearch!.Text = "";
            RefreshAnimationWorkspace();
            await Settle(3);
            GetViewport().GuiReleaseFocus();
            _timelineLastPropertyKey = Key.None;
            SendKey(Key.U);
            await Settle(3);
            var revealedPaths = _animationRows.Where(r => !r.IsGroup).SelectMany(AnimationRowChannels).Select(b => b.Path).ToArray();
            Check(revealedPaths.Length == 2 && revealedPaths.Contains("Transform.Position.X") && revealedPaths.Contains("Transform.Rotation.Y"),
                "Pressing U globally expands ONLY genuinely animated properties (hides static 1-key and flat-constant channels)");

            // Second U press collapses them cleanly
            _timelineLastPropertyKey = Key.None;
            SendKey(Key.U);
            await Settle(3);
            Check(!_animationRows.Any(r => !r.IsGroup && r.TargetId == cid),
                "Pressing U a second time collapses revealed animated tracks cleanly");

            // Reveal again so rows are expanded, then switch to Graph mode
            _timelineLastPropertyKey = Key.None;
            SendKey(Key.U);
            await Settle(3);
            _animationSelectedChannels.Clear();
            SetAnimationWorkspaceMode("Graph");
            await Settle(3);
            Check(_animationGraph!.Channels.Count == 0,
                "Graph Editor never auto-dumps unselected curves when entering Graph mode");

            // Clicking group header in Graph hierarchy does NOT dump all child curves
            var groupRowRect = _animationHierarchy!.GroupRowRect(cid, 0);
            _animationHierarchy._GuiInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = groupRowRect.GetCenter() + new Vector2(30, 0) });
            await Settle(2);
            Check(_animationGraph.Channels.Count == 0, "Clicking an object group header in Graph tree does not flood the Graph with all parameters");
            // Re-expand CurveBox via U
            _timelineLastPropertyKey = Key.None;
            SendKey(Key.U);
            if (_timelinePropertyReveal != TimelinePropertyReveal.Animated) { _timelineLastPropertyKey = Key.None; SendKey(Key.U); }
            await Settle(2);

            // Single-click leaf selects ONLY 1 curve; plain click another switches to ONLY that 1; Shift+click adds second curve!
            var rowXRect = _animationHierarchy.RowRect(chX.Identity);
            var rowRotYRect = _animationHierarchy.RowRect(chRotY.Identity);
            _animationHierarchy._GuiInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = new Vector2(60, rowXRect.GetCenter().Y) });
            await Settle(2);
            Check(_animationGraph.Channels.Count == 1 && _animationGraph.Channels[0].Identity == chX.Identity,
                "Single-clicking a parameter displays ONLY that single curve in the Graph");

            _animationHierarchy._GuiInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = new Vector2(60, rowRotYRect.GetCenter().Y) });
            await Settle(2);
            Check(_animationGraph.Channels.Count == 1 && _animationGraph.Channels[0].Identity == chRotY.Identity,
                "Clicking another parameter without Shift switches Graph to ONLY that parameter");

            _animationHierarchy._GuiInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, ShiftPressed = true, Position = new Vector2(60, rowXRect.GetCenter().Y) });
            await Settle(3);
            _animationGraph.FitCurves();
            await Settle(3);
            Check(_animationGraph.Channels.Count == 2 && _animationGraph.Channels.Any(c => c.Identity == chX.Identity) && _animationGraph.Channels.Any(c => c.Identity == chRotY.Identity),
                "Shift+clicking adds a second parameter curve for intentional multi-curve comparison");
            await Snap("13-graph-multi-curve-legend.png");

            // Alt+Click directly on the second curve (chRotY at t = 1.0 s -> value 30) inserts key ONLY on chRotY, NOT chX!
            int xCountBeforeAlt = chX.Curve()!.Keys.Count;
            int rotYCountBeforeAlt = chRotY.Curve()!.Keys.Count;
            var kRot0 = _animationGraph.KeyScreenPoint(chRotY.Identity, chRotY.Curve()!.Keys[0].Id);
            var kRot2 = _animationGraph.KeyScreenPoint(chRotY.Identity, chRotY.Curve()!.Keys[1].Id);
            var onRotYMid = (kRot0 + kRot2) * 0.5f;
            _animationGraph._GuiInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, AltPressed = true, Position = onRotYMid });
            _animationGraph._Input(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = _animationGraph.GetGlobalTransformWithCanvas() * onRotYMid });
            await Settle(2);
            Check(chRotY.Curve()!.Keys.Count == rotYCountBeforeAlt + 1 && chX.Curve()!.Keys.Count == xCountBeforeAlt,
                "Alt+Click directly on a specific curve inserts a keyframe on that exact curve (not always channel 0)");

            // Isolate chX, select all keys (Ctrl+A), verify Group Bounding Box appears and scales Time & Value!
            _animationHierarchy._GuiInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = new Vector2(60, rowXRect.GetCenter().Y) });
            await Settle(3);
            _animationGraph.FitCurves();
            await Settle(2);
            _animationGraph.GrabFocus();
            _animationGraph._GuiInput(new InputEventKey { Keycode = Key.A, Pressed = true, CtrlPressed = true });
            await Settle(2);
            var grpBox = _animationGraph.GroupBoxRect();
            Check(_animationGraph.SelectedKeyCount == 3 && grpBox.Size.X > 20 && grpBox.Size.Y > 20,
                "Selecting a group of keyframes in the Graph displays a transform bounding box with scaling handles");
            await Snap("14-graph-group-bounding-box.png");

            // Drag Right handle to stretch time from 0..4s -> ~0..6s
            var rightHandle = _animationGraph.GroupBoxHandleScreenPoint("Right");
            float pxPerSec = (_animationGraph.KeyScreenPoint(chX.Identity, chX.Curve()!.Keys[2].Id).X - _animationGraph.KeyScreenPoint(chX.Identity, chX.Curve()!.Keys[0].Id).X) / 4f;
            var rightDragTo = rightHandle + new Vector2(pxPerSec * 2f, 0);
            _animationGraph._GuiInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = rightHandle });
            _animationGraph._Input(new InputEventMouseMotion { Position = _animationGraph.GetGlobalTransformWithCanvas() * rightDragTo, Relative = rightDragTo - rightHandle, ButtonMask = MouseButtonMask.Left });
            _animationGraph._Input(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = _animationGraph.GetGlobalTransformWithCanvas() * rightDragTo });
            await Settle(2);
            double stretchedEnd = chX.Curve()!.Keys.Max(k => k.Time);
            double stretchedMid = chX.Curve()!.Keys.OrderBy(k => k.Time).ElementAt(1).Time;
            Check(stretchedEnd > 5.5 && stretchedEnd < 6.5 && stretchedMid > 2.7 && stretchedMid < 3.3,
                "Dragging the Right handle of the keyframe bounding box stretches the entire group proportionally in time");

            // Drag Top handle upward to scale peak value cleanly above 4.0 while keeping min (0.0) anchored
            var topHandle = _animationGraph.GroupBoxHandleScreenPoint("Top");
            var topDragTo = topHandle + new Vector2(0, -30);
            _animationGraph._GuiInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = topHandle });
            _animationGraph._Input(new InputEventMouseMotion { Position = _animationGraph.GetGlobalTransformWithCanvas() * topDragTo, Relative = topDragTo - topHandle, ButtonMask = MouseButtonMask.Left });
            _animationGraph._Input(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = _animationGraph.GetGlobalTransformWithCanvas() * topDragTo });
            await Settle(2);
            double scaledPeak = chX.Curve()!.Keys.Max(k => k.Value);
            double scaledMin = chX.Curve()!.Keys.Min(k => k.Value);
            Check(scaledPeak > 4.4 && Math.Abs(scaledMin) < 0.05,
                "Dragging the Top handle of the keyframe bounding box scales amplitude around the anchored bottom edge");

            // Ctrl+C on Position.X, then select a completely different parameter (Scale.Y) and Ctrl+V at t = 1.0s!
            _animationGraph._GuiInput(new InputEventKey { Keycode = Key.C, Pressed = true, CtrlPressed = true });
            await Settle(1);
            ClearTimelinePropertyReveal();
            ExpandAnimationChannel(chScaleY);
            _animationStructureHash = 0; RefreshAnimationWorkspace();
            await Settle(2);
            var rowScaleYRect = _animationHierarchy.RowRect(chScaleY.Identity);
            _animationHierarchy.GrabFocus();
            _animationHierarchy._GuiInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = new Vector2(60, rowScaleYRect.GetCenter().Y) });
            await Settle(2);
            SetTime(1.0);
            _animationHierarchy._GuiInput(new InputEventKey { Keycode = Key.V, Pressed = true, CtrlPressed = true });
            await Settle(2);
            var pastedScaleCurve = chScaleY.Curve();
            Check(pastedScaleCurve != null && pastedScaleCurve.Keys.Count == 3 && Math.Abs(pastedScaleCurve.Keys.Min(k => k.Time) - 1.0) < 0.05,
                "Ctrl+C / Ctrl+V copies keyframes from one axis (Position X) and pastes them into a completely different selected parameter (Scale Y)");

            ClearTimelinePropertyReveal();
            SetAnimationWorkspaceMode("Dope sheet");
        }

        // 12. Saved Animal Pose Thumbnail, Null / Pivot Hierarchy (Ctrl+G + Scale), and Sparse Authored Pose Keyframes
        {
            // 12A. Null / Pivot Helper + Group under Null (Ctrl+G) + Position/Rotation/Scale inheritance
            var ncA = AddObject("box", new Vector3(-2f, 0.5f, 6f), "NullChildA");
            var ncB = AddObject("box", new Vector3(2f, 0.5f, 6f), "NullChildB");
            SelectEntries(new[] { ncA, ncB });
            await Settle(2);
            GroupSelectedUnderNull();
            await Settle(2);
            var nullParent = _selected;
            Check(nullParent != null && IsNullHelperKind(nullParent.Data.Kind)
                && ncA.Data.Parent?.TargetId == nullParent.Data.Id && ncB.Data.Parent?.TargetId == nullParent.Data.Id,
                "Group under Null creates a Null pivot at the group centroid and parents all selected children under it");
            Check(Descendants(nullParent!.Node).OfType<MeshInstance3D>().All(m => m.Layers == StudioCameraRig.EditorLayer),
                "Null / Pivot helper visuals live strictly on EditorLayer (visible in editor, excluded from camera exports)");

            // Translate, Rotate, and Scale the Null parent -> children follow all three!
            nullParent.Data.Position = Array3(Vector(nullParent.Data.Position) + new Vector3(1.5f, 0f, 0f));
            nullParent.Data.Rotation = new[] { 0f, 90f, 0f };
            nullParent.Data.Scale = new[] { 2f, 2f, 2f };
            SetTime(_time);
            await Settle(2);
            float childDist = ncA.Node.GlobalPosition.DistanceTo(ncB.Node.GlobalPosition);
            Check(Math.Abs(childDist - 8f) < 0.1f && Math.Abs(ncA.Node.GlobalBasis.Scale.X - 2f) < 0.05f
                && Math.Abs(ncA.Node.GlobalPosition.X - 1.5f) < 0.1f && Math.Abs(ncB.Node.GlobalPosition.X - 1.5f) < 0.1f,
                "Transforming a Null / Pivot parent (Position, Rotation, and Scale) cleanly transforms all child objects hierarchically");
            ShowCategory("Outliner");
            await Snap("15-null-hierarchy.png");

            // 12B. Bull saved animal pose thumbnail renders directly into the Poses library grid!
            var bullModel = ContentCatalog.All.FirstOrDefault(m => m.Id.Contains("bull", StringComparison.OrdinalIgnoreCase))
                ?? ContentCatalog.All.First(m => m.ActorFamily.StartsWith("animal-common-", StringComparison.Ordinal));
            var bull = AddCatalogModel(bullModel, new Vector3(0, 0, -4), false);
            Select(bull);
            SetTime(0.5);
            var savedBullPose = SaveCapturedPose("Bull UX Thumbnail Test");
            // Wait for RenderAnimalPoseCover async frame rendering to finish & refresh the grid icon
            await Settle(14);
            try
            {
                string thumbPath = SavedPoseLibrary.ThumbnailPath(savedBullPose.Id);
                int idx = Array.FindIndex(_browserResults, c => c.Id == savedBullPose.Id);
                Check(File.Exists(thumbPath) && idx >= 0 && _libraryGrid!.GetItemIcon(idx) != null,
                    "Saving an animal pose renders its thumbnail PNG and live-updates its icon in the Poses library grid");
            }
            finally
            {
                _userPoses.RemoveAll(p => p.Id == savedBullPose.Id);
                _libraryIcons.Remove(savedBullPose.Id);
                try { File.Delete(Path.Combine(SavedPoseLibrary.StoragePath, savedBullPose.Id + ".json")); } catch { }
                try { File.Delete(SavedPoseLibrary.ThumbnailPath(savedBullPose.Id)); } catch { }
            }

            // 12C. Bull pose keyframes (3 authored head/neck poses) remain EXACTLY 3 sparse keys in Dope sheet & Graph (never baked per frame!)
            string headBone = bull.NativeTrack!.PoseBoneNames.FirstOrDefault(b => b.Contains("Neck", StringComparison.OrdinalIgnoreCase) || b.Contains("Head", StringComparison.OrdinalIgnoreCase))
                ?? bull.NativeTrack.DefaultPoseBone;
            bull.Data.PoseCorrections.Bones[headBone] = new();
            PoseCorrectionRuntime.UpsertRotation(bull.Data.PoseCorrections.Bones[headBone], 0.0, Quaternion.Identity);
            PoseCorrectionRuntime.UpsertRotation(bull.Data.PoseCorrections.Bones[headBone], 1.5, Quaternion.FromEuler(new Vector3(0.35f, 0.55f, -0.25f)));
            PoseCorrectionRuntime.UpsertRotation(bull.Data.PoseCorrections.Bones[headBone], 3.2, Quaternion.FromEuler(new Vector3(-0.20f, -0.45f, 0.15f)));
            _poseMigrationCache.Clear();
            SetTime(1.5);
            var neckBindings = AnimationBindings(bull.Data.Id).Where(b => b.Path.StartsWith("Pose.Bones." + headBone + ".Rotation.", StringComparison.Ordinal)).ToArray();
            Check(neckBindings.Length == 3 && neckBindings.All(b => b.Curve()?.Keys.Count == 3),
                "Authoring 3 multi-axis animal pose keyframes shows ONLY those 3 editable keyframes in Dope sheet / Graph (no per-frame baking)");
            SetAnimationWorkspaceMode("Dope sheet");
            _timelineLastPropertyKey = Key.None;
            SendKey(Key.U);
            await Settle(3);
            await Snap("16-sparse-pose-keyframes.png");
            ClearTimelinePropertyReveal();
        }

        File.WriteAllText(Path.Combine(folder, "report.json"), JsonSerializer.Serialize(new { status = "passed", checks, bugs }, _json));
        GD.Print($"UX_CLICKTHROUGH_OK checks={checks} output={folder}");
        return checks;
    }
}
