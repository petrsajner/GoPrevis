using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace GoPrevis;

/// <summary>
/// A picture beside the work: what the active camera sees, or the film, which shows every moment through the camera of its shot.
/// It is closed until it is asked for, and then nothing lies over the 3D view.
/// </summary>
public partial class GoPrevisApp
{
    static readonly string[] CameraPictures = { "Off", "Small", "Large" };
    PanelContainer? _cameraMonitor;
    MenuButton? _cameraMonitorMenu;
    Button? _monitorButton, _monitorCameraTab, _monitorFilmTab;
    Control? _cameraTools, _monitorEmpty;
    Label? _monitorTitle, _monitorEmptyText;
    Action? _monitorRestore;
    int _monitorKey, _monitorTurn;
    double _monitorAge;

    // ---- What it shows ----

    /// <summary>Off, Small in the corner of the view, or Large beside it.</summary>
    string CameraPicture => !UiPrefs.MonitorOpen ? "Off" : UiPrefs.CameraPicture == "Large" ? "Large" : "Small";
    bool FilmPicture => UiPrefs.MonitorFilm && _shots.Count > 0;
    /// <summary>Through the camera the view itself is its picture, and in Cut the view is the film.</summary>
    bool MonitorShown => UiPrefs.MonitorOpen && !CutMode && (FilmPicture || !_pilot);
    bool CameraMonitorBeside => CameraPicture == "Large" && MonitorShown;

    void ChooseCameraPicture(string size, bool? film = null)
    {
        UiPrefs.MonitorOpen = size != "Off"; if (size != "Off") UiPrefs.CameraPicture = size; if (film is { } wanted) UiPrefs.MonitorFilm = wanted;
        SaveUiPreferences(); if (_cameraMonitor != null) { ArrangeCameraMonitor(); UpdatePreview(); }
    }
    void ToggleCameraMonitor()
    {
        if (CutMode) { Status("In Cut the view itself shows the film."); return; }
        if (MonitorShown) { ChooseCameraPicture("Off"); return; }
        ChooseCameraPicture(UiPrefs.CameraPicture == "Large" ? "Large" : "Small", _pilot && _shots.Count > 0 ? true : null);
        Status(FilmPicture ? "The picture shows the film: every moment through the camera of its shot. M closes it." : _pilot ? "You are looking through the camera, so the view is its picture. It opens beside the working view." : "The picture shows what " + ActiveCameraName + " sees. M closes it.");
    }
    void ShowFilmPicture(bool film)
    {
        if (film && _shots.Count == 0) { ArrangeCameraMonitor(); Status("The film has no shots yet. Make them in Cut from the cameras."); return; }
        ChooseCameraPicture(CameraPicture == "Off" ? "Small" : CameraPicture, film);
    }

    /// <summary>The camera and the state in the picture, or null where the film has no shot.</summary>
    (CameraEntry Camera, string State)? PictureView
    {
        get
        {
            if (!FilmPicture) return ActiveCamera is { } active ? (active, _workingStateId) : null;
            return ShotAtPlayhead() is { } shot ? (ShotCamera(shot), _states.Any(s => s.Id == shot.StateId) ? shot.StateId : "") : null;
        }
    }
    StudioCameraRig PictureRig => PictureView?.Camera.Rig ?? _shot;

    // ---- The window ----

    Control BuildCameraMonitor()
    {
        Button Tab(string text, string tip, bool film)
        {
            var tab = Button(text, () => ShowFilmPicture(film), true); tab.TooltipText = tip; tab.AddThemeFontSizeOverride("font_size", 11);
            foreach (string state in new[] { "normal", "hover" }) tab.AddThemeStyleboxOverride(state, CompactStyle(new Color(state == "normal" ? "26262d" : "33333d"), 7, 2));
            foreach (string state in new[] { "pressed", "hover_pressed" }) tab.AddThemeStyleboxOverride(state, CompactStyle(new Color("4a3d70"), 7, 2)); return tab;
        }
        _monitorCameraTab = Tab("Camera", "What the active camera sees", false); _monitorFilmTab = Tab("Film", "The film at the playhead: each moment through the camera and the state of its shot. The working camera and the selection stay.", true);
        _monitorTitle = Text("", 11, true); _monitorTitle.ClipText = true; _monitorTitle.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis; _monitorTitle.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _cameraMonitorMenu = new MenuButton { Icon = UiIcon("dots", new Color("d8d4e4"), 14), Flat = false, FocusMode = FocusModeEnum.None, TooltipText = "Size of the picture and the background of the camera" };
        foreach (string state in new[] { "normal", "hover", "pressed" }) _cameraMonitorMenu.AddThemeStyleboxOverride(state, CompactStyle(new Color(state == "normal" ? "26262d" : "33333d"), 5, 3));
        var popup = _cameraMonitorMenu.GetPopup(); popup.AddRadioCheckItem("Small picture in the view", 1); popup.AddRadioCheckItem("Large picture beside the view", 2); popup.AddSeparator(); popup.AddItem("Background of the camera…", 3);
        popup.IdPressed += id => { if (id < 3) ChooseCameraPicture(CameraPictures[(int)id]); else if (!OperationRunning()) OpenActiveCameraBackground(); };
        popup.AboutToPopup += () => { for (int i = 0; i < 2; i++) popup.SetItemChecked(i, CameraPictures[i + 1] == CameraPicture); };
        var close = CutButton("✕", () => ChooseCameraPicture("Off")); close.TooltipText = "Close the picture (M)";

        _previewAspect = new AspectRatioContainer { Ratio = ProjectAspect, StretchMode = AspectRatioContainer.StretchModeEnum.Fit, MouseFilter = MouseFilterEnum.Ignore };
        _layoutCameraPreview = new SubViewportContainer { Stretch = true, MouseFilter = MouseFilterEnum.Ignore };
        _previewViewport = new SubViewport { Size = new Vector2I(480, 270), RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled, PositionalShadowAtlasSize = 2048, Msaa3D = Viewport.Msaa.Msaa4X }; _layoutCameraPreview.AddChild(_previewViewport);
        _previewGuides = new PreviewGuideOverlay { App = this, MouseFilter = MouseFilterEnum.Ignore }; _previewGuides.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect); _layoutCameraPreview.AddChild(_previewGuides);
        _monitorEmpty = new ColorRect { Color = new Color("101014"), MouseFilter = MouseFilterEnum.Ignore, Visible = false }; _monitorEmpty.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _monitorEmptyText = Text("No shot at this moment", 12, true); _monitorEmptyText.HorizontalAlignment = HorizontalAlignment.Center; _monitorEmptyText.VerticalAlignment = VerticalAlignment.Center; _monitorEmptyText.MouseFilter = MouseFilterEnum.Ignore; _monitorEmptyText.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _monitorEmpty.AddChild(_monitorEmptyText); _layoutCameraPreview.AddChild(_monitorEmpty); _previewAspect.AddChild(_layoutCameraPreview);

        var bar = Row(_monitorCameraTab, _monitorFilmTab, _monitorTitle, _cameraMonitorMenu, close); bar.AddThemeConstantOverride("separation", 3);
        var box = new VBoxContainer(); box.AddThemeConstantOverride("separation", 3); box.AddChild(bar); box.AddChild(_previewAspect);
        _cameraMonitor = CompactPanel(box, 4, 4); _cameraMonitor.TooltipText = "Double-click to look through this camera"; _cameraMonitor.Visible = false;
        _cameraMonitor.GuiInput += input => { if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left, DoubleClick: true }) LookThroughPicture(); };
        return _cameraMonitor;
    }
    void LookThroughPicture()
    {
        if (OperationRunning() || PictureView is not { } seen) return;
        if (FilmPicture && ShotAtPlayhead() is { } shot) { SetPlaying(false); GoToShot(shot, _time); }
        LookThroughCamera(); Status("Looking through " + seen.Camera.Name + ". Numpad 0 returns to the working view.");
    }
    /// <summary>The camera and its lens stand over the view while somebody works with them.</summary>
    Control BuildCameraTools()
    {
        _cameraChoice = new OptionButton { CustomMinimumSize = new Vector2(118, 0), FitToLongestItem = false, ClipText = true, FocusMode = FocusModeEnum.None };
        _cameraChoice.AddThemeFontSizeOverride("font_size", 11); foreach (string state in new[] { "normal", "hover", "pressed" }) _cameraChoice.AddThemeStyleboxOverride(state, CompactStyle(new Color(state == "normal" ? "26262d" : "33333d"), 6, 2));
        _cameraChoice.ItemSelected += i => { if (!_refreshing && i >= 0 && i < _cameras.Count) SelectCamera(_cameras[(int)i]); };
        _lens = Spin(1, 300, .1, 35, true); _lens.Suffix = "mm"; _lens.CustomMinimumSize = new Vector2(98, 0); _lens.SizeFlagsHorizontal = SizeFlags.ShrinkEnd; _lens.TooltipText = "Focal length of the active camera"; _lens.ValueChanged += ChangeCameraLens;
        var key = CutButton("◆", CaptureCameraKey); key.TooltipText = "Key the place, direction and lens of the active camera at the playhead";
        var row = Row(_cameraChoice, _lens, key); row.AddThemeConstantOverride("separation", 3); _cameraTools = row; row.Visible = false; return row;
    }

    /// <summary>The camera and its lens are at hand whenever a camera is what one works with: looked through, selected, or seen in the picture.</summary>
    void ShowCameraTools()
    {
        if (_cameraTools == null) return; bool wanted = _pilot || _selectedCamera != null || MonitorShown && !FilmPicture;
        // A small window has no room for the list; the tree chooses the camera there.
        if (_cameraTools.Visible != wanted) _cameraTools.Visible = wanted; if (_cameraChoice.Visible == _viewportToolbarCompact) _cameraChoice.Visible = !_viewportToolbarCompact;
    }
    void ArrangeCameraMonitor()
    {
        if (_cameraMonitor == null) return;
        bool shown = MonitorShown, beside = CameraMonitorBeside; _cameraMonitor.Visible = shown; _previewAspect!.Visible = shown;
        Node home = beside ? _viewRow : _sceneContainer; if (_cameraMonitor.GetParent() != home) _cameraMonitor.Reparent(home, false);
        _cameraMonitor.SizeFlagsHorizontal = _cameraMonitor.SizeFlagsVertical = _previewAspect.SizeFlagsVertical = beside ? SizeFlags.ExpandFill : SizeFlags.Fill;
        _monitorCameraTab!.SetPressedNoSignal(!FilmPicture); _monitorFilmTab!.SetPressedNoSignal(FilmPicture); _monitorButton?.SetPressedNoSignal(shown);
        ShowCameraTools();
        FitCameraMonitor(); RefreshPreviewRendering(); _viewportCompass?.QueueRedraw();
    }
    void FitCameraMonitor()
    {
        if (_cameraMonitor == null || _previewAspect == null) return;
        _previewAspect.Ratio = ProjectAspect;
        if (CameraMonitorBeside) { _previewAspect.CustomMinimumSize = Vector2.Zero; return; }
        var view = _sceneContainer.Size; if (view.X < 1) return;
        float width = Math.Clamp(view.X * .3f, 280, 460); _previewAspect.CustomMinimumSize = new Vector2(0, Mathf.Round(Math.Min((width - 10) / ProjectAspect, Math.Max(90, view.Y * .5f))));
        _cameraMonitor.SetAnchorsPreset(LayoutPreset.TopLeft); _cameraMonitor.Size = new Vector2(width, _cameraMonitor.GetCombinedMinimumSize().Y); _cameraMonitor.Position = new Vector2(view.X - _cameraMonitor.Size.X - 8, 8);
    }
    /// <summary>The room the picture takes in the corner of the view. The compass stands next to it.</summary>
    float CameraMonitorRoom => _cameraMonitor?.Visible == true && _cameraMonitor.GetParent() == _sceneContainer ? _cameraMonitor.Size.X + 12 : 0;

    // ---- Drawing ----

    /// <summary>A shot may show another state of the scene, or objects may differ for its camera. The view and the picture then cannot share one scene.</summary>
    SceneView? PictureScene => FilmPicture && PictureView is { } seen ? ViewFor(seen.State, seen.Camera.Id, null) : null;
    void RefreshPreviewRendering() => _previewViewport.RenderTargetUpdateMode = MonitorShown && PictureView != null && PictureScene == null ? SubViewport.UpdateMode.Always : SubViewport.UpdateMode.Disabled;

    void UpdateCameraMonitor(double delta)
    {
        if (_cameraMonitor == null || _renderingFrames || _shotPicturesRunning) return;
        ShowCameraTools(); if (_cameraMonitor.Visible != MonitorShown || _monitorFilmTab!.ButtonPressed != FilmPicture) ArrangeCameraMonitor();
        if (!MonitorShown) { _monitorKey = 0; return; }
        var seen = PictureView; var shot = FilmPicture ? ShotAtPlayhead() : null; _monitorEmpty!.Visible = seen == null;
        string title = seen is not { } picture ? "No shot" : (shot == null ? "" : $"{_shots.IndexOf(shot) + 1} · {shot.Name} · ") + $"{picture.Camera.Name} · {picture.Camera.Rig.FocalLengthMm:0.#} mm";
        if (_monitorTitle!.Text != title) { _monitorTitle.Text = title; _monitorTitle.TooltipText = title; }
        RefreshPreviewRendering(); if (PictureScene is not { } scene || IsBusy || DisplayServer.GetName() == "headless") { _monitorKey = 0; return; }
        // While something is dragged the scene changes without a new version of the project.
        int key = HashCode.Combine(_time, _documentStore.ContentVersion, scene.StateId, scene.CameraId, _previewViewport.Size, ProjectAspect); _monitorAge += delta;
        if (key == _monitorKey && (Input.GetMouseButtonMask() == 0 || _monitorAge < .1) || ++_monitorTurn % 2 == 0) return;
        _monitorKey = key; _monitorAge = 0; DrawPictureScene(scene, seen!.Value.Camera.Rig);
    }
    /// <summary>Gives one drawn frame to the picture alone: the scene is evaluated for it, drawn, and put back before anything else can touch it. The view keeps its last frame meanwhile.</summary>
    void DrawPictureScene(SceneView scene, StudioCameraRig rig)
    {
        var mode = _sceneViewport.RenderTargetUpdateMode;
        _monitorRestore = () =>
        {
            _monitorRestore = null; RenderingServer.FramePostDraw -= FinishPictureScene;
            _sceneView = null; try { SetTime(_time); } finally { _renderingFrames = false; _sceneViewport.RenderTargetUpdateMode = mode; }
            UpdatePreview();
        };
        _sceneView = scene; _renderingFrames = true;
        try
        {
            SetTime(_time); PlacePictureCamera(rig); UpdateLensFocus();
            _sceneViewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled; _previewViewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
            RenderingServer.FramePostDraw += FinishPictureScene;
        }
        catch { FinishPictureScene(); throw; }
    }
    void FinishPictureScene() { if (IsInsideTree()) _monitorRestore?.Invoke(); }
    void PlacePictureCamera(StudioCameraRig rig) { _previewCamera.GlobalTransform = rig.ShotCamera.GlobalTransform; rig.CopyLensTo(_previewCamera); }
}
