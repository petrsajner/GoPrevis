using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    async Task RunWorkspacesChecksAndQuit()
    {
        int checks = 0; void Check(bool value, string message) { Require(value, "Workspaces: " + message); checks++; }
        async Task Settle(int frames = 5) { for (int i = 0; i < frames; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        async Task Press(Key key, bool ctrl = false, bool shift = false) { foreach (bool down in new[] { true, false }) { GetViewport().PushInput(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = down, CtrlPressed = ctrl, ShiftPressed = shift }, true); await Settle(2); } await Settle(); }
        void Mouse(Vector2 at, bool down, bool twice = false) => GetViewport().PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = down, DoubleClick = twice, Position = at, GlobalPosition = at, ButtonMask = down ? MouseButtonMask.Left : 0 }, true);
        bool Near(double a, double b, double within = 1e-4) => Math.Abs(a - b) <= within;
        string picture = UiPrefs.CameraPicture;
        try
        {
            GetWindow().Mode = Window.ModeEnum.Windowed; GetWindow().Size = new(2600, 1500); ChooseCameraPicture("Small"); await Settle(8);
            NewSceneCore(); _durationField.Value = 8; await Settle();
            var box = AddObject("box", new(0, .5f, 0), "Box"); Select(box); SetTime(0); await Settle();

            // ---- Set ----
            Check(SetMode && _workspaceTabs["Set"].ButtonPressed && !_workspaceTabs["Animate"].ButtonPressed && !_workspaceTabs["Cut"].ButtonPressed, "the program opens in Set and its tab is on");
            Check(!_animationWorkspace!.IsVisibleInTree() && _timeStrip!.IsVisibleInTree() && _timeStrip.Size.X > 300 && _layoutTimelinePane.Size.Y < 60, $"time is one slim strip: {_timeStrip!.Size.X:0} wide in a pane {_layoutTimelinePane.Size.Y:0} high");
            Check(_layoutTreeDock.IsVisibleInTree() && !_layoutLibraryDock.Visible && _layoutInspectorBody!.IsVisibleInTree(), "the tree and the selected object stand beside the view");
            var tabs = _workspaceTabs["Animate"].GetGlobalRect(); Check(Math.Abs(tabs.GetCenter().X - _layoutRoot.GetGlobalRect().GetCenter().X) < 60, "the tabs stand in the middle of the header");
            var strip = _timeStrip.GetGlobalRect(); Mouse(strip.Position + new Vector2(strip.Size.X * .5f, 8), true); await Settle(1); Mouse(strip.Position + new Vector2(strip.Size.X * .5f, 8), false); await Settle();
            Check(Near(_time, 4) && Near(_time * _fps, Math.Round(_time * _fps)), "a click on the strip moves the time to a whole frame: " + _time);
            await Press(Key.End); Check(Near(_time, 8 - 1.0 / _fps), "End goes to the last frame"); await Press(Key.Home); Check(_time == 0, "Home to the first one");

            // ---- Switching ----
            var view = _editorCamera.GlobalTransform; float inspector = _layoutInspectorDock.Size.X, tree = _layoutTreeDock.Size.X;
            await Press(Key.Key2, true); Check(AnimateMode && _animationWorkspace.IsVisibleInTree() && !_timeStrip.Visible && _animationToolbarMain!.IsVisibleInTree(), "Ctrl+2 opens Animate with the time axis");
            Check(Near(_layoutInspectorDock.Size.X, inspector) && Near(_layoutTreeDock.Size.X, tree) && _layoutTreeDock.IsVisibleInTree() && _selected == box && _editorCamera.GlobalTransform.IsEqualApprox(view), $"the panels, the selection and the view stay where they were: {_layoutInspectorDock.Size.X} {inspector} {_layoutTreeDock.Size.X} {tree} {_selected == box} {_editorCamera.GlobalTransform.Origin} {view.Origin}");
            _layoutWorkSplit.SplitOffsets = new[] { -90 }; await Settle(); float pulled = _layoutTimelinePane.Size.Y;
            await Press(Key.Key3, true); Check(CutMode && _cutShotPanel!.IsVisibleInTree() && !_cameraMonitor!.Visible && !_timeStrip.Visible, "Ctrl+3 opens Cut, whose picture is the view itself");
            await Press(Key.Key1, true); Check(SetMode && !_animationWorkspace.IsVisibleInTree() && _layoutTimelinePane.Size.Y < 60 && _cameraMonitor!.Visible && _editorCamera.GlobalTransform.IsEqualApprox(view), "Ctrl+1 returns to Set and its view");
            _workspaceTabs["Animate"].EmitSignal(BaseButton.SignalName.Pressed); await Settle(8); Check(AnimateMode && Near(_layoutTimelinePane.Size.Y, pulled, 2), "a tab does the same, and the time axis keeps the height it was given");
            ApplyWorkspacePreset("Layout"); await Settle(); Check(SetMode, "Layout, the former name, is Set");
            await Press(Key.U); Check(AnimateMode, "a command for keys opens Animate"); ApplyWorkspacePreset("Set"); await Settle();

            // ---- The camera ----
            ChooseCameraPicture("Small", false); await Settle();
            Check(_cameraMonitor!.GetParent() == _sceneContainer && _previewAspect!.IsVisibleInTree() && _cameraMonitor.GetGlobalRect().End.X <= _sceneContainer.GetGlobalRect().End.X && CompassCenter(_sceneContainer.Size).X + 40 < _cameraMonitor.Position.X, "the camera picture is in the corner of the view, the compass beside it");
            Check(_previewViewport.RenderTargetUpdateMode != SubViewport.UpdateMode.Disabled, "and it is drawn");
            _workingViewButton!.EmitSignal(BaseButton.SignalName.Pressed); await Settle(); Check(!_pilot && _workingViewButton.ButtonPressed && !_viewportCameraButton!.ButtonPressed, "Working view is on and stays on");
            var title = _cameraMonitor.GetGlobalRect().Position + new Vector2(2, 2); Mouse(title, true, true); await Settle(1); Mouse(title, false); await Settle();
            Check(_pilot && _viewportCameraButton!.ButtonPressed && !_previewAspect.Visible && _lens.IsVisibleInTree(), "a double-click on the picture looks through the camera, whose lens stays at hand");
            _workingViewButton.EmitSignal(BaseButton.SignalName.Pressed); await Settle(); Check(!_pilot && _editorCamera.GlobalTransform.IsEqualApprox(view) && _previewAspect.Visible, "Working view returns exactly where it was");
            ChooseCameraPicture("Large"); await Settle(); Check(_cameraMonitor.GetParent() == _viewRow && Math.Abs(_cameraMonitor.Size.X - _sceneContainer.Size.X) < 12 && CameraMonitorRoom == 0, "the large picture stands beside the view");
            Check(_previewViewport.RenderTargetUpdateMode != SubViewport.UpdateMode.Disabled && Math.Abs(_layoutCameraPreview.Size.X / _layoutCameraPreview.Size.Y - ProjectAspect) < .03, "in the format of the project");
            ChooseCameraPicture("Off"); await Settle(); Select(null!); await Settle(); Check(!_previewAspect.Visible && !_cameraTools!.IsVisibleInTree() && _previewViewport.RenderTargetUpdateMode == SubViewport.UpdateMode.Disabled, "without a picture nothing is drawn for it and the toolbar is short"); var chosen = _cameras[0]; SelectCamera(chosen); await Settle(); Check(_cameraChoice.IsVisibleInTree() && _lens.IsVisibleInTree(), "a selected camera brings its lens");
            ChooseCameraPicture("Small"); await Settle();
            foreach (var (width, height) in new[] { (1080, 1920), (1920, 1080), (2582, 1080) }) { ApplyProjectSetup(new ProjectSetupData { Width = width, Height = height }); await Settle(); Check(_cameraMonitor.GetRect().End.Y <= _sceneContainer.Size.Y && Math.Abs(_layoutCameraPreview.Size.X / _layoutCameraPreview.Size.Y - ProjectAspect) < .03, $"{width} × {height} fits the corner"); }
            ApplyProjectSetup(new ProjectSetupData());

            // ---- One place for everything ----
            var labels = Descendants(_layoutRoot).OfType<Button>().Where(b => b.IsVisibleInTree()).Select(b => b.Text).ToArray();
            foreach (string once in new[] { "Working view", "Through camera", "View ⌄", "Export ⌄", "+ Add" }) Check(labels.Count(l => l == once) == 1, once + " is on the screen once");
            Check(!labels.Any(l => l is "Overlays ⌄" or "Preview" or "Camera view" or "Frame" or "⌘" or "Export shot"), "the doubled buttons are gone");
            string[] Items(PopupMenu menu) => Enumerable.Range(0, menu.ItemCount).Select(menu.GetItemText).ToArray();
            Check(_viewMenus.Count == 2 && Items(_viewMenus[0]).SequenceEqual(Items(_viewMenus[1])), "View in the menu bar and in the toolbar is one menu");
            foreach (string item in new[] { "Bottom", "Perspective / orthographic", "Working view / through camera", "Frame selected", "Ground & grid", "Object labels", "Camera frustums", "Rule of thirds", "Safe frames" }) Check(Items(_viewMenus[0]).Any(t => t.StartsWith(item, StringComparison.Ordinal)), "View has " + item);
            var addMenus = Descendants(_layoutRoot).OfType<MenuButton>().Where(b => b.Text is "Add" or "+ Add").Select(b => Items(b.GetPopup())).ToArray(); Check(addMenus.Length == 2 && addMenus[0].SequenceEqual(addMenus[1]), "Add in the menu bar and over the tree is one menu");
            Descendants(_layoutRoot).OfType<MenuButton>().First(b => b.Text == "+ Add").GetPopup().EmitSignal(PopupMenu.SignalName.IdPressed, 1); await Settle(); Check(_layoutLibraryDock.Visible && _category == "Objects" && _tabs["Objects"].ButtonPressed && _tabs["Objects"].IsVisibleInTree(), "+ Add opens the library with its kinds above the items");
            _tabs["Models"].EmitSignal(BaseButton.SignalName.Pressed); await Settle(); Check(_category == "Models" && _layoutLibraryDock.Visible, "another kind is one click away"); ShowCategory("Outliner"); await Settle();
            bool ground = _sceneSettings.GroundVisible; _viewMenus[1].EmitSignal(PopupMenu.SignalName.IdPressed, 20); Check(_sceneSettings.GroundVisible != ground, "an item of View works"); _viewMenus[1].EmitSignal(PopupMenu.SignalName.IdPressed, 20);
            _viewMenus[1].EmitSignal(PopupMenu.SignalName.IdPressed, 1); Check(_viewportViewMenu!.Text == "Top ⌄", "the button says which side the view looks from"); _viewMenus[1].EmitSignal(PopupMenu.SignalName.IdPressed, 0); await Settle();

            // ---- Small windows ----
            foreach (var size in new Vector2I[] { new(1920, 1080), new(1650, 1050), new(3840, 2160) }) foreach (string mode in new[] { "Set", "Animate", "Cut" })
            {
                GetWindow().Size = size; ApplyWorkspacePreset(mode); await Settle(8); var room = GetViewportRect().Size; var last = Descendants(_layoutRoot).OfType<MenuButton>().First(b => b.Text == "Export ⌄").GetGlobalRect();
                Check(_layoutRoot.Size.X <= room.X + 1 && _layoutRoot.Size.Y <= room.Y + 1 && last.End.X <= room.X + 1, $"{mode} fits {room.X:0} × {room.Y:0}: {_layoutRoot.Size.X:0} × {_layoutRoot.Size.Y:0}");
            }
            GD.Print($"WORKSPACES_OK {checks} checks"); ChooseCameraPicture(picture); GetTree().Quit(0);
        }
        catch (Exception error) { GD.PrintErr("WORKSPACES_FAILED " + error); ChooseCameraPicture(picture); GetTree().Quit(1); }
    }
}
