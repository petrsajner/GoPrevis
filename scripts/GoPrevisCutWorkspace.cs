using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace GoPrevis;

/// <summary>The Cut workspace: cameras as pictures on the left, the film in the middle, the shot on the right and only shots and sounds below.</summary>
public partial class GoPrevisApp
{
    bool CutMode => _workspacePreset == "Cut";
    Control? _layoutRail, _viewportToolbarPanel, _layoutInspectorBody, _cutTitlePanel, _cutShotPanel, _cutCameraPanel, _cutTransport;
    MenuButton? _cutExportMenu;
    Button? _prevKeyButton, _nextKeyButton, _cutViewButton, _cutUseButton;
    Label? _cutTitle, _cutTitleCamera, _cutFilmTime, _cutShotTitle, _cutShotHint;
    VBoxContainer? _cutShotFields;
    LineEdit? _cutShotName;
    TextEdit? _cutShotNotes;
    OptionButton? _cutShotCamera, _cutShotState;
    Label? _cutShotStateLabel;
    SpinBox? _cutShotStart, _cutShotEnd, _cutShotLength, _cutShotPlace;
    Action? _cutRestoreView;
    bool _cutTookPilot, _cutLaneWasShown, _refreshingCut;
    string _cutCategory = "", _cutTypingIn = "";
    List<string> _cutSelection = new();
    bool _cutCameraWasSelected;
    double _cutFollowedTime = double.NaN;
    int _cutPanelStamp;

    // ---- Entering and leaving ----

    /// <summary>Remembers how the working view stands and returns what puts it back.</summary>
    Action KeepEditorView()
    {
        var (view, projection, fov, size, keep, target, yaw, pitch, distance, preset) = (_editorCamera.GlobalTransform, _editorCamera.Projection, _editorCamera.Fov, _editorCamera.Size, _editorCamera.KeepAspect, _orbitTarget, _yaw, _pitch, _distance, _editorViewPreset);
        return () => { (_orbitTarget, _yaw, _pitch, _distance, _editorViewPreset) = (target, yaw, pitch, distance, preset); (_editorCamera.Projection, _editorCamera.Fov, _editorCamera.Size, _editorCamera.KeepAspect) = (projection, fov, size, keep); _editorCamera.GlobalTransform = view; RefreshViewportViewMenu(); };
    }

    void EnterCut()
    {
        SetPlaying(false);
        if (_poseEditing) StopPoseEditing(); if (_drawingPath) CancelDrawingPath(); CancelPlacement();
        _cutSelection = SelectedEntries().Select(e => e.Data.Id).ToList(); _cutCameraWasSelected = _selectedCamera != null; Select(null);
        _cutCategory = _category; if (_category != "Outliner") ShowCategory("Outliner");
        _cutLaneWasShown = _shotStripPanel!.Visible; _shotStripPanel.Visible = true;
        _cutTookPilot = !_pilot; if (!_pilot) LookThroughCamera();
        _cutFollowedTime = double.NaN; ArrangeCutPanels(); FitAnimationShot();
        if (_shots.Count > 0 && ShotAtPlayhead() == null) GoToShot(CurrentShot ?? _shots[0], (CurrentShot ?? _shots[0]).Start);
        UpdateCutWorkspace();
    }
    void LeaveCut()
    {
        SetPlaying(false); _cutTypingIn = "";
        if (_cutTookPilot && _pilot) { TogglePilot(); _cutRestoreView?.Invoke(); }
        _cutRestoreView = null; _shotStripPanel!.Visible = _cutLaneWasShown; ArrangeCutPanels();
        if (_cutCategory != "Outliner" && _category == "Outliner") ShowCategory(_cutCategory);
        var selected = _entries.Where(e => _cutSelection.Contains(e.Data.Id)).ToList();
        if (selected.Count > 0) SelectEntries(selected, ""); else if (_cutCameraWasSelected && _cameras.FirstOrDefault(c => c.Rig == _shot) is { } camera) SelectCamera(camera);
        _cutSelection.Clear();
    }
    /// <summary>Shows what belongs to the workspace and hides the rest. The panels themselves stay as they were.</summary>
    void ArrangeCutPanels()
    {
        bool cut = CutMode;
        foreach (var control in new Control?[] { _layoutRail, _viewportToolbarPanel, _layoutInspectorBody, _layoutOutlinerSection, _shotButtons, _shotsToggle }) if (control != null) control.Visible = !cut;
        foreach (var control in new Control?[] { _cutTitlePanel, _cutShotPanel, _cutCameraPanel, _cutTransport, _cutExportMenu }) if (control != null) control.Visible = cut;
        if (_prevKeyButton != null && _nextKeyButton != null)
        {
            (_prevKeyButton.Text, _nextKeyButton.Text) = cut ? ("«|", "|»") : ("«◆", "◆»");
            _prevKeyButton.TooltipText = cut ? "Previous cut ([ or Alt+Left)" : "Previous keyframe ([ or Alt+Left)"; _nextKeyButton.TooltipText = cut ? "Next cut (] or Alt+Right)" : "Next keyframe (] or Alt+Right)";
        }
        RefreshPreviewRendering(); SetAnimationWorkspaceMode(_animationWorkspaceMode); FitShotLane(); QueueTimeAxisLayout();
    }
    void RefreshPreviewRendering() => _previewViewport.RenderTargetUpdateMode = _previewAspect!.Visible && !CutMode ? SubViewport.UpdateMode.Always : SubViewport.UpdateMode.Disabled;

    void LookThroughCamera() { if (_pilot) return; _cutRestoreView = KeepEditorView(); TogglePilot(); }
    /// <summary>Leaves the camera to look around the scene, or returns to it.</summary>
    void ToggleCutView()
    {
        SetPlaying(false);
        if (_pilot) { TogglePilot(); _cutRestoreView?.Invoke(); Status("Working view. + From view makes a camera here."); }
        else { LookThroughCamera(); Status("Looking through " + ActiveCameraName + "."); }
    }

    // ---- What the panels are made of ----

    Control BuildCutTitle()
    {
        _cutTitle = Text("", 13); _cutTitleCamera = Text("", 12, true); _cutFilmTime = Text("", 12, true);
        _cutTitle.ClipText = _cutTitleCamera.ClipText = true; _cutTitle.TextOverrunBehavior = _cutTitleCamera.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _cutTitle.SizeFlagsHorizontal = _cutTitleCamera.SizeFlagsHorizontal = SizeFlags.ExpandFill; _cutTitleCamera.SizeFlagsStretchRatio = 1.2f;
        _cutUseButton = CutButton("Use in shot", () => { if (CurrentShot is { } shot && ActiveCamera is { } camera) UseCameraInShot(shot, camera); }, true); _cutUseButton.TooltipText = "The shot will be filmed by the camera you are looking through";
        _cutViewButton = CutButton("Look around", ToggleCutView);
        _cutTitlePanel = CompactPanel(Row(_cutTitle, _cutTitleCamera, _cutUseButton, _cutFilmTime, _cutViewButton), 8, 3); _cutTitlePanel.Visible = false; return _cutTitlePanel;
    }
    Button CutButton(string text, Action action, bool accent = false)
    {
        var button = Button(text, action); button.AddThemeFontSizeOverride("font_size", 11);
        button.AddThemeStyleboxOverride("normal", CompactStyle(new Color(accent ? "4a3d70" : "26262d"), 8, 3)); button.AddThemeStyleboxOverride("hover", CompactStyle(new Color(accent ? "5c4c8a" : "33333d"), 8, 3)); return button;
    }
    CameraEntry? ActiveCamera => _cameras.FirstOrDefault(c => c.Rig == _shot);

    Control BuildCutTransport()
    {
        var cut = CutButton("Cut here  C", CutHere, true); cut.TooltipText = "Divide the shot at the playhead (C). The part after it is filmed by the camera you are looking through.";
        var add = CutButton("+ Shot", AddShot); add.TooltipText = "Add a shot of the camera you are looking through. It fills the empty part at the playhead, the In/Out range, or the part after the last shot.";
        _cutTransport = Row(cut, add); _cutTransport.Visible = false; return _cutTransport;
    }
    MenuButton BuildCutExportMenu()
    {
        var more = new MenuButton { Text = "Export ⌄", FocusMode = FocusModeEnum.None, TooltipText = "Export the cut" }; var popup = more.GetPopup();
        popup.AddItem("All shots and the cut…", 0); popup.AddItem("Storyboard PDF…", 1); popup.AddItem("Edit list (EDL)…", 2);
        popup.IdPressed += id => { if (OperationRunning()) return; if (id == 0) OpenAllShotsExport(); else if (id == 1) ChooseStoryboardFile(); else ChooseEdlFile(); };
        return more;
    }

    /// <summary>Properties of the current shot. Every change is made at once and can be undone.</summary>
    Control BuildCutShotPanel()
    {
        double frame = 1.0 / _fps;
        _cutShotTitle = Text("Shot", 14); _cutShotHint = Text("", 12, true); _cutShotHint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _cutShotName = new LineEdit { SizeFlagsHorizontal = SizeFlags.ExpandFill }; _cutShotName.TextChanged += text => TypeInShot("name", shot => shot.Name = text);
        _cutShotNotes = new TextEdit { PlaceholderText = "Action, dialogue, notes for the storyboard…", CustomMinimumSize = new Vector2(0, 90), SizeFlagsVertical = SizeFlags.ExpandFill, WrapMode = TextEdit.LineWrappingMode.Boundary };
        _cutShotNotes.TextChanged += () => TypeInShot("notes", shot => shot.Notes = _cutShotNotes.Text);
        foreach (var field in new Control[] { _cutShotName, _cutShotNotes }) { field.FocusEntered += () => _cutTypingIn = ""; field.FocusExited += () => _cutTypingIn = ""; }
        _cutShotName.TextSubmitted += _ => _cutShotName.ReleaseFocus();
        _cutShotCamera = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill, FitToLongestItem = false, ClipText = true, TooltipText = "Or double-click a picture on the left, or drag it onto the shot" };
        _cutShotCamera.ItemSelected += i => { if (!_refreshingCut && CurrentShot is { } shot && i >= 0 && i < _cameras.Count) UseCameraInShot(shot, _cameras[(int)i]); };
        _cutShotState = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill, FitToLongestItem = false, ClipText = true };
        _cutShotState.ItemSelected += i =>
        {
            if (_refreshingCut || CurrentShot is not { } shot) return; string id = i > 0 && i <= _states.Count ? _states[(int)i - 1].Id : "";
            EditShots($"{shot.Name} · {StateName(id)}.", () => shot.StateId = id); GoToShot(shot, TimeInShot(shot));
        };
        _cutShotStart = Spin(0, 600, frame, 0, true); _cutShotEnd = Spin(0, 600, frame, 1, true); _cutShotLength = Spin(0, 600, frame, 1, true); _cutShotPlace = Spin(1, 1, 1, 1, true);
        _cutShotLength.TooltipText = "Changes where the shot ends"; _cutShotPlace.TooltipText = "When this shot plays in the film";
        _cutShotStart.ValueChanged += v => TrimShot(shot => { shot.Start = Math.Clamp(WholeFrame(v), 0, Math.Max(0, _duration - 1 / _fps)); shot.End = Math.Max(shot.End, shot.Start + 1 / _fps); });
        _cutShotEnd.ValueChanged += v => TrimShot(shot => { shot.End = Math.Max(WholeFrame(v), 1 / _fps); shot.Start = Math.Min(shot.Start, shot.End - 1 / _fps); });
        _cutShotLength.ValueChanged += v => TrimShot(shot => shot.End = Math.Clamp(WholeFrame(shot.Start + v), shot.Start + 1 / _fps, Math.Max(_duration, shot.Start + 1 / _fps)));
        _cutShotPlace.ValueChanged += v => { if (!_refreshingCut && CurrentShot is { } shot) MoveShotInFilm(shot, (int)Math.Round(v) - 1); };
        var grid = new GridContainer { Columns = 2 }; grid.AddThemeConstantOverride("h_separation", 10); grid.AddThemeConstantOverride("v_separation", 6);
        _cutShotStateLabel = Text("Scene state", 12, true);
        foreach (var (label, field) in new (Label, Control)[] { (Text("Name", 12, true), _cutShotName), (Text("Camera", 12, true), _cutShotCamera), (_cutShotStateLabel, _cutShotState), (Text("From – to", 12, true), Row(_cutShotStart, _cutShotEnd)), (Text("Length (s)", 12, true), _cutShotLength), (Text("Film order", 12, true), _cutShotPlace) }) { grid.AddChild(label); grid.AddChild(field); }
        var animate = CutButton("Animate this shot →", () => { if (CurrentShot is { } shot) AnimateShot(shot); }, true); animate.TooltipText = "Open the timeline with keys and curves on just this part of the scene, with the camera of the shot selected";
        var duplicate = CutButton("Duplicate", () => { if (CurrentShot is { } shot) DuplicateShot(shot); }); var export = CutButton("Export…", () => { if (CurrentShot is { } shot && !OperationRunning()) OpenShotExportFor(shot); }); export.TooltipText = "Export only this shot";
        var remove = CutButton("Remove", () => { if (CurrentShot is { } shot) RemoveShot(shot); }); remove.TooltipText = "Take the shot out of the film (Delete). The scene and the camera stay.";
        foreach (var button in new[] { duplicate, export, remove }) button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _cutShotFields = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill }; _cutShotFields.AddThemeConstantOverride("separation", 7);
        foreach (var item in new Control[] { grid, Text("Notes", 12, true), _cutShotNotes, animate, Row(duplicate, export, remove) }) _cutShotFields.AddChild(item);
        var box = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill }; box.AddThemeConstantOverride("separation", 8);
        foreach (var item in new Control[] { _cutShotTitle, _cutShotHint, _cutShotFields }) box.AddChild(item);
        var scroll = new ScrollContainer { Visible = false, SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true }; scroll.AddChild(box);
        _cutShotPanel = scroll; return scroll;
    }

    // ---- Editing ----

    /// <summary>Text goes into the shot as it is typed; one visit to the field is one step of Undo.</summary>
    void TypeInShot(string field, Action<ShotData> change)
    {
        if (_refreshingCut || CurrentShot is not { } shot) return;
        if (OperationRunning()) { _cutPanelStamp = 0; return; }
        string typing = field + ":" + shot.Id; if (_cutTypingIn != typing) { PushUndo(); _cutTypingIn = typing; }
        change(shot); _shotStrip?.QueueRedraw(); RefreshProjectDirtyState();
    }
    void TrimShot(Action<ShotData> change)
    {
        if (_refreshingCut || CurrentShot is not { } shot) return;
        if (OperationRunning()) { _cutPanelStamp = 0; return; }
        SetPlaying(false); PushUndo(); change(shot); RefreshShotStrip(); RefreshProjectDirtyState(); Status($"{shot.Name} · {shot.Start:0.##}–{shot.End:0.##} s.");
        SetTime(TimeInShot(shot));
    }
    bool ShotHolds(ShotData shot, double time) => time >= shot.Start - 1e-6 && time < shot.End - 1e-6;
    double TimeInShot(ShotData shot) => ShotHolds(shot, _time) ? _time : _time < shot.Start ? shot.Start : Math.Max(shot.Start, shot.End - 1.0 / _fps);
    /// <summary>The shot seen at the playhead: the current one when it covers this moment, otherwise the first in the film that does.</summary>
    ShotData? ShotAtPlayhead() => CurrentShot is { } current && ShotHolds(current, _time) ? current : _shots.FirstOrDefault(s => ShotHolds(s, _time));

    void UseCameraInShot(ShotData shot, CameraEntry camera)
    {
        if (OperationRunning()) { _cutPanelStamp = 0; return; }
        if (shot.CameraId != camera.Id) EditShots($"{shot.Name} is filmed by {camera.Name}.", () => shot.CameraId = camera.Id);
        GoToShot(shot, TimeInShot(shot));
    }
    /// <summary>Shows what a camera sees at the playhead. The film does not change until it is cut in.</summary>
    void LookAtCutCamera(CameraEntry camera)
    {
        if (OperationRunning()) return;
        SetPlaying(false); LookThroughCamera(); SetActiveCamera(camera.Id);
        Status(CurrentShot is { } shot && shot.CameraId != camera.Id ? $"Looking through {camera.Name}. C cuts to it at the playhead, a double-click puts it into {shot.Name}." : "Looking through " + camera.Name + ".");
    }
    /// <summary>Cuts at the playhead to the camera in view. At the first frame of a shot there is nothing to divide, so the shot takes the camera.</summary>
    void CutHere()
    {
        if (OperationRunning()) return;
        bool playing = _playingCut; double frame = 1.0 / _fps, time = Math.Round(_time * _fps) / _fps;
        if (ShotAtPlayhead() is { } shot && Math.Abs(shot.Start - time) < frame * .5 && ActiveCamera is { } camera && camera.Id != shot.CameraId) UseCameraInShot(shot, camera);
        else SplitShotAtPlayhead();
        if (playing) TogglePlayCut();
    }
    /// <summary>The part of the scene around a moment that no shot films, or null.</summary>
    (double Start, double End)? GapAt(double time)
    {
        double frame = 1.0 / _fps; if (_shots.Count == 0 || _shots.Any(s => ShotHolds(s, time))) return null;
        double start = _shots.Where(s => s.End <= time + 1e-6).Select(s => s.End).DefaultIfEmpty(0).Max(), end = _shots.Where(s => s.Start > time).Select(s => s.Start).DefaultIfEmpty(_duration).Min();
        return Math.Min(end, _duration) - start >= frame * .5 ? (start, Math.Min(end, _duration)) : null;
    }
    void AddShotInGap(CameraEntry camera, double time)
    {
        if (OperationRunning()) return;
        var (start, end) = GapAt(time) ?? (0, _duration);
        var shot = new ShotData { Name = ShotSequence.NextName(_shots), CameraId = camera.Id, StateId = _workingStateId, Start = start, End = end };
        int place = _shots.FindLastIndex(s => s.Start < start) + 1;
        EditShots($"{shot.Name} added · {camera.Name} · {start:0.##}–{end:0.##} s.", () => { _shots.Insert(place, shot); _currentShotId = shot.Id; });
        GoToShot(shot, TimeInShot(shot));
    }
    void NewCutCamera()
    {
        if (OperationRunning()) return;
        SetPlaying(false); AddCameraFromView(false); Select(null); LookThroughCamera();
        Status(ActiveCameraName + " added. Look with the right mouse button and move with W A S D; C cuts to it.");
    }
    /// <summary>From the cut to the keys of one shot: its part of the scene fills the timeline and its camera is selected.</summary>
    void AnimateShot(ShotData shot)
    {
        if (OperationRunning()) return;
        double time = TimeInShot(shot); ApplyWorkspacePreset("Animate"); GoToShot(shot, time); SelectCamera(ShotCamera(shot));
        _animationTimeRange.SetDocument(_duration, _fps); _animationTimeRange.SetWindow(shot.Start, shot.End);
        Status($"{shot.Name} · {ShotCamera(shot).Name} · {shot.Start:0.##}–{shot.End:0.##} s. Fit shows the whole scene again.");
    }
    void NameCurrentShot() { UpdateCutWorkspace(); _cutShotName!.GrabFocus(); _cutShotName.SelectAll(); }
    void JumpToAdjacentCut(int direction)
    {
        SetPlaying(false); double frame = 1.0 / _fps;
        var edges = _shots.SelectMany(s => new[] { s.Start, s.End }).Append(0).Append(_duration).Where(t => t <= _duration + 1e-6).Distinct().OrderBy(t => t).ToList();
        double next = direction > 0 ? edges.FirstOrDefault(t => t > _time + frame * .5, _duration) : edges.LastOrDefault(t => t < _time - frame * .5, 0); SetTime(next);
    }
    /// <summary>Play means the film in Cut and the scene everywhere else.</summary>
    void TogglePlay() { if (CutMode && _shots.Count > 0) TogglePlayCut(); else SetPlaying(!_playing); }

    // ---- Following the playhead ----

    void UpdateCutWorkspace()
    {
        if (!CutMode || _renderingFrames || _shotPicturesRunning && !_shotPicturesStopped) return;
        FollowCut(); RefreshCutTitle(); RefreshCutShotPanel(); RefreshCutCameras();
    }
    /// <summary>Moving the playhead into another shot shows that shot. Inside a shot the chosen camera stays, so that it can be compared and cut in.</summary>
    void FollowCut()
    {
        if (_playingCut || IsBusy || _shots.Count == 0 || _time == _cutFollowedTime && CurrentShot != null) return;
        bool again = double.IsNaN(_cutFollowedTime); _cutFollowedTime = _time; if (!again && CurrentShot is { } current && ShotHolds(current, _time)) return;
        if (ShotAtPlayhead() is { } shot) GoToShot(shot, _time);
    }
    void RefreshCutTitle()
    {
        void Put(Label label, string text) { if (label.Text != text) { label.Text = text; label.TooltipText = text; } }
        var placed = PlacedShots(); var here = ShotAtPlayhead(); int index = here == null ? -1 : placed.FindIndex(p => p.Shot == here); var camera = ActiveCamera;
        bool other = camera != null && CurrentShot is { } current && ShotCamera(current) != camera && !_playingCut;
        Put(_cutTitle!, here != null && index >= 0 ? $"Shot {index + 1} · {here.Name}" : _shots.Count == 0 ? "No shots yet" : "No shot at the playhead");
        Put(_cutTitleCamera!, !_pilot ? "Working view" : (camera?.Name ?? "") + $" · {camera?.Rig.FocalLengthMm:0.#} mm" + (other ? " · not in this shot" : "") + (_workingStateId == "" ? "" : " · " + StateName(_workingStateId)));
        _cutUseButton!.Visible = other; if (other) { string use = "Use in shot " + (_shots.IndexOf(CurrentShot!) + 1); if (_cutUseButton.Text != use) _cutUseButton.Text = use; }
        double total = placed.Count == 0 ? 0 : ShotSequence.Length(placed);
        Put(_cutFilmTime!, placed.Count == 0 ? "" : "Film " + (index >= 0 ? FilmTime(placed[index].CutStart + _time - placed[index].Start) : "–") + " / " + FilmTime(total));
        string view = _pilot ? "Look around" : "Back to the camera"; if (_cutViewButton!.Text != view) { _cutViewButton.Text = view; _cutViewButton.TooltipText = _pilot ? "Leave the camera and look around the scene. + From view then makes a camera there." : "See the film through its cameras again"; }
    }
    string FilmTime(double seconds) { long frame = (long)Math.Floor(seconds * _fps + .001); int timebase = FrameRates.Timebase(_fps); return $"{frame / timebase / 60:00}:{frame / timebase % 60:00}:{frame % timebase:00}"; }

    void RefreshCutShotPanel()
    {
        var shot = CurrentShot; var stamp = new HashCode(); stamp.Add(shot?.Id); stamp.Add(_shots.Count); stamp.Add(_duration); stamp.Add(_fps);
        if (shot != null) { stamp.Add(_shots.IndexOf(shot)); stamp.Add(shot.Name); stamp.Add(shot.Notes); stamp.Add(shot.CameraId); stamp.Add(shot.StateId); stamp.Add(shot.Start); stamp.Add(shot.End); }
        foreach (var camera in _cameras) { stamp.Add(camera.Id); stamp.Add(camera.Name); }
        foreach (var state in _states) { stamp.Add(state.Id); stamp.Add(state.Name); }
        int now = stamp.ToHashCode(); if (now == 0) now = 1; if (now == _cutPanelStamp) return;
        _cutPanelStamp = now; _refreshingCut = true;
        try
        {
            _cutShotFields!.Visible = shot != null; _cutShotHint!.Visible = shot == null;
            if (shot == null)
            {
                _cutShotTitle!.Text = "Shot";
                _cutShotHint.Text = _shots.Count == 0 ? "The film has no shots yet.\n\nChoose a camera on the left and press + Shot, or drag its picture into the Picture lane below." : "Choose a shot in the Picture lane below.";
                return;
            }
            int index = _shots.IndexOf(shot); _cutShotTitle!.Text = $"Shot {index + 1} of {_shots.Count}";
            // Text that comes from elsewhere, from Undo or another shot, ends the typing.
            if (_cutShotName!.Text != shot.Name) { _cutShotName.Text = shot.Name; _cutTypingIn = ""; } if (_cutShotNotes!.Text != shot.Notes) { _cutShotNotes.Text = shot.Notes; _cutTypingIn = ""; }
            _cutShotCamera!.Clear(); foreach (var camera in _cameras) _cutShotCamera.AddItem(camera.Name);
            int chosen = _cameras.FindIndex(c => c.Id == shot.CameraId); _cutShotCamera.Select(chosen); if (chosen < 0) _cutShotCamera.Text = "Camera missing";
            _cutShotState!.Clear(); foreach (string id in _states.Select(s => s.Id).Prepend("")) _cutShotState.AddItem(StateName(id));
            _cutShotState.Select(_states.FindIndex(s => s.Id == shot.StateId) + 1); _cutShotState.Visible = _cutShotStateLabel!.Visible = _states.Count > 0 || shot.StateId != "";
            foreach (var spin in new[] { _cutShotStart!, _cutShotEnd!, _cutShotLength! }) { spin.Step = 1.0 / _fps; spin.MaxValue = Math.Max(_duration, shot.End); }
            _cutShotStart!.Value = shot.Start; _cutShotEnd!.Value = shot.End; _cutShotLength!.Value = shot.End - shot.Start; _cutShotPlace!.MaxValue = _shots.Count; _cutShotPlace.Value = index + 1;
        }
        finally { _refreshingCut = false; }
    }
}
