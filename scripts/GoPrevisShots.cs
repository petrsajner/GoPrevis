using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis;

/// <summary>Shots of the project: the strip above the timeline, their editing and playback of the cut.</summary>
public partial class GoPrevisApp
{
    List<ShotData> _shots = new();
    string _currentShotId = "";
    Control? _shotStripPanel;
    ShotStripView? _shotStrip;
    Button? _shotsToggle, _playCutButton;
    bool _playingCut, _cutTurnedPilotOn;
    int _cutIndex;
    readonly Dictionary<string, (int Key, ImageTexture Picture)> _shotPictures = new(StringComparer.Ordinal);
    double _shotPictureWait;
    long _shotPictureVersion = -1;
    bool _shotPicturesRunning, _shotPicturesStopped;
    double _shotPictureTime, _shotPictureReturn;
    Action? _restoreEditorView;

    List<PlacedShot> PlacedShots() => ShotSequence.Place(_shots, _duration, _fps);
    CameraEntry ShotCamera(ShotData shot) => _cameras.FirstOrDefault(c => c.Id == shot.CameraId) ?? _cameras.First(c => c.Id == ActiveCameraId);
    ShotData? CurrentShot => _shots.FirstOrDefault(s => s.Id == _currentShotId);

    void ApplyShots(IEnumerable<ShotData>? shots)
    {
        _shots = (shots ?? Array.Empty<ShotData>()).Select(s => s.Copy()).ToList();
        if (CurrentShot == null) _currentShotId = "";
        if (_shots.Count > 0) ShowShotStrip();
        RefreshShotStrip();
    }

    // ---- Strip ----

    Control BuildShotStrip()
    {
        _playCutButton = Button("▶ Play all", TogglePlayCut); _playCutButton.TooltipText = "Play all shots one after another, each through its own camera";
        var add = Button("+ Shot", AddShot); add.TooltipText = "Add a shot of the active camera. It covers the In/Out range, or the part of the scene after the last shot.";
        var split = Button("Split here", SplitShotAtPlayhead); split.TooltipText = "Divide the current shot at the playhead. The second part uses the active camera.";
        var more = new MenuButton { Text = "Export ⌄", FocusMode = FocusModeEnum.None, TooltipText = "Export the cut" };
        var popup = more.GetPopup();
        popup.AddItem("All shots and the cut…", 0); popup.AddItem("Storyboard PDF…", 1); popup.AddItem("Edit list (EDL)…", 2);
        popup.IdPressed += id => { if (OperationRunning()) return; if (id == 0) OpenAllShotsExport(); else if (id == 1) ChooseStoryboardFile(); else ChooseEdlFile(); };
        foreach (var button in new Button[] { _playCutButton, add, split, more })
        {
            button.AddThemeFontSizeOverride("font_size", 11);
            button.AddThemeStyleboxOverride("normal", CompactStyle(new Color("222228"), 6, 3)); button.AddThemeStyleboxOverride("hover", CompactStyle(new Color("303039"), 6, 3));
            button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        }
        var buttons = new GridContainer { Columns = 2, SizeFlagsVertical = SizeFlags.ShrinkCenter }; buttons.AddThemeConstantOverride("h_separation", 3); buttons.AddThemeConstantOverride("v_separation", 3);
        foreach (var button in new Button[] { _playCutButton, add, split, more }) buttons.AddChild(button);
        _shotStrip = new ShotStripView { App = this, CustomMinimumSize = new Vector2(120, 62), SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill, ClipContents = true };
        var row = new HBoxContainer(); row.AddThemeConstantOverride("separation", 6); row.AddChild(buttons); row.AddChild(_shotStrip);
        _shotStripPanel = CompactPanel(row, 5, 3); _shotStripPanel.Visible = false;
        return _shotStripPanel;
    }

    void ToggleShotStrip() { _shotStripPanel!.Visible = !_shotStripPanel.Visible; ApplyResponsiveLayout(); RefreshShotStrip(); }
    void ShowShotStrip() { if (_shotStripPanel is { Visible: false }) { _shotStripPanel.Visible = true; ApplyResponsiveLayout(); } }

    void RefreshShotStrip()
    {
        if (_shotStripPanel == null) return;
        RefreshOutlinerShots();
        if (_shotsToggle != null) { _shotsToggle.Text = _shots.Count == 0 ? "Shots" : "Shots " + _shots.Count; _shotsToggle.SetPressedNoSignal(_shotStripPanel.Visible); }
        foreach (string id in _shotPictures.Keys.Where(id => _shots.All(s => s.Id != id)).ToArray()) _shotPictures.Remove(id);
        _shotStrip!.QueueRedraw();
    }

    // ---- Editing ----

    void EditShots(string status, Action edit)
    {
        if (OperationRunning()) return;
        SetPlaying(false); PushUndo(); edit(); RefreshShotStrip(); RefreshProjectDirtyState(); Status(status);
    }

    void AddShot()
    {
        if (OperationRunning()) return;
        double frame = 1.0 / _fps, start = 0, end = _duration;
        if (_workArea.Enabled) { start = _workArea.Start; end = _workArea.End; }
        else if (_shots.Count > 0 && _shots[^1].End < _duration - frame) start = _shots[^1].End;
        var shot = new ShotData { Name = ShotSequence.NextName(_shots), CameraId = ActiveCameraId, StateId = _workingStateId, Start = start, End = end };
        EditShots($"{shot.Name} added · {ActiveCameraName} · {start:0.##}–{end:0.##} s.", () => { _shots.Add(shot); _currentShotId = shot.Id; });
        ShowShotStrip();
        SetTime(start);
    }

    void SplitShotAtPlayhead()
    {
        if (OperationRunning()) return;
        double frame = 1.0 / _fps, time = Math.Round(_time * _fps) / _fps;
        bool Holds(ShotData s) => time > s.Start + frame * .5 && time < s.End - frame * .5;
        var shot = CurrentShot is { } current && Holds(current) ? current : _shots.FirstOrDefault(Holds);
        if (shot == null) { Status(_shots.Count == 0 ? "Add a shot first, then move the playhead to where it should be cut." : "Move the playhead inside a shot to cut it there."); return; }
        var second = shot.Copy(); second.Id = Guid.NewGuid().ToString("N"); second.Name = ShotSequence.NextName(_shots); second.Start = time; second.CameraId = ActiveCameraId; second.StateId = _workingStateId; second.Notes = "";
        EditShots($"{shot.Name} cut at {time:0.##} s. {second.Name} continues with {ActiveCameraName}.", () => { shot.End = time; _shots.Insert(_shots.IndexOf(shot) + 1, second); _currentShotId = second.Id; });
    }

    void RemoveShot(ShotData shot) => EditShots(shot.Name + " removed from the cut. The scene stays as it is.", () => _shots.Remove(shot));

    void DuplicateShot(ShotData shot)
    {
        var copy = shot.Copy(); copy.Id = Guid.NewGuid().ToString("N"); copy.Name = ShotSequence.NextName(_shots);
        EditShots(copy.Name + " added.", () => { _shots.Insert(_shots.IndexOf(shot) + 1, copy); _currentShotId = copy.Id; });
    }

    /// <summary>Shows a shot: its camera and one time inside it.</summary>
    void GoToShot(ShotData shot, double sceneTime)
    {
        _currentShotId = shot.Id;
        var camera = ShotCamera(shot);
        if (camera.Id != ActiveCameraId) SetActiveCamera(camera.Id);
        SetWorkingState(shot.StateId);
        SetTime(sceneTime); _shotStrip?.QueueRedraw();
    }

    void EditShotDetails(ShotData shot)
    {
        if (OperationRunning()) return;
        SetPlaying(false);
        var dialog = new ConfirmationDialog { Title = "Shot", Exclusive = true }; dialog.GetOkButton().Text = "Apply"; AddChild(dialog);
        var name = new LineEdit { Text = shot.Name, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var camera = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        foreach (var item in _cameras) camera.AddItem(item.Name);
        camera.Select(Math.Max(0, _cameras.FindIndex(c => c.Id == ShotCamera(shot).Id)));
        var state = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill }; foreach (string id in _states.Select(s => s.Id).Prepend("")) state.AddItem(StateName(id));
        state.Select(_states.FindIndex(s => s.Id == shot.StateId) + 1);
        double frame = 1.0 / _fps;
        var start = Spin(0, Math.Max(0, _duration - frame), frame, shot.Start); var end = Spin(frame, _duration, frame, shot.End);
        var notes = new TextEdit { Text = shot.Notes, PlaceholderText = "Action, dialogue, notes for the storyboard…", CustomMinimumSize = new Vector2(360, 90), WrapMode = TextEdit.LineWrappingMode.Boundary };
        var grid = new GridContainer { Columns = 2 }; grid.AddThemeConstantOverride("h_separation", 10); grid.AddThemeConstantOverride("v_separation", 7);
        foreach (var (label, field) in new (string, Control)[] { ("Name", name), ("Camera", camera), ("State", state), ("Range (s)", Row(start, Text("–", 12), end)), ("Notes", notes) }) { if (field == state && _states.Count == 0) { state.QueueFree(); continue; } grid.AddChild(Text(label, 12, true)); grid.AddChild(field); }
        dialog.AddChild(grid); dialog.RegisterTextEnter(name);
        dialog.Confirmed += () =>
        {
            foreach (var spin in new[] { start, end }) spin.Apply();
            EditShots(name.Text + " updated.", () =>
            {
                shot.Name = name.Text; shot.CameraId = _cameras[camera.Selected].Id; if (_states.Count > 0) shot.StateId = state.Selected > 0 ? _states[state.Selected - 1].Id : ""; shot.Notes = notes.Text;
                shot.Start = Math.Min(start.Value, end.Value); shot.End = Math.Max(Math.Max(start.Value, end.Value), shot.Start + frame);
            });
            GoToShot(shot, shot.Start);
        };
        dialog.VisibilityChanged += () => { if (!dialog.Visible) dialog.QueueFree(); };
        dialog.PopupCentered(); name.GrabFocus(); name.SelectAll();
    }

    // ---- Playback of the cut ----

    void TogglePlayCut()
    {
        if (_playingCut) { SetPlaying(false); return; }
        if (OperationRunning()) return;
        if (_shots.Count == 0) { Status("Add a shot first: + Shot uses the active camera."); return; }
        var placed = PlacedShots(); int index = placed.FindIndex(p => p.Shot.Id == _currentShotId);
        bool resume = index >= 0 && ShotCamera(placed[index].Shot).Id == ActiveCameraId && _workingStateId == placed[index].Shot.StateId && _time >= placed[index].Start - 1e-6 && _time < placed[index].End - 1.5 / _fps;
        SetPlaying(false);
        if (!resume) { index = 0; GoToShot(placed[0].Shot, placed[0].Start); }
        if (!_pilot)
        {
            var (view, projection, fov, size, keep, target, yaw, pitch, distance, preset) = (_editorCamera.GlobalTransform, _editorCamera.Projection, _editorCamera.Fov, _editorCamera.Size, _editorCamera.KeepAspect, _orbitTarget, _yaw, _pitch, _distance, _editorViewPreset);
            _restoreEditorView = () => { (_orbitTarget, _yaw, _pitch, _distance, _editorViewPreset) = (target, yaw, pitch, distance, preset); (_editorCamera.Projection, _editorCamera.Fov, _editorCamera.Size, _editorCamera.KeepAspect) = (projection, fov, size, keep); _editorCamera.GlobalTransform = view; RefreshViewportViewMenu(); };
            TogglePilot(); _cutTurnedPilotOn = true;
        }
        _cutIndex = index; _playingCut = _playing = true; _play.Text = "Ⅱ"; _playCutButton!.Text = "Ⅱ Pause";
    }

    void AdvanceCut(double delta)
    {
        var placed = PlacedShots();
        if (_cutIndex >= placed.Count) { SetPlaying(false); return; }
        double next = _time + delta;
        while (next >= placed[_cutIndex].End - 1e-9)
        {
            double over = next - placed[_cutIndex].End;
            if (++_cutIndex >= placed.Count) { SetPlaying(false); GoToShot(placed[0].Shot, placed[0].Start); Status($"Cut played · {placed.Count} shots · {ShotSequence.Length(placed):0.##} s."); return; }
            next = placed[_cutIndex].Start + over;
            _currentShotId = placed[_cutIndex].Shot.Id;
            // Only the picture changes here. The camera list and the panels follow when playback stops.
            _shot = ShotCamera(placed[_cutIndex].Shot).Rig; _workingStateId = _states.Any(s => s.Id == placed[_cutIndex].Shot.StateId) ? placed[_cutIndex].Shot.StateId : "";
        }
        SetTime(next); _shotStrip?.QueueRedraw();
    }

    void EndCutPlayback()
    {
        if (!_playingCut) return;
        _playingCut = false; _playCutButton!.Text = "▶ Play all";
        if (_cutTurnedPilotOn) { _cutTurnedPilotOn = false; if (_pilot) { TogglePilot(); _restoreEditorView?.Invoke(); } }
        SetActiveCamera(ActiveCameraId); RefreshStateControls(); RefreshObjects(); _shotStrip?.QueueRedraw();
    }

    // ---- Pictures in the strip ----

    int ShotPictureKey(ShotData shot) => HashCode.Combine(_shotPictureVersion, shot.CameraId, shot.StateId, shot.Start, ProjectAspect);

    void PollShotPictures(double delta)
    {
        if (_shotPicturesRunning || _shotStripPanel?.IsVisibleInTree() != true || _shots.Count == 0 || DisplayServer.GetName() == "headless") return;
        if (_playing || IsBusy || _renderingFrames || Input.GetMouseButtonMask() != 0) { _shotPictureWait = 0; return; }
        if (_shotPictureVersion != _documentStore.ContentVersion) { _shotPictureVersion = _documentStore.ContentVersion; _shotPictureWait = 0; return; }
        if ((_shotPictureWait += delta) < .4) return;
        _shotPictureWait = 0;
        if (_shots.Any(s => !_shotPictures.TryGetValue(s.Id, out var p) || p.Key != ShotPictureKey(s))) RunSafeAsync(DrawShotPicturesAsync, "Shot pictures");
    }

    async Task DrawShotPicturesAsync()
    {
        _shotPicturesRunning = true; _shotPicturesStopped = false; _shotPictureReturn = _time;
        var size = new Vector2I(192, Math.Max(2, (int)Math.Round(96 / ProjectAspect) * 2));
        var renderer = new FrameRenderer(this, new FrameRenderPlan { Directory = "", Width = size.X, Height = size.Y, Fps = 24, Passes = new[] { "color" }, Png = false });
        try
        {
            foreach (var placed in PlacedShots())
            {
                int key = ShotPictureKey(placed.Shot);
                if (_shotPictures.TryGetValue(placed.Shot.Id, out var known) && known.Key == key) continue;
                _shotPictureTime = Math.Clamp(placed.Start, 0, _duration); _renderingFrames = true;
                var pixels = await renderer.PictureAsync(placed.Start, ShotCamera(placed.Shot), CancellationToken.None, placed.Shot.StateId);
                if (_time != _shotPictureTime || IsBusy || _playing) StopShotPictures();
                if (_shotPicturesStopped) break;
                using var image = Image.CreateFromData(size.X, size.Y, false, Image.Format.Rgb8, pixels);
                _shotPictures[placed.Shot.Id] = (key, ImageTexture.CreateFromImage(image));
            }
        }
        finally
        {
            StopShotPictures(); await renderer.DisposeAsync(); _shotPicturesRunning = false;
            _shotStrip?.QueueRedraw();
        }
    }

    /// <summary>Puts the scene back at once, before a click or a key reaches it. Pictures still missing are drawn when the editor rests again.</summary>
    void StopShotPictures()
    {
        if (!_shotPicturesRunning || _shotPicturesStopped) return;
        _shotPicturesStopped = true; _renderingFrames = false; _sceneView = null;
        if (IsInsideTree()) SetTime(_time == _shotPictureTime ? _shotPictureReturn : _time);
    }

    async Task FinishShotPicturesAsync()
    {
        StopShotPictures();
        while (_shotPicturesRunning && IsInsideTree()) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    partial class ShotStripView : Control
    {
        public GoPrevisApp App = null!;
        enum Drag { None, Seek, Move, Start, End }
        Drag _drag;
        ShotData? _shot;
        PlacedShot _before;
        float _pressX, _scale;
        int _insert = -1;
        bool _edited;

        List<PlacedShot> Placed => App.PlacedShots();
        float PixelsPerSecond(List<PlacedShot> placed) => _drag is Drag.Start or Drag.End ? _scale : (float)(Size.X / Math.Max(.001, ShotSequence.Length(placed)));
        Rect2 Box(PlacedShot shot, float scale) => new((float)shot.CutStart * scale + 1, 1, Math.Max(3, (float)shot.Length * scale - 2), Size.Y - 2);

        public override void _Draw()
        {
            var font = GetThemeDefaultFont(); var placed = Placed;
            if (placed.Count == 0) { DrawString(font, new Vector2(8, Size.Y * .5f + 4), "+ Shot adds " + App.ActiveCameraName + ". Split here divides a shot and continues with another camera.", HorizontalAlignment.Left, Size.X - 10, 11, new Color("9a96a8")); return; }
            float scale = PixelsPerSecond(placed);
            foreach (var item in placed)
            {
                var box = Box(item, scale); bool current = item.Shot.Id == App._currentShotId, found = App._cameras.Any(c => c.Id == item.Shot.CameraId);
                DrawRect(box, new Color(current ? "3a3150" : "24232b"));
                if (App._shotPictures.TryGetValue(item.Shot.Id, out var picture))
                {
                    var inner = box.Grow(-2); inner.Size = new Vector2(inner.Size.X, Math.Max(1, inner.Size.Y - 15)); inner.Position += new Vector2(0, 15);
                    float aspect = picture.Picture.GetWidth() / (float)picture.Picture.GetHeight(), step = inner.Size.Y * aspect;
                    for (float x = 0; x < inner.Size.X; x += step + 2)
                    {
                        float part = Math.Min(1, (inner.Size.X - x) / step);
                        DrawTextureRectRegion(picture.Picture, new Rect2(inner.Position + new Vector2(x, 0), new Vector2(step * part, inner.Size.Y)), new Rect2(0, 0, picture.Picture.GetWidth() * part, picture.Picture.GetHeight()));
                    }
                }
                DrawRect(box, new Color(current ? "b7a5ee" : "4a4756"), false, current ? 1.6f : 1);
                string label = item.Shot.Name + "  " + (found ? App.ShotCamera(item.Shot).Name : "Camera missing") + (item.Shot.StateId == "" ? "" : " · " + App.StateName(item.Shot.StateId)) + "  " + item.Length.ToString("0.##") + " s";
                if (box.Size.X > 16) DrawString(font, box.Position + new Vector2(5, 12), label, HorizontalAlignment.Left, box.Size.X - 8, 10, new Color(found ? "e6e3ee" : "ff8f80"));
            }
            if (_drag == Drag.Move && _insert >= 0)
            {
                float x = _insert < placed.Count ? (float)placed[_insert].CutStart * scale : Size.X - 2;
                DrawRect(new Rect2(Math.Max(0, x - 1.5f), 0, 3, Size.Y), new Color("ffdc62"));
            }
            int index = placed.FindIndex(p => p.Shot.Id == App._currentShotId);
            if (index >= 0 && App._time >= placed[index].Start - 1e-6 && App._time <= placed[index].End + 1e-6)
            {
                float x = (float)(placed[index].CutStart + App._time - placed[index].Start) * scale;
                DrawLine(new Vector2(x, 0), new Vector2(x, Size.Y), new Color("ffffff"), 1.5f);
            }
        }

        (PlacedShot Shot, Drag Part)? Hit(Vector2 position)
        {
            var placed = Placed; float scale = PixelsPerSecond(placed);
            foreach (var item in placed)
            {
                var box = Box(item, scale);
                if (position.X < box.Position.X - 1 || position.X > box.End.X + 1) continue;
                float edge = Math.Min(6, box.Size.X / 4);
                return (item, position.X <= box.Position.X + edge ? Drag.Start : position.X >= box.End.X - edge ? Drag.End : Drag.Seek);
            }
            return null;
        }

        void Seek(float x)
        {
            var placed = Placed; if (placed.Count == 0) return;
            double cut = Math.Clamp(x / PixelsPerSecond(placed), 0, ShotSequence.Length(placed));
            var item = placed.LastOrDefault(p => p.CutStart <= cut + 1e-9); if (item.Shot == null) item = placed[0];
            App.GoToShot(item.Shot, Math.Clamp(Math.Round((item.Start + cut - item.CutStart) * App._fps) / App._fps, item.Start, item.End - 1.0 / App._fps));
        }

        public override void _GuiInput(InputEvent input)
        {
            if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left } left)
            {
                if (left.Pressed)
                {
                    if (App.IsBusy || Hit(left.Position) is not { } hit) return;
                    if (left.DoubleClick) { _drag = Drag.None; App.EditShotDetails(hit.Shot.Shot); AcceptEvent(); return; }
                    App.SetPlaying(false); _scale = PixelsPerSecond(Placed); _drag = hit.Part; _shot = hit.Shot.Shot; _before = hit.Shot; _pressX = left.Position.X; _edited = false; _insert = -1;
                    if (_drag == Drag.Seek) Seek(left.Position.X); else App.GoToShot(_shot, _drag == Drag.Start ? _before.Start : _before.End - 1.0 / App._fps);
                }
                else if (_drag != Drag.None)
                {
                    if (_drag == Drag.Move && _insert >= 0 && _shot != null)
                    {
                        int from = App._shots.IndexOf(_shot), to = _insert > from ? _insert - 1 : _insert; var moved = _shot;
                        if (to != from) App.EditShots($"{moved.Name} is now shot {to + 1} of {App._shots.Count}.", () => { App._shots.Remove(moved); App._shots.Insert(to, moved); });
                    }
                    else if (_edited && _shot != null) { App.RefreshProjectDirtyState(); App.Status($"{_shot.Name} · {_shot.Start:0.##}–{_shot.End:0.##} s."); }
                    _drag = Drag.None; _insert = -1; QueueRedraw();
                }
                AcceptEvent();
            }
            else if (input is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } right && Hit(right.Position) is { } target && !App.IsBusy)
            {
                App.SetPlaying(false); App.GoToShot(target.Shot.Shot, target.Shot.Start); ShowMenu(target.Shot.Shot, right.GlobalPosition); AcceptEvent();
            }
            else if (input is InputEventMouseMotion motion)
            {
                if (_drag == Drag.None) { MouseDefaultCursorShape = Hit(motion.Position) is { Part: Drag.Start or Drag.End } ? CursorShape.Hsize : CursorShape.PointingHand; return; }
                if (_drag is Drag.Start or Drag.End) Trim(motion.Position.X);
                else if (_drag == Drag.Seek && motion.CtrlPressed) Seek(motion.Position.X);
                else if (_drag == Drag.Move || Math.Abs(motion.Position.X - _pressX) > 8)
                {
                    _drag = Drag.Move; var placed = Placed; float scale = PixelsPerSecond(placed);
                    _insert = placed.Count(p => (p.CutStart + p.Length * .5) * scale < motion.Position.X); QueueRedraw();
                }
                AcceptEvent();
            }
        }

        void Trim(float x)
        {
            double frame = 1.0 / App._fps, change = Math.Round((x - _pressX) / _scale * App._fps) / App._fps;
            double start = _before.Start, end = _before.End;
            if (_drag == Drag.Start) start = Math.Clamp(start + change, 0, end - frame); else end = Math.Clamp(end + change, start + frame, App._duration);
            if (Math.Abs(start - _shot!.Start) < 1e-9 && Math.Abs(end - _shot.End) < 1e-9) return;
            if (!_edited) { App.PushUndo(); _edited = true; }
            _shot.Start = start; _shot.End = end;
            App.SetTime(_drag == Drag.Start ? start : end - frame); QueueRedraw();
        }

        void ShowMenu(ShotData shot, Vector2 position)
        {
            var menu = new PopupMenu(); AddChild(menu);
            foreach (var (id, text) in new[] { (0, "Edit shot…"), (1, App._states.Count == 0 ? "Use the active camera" : "Use the active camera and state"), (2, "Use the In/Out range"), (3, "Duplicate"), (4, "Export this shot…"), (5, "Remove") }) menu.AddItem(text, id);
            menu.SetItemDisabled(2, !App._workArea.Enabled);
            menu.IdPressed += id =>
            {
                switch (id)
                {
                    case 0: App.EditShotDetails(shot); break;
                    case 1: App.EditShots($"{shot.Name} uses {App.ActiveCameraName}{(App._states.Count == 0 ? "" : " in " + App.StateName(App._workingStateId))}.", () => { shot.CameraId = App.ActiveCameraId; shot.StateId = App._workingStateId; }); break;
                    case 2: App.EditShots($"{shot.Name} · {App._workArea.Start:0.##}–{App._workArea.End:0.##} s.", () => { shot.Start = App._workArea.Start; shot.End = App._workArea.End; }); break;
                    case 3: App.DuplicateShot(shot); break;
                    case 4: App.OpenShotExportFor(shot); break;
                    case 5: App.RemoveShot(shot); break;
                }
            };
            menu.PopupHide += menu.QueueFree;
            menu.Position = (Vector2I)(GetScreenPosition() + (position - GlobalPosition)); menu.Popup();
        }
    }
}
