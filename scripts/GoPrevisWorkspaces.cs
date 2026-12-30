using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace GoPrevis;

/// <summary>Set builds the scene, Animate moves it, Cut makes the film. The window shows what the chosen work needs, and every control is in one place.</summary>
public partial class GoPrevisApp
{
    static readonly (string Name, string Tip)[] Workspaces =
    {
        ("Set", "Build the scene: objects, cameras and lights, with a slim strip of time (Ctrl+1)"),
        ("Animate", "Move the scene: motions, keys and curves on one time axis (Ctrl+2)"),
        ("Cut", "Make the film: cameras as pictures, shots and sounds (Ctrl+3)")
    };
    static readonly string[] CameraPictures = { "Off", "Small", "Large" };

    string _workspacePreset = "Set";
    readonly Dictionary<string, Button> _workspaceTabs = new(StringComparer.Ordinal);
    readonly Dictionary<string, (int Timeline, int Inspector)> _workspaceSplits = new(StringComparer.Ordinal);
    readonly List<PopupMenu> _viewMenus = new();
    HBoxContainer _viewRow = null!;
    PanelContainer? _cameraMonitor;
    MenuButton? _cameraMonitorMenu;
    Button? _workingViewButton;
    Control? _transportSpace;
    TimeStripView? _timeStrip;
    Action? _pilotRestoreView;

    bool SetMode => _workspacePreset == "Set";
    bool AnimateMode => _workspacePreset == "Animate";

    // ---- Switching ----

    Control BuildWorkspaceTabs()
    {
        var row = new HBoxContainer(); row.AddThemeConstantOverride("separation", 2);
        foreach (var (name, tip) in Workspaces)
        {
            var tab = Button(name, () => { if (OperationRunning()) RefreshWorkspaceTabs(); else ApplyWorkspacePreset(name); }, true);
            tab.TooltipText = tip; tab.CustomMinimumSize = new Vector2(72, 0); tab.AddThemeFontSizeOverride("font_size", 12);
            tab.AddThemeStyleboxOverride("normal", CompactStyle(new Color("131318"), 8, 3)); tab.AddThemeStyleboxOverride("hover", CompactStyle(new Color("2a2833"), 8, 3));
            foreach (string state in new[] { "pressed", "hover_pressed" }) tab.AddThemeStyleboxOverride(state, CompactStyle(new Color("4a3d70"), 8, 3));
            _workspaceTabs[name] = tab; row.AddChild(tab);
        }
        var panel = new PanelContainer { SizeFlagsVertical = SizeFlags.ShrinkCenter }; panel.AddThemeStyleboxOverride("panel", CompactStyle(new Color("131318"), 2, 1)); panel.AddChild(row);
        RefreshWorkspaceTabs(); return panel;
    }
    void RefreshWorkspaceTabs() { foreach (var (name, tab) in _workspaceTabs) tab.SetPressedNoSignal(name == _workspacePreset); }

    /// <summary>The name of a workspace. Layout and Camera are what earlier versions called Set, without and with a large camera picture.</summary>
    static string? WorkspaceName(string? asked) => asked == null ? null : asked.Equals("Layout", StringComparison.OrdinalIgnoreCase) || asked.Equals("Camera", StringComparison.OrdinalIgnoreCase) ? "Set" : Workspaces.Select(w => w.Name).FirstOrDefault(w => w.Equals(asked, StringComparison.OrdinalIgnoreCase));

    internal void ApplyWorkspacePreset(string preset)
    {
        string before = _workspacePreset, next = WorkspaceName(preset) ?? "Set"; bool wasCut = CutMode;
        if (before != next && _layoutWorkSplit != null && _layoutInspectorSplit != null) _workspaceSplits[before] = (_layoutWorkSplit.SplitOffsets.FirstOrDefault(), _layoutInspectorSplit.SplitOffsets.FirstOrDefault());
        _workspacePreset = next; RefreshWorkspaceTabs();
        if (preset == "Camera") ChooseCameraPicture("Large");
        if (_layoutRoot == null || before == next) return;
        if (CutMode) EnterCut(); else if (wasCut) LeaveCut(); else ArrangeWorkspace();
        var (timeline, inspector) = _workspaceSplits.GetValueOrDefault(next);
        _layoutWorkSplit!.SplitOffsets = new[] { timeline }; _layoutInspectorSplit!.SplitOffsets = new[] { inspector };
        ApplyResponsiveLayout();
        Status(next switch { "Animate" => "Animate · motions, keys and curves of what moves.", "Cut" => "Cut · choose a camera, C cuts to it at the playhead.", _ => "Set · build the scene. Animate shows its keys, Cut makes the film." });
    }

    /// <summary>Shows what belongs to the workspace and hides the rest. The panels themselves stay as they were.</summary>
    void ArrangeWorkspace()
    {
        void Show(bool shown, params Control?[] controls) { foreach (var control in controls) if (control != null) control.Visible = shown; }
        Show(!CutMode, _viewportToolbarPanel, _layoutInspectorBody, _layoutOutlinerSection, _shotButtons);
        Show(CutMode, _cutTitlePanel, _cutShotPanel, _cutCameraPanel, _cutTransport);
        Show(SetMode, _timeStrip); Show(!SetMode, _animationWorkspace, _transportSpace);
        // The strip of time has one height; there is nothing to pull.
        _layoutWorkSplit.DraggingEnabled = !SetMode; _layoutWorkSplit.DraggerVisibility = SetMode ? SplitContainer.DraggerVisibilityEnum.HiddenCollapsed : SplitContainer.DraggerVisibilityEnum.Visible;
        if (_prevKeyButton != null && _nextKeyButton != null)
        {
            (_prevKeyButton.Text, _nextKeyButton.Text) = CutMode ? ("«|", "|»") : ("«◆", "◆»");
            _prevKeyButton.TooltipText = CutMode ? "Previous cut ([ or Alt+Left)" : "Previous keyframe ([ or Alt+Left)"; _nextKeyButton.TooltipText = CutMode ? "Next cut (] or Alt+Right)" : "Next keyframe (] or Alt+Right)";
        }
        ArrangeCameraMonitor(); SetAnimationWorkspaceMode(_animationWorkspaceMode); FitShotLane(); QueueTimeAxisLayout();
    }

    /// <summary>For commands whose result is on the time axis.</summary>
    void ShowTimeline() { if (!AnimateMode) ApplyWorkspacePreset("Animate"); }

    bool HandleWorkspaceShortcut(InputEvent input)
    {
        if (input is not InputEventKey { Pressed: true, Echo: false } key || IsBusy || GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit) return false;
        bool plain = !key.CtrlPressed && !key.MetaPressed && !key.AltPressed; int tab = key.Keycode switch { Key.Key1 => 0, Key.Key2 => 1, Key.Key3 => 2, _ => -1 };
        bool workspace = tab >= 0 && key.CtrlPressed && !key.AltPressed && !key.ShiftPressed, time = SetMode && plain && key.Keycode is Key.U or Key.Home or Key.End or Key.B or Key.N;
        if (!workspace && !(SetMode && time) || Descendants(this).OfType<Window>().Any(w => w.Visible)) return false;
        if (workspace) { ApplyWorkspacePreset(Workspaces[tab].Name); return true; }
        // The keys of the time axis also work over its strip in Set. Home and End belong to a list that has the focus.
        if (key.Keycode is Key.Home or Key.End && GetViewport().GuiGetFocusOwner() is Tree or ItemList) return false;
        switch (key.Keycode)
        {
            case Key.U: if (_timelinePropertyReveal == TimelinePropertyReveal.Animated) ShowTimeline(); else ApplyTimelinePropertyReveal(mode: TimelinePropertyReveal.Animated); break;
            case Key.Home: StopHistoryPlayback(); SetTime(0); break;
            case Key.End: StopHistoryPlayback(); SetTime(Math.Max(0, _duration - 1.0 / _fps)); break;
            case Key.B: if (key.ShiftPressed) ToggleWorkArea(); else SetWorkAreaIn(_time); break;
            default: if (key.ShiftPressed) ToggleWorkArea(); else SetWorkAreaOut(_time); break;
        }
        _timeStrip?.QueueRedraw(); return true;
    }

    // ---- The active camera in the view ----

    /// <summary>The active camera with its lens and picture. It lies in the corner of the 3D view, or stands beside it when it is large.</summary>
    Control BuildCameraMonitor()
    {
        _cameraChoice = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill, FitToLongestItem = false, ClipText = true, FocusMode = FocusModeEnum.None };
        _cameraChoice.AddThemeFontSizeOverride("font_size", 11); foreach (string state in new[] { "normal", "hover", "pressed" }) _cameraChoice.AddThemeStyleboxOverride(state, CompactStyle(new Color(state == "normal" ? "26262d" : "33333d"), 6, 2));
        _cameraChoice.ItemSelected += i => { if (!_refreshing && i >= 0 && i < _cameras.Count) SelectCamera(_cameras[(int)i]); };
        _lens = Spin(1, 300, .1, 35, true); _lens.Suffix = "mm"; _lens.CustomMinimumSize = new Vector2(98, 0); _lens.SizeFlagsHorizontal = SizeFlags.ShrinkEnd; _lens.TooltipText = "Focal length of the active camera"; _lens.ValueChanged += ChangeCameraLens;
        var key = CutButton("◆", CaptureCameraKey); key.TooltipText = "Key the place, direction and lens of the active camera at the playhead";
        _cameraMonitorMenu = new MenuButton { Icon = UiIcon("dots", new Color("d8d4e4"), 14), Flat = false, FocusMode = FocusModeEnum.None, TooltipText = "Size of the camera picture and its background" };
        foreach (string state in new[] { "normal", "hover", "pressed" }) _cameraMonitorMenu.AddThemeStyleboxOverride(state, CompactStyle(new Color(state == "normal" ? "26262d" : "33333d"), 5, 3));
        var popup = _cameraMonitorMenu.GetPopup(); popup.AddRadioCheckItem("No picture", 0); popup.AddRadioCheckItem("Small picture", 1); popup.AddRadioCheckItem("Large picture beside the view", 2); popup.AddSeparator(); popup.AddItem("Background of the camera…", 3);
        popup.IdPressed += id => { if (id < 3) ChooseCameraPicture(CameraPictures[(int)id]); else if (!OperationRunning()) OpenActiveCameraBackground(); };
        popup.AboutToPopup += () => { for (int i = 0; i < 3; i++) popup.SetItemChecked(i, CameraPictures[i] == CameraPicture); };

        _previewAspect = new AspectRatioContainer { Ratio = ProjectAspect, StretchMode = AspectRatioContainer.StretchModeEnum.Fit, MouseFilter = MouseFilterEnum.Ignore };
        _layoutCameraPreview = new SubViewportContainer { Stretch = true, MouseFilter = MouseFilterEnum.Ignore };
        _previewViewport = new SubViewport { Size = new Vector2I(480, 270), RenderTargetUpdateMode = SubViewport.UpdateMode.Always, PositionalShadowAtlasSize = 2048, Msaa3D = Viewport.Msaa.Msaa4X }; _layoutCameraPreview.AddChild(_previewViewport);
        _previewGuides = new PreviewGuideOverlay { App = this, MouseFilter = MouseFilterEnum.Ignore }; _previewGuides.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect); _layoutCameraPreview.AddChild(_previewGuides); _previewAspect.AddChild(_layoutCameraPreview);

        var bar = Row(_cameraChoice, _lens, key, _cameraMonitorMenu); bar.AddThemeConstantOverride("separation", 3);
        var box = new VBoxContainer(); box.AddThemeConstantOverride("separation", 3); box.AddChild(bar); box.AddChild(_previewAspect);
        _cameraMonitor = CompactPanel(box, 4, 4); _cameraMonitor.TooltipText = "Double-click to look through the camera";
        _cameraMonitor.GuiInput += input => { if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left, DoubleClick: true } && !OperationRunning() && !_pilot) TogglePilot(); };
        return _cameraMonitor;
    }
    string CameraPicture => CameraPictures.Contains(UiPrefs.CameraPicture) ? UiPrefs.CameraPicture : "Small";
    void ChooseCameraPicture(string size) { UiPrefs.CameraPicture = size; SaveUiPreferences(); if (_cameraMonitor != null) ArrangeCameraMonitor(); }

    bool CameraMonitorBeside => CameraPicture == "Large" && !_pilot && !CutMode;
    /// <summary>Through the camera the view itself is the picture, so only the camera and its lens stay.</summary>
    void ArrangeCameraMonitor()
    {
        if (_cameraMonitor == null) return;
        _cameraMonitor.Visible = !CutMode; _previewAspect!.Visible = !CutMode && !_pilot && CameraPicture != "Off";
        Node home = CameraMonitorBeside ? _viewRow : _sceneContainer; if (_cameraMonitor.GetParent() != home) _cameraMonitor.Reparent(home, false);
        _cameraMonitor.SizeFlagsHorizontal = _cameraMonitor.SizeFlagsVertical = _previewAspect.SizeFlagsVertical = CameraMonitorBeside ? SizeFlags.ExpandFill : SizeFlags.Fill;
        FitCameraMonitor(); RefreshPreviewRendering();
    }
    void FitCameraMonitor()
    {
        if (_cameraMonitor == null || _previewAspect == null) return;
        _previewAspect.Ratio = ProjectAspect;
        if (CameraMonitorBeside) { _previewAspect.CustomMinimumSize = Vector2.Zero; return; }
        var view = _sceneContainer.Size; if (view.X < 1) return;
        float width = Math.Clamp(view.X * .24f, 262, 380); _previewAspect.CustomMinimumSize = new Vector2(0, Mathf.Round(Math.Min((width - 10) / ProjectAspect, Math.Max(90, view.Y * .42f))));
        _cameraMonitor.SetAnchorsPreset(LayoutPreset.TopLeft); _cameraMonitor.Size = new Vector2(width, _cameraMonitor.GetCombinedMinimumSize().Y); _cameraMonitor.Position = new Vector2(view.X - _cameraMonitor.Size.X - 8, 8);
    }
    /// <summary>The room the camera takes in the corner of the view. The compass stands next to it.</summary>
    float CameraMonitorRoom => _cameraMonitor?.Visible == true && _cameraMonitor.GetParent() == _sceneContainer ? _cameraMonitor.Size.X + 12 : 0;

    // ---- Menus that are the same wherever they open ----

    void FillViewMenu(PopupMenu menu)
    {
        foreach (var (id, text) in new[] { (0, "Perspective"), (1, "Top (Numpad 7)"), (6, "Bottom (Ctrl+Numpad 7)"), (2, "Front (Numpad 1)"), (4, "Back (Ctrl+Numpad 1)"), (3, "Right (Numpad 3)"), (5, "Left (Ctrl+Numpad 3)") }) menu.AddItem(text, id);
        menu.AddSeparator(); menu.AddItem("Perspective / orthographic (Numpad 5)", 8); menu.AddItem("Working view / through camera (Numpad 0)", 9);
        menu.AddSeparator(); menu.AddItem("Frame selected (F)", 12); menu.AddItem("Reset working view", 7);
        menu.AddSeparator(); menu.AddCheckItem("Ground & grid", 20); menu.AddCheckItem("Object labels", 21); menu.AddCheckItem("Camera frustums", 22); menu.AddCheckItem("Rule of thirds", 10); menu.AddCheckItem("Safe frames (90% / 80%)", 11);
        menu.IdPressed += id =>
        {
            if (OperationRunning()) return;
            switch (id)
            {
                case 0: SetEditorAxisView("Perspective"); break;
                case 1: SetEditorAxisView("Top"); break;
                case 2: SetEditorAxisView("Front"); break;
                case 3: SetEditorAxisView("Right"); break;
                case 4: SetEditorAxisView("Back"); break;
                case 5: SetEditorAxisView("Left"); break;
                case 6: SetEditorAxisView("Bottom"); break;
                case 7: if (_pilot) TogglePilot(); ResetEditorView(); RefreshViewportViewMenu(); Status("Working view reset."); break;
                case 8: TogglePerspectiveOrthographicInPlace(); break;
                case 9: TogglePilot(); break;
                case 10: ChangeSceneSetting(s => s.ShowRuleOfThirds = !s.ShowRuleOfThirds); break;
                case 11: ChangeSceneSetting(s => s.ShowSafeFrames = !s.ShowSafeFrames); break;
                case 12: FrameSelected(); break;
                case 20: ChangeSceneSetting(s => s.GroundVisible = !s.GroundVisible); break;
                case 21: ChangeSceneSetting(s => s.ObjectLabelsVisible = !s.ObjectLabelsVisible); break;
                case 22: ToggleCameraFrustums(); break;
            }
        };
        menu.AboutToPopup += RefreshViewportViewMenu; _viewMenus.Add(menu);
    }
    Control BuildViewportViewMenu()
    {
        _viewportViewMenu = new MenuButton { Text = "View ⌄", FocusMode = FocusModeEnum.None, TooltipText = "Views from the sides, framing, and what the view shows" };
        FillViewMenu(_viewportViewMenu.GetPopup()); RefreshViewportViewMenu(); return _viewportViewMenu;
    }
    void RefreshViewportViewMenu()
    {
        if (_viewportViewMenu != null) _viewportViewMenu.Text = (_pilot || _editorViewPreset == "Perspective" ? "View" : _editorViewPreset) + " ⌄";
        foreach (var menu in _viewMenus)
        {
            void Check(int id, bool on) => menu.SetItemChecked(menu.GetItemIndex(id), on);
            Check(10, _sceneSettings.ShowRuleOfThirds); Check(11, _sceneSettings.ShowSafeFrames); Check(20, _sceneSettings.GroundVisible); Check(21, _sceneSettings.ObjectLabelsVisible); Check(22, _showCameraFrustums);
        }
        RefreshUnifiedWorkflow();
    }
    void ToggleCameraFrustums() { _showCameraFrustums = !_showCameraFrustums; UiPrefs.ShowCameraFrustums = _showCameraFrustums; SaveUiPreferences(); RefreshViewportViewMenu(); UpdatePreview(); }

    void FillAddMenu(PopupMenu menu)
    {
        foreach (var (id, text) in new[] { (0, "People & animals…"), (1, "Props & set…"), (2, "Motions…"), (3, "Poses…"), (-1, ""), (4, "Blockout box"), (5, "Dome"), (-1, ""), (6, "Camera from this view"), (7, "Copy of the active camera"), (8, "Camera moves…"), (-1, ""), (9, "Point light"), (10, "Directional light"), (11, "Light, sky & ground…"), (-1, ""), (12, "Folder  (Ctrl+Shift+G)"), (13, "Null / Pivot") })
            if (id < 0) menu.AddSeparator(); else menu.AddItem(text, id);
        menu.IdPressed += id =>
        {
            if (OperationRunning()) return;
            switch (id)
            {
                case 0: OpenLibrary("Models"); break;
                case 1: OpenLibrary("Objects"); break;
                case 2: OpenLibrary("Motions"); break;
                case 3: OpenLibrary("Poses"); break;
                case 4: AddFromLibrary("box"); break;
                case 5: AddShape("dome"); break;
                case 6: AddCameraFromView(false); break;
                case 7: AddCameraFromView(true); break;
                case 8: OpenLibrary("Cameras"); break;
                case 9: AddSceneLight("point_light"); break;
                case 10: AddSceneLight("directional_light"); break;
                case 11: OpenLibrary("Scene"); break;
                case 12: NewFolderFromSelection(); break;
                case 13: AddNullHelper(); break;
            }
        };
    }
    /// <summary>Opens the library; from the cut it goes to the set, where the library has its place.</summary>
    void OpenLibrary(string category) { if (CutMode) ApplyWorkspacePreset("Set"); ShowCategory(category); }

    /// <summary>Everything that leaves the program as a picture or a film.</summary>
    MenuButton BuildExportMenu()
    {
        var export = new MenuButton { Text = "Export ⌄", Flat = false, FocusMode = FocusModeEnum.None, TooltipText = "Export a shot, a frame, or the whole film" };
        foreach (string state in new[] { "normal", "hover", "pressed" }) export.AddThemeStyleboxOverride(state, CompactStyle(new Color(state == "normal" ? "e5e2ec" : "f4f2f8"), 8, 4));
        foreach (string color in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color" }) export.AddThemeColorOverride(color, new Color("202026"));
        var popup = export.GetPopup(); popup.AddItem("Shot…", 0); popup.AddItem("Frame…", 1); popup.AddSeparator(); popup.AddItem("All shots and the cut…", 2); popup.AddItem("Storyboard PDF…", 3); popup.AddItem("Edit list (EDL)…", 4);
        popup.IdPressed += id =>
        {
            if (OperationRunning()) return;
            switch (id) { case 0: OpenShotExport(); break; case 1: ExportFrame(); break; case 2: OpenAllShotsExport(); break; case 3: ChooseStoryboardFile(); break; case 4: ChooseEdlFile(); break; }
        };
        return export;
    }

    // ---- Time in Set ----

    /// <summary>The whole scene on one slim strip: shots, the In/Out range and the playhead. Click or drag moves the time.</summary>
    partial class TimeStripView : Control
    {
        public GoPrevisApp App = null!;
        bool _seeking;
        float X(double time) => (float)(time / Math.Max(1e-9, App._duration)) * Size.X;

        public override void _Draw()
        {
            var font = GetThemeDefaultFont(); DrawRect(new Rect2(Vector2.Zero, Size), new Color("202027")); float baseline = Size.Y * .5f + 4;
            if (App._shots.Count == 0)
            {
                double step = new[] { 1.0, 2, 5, 10, 15, 30, 60, 120, 300, 600, 1800, 3600 }.FirstOrDefault(s => X(s) >= 46, 7200);
                for (double time = 0; time < App._duration - 1e-6; time += step) { DrawLine(new Vector2(X(time), Size.Y - 5), new Vector2(X(time), Size.Y), new Color("5a5666")); DrawString(font, new Vector2(X(time) + 4, baseline), TimelineTimeText.Label(time, 60), HorizontalAlignment.Left, -1, 10, new Color("8a8698")); }
            }
            foreach (var shot in App.PlacedShots())
            {
                float from = X(shot.Start), to = Math.Min(Size.X, X(shot.End)); if (to - from < 1) continue; bool current = shot.Shot.Id == App._currentShotId;
                DrawRect(new Rect2(from, 1, Math.Max(1, to - from - 2), Size.Y - 2), new Color(current ? "7a66b5" : "4c3f73"));
                if (to - from > 18) DrawString(font, new Vector2(from + 6, baseline), (shot.Index + 1) + "  " + shot.Shot.Name, HorizontalAlignment.Left, to - from - 12, 11, new Color("f0edf8"));
            }
            if (App._workArea.Enabled) { float a = X(App._workArea.Start), b = X(App._workArea.End); DrawRect(new Rect2(0, 0, a, Size.Y), new Color(0, 0, 0, .5f)); DrawRect(new Rect2(b, 0, Math.Max(0, Size.X - b), Size.Y), new Color(0, 0, 0, .5f)); }
            float head = Math.Clamp(X(App._time), 1, Size.X - 1); DrawLine(new Vector2(head, 0), new Vector2(head, Size.Y), new Color("f2ecff"), 2);
        }
        public override void _GuiInput(InputEvent input)
        {
            if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left } button) _seeking = button.Pressed; else if (input is not InputEventMouseMotion || !_seeking) return;
            if (_seeking && input is InputEventMouse mouse) { App.SetPlaying(false); App.SetTime(App.WholeFrame(mouse.Position.X / Math.Max(1, Size.X) * App._duration)); }
            AcceptEvent();
        }
    }
}
