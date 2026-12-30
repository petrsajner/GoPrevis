using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace GoPrevis;

/// <summary>How the mouse and the keys behave: the camera or film picture, the graph, shortcuts of the panel under the mouse and the digits of a number.</summary>
public partial class GoPrevisApp
{
    async Task RunControlsChecksAndQuit()
    {
        int checks = 0; void Check(bool value, string message) { Require(value, "Controls: " + message); checks++; GD.Print("PASS Controls: " + message); }
        async Task Settle(int frames = 4) { for (int i = 0; i < frames; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        async Task Drawn() { await Settle(3); if (DisplayServer.GetName() != "headless") await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); }
        async Task Over(Vector2 at) { GetViewport().PushInput(new InputEventMouseMotion { Position = at, GlobalPosition = at, Relative = Vector2.One }, true); await Settle(1); }
        async Task Press(Key key, bool ctrl = false, bool shift = false, bool alt = false) { foreach (bool down in new[] { true, false }) { GetViewport().PushInput(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = down, CtrlPressed = ctrl, ShiftPressed = shift, AltPressed = alt }, true); await Settle(1); } await Settle(2); }
        async Task Mouse(Vector2 at, MouseButton button = MouseButton.Left, bool twice = false, bool ctrl = false, bool alt = false, bool shift = false)
        { await Over(at); foreach (bool down in new[] { true, false }) { GetViewport().PushInput(new InputEventMouseButton { ButtonIndex = button, Pressed = down, DoubleClick = twice && down, Position = at, GlobalPosition = at, CtrlPressed = ctrl, AltPressed = alt, ShiftPressed = shift }, true); if (button is not (MouseButton.WheelUp or MouseButton.WheelDown)) await Settle(1); } await Settle(2); }
        async Task Pull(Vector2 from, Vector2 to, MouseButton button, bool alt = false)
        {
            await Over(from); GetViewport().PushInput(new InputEventMouseButton { ButtonIndex = button, Pressed = true, Position = from, GlobalPosition = from, AltPressed = alt }, true);
            for (int i = 1; i <= 4; i++) { var at = from.Lerp(to, i / 4f); GetViewport().PushInput(new InputEventMouseMotion { Position = at, GlobalPosition = at, Relative = (to - from) / 4, AltPressed = alt, ButtonMask = button == MouseButton.Middle ? MouseButtonMask.Middle : MouseButtonMask.Left }, true); await Settle(1); }
            GetViewport().PushInput(new InputEventMouseButton { ButtonIndex = button, Pressed = false, Position = to, GlobalPosition = to }, true); await Settle(2);
        }
        bool Near(double a, double b, double within = 1e-4) => Math.Abs(a - b) <= within;
        string root = Path.GetFullPath(ProjectSettings.GlobalizePath("res://output/controls-checks")); Directory.CreateDirectory(root);
        void Snap(string name) { if (DisplayServer.GetName() != "headless") GetViewport().GetTexture().GetImage().SavePng(Path.Combine(root, name + ".png")); }
        try
        {
            GetWindow().Mode = Window.ModeEnum.Windowed; GetWindow().Size = new(2600, 1500); await Settle(8);
            NewSceneCore(); foreach (var old in _entries.ToArray()) { Select(old); DeleteSelected(); }
            _durationField.Value = 8; var box = AddObject("box", new(0, .5f, 0), "Box"); var post = AddObject("cylinder", new(2, .5f, 0), "Post");
            var a = _cameras[0]; var b = CreateCamera("Camera B", null, false); var c = CreateCamera("Camera C", null, false);
            b.BasePosition = new(-5, 2, 5); b.BaseRotation = new(-12, -45, 0); c.BasePosition = new(0, 9, .1f); c.BaseRotation = new(-89, 0, 0); SetTime(0); Select(box); await Settle();

            // ---- The picture ----
            Vector2 middle = _sceneContainer.GetGlobalRect().GetCenter();
            Check(!_cameraMonitor!.IsVisibleInTree() && !_monitorButton!.ButtonPressed && CameraMonitorRoom == 0 && _previewViewport.RenderTargetUpdateMode == SubViewport.UpdateMode.Disabled && !_cameraTools!.IsVisibleInTree(), "nothing lies over the view until the picture is asked for, and nothing is drawn for it");
            float compass = CompassCenter(_sceneContainer.Size).X; Check(_sceneContainer.Size.X - compass < 60, "the compass has the corner for itself");
            _monitorButton.EmitSignal(BaseButton.SignalName.Pressed); await Settle(); Check(_cameraMonitor.IsVisibleInTree() && _monitorButton.ButtonPressed && _previewViewport.RenderTargetUpdateMode == SubViewport.UpdateMode.Always && _monitorCameraTab!.ButtonPressed && _monitorTitle!.Text.StartsWith(a.Name), "one button opens it with the active camera: " + _monitorTitle!.Text);
            Check(_cameraTools.IsVisibleInTree() && _cameraChoice.IsVisibleInTree() && _lens.IsVisibleInTree() && CompassCenter(_sceneContainer.Size).X < _cameraMonitor.Position.X, "the camera and its lens stand over the view, the compass beside the picture");
            _monitorFilmTab!.EmitSignal(BaseButton.SignalName.Pressed); await Settle(); Check(!FilmPicture && _monitorCameraTab.ButtonPressed && !_monitorFilmTab.ButtonPressed && _status.Text.Contains("no shots"), "the film without shots says so and the camera stays");
            await Over(middle); await Press(Key.M); Check(!_cameraMonitor.Visible && !_monitorButton.ButtonPressed, "M closes it"); await Press(Key.M); Check(_cameraMonitor.IsVisibleInTree(), "and opens it");

            // ---- The film while the time moves ----
            _shots.AddRange(new[] { new ShotData { Name = "Wide", CameraId = a.Id, Start = 0, End = 2 }, new ShotData { Name = "Close", CameraId = b.Id, Start = 2, End = 4 }, new ShotData { Name = "Top", CameraId = c.Id, Start = 5, End = 8 } }); RefreshShotStrip(); await Settle();
            Check(FilmPicture && _monitorFilmTab.ButtonPressed && _monitorTitle.Text.StartsWith("1 · Wide"), "with shots the picture is the film: " + _monitorTitle.Text);
            foreach (string mode in new[] { "Animate", "Set" })
            {
                ApplyWorkspacePreset(mode); await Settle(6); string shot = _currentShotId;
                foreach (var (time, camera, title) in new[] { (1.0, a, "1 · Wide"), (3.0, b, "2 · Close"), (6.0, c, "3 · Top") })
                {
                    SetTime(time); await Settle(2); Check(_previewCamera.GlobalTransform.IsEqualApprox(camera.Rig.ShotCamera.GlobalTransform) && _monitorTitle.Text.StartsWith(title) && !_monitorEmpty!.Visible, $"{mode}: at {time} s the picture is the shot's camera, {title}");
                    Check(ActiveCamera == a && _selected == box && !_pilot && _currentShotId == shot, "the active camera, the selection and the view stay");
                }
                SetTime(4.5); await Settle(2); Check(_monitorEmpty!.Visible && _previewViewport.RenderTargetUpdateMode == SubViewport.UpdateMode.Disabled, mode + ": a moment without a shot says so");
            }
            if (DisplayServer.GetName() != "headless")
            {
                byte[] Picture() { using var image = _previewViewport.GetTexture().GetImage(); return image.GetData(); }
                byte[] View() { using var image = _sceneViewport.GetTexture().GetImage(); return image.GetData(); }
                SetTime(1); await Drawn(); var wide = Picture(); SetTime(3); await Drawn(); var close = Picture(); Check(!wide.SequenceEqual(close), "the picture really changes at the cut"); Snap("film-in-set");
                // The shot has a state in which the post is not there; the working view keeps it.
                var state = new SceneStateData { Name = "Without post" }; _states.Add(state); _stateChanges.Add(new StateChangeData { StateId = state.Id, TargetId = post.Data.Id, Values = new() { ["Visible"] = 0 } }); _shots[1].StateId = state.Id; PushUndo(); SetTime(3); await Drawn(); await Settle(6);
                var without = Picture(); Check(PictureScene != null && !without.SequenceEqual(close) && post.Node.IsVisibleInTree() && _workingStateId == "" && _sceneView == null && !_renderingFrames, "a shot in another state is drawn in that state, the scene being worked on stays");
                Check(_sceneViewport.RenderTargetUpdateMode == SubViewport.UpdateMode.Always && View().Length > 0, "and the view goes on being drawn"); int drawn = _monitorKey; SetTime(3.5); await Settle(6); Check(_monitorKey != drawn && _monitorRestore == null, "it follows the time as well");
                SetTime(1); await Drawn(); Check(Picture().SequenceEqual(wide), "the next shot is back in the shared scene"); _shots[1].StateId = ""; _states.Clear(); _stateChanges.Clear(); SetTime(3); await Settle();
            }
            LookThroughPicture(); await Settle(); Check(_pilot && ActiveCamera == b && _cameraMonitor.Visible, "a double-click looks through the camera of the shot"); TogglePilot(); SetActiveCamera(a.Id); await Settle();
            ShowFilmPicture(false); await Settle(); Check(_previewCamera.GlobalTransform.IsEqualApprox(a.Rig.ShotCamera.GlobalTransform) && _monitorTitle.Text.StartsWith(a.Name), "Camera shows the active camera again");
            TogglePilot(); await Settle(); Check(!_cameraMonitor.Visible && _lens.IsVisibleInTree(), "through the camera there is no second picture of it, the lens is at hand"); TogglePilot(); await Settle(); ChooseCameraPicture("Off"); await Settle();

            // ---- The graph ----
            ApplyWorkspacePreset("Animate"); Select(box); await Settle(); AnimationChannelBinding Path(string path) => AnimationBindings(box.Data.Id).Single(k => k.Path == path);
            var x = Path("Transform.Position.X"); var curve = x.EnsureCurve(); foreach (var (time, value) in new[] { (0.0, 0.0), (2.0, 1.0), (2.5, 1.2), (6.0, 40.0), (8.0, -20.0) }) PropertyCurveRuntime.Upsert(curve, time, value);
            var y = Path("Transform.Position.Y"); PropertyCurveRuntime.Upsert(y.EnsureCurve(), 1, .5); PropertyCurveRuntime.Upsert(y.EnsureCurve(), 3, .6); AnimationWorkspaceChanged();
            SetAnimationWorkspaceMode("Graph"); ExpandAnimationRows(0); _animationSelectedChannels.Clear(); _animationSelectedChannels.Add(x.Identity); RefreshAnimationWorkspace(); await Settle(8);
            var graph = _animationGraph!; Vector2 Graph(Vector2 at) => graph.GetGlobalTransformWithCanvas() * at; Vector2 KeyAt(int i) => Graph(graph.KeyScreenPoint(x.Identity, curve.Keys[i].Id)); var plot = graph.PlotRect; var spot = plot.Position + plot.Size * new Vector2(.4f, .6f); Vector2 Empty() => Graph(graph.PlotRect.Position + new Vector2(8, graph.PlotRect.Size.Y - 30));
            FitWholeAnimation(); await Settle(); var full = graph.ViewBounds; double TimeOf(Vector2 p) => graph.ViewBounds.From + (p.X - plot.Position.X) / plot.Size.X * (graph.ViewBounds.To - graph.ViewBounds.From); double ValueOf(Vector2 p) => graph.ViewBounds.High - (p.Y - plot.Position.Y) / plot.Size.Y * (graph.ViewBounds.High - graph.ViewBounds.Low);
            double t0 = TimeOf(spot), v0 = ValueOf(spot); for (int i = 0; i < 4; i++) await Mouse(Graph(spot), MouseButton.WheelUp); var zoomed = graph.ViewBounds;
            Check(zoomed.To - zoomed.From < (full.To - full.From) * .5 && zoomed.High - zoomed.Low < (full.High - full.Low) * .5 && Near(TimeOf(spot), t0, .01) && Near(ValueOf(spot), v0, .05), "the wheel zooms time and values around the mouse");
            await Mouse(Graph(spot), MouseButton.WheelUp, ctrl: true); var after = graph.ViewBounds; Check(Near(after.From, zoomed.From) && Near(after.To, zoomed.To) && after.High - after.Low < zoomed.High - zoomed.Low - .1, "Ctrl+wheel only the values");
            await Mouse(Graph(spot), MouseButton.WheelUp, alt: true); var alone = graph.ViewBounds; Check(Near(alone.Low, after.Low) && Near(alone.High, after.High) && alone.To - alone.From < after.To - after.From - .01, "Alt+wheel only the time");
            await Mouse(Graph(new(20, plot.GetCenter().Y)), MouseButton.WheelDown); var left = graph.ViewBounds; Check(Near(left.From, alone.From) && left.High - left.Low > alone.High - alone.Low, "over the numbers on the left only the values");
            await Pull(Graph(spot), Graph(spot + new Vector2(60, 40)), MouseButton.Middle); var panned = graph.ViewBounds; Check(panned.From < left.From && panned.High > left.High && Near(panned.To - panned.From, left.To - left.From) && Near(panned.High - panned.Low, left.High - left.Low), "the middle button moves both");
            await Pull(Graph(spot), Graph(spot + new Vector2(80, 0)), MouseButton.Middle, true); var wideTime = graph.ViewBounds; Check(wideTime.To - wideTime.From < panned.To - panned.From && Near(wideTime.High - wideTime.Low, panned.High - panned.Low), "Alt+middle to the right comes closer only in time");
            await Pull(Graph(spot), Graph(spot + new Vector2(0, -80)), MouseButton.Middle, true); var tall = graph.ViewBounds; Check(Near(tall.To - tall.From, wideTime.To - wideTime.From) && tall.High - tall.Low < wideTime.High - wideTime.Low, "and up only in values");
            await Pull(Graph(new(20, plot.GetCenter().Y)), Graph(new(20, plot.GetCenter().Y + 60)), MouseButton.Left); Check(graph.ViewBounds.High - graph.ViewBounds.Low > tall.High - tall.Low && graph.SelectedKeyCount == 0 && Near(graph.ViewBounds.From, tall.From), "dragging the numbers stretches the values");

            // ---- F ----
            var eye = _editorCamera.GlobalTransform; await Over(Graph(spot)); await Press(Key.F, shift: true); Check(Near(graph.ViewBounds.From, 0) && Near(graph.ViewBounds.To, 8), "Shift+F shows the whole shot");
            var held = graph.PlotRect; await Mouse(KeyAt(1)); Check(graph.SelectedKeyCount == 1 && graph.PlotRect == held, "the graph keeps its size when a key is clicked"); await Mouse(KeyAt(2), shift: true); Check(graph.SelectedKeyCount == 2, "two keys are selected"); await Press(Key.F); var framed = graph.ViewBounds;
            Check(framed.From > 1 && framed.From < 2 && framed.To > 2.5 && framed.To < 3.5 && framed.Low < 1 && framed.Low > .5 && framed.High > 1.2 && framed.High < 1.7, $"F frames the selected keys in time and value: {framed}");
            Snap("graph-detail"); await Mouse(Empty()); Check(graph.SelectedKeyCount == 0, "a click beside deselects"); await Press(Key.F); framed = graph.ViewBounds;
            Check(framed.From < 0 && framed.To > 8 && framed.High > 40 && framed.Low < -20, $"F without a selection frames the curves with room around the first and the last key: {framed}");
            Check(_editorCamera.GlobalTransform.IsEqualApprox(eye), "and the 3D view does not move"); var label = _animationNavigator!.WindowRect; Check(label.Position.X >= 0 && label.End.X <= _animationNavigator.Size.X, "the time window stays inside its bar"); Snap("graph-curves");

            // ---- The panel under the mouse ----
            graph.GrabFocus(); await Over(middle = _sceneContainer.GetGlobalRect().GetCenter()); var bounds = graph.ViewBounds; await Press(Key.F); Check(!_editorCamera.GlobalTransform.IsEqualApprox(eye) && graph.ViewBounds == bounds, "with the mouse over the view F frames the object, though the graph was clicked last");
            eye = _editorCamera.GlobalTransform; _outliner.GrabFocus(); await Over(Graph(spot)); await Press(Key.F, shift: true); Check(_editorCamera.GlobalTransform.IsEqualApprox(eye) && Near(graph.ViewBounds.To, 8), "over the graph it belongs to the graph, though the tree was clicked last");
            int objects = _entries.Count, keys = curve.Keys.Count; await Press(Key.A, true); Check(graph.SelectedKeyCount == keys && _multiSelectedIds.Count <= 1, "Ctrl+A over the graph selects keys"); await Mouse(Empty());
            await Press(Key.Delete); Check(_entries.Count == objects && Path("Transform.Position.X").Curve()!.Keys.Count == keys, "Delete over the graph never removes the object");
            await Over(middle); await Press(Key.W); Check(_transformTool == TransformToolMode.Move, "W over the view is Move"); graph.GrabFocus(); await Press(Key.R); Check(_transformTool == TransformToolMode.Scale && _timelinePropertyReveal != TimelinePropertyReveal.Groups, "R over the view is Scale, not the Rotation rows");
            await Over(_animationDope!.IsVisibleInTree() ? _animationDope.GetGlobalRect().GetCenter() : Graph(spot)); await Press(Key.P); Check(_timelinePropertyReveal == TimelinePropertyReveal.Groups && _transformTool == TransformToolMode.Scale, "P over the timeline shows the Position rows"); ClearTimelinePropertyReveal(); RefreshAnimationWorkspace();
            SetTime(1); await Over(middle); await Press(Key.Right); Check(Near(_time, 1 + 1 / _fps), "Right is one frame on"); await Press(Key.Left, shift: true); Check(Near(_time, 1 - 9 / _fps), "Shift+Left ten back"); SetTime(1);

            // ---- Rows of keys ----
            SetAnimationWorkspaceMode("Dope sheet"); ExpandAnimationRows(0); await Settle(8); var dope = _animationDope!; Vector2 Row(int i) => dope.GetGlobalTransformWithCanvas() * dope.KeyRect(x.Identity, Path("Transform.Position.X").Curve()!.Keys[i].Id).GetCenter();
            FitWholeAnimation(); await Settle(); await Mouse(Row(1)); await Mouse(Row(2), ctrl: true); await Press(Key.F); Check(_animationTimeRange.Start > 1 && _animationTimeRange.End < 3.5, $"F over the rows frames the selected keys: {_animationTimeRange.Start:0.##}–{_animationTimeRange.End:0.##}"); await Press(Key.F, shift: true); Check(_animationTimeRange.IsShotRange, "Shift+F the shot");

            // ---- Digits ----
            ApplyWorkspacePreset("Set"); post = _entries.First(e => e.Data.Name == "Post"); Select(post); await Settle(6); var field = (PrecisionSpinBox)_fields["Position0"]; var entry = field.GetLineEdit(); field.Value = 12.345; await Settle(4);
            async Task Caret(int column) { await Mouse(entry.GetGlobalRect().Position + new Vector2(6, entry.Size.Y / 2)); entry.CaretColumn = column; await Settle(2); }
            int undo = _undo.Count; await Caret(0); await Press(Key.Up); Check(Near(field.Value, 22.345) && entry.CaretColumn == 0 && Near(post.Node.Position.X, 22.345), "Up with the cursor before the tens adds ten: " + field.Value);
            await Press(Key.Down); await Press(Key.Down); Check(Near(field.Value, 2.345), "Down takes it off again, also when the number gets shorter: " + field.Value); await Press(Key.Up); Check(Near(field.Value, 12.345), "and the digit is remembered: " + field.Value);
            Check(_undo.Count == undo + 1, "steps one after another are one Undo"); field.EndSteps();
            await Caret(1); await Mouse(entry.GetGlobalRect().GetCenter(), MouseButton.WheelUp); Check(Near(field.Value, 13.345) && entry.CaretColumn == 1, "the wheel changes the ones"); field.EndSteps();
            await Caret(4); for (int i = 0; i < 3; i++) foreach (bool down in new[] { true, false }) GetViewport().PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.WheelDown, Pressed = down, Position = entry.GetGlobalRect().GetCenter(), GlobalPosition = entry.GetGlobalRect().GetCenter() }, true); await Settle(4); Check(Near(field.Value, 13.315) && entry.CaretColumn == 4, "a quick wheel keeps to the hundredths: " + field.Value);
            await Caret(6); await Press(Key.Up); Check(Near(field.Value, 13.316) && entry.CaretColumn == 6, "at the end it is the last digit"); await Press(Key.Up, shift: true); Check(Near(field.Value, 13.326), "Shift is ten times more"); field.EndSteps();
            await Caret(1); field.ArrowControl.EmitSignal(Control.SignalName.GuiInput, new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = new(8, 4) }); field._Input(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false }); await Settle(4); Check(Near(field.Value, 14.326) && entry.HasFocus() && entry.CaretColumn == 1, "the arrows of the field change that digit too: " + field.Value);
            field.EndSteps(); double kept = field.Value; await Press(Key.Up); field.EndSteps(); await Press(Key.Z, true); Check(Near(_fields["Position0"].Value, kept), "Ctrl+Z in the number is Undo of the scene");
            post = _entries.First(e => e.Data.Name == "Post"); Select(post); await Settle(); field.Value = 1.5; await Settle(); await Caret(0); entry.SelectAll(); entry.DeleteText(0, entry.Text.Length); entry.InsertTextAtCaret("2.25"); entry.EmitSignal(LineEdit.SignalName.TextChanged, "2.25");
            eye = _editorCamera.GlobalTransform; await Over(_sceneContainer.GetGlobalRect().GetCenter()); await Press(Key.F); Check(Near(post.Node.Position.X, 2.25) && !_editorCamera.GlobalTransform.IsEqualApprox(eye) && GetViewport().GuiGetFocusOwner() == null, "over the view a letter finishes the number and works as a shortcut");
            await Caret(0); await Press(Key.Enter); eye = _editorCamera.GlobalTransform; _orbitTarget += Vector3.One; UpdateOrbit(); await Over(_layoutInspectorDock.GetGlobalRect().Position + new Vector2(3, 300)); await Press(Key.F); Check(!Typing && _editorCamera.GlobalTransform.IsEqualApprox(eye), "after Enter the keys are free again");
            await Mouse(entry.GetGlobalRect().Position + new Vector2(6, 6)); await Press(Key.Escape); Check(!entry.HasFocus(), "Escape leaves the number");
            var angle = (PrecisionSpinBox)_fields["Rotation1"]; angle.Value = -9.5; await Settle(4); await Mouse(angle.GetLineEdit().GetGlobalRect().Position + new Vector2(6, 6)); angle.GetLineEdit().CaretColumn = 1; await Press(Key.Up); Check(Near(angle.Value, -8.5), "a negative number goes up too: " + angle.Value);
            Snap("digits"); GD.Print($"CONTROLS_OK {checks} checks"); GetTree().Quit(0);
        }
        catch (Exception error) { Snap("failed"); GD.PrintErr("CONTROLS_FAILED " + error); GetTree().Quit(1); }
    }
}
