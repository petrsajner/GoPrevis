using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis;

/// <summary>Shots of the project: the lane on the time axis, their editing and playback of the cut.</summary>
public partial class GoPrevisApp
{
    List<ShotData> _shots = new();
    string _currentShotId = "";
    Control? _shotStripPanel;
    ShotStripView? _shotStrip;
    GridContainer? _shotButtons;
    Button? _shotsToggle, _playCutButton;
    bool _playingCut, _cutTurnedPilotOn;
    int _cutIndex;
    readonly Dictionary<string, (int Key, ImageTexture Picture)> _shotPictures = new(StringComparer.Ordinal);
    double _shotPictureWait;
    long _shotPictureVersion = -1;
    bool _shotPicturesRunning, _shotPicturesStopped;
    double _shotPictureTime, _shotPictureReturn;
    double _shotPicturePlayhead = double.NaN;
    Action? _restoreEditorView;

    List<PlacedShot> PlacedShots() => ShotSequence.Place(_shots, _duration, _fps);
    CameraEntry ShotCamera(ShotData shot) => _cameras.FirstOrDefault(c => c.Id == shot.CameraId) ?? _cameras.First(c => c.Id == ActiveCameraId);
    ShotData? CurrentShot => _shots.FirstOrDefault(s => s.Id == _currentShotId);

    void ApplyShots(IEnumerable<ShotData>? shots)
    {
        _shots = (shots ?? Array.Empty<ShotData>()).Select(s => s.Copy()).ToList();
        if (CurrentShot == null) _currentShotId = "";
        _cutFollowedTime = double.NaN; // Undo or another project: Cut looks again which shot is at the playhead.
        if (_shots.Count > 0) ShowShotStrip();
        RefreshShotStrip();
    }

    // ---- Strip ----

    /// <summary>The shots on the time axis, each over the part of the scene it films. The film plays them in the order of their numbers.</summary>
    Control BuildShotLane()
    {
        _playCutButton = Button("▶ Play all", TogglePlayCut); _playCutButton.TooltipText = "Play all shots one after another, each through its own camera";
        var add = Button("+ Shot", AddShot); add.TooltipText = "Add a shot of the active camera. It covers the In/Out range, or the part of the scene after the last shot.";
        var split = Button("Split here", SplitShotAtPlayhead); split.TooltipText = "Divide the current shot at the playhead. The second part uses the active camera.";
        var more = new MenuButton { Text = "Export ⌄", FocusMode = FocusModeEnum.None, TooltipText = "Export the cut" };
        var popup = more.GetPopup();
        popup.AddItem("All shots and the cut…", 0); popup.AddItem("Storyboard PDF…", 1); popup.AddItem("Edit list (EDL)…", 2);
        popup.IdPressed += id => { if (OperationRunning()) return; if (id == 0) OpenAllShotsExport(); else if (id == 1) ChooseStoryboardFile(); else ChooseEdlFile(); };
        _shotButtons = new GridContainer { Columns = 2 }; _shotButtons.AddThemeConstantOverride("h_separation", 3); _shotButtons.AddThemeConstantOverride("v_separation", 2);
        foreach (var button in new Button[] { add, _playCutButton, split, more })
        {
            button.AddThemeFontSizeOverride("font_size", 11); button.CustomMinimumSize = new Vector2(0, 21); button.ClipText = true;
            button.AddThemeStyleboxOverride("normal", CompactStyle(new Color("26262d"), 6, 1)); button.AddThemeStyleboxOverride("hover", CompactStyle(new Color("33333d"), 6, 1));
            button.SizeFlagsHorizontal = SizeFlags.ExpandFill; _shotButtons.AddChild(button);
        }
        _shotStrip = new ShotStripView { App = this, SizeFlagsHorizontal = SizeFlags.ExpandFill, ClipContents = true }; _shotStrip.AddChild(_shotButtons);
        var scroll = new ScrollContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled }; scroll.AddChild(_shotStrip);
        _shotStripPanel = scroll; FitShotLane(); return scroll;
    }

    void ToggleShotStrip() { _shotStripPanel!.Visible = !_shotStripPanel.Visible; ApplyResponsiveLayout(); RefreshShotStrip(); }
    void ShowShotStrip() { if (_shotStripPanel is { Visible: false }) { _shotStripPanel.Visible = true; ApplyResponsiveLayout(); } }

    /// <summary>One slim row without shots; with them a row of pictures, or more rows when cameras film the same moment.</summary>
    void FitShotLane()
    {
        if (_shotStrip == null || _shotStripPanel == null || _shotButtons == null) return;
        _shotStripPanel.SizeFlagsVertical = _shotStrip.SizeFlagsVertical = CutMode ? SizeFlags.ExpandFill : SizeFlags.Fill;
        if (CutMode)
        {
            // The pictures take all the room the sounds leave.
            float rows = _shotStrip.ArrangeRows(); _shotStrip.CustomMinimumSize = new Vector2(0, rows); _shotStripPanel.CustomMinimumSize = new Vector2(0, Math.Min(rows, 88)); QueueTimeAxisLayout(); return;
        }
        float height = _shotStrip.ArrangeRows(), shown = Math.Min(height, Math.Max(48, (_animationWorkspace?.Size.Y ?? 0) * .4f));
        for (int i = 0; i < _shotButtons.GetChildCount(); i++) ((Control)_shotButtons.GetChild(i)).Visible = i == 0 || _shots.Count > 0;
        _shotStrip.CustomMinimumSize = new Vector2(0, height);
        if (_shotStripPanel.CustomMinimumSize.Y == shown) return;
        _shotStripPanel.CustomMinimumSize = new Vector2(0, shown); if (_shotStripPanel.IsInsideTree()) ApplyResponsiveLayout(); QueueTimeAxisLayout();
    }

    void RefreshShotStrip()
    {
        if (_shotStripPanel == null) return;
        RefreshOutlinerShots();
        if (_shotsToggle != null) { _shotsToggle.Text = _shots.Count == 0 ? "Shots" : "Shots " + _shots.Count; _shotsToggle.SetPressedNoSignal(_shotStripPanel.Visible); }
        foreach (string id in _shotPictures.Keys.Where(id => _shots.All(s => s.Id != id)).ToArray()) _shotPictures.Remove(id);
        FitShotLane(); _shotStrip!.QueueRedraw();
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
        else if (CutMode && GapAt(_time) is { } gap) (start, end) = gap;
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

    /// <summary>Changes when the shot plays in the film; the part of the scene it shows stays.</summary>
    void MoveShotInFilm(ShotData shot, int place)
    {
        place = Math.Clamp(place, 0, _shots.Count - 1); if (_shots.IndexOf(shot) == place) return;
        EditShots($"{shot.Name} is now shot {place + 1} of {_shots.Count}.", () => { _shots.Remove(shot); _shots.Insert(place, shot); });
    }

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
        var place = Spin(1, _shots.Count, 1, _shots.IndexOf(shot) + 1); place.TooltipText = "When this shot plays in the film";
        var notes = new TextEdit { Text = shot.Notes, PlaceholderText = "Action, dialogue, notes for the storyboard…", CustomMinimumSize = new Vector2(360, 90), WrapMode = TextEdit.LineWrappingMode.Boundary };
        var grid = new GridContainer { Columns = 2 }; grid.AddThemeConstantOverride("h_separation", 10); grid.AddThemeConstantOverride("v_separation", 7);
        foreach (var (label, field) in new (string, Control)[] { ("Name", name), ("Camera", camera), ("State", state), ("Range (s)", Row(start, Text("–", 12), end)), ("Number in the film", place), ("Notes", notes) }) { if (field == state && _states.Count == 0) { state.QueueFree(); continue; } grid.AddChild(Text(label, 12, true)); grid.AddChild(field); }
        dialog.AddChild(grid); dialog.RegisterTextEnter(name);
        dialog.Confirmed += () =>
        {
            foreach (var spin in new[] { start, end, place }) spin.Apply();
            EditShots(name.Text + " updated.", () =>
            {
                shot.Name = name.Text; shot.CameraId = _cameras[camera.Selected].Id; if (_states.Count > 0) shot.StateId = state.Selected > 0 ? _states[state.Selected - 1].Id : ""; shot.Notes = notes.Text;
                shot.Start = Math.Min(start.Value, end.Value); shot.End = Math.Max(Math.Max(start.Value, end.Value), shot.Start + frame);
                _shots.Remove(shot); _shots.Insert(Math.Clamp((int)place.Value - 1, 0, _shots.Count), shot);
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
        if (!resume && CutMode && ShotAtPlayhead() is { } seen && _time < seen.End - 1.5 / _fps) { index = placed.FindIndex(p => p.Shot == seen); GoToShot(seen, _time); }
        else if (!resume) { index = 0; GoToShot(placed[0].Shot, placed[0].Start); }
        if (!_pilot)
        {
            _restoreEditorView = KeepEditorView();
            TogglePilot(); _cutTurnedPilotOn = true;
        }
        _cutIndex = index; _currentShotId = placed[index].Shot.Id; _playingCut = _playing = true; _play.Text = "Ⅱ"; _playCutButton!.Text = "Ⅱ Pause";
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
        if (_shotPicturesRunning || _shotStripPanel?.IsVisibleInTree() != true || _shots.Count == 0 && !CutMode || DisplayServer.GetName() == "headless") return;
        if (CutMode && _shotPicturePlayhead != _time) { _shotPicturePlayhead = _time; _shotPictureWait = 0; return; }
        if (_playing || IsBusy || _renderingFrames || Input.GetMouseButtonMask() != 0 || CutMode && GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit && _cutShotPanel!.IsAncestorOf(GetViewport().GuiGetFocusOwner())) { _shotPictureWait = 0; return; }
        if (_shotPictureVersion != _documentStore.ContentVersion) { _shotPictureVersion = _documentStore.ContentVersion; _shotPictureWait = 0; return; }
        if ((_shotPictureWait += delta) < .4) return;
        _shotPictureWait = 0;
        if (_shots.Any(s => !_shotPictures.TryGetValue(s.Id, out var p) || p.Key != ShotPictureKey(s)) || CamerasWithoutPicture().Count > 0) RunSafeAsync(DrawShotPicturesAsync, "Shot pictures");
    }

    async Task DrawShotPicturesAsync()
    {
        _shotPicturesRunning = true; _shotPicturesStopped = false; _shotPictureReturn = _time;
        var size = new Vector2I(384, Math.Max(2, (int)Math.Round(192 / ProjectAspect) * 2));
        var renderer = new FrameRenderer(this, new FrameRenderPlan { Directory = "", Width = size.X, Height = size.Y, Fps = 24, Passes = new[] { "color" }, Png = false });
        try
        {
            var wanted = PlacedShots().Select(p => (Pictures: _shotPictures, p.Shot.Id, Key: ShotPictureKey(p.Shot), Time: p.Start, Camera: ShotCamera(p.Shot), State: p.Shot.StateId)).ToList();
            wanted.AddRange(CamerasWithoutPicture().Select(c => (_cameraPictures, c.Id, CameraPictureKey(c), _time, c, _workingStateId)));
            foreach (var (pictures, id, key, time, camera, state) in wanted)
            {
                if (pictures.TryGetValue(id, out var known) && known.Key == key) continue;
                _shotPictureTime = Math.Clamp(time, 0, _duration); _renderingFrames = true;
                var pixels = await renderer.PictureAsync(time, camera, CancellationToken.None, state);
                if (_time != _shotPictureTime || IsBusy || _playing) StopShotPictures();
                if (_shotPicturesStopped) break;
                using var image = Image.CreateFromData(size.X, size.Y, false, Image.Format.Rgb8, pixels);
                pictures[id] = (key, ImageTexture.CreateFromImage(image)); _cutCameras?.QueueRedraw();
            }
        }
        finally
        {
            StopShotPictures(); await renderer.DisposeAsync(); _shotPicturesRunning = false;
            RefreshPreviewRendering(); _shotStrip?.QueueRedraw(); _cutCameras?.QueueRedraw();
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
        const float Slim = 25, Single = 48, Stacked = 32, CutLeast = 44, CutMost = 260;
        string _dropOn = "";
        double _dropAt = double.NaN;
        enum Drag { None, Seek, Slide, Start, End }
        Drag _drag;
        ShotData? _shot;
        PlacedShot _before;
        float _pressX, _panFrom = float.NaN;
        bool _edited;
        int _rowCount;
        readonly Dictionary<string, int> _rows = new(StringComparer.Ordinal);

        List<PlacedShot> Placed => App.PlacedShots();
        float RowHeight => App.CutMode ? Math.Clamp(Size.Y / Math.Max(1, _rowCount), CutLeast, CutMost) : _rowCount > 1 ? Stacked : Single;

        /// <summary>Shots that show the same moment stand below each other. A dragged shot keeps its row until it is dropped. Returns the height of the lane.</summary>
        public float ArrangeRows()
        {
            if (_drag is Drag.None or Drag.Seek)
            {
                _rows.Clear(); var ends = new List<double>();
                foreach (var shot in Placed.OrderBy(s => s.Start))
                {
                    int row = ends.FindIndex(end => end <= shot.Start + 1e-6); if (row < 0) { row = ends.Count; ends.Add(0); }
                    ends[row] = shot.End; _rows[shot.Shot.Id] = row;
                }
                _rowCount = ends.Count;
            }
            return App.CutMode ? Math.Max(1, _rowCount) * CutLeast : _rowCount == 0 ? Slim : _rowCount * RowHeight;
        }
        internal Rect2 Box(PlacedShot shot)
        {
            var column = App.TimeColumnIn(this); float from = App.TimeX(column, shot.Start), to = App.TimeX(column, shot.End);
            return new Rect2(from, _rows.GetValueOrDefault(shot.Shot.Id) * RowHeight + 1, Math.Max(3, to - from), RowHeight - 2);
        }

        public override void _Draw()
        {
            var font = GetThemeDefaultFont(); var column = App.TimeColumnIn(this); float left = column.Position.X, right = column.End.X; var placed = Placed;
            DrawRect(new Rect2(Vector2.Zero, Size), new Color("1b1b20")); DrawRect(column, new Color("202027"));
            if (placed.Count == 0) DrawString(font, new Vector2(left + 8, (App.CutMode ? Math.Min(Size.Y, RowHeight) : Size.Y) * .5f + 4), App.CutMode ? "No shots yet. Drag a camera here, or choose one and press + Shot." : "No shots yet. + Shot makes one with " + App.ActiveCameraName + ".", HorizontalAlignment.Left, column.Size.X - 12, 11, new Color("8a8698"));
            bool tall = RowHeight >= 60; int text = tall ? 12 : 10; float caption = tall ? 20 : 14;
            if (App.CutMode) DrawString(font, new Vector2(10, Math.Min(Size.Y, RowHeight * Math.Max(1, _rowCount)) / 2 + 4), "Picture", HorizontalAlignment.Left, left - 16, 12, new Color("d2cedd"));
            if (!double.IsNaN(_dropAt)) { var gap = App.GapAt(_dropAt) ?? (0, App._duration); float a = Math.Max(left, App.TimeX(column, gap.Start)), b = Math.Min(right, App.TimeX(column, gap.End)); if (b > a) DrawRect(new Rect2(a, 1, b - a, Math.Min(Size.Y, RowHeight) - 2), new Color("b7a5ee", .35f)); }
            foreach (var item in placed)
            {
                var whole = Box(item); float from = Math.Max(left, whole.Position.X), to = Math.Min(right, whole.End.X); if (to - from < 1) continue;
                var box = new Rect2(from + 1, whole.Position.Y, Math.Max(2, to - from - 2), whole.Size.Y);
                bool current = item.Shot.Id == App._currentShotId, found = App._cameras.Any(c => c.Id == item.Shot.CameraId);
                DrawRect(box, new Color(current ? "3a3150" : "26252e"));
                if (App._shotPictures.TryGetValue(item.Shot.Id, out var picture))
                {
                    var size = picture.Picture.GetSize(); float height = Math.Max(1, box.Size.Y - caption - 1), step = height * size.X / size.Y + 2, y = box.Position.Y + caption, end = box.End.X - 1;
                    for (int i = Math.Max(0, (int)((box.Position.X - whole.Position.X) / step)); whole.Position.X + 2 + i * step < end; i++)
                    {
                        float x0 = whole.Position.X + 2 + i * step, x1 = x0 + step - 2, a = Math.Max(x0, box.Position.X + 1), b = Math.Min(x1, end); if (b <= a) continue;
                        DrawTextureRectRegion(picture.Picture, new Rect2(a, y, b - a, height), new Rect2((a - x0) / (step - 2) * size.X, 0, (b - a) / (step - 2) * size.X, size.Y));
                    }
                }
                bool target = item.Shot.Id == _dropOn; DrawRect(box, new Color(target ? "ffe9a8" : current ? "b7a5ee" : "4a4756"), false, target ? 3 : current ? 1.6f : 1);
                string label = (item.Index + 1) + " · " + item.Shot.Name + "  " + (found ? App.ShotCamera(item.Shot).Name : "Camera missing") + (item.Shot.StateId == "" ? "" : " · " + App.StateName(item.Shot.StateId)) + "  " + item.Length.ToString("0.##") + " s";
                if (App.CutMode && box.Size.X > 16)
                {
                    // Number and name, the camera when the name does not tell it, and the length on the right.
                    var ink = new Color(found ? "f0edf8" : "ff8f80"); string title = (item.Index + 1) + " · " + item.Shot.Name, length = item.Length.ToString("0.00") + " s", camera = found ? App.ShotCamera(item.Shot).Name : "Camera missing";
                    float y = box.Position.Y + caption - (tall ? 5 : 3), titled = font.GetStringSize(title, fontSize: text).X, measured = font.GetStringSize(length, fontSize: text).X, room = box.Size.X - 12; bool timed = room > titled + measured + 10;
                    DrawString(font, new Vector2(box.Position.X + 6, y), title, HorizontalAlignment.Left, room, text, ink); if (timed) { DrawString(font, new Vector2(box.End.X - 6 - measured, y), length, HorizontalAlignment.Left, -1, text, ink); room -= measured + 10; }
                    if (room > titled + 40 && !camera.EndsWith(item.Shot.Name, StringComparison.OrdinalIgnoreCase)) DrawString(font, new Vector2(box.Position.X + 16 + titled, y), camera, HorizontalAlignment.Left, room - titled - 10, text - 1, new Color("aaa5ba"));
                }
                else if (box.Size.X > 16) DrawString(font, box.Position + new Vector2(5, caption - (tall ? 5 : 3)), label, HorizontalAlignment.Left, box.Size.X - 8, text, new Color(found ? "e6e3ee" : "ff8f80"));
            }
            float head = App.TimeX(column, App._time); if (head >= left - 1 && head <= right + 1) DrawLine(new Vector2(head, 0), new Vector2(head, Size.Y), new Color("f2ecff"), 1.5f);
        }

        (PlacedShot Shot, Drag Part)? Hit(Vector2 position)
        {
            if (position.X < App.TimeColumnIn(this).Position.X - 1) return null;
            var placed = Placed;
            // Neighbours share an edge: the current shot is the one being trimmed.
            foreach (var item in placed.OrderBy(p => p.Shot.Id == App._currentShotId ? 0 : 1))
            {
                var box = Box(item); if (!box.Grow(1).HasPoint(position)) continue;
                float edge = Math.Min(6, box.Size.X / 4);
                return (item, position.X <= box.Position.X + edge ? Drag.Start : position.X >= box.End.X - edge ? Drag.End : Drag.Slide);
            }
            return null;
        }

        void Seek(Vector2 position)
        {
            double time = App.WholeFrame(App.TimeAt(App.TimeColumnIn(this), position.X));
            if (Hit(position) is { } hit) App.GoToShot(hit.Shot.Shot, Math.Clamp(time, hit.Shot.Start, hit.Shot.End - 1.0 / App._fps)); else App.SetTime(time);
        }

        public override void _GuiInput(InputEvent input)
        {
            if (App.NavigateTime(this, input, ref _panFrom)) return;
            if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left } left)
            {
                if (left.Pressed)
                {
                    if (App.IsBusy || left.Position.X < App.TimeColumnIn(this).Position.X - 1) return;
                    App.SetPlaying(false); _pressX = left.Position.X; _edited = false; _shot = null;
                    if (Hit(left.Position) is not { } hit) { _drag = Drag.Seek; Seek(left.Position); AcceptEvent(); return; }
                    if (left.DoubleClick) { _drag = Drag.None; if (App.CutMode) { App.GoToShot(hit.Shot.Shot, App.TimeInShot(hit.Shot.Shot)); App.NameCurrentShot(); } else App.EditShotDetails(hit.Shot.Shot); AcceptEvent(); return; }
                    _shot = hit.Shot.Shot; _before = hit.Shot; _drag = left.CtrlPressed ? Drag.Seek : hit.Part;
                    if (_drag is Drag.Start or Drag.End) App.GoToShot(_shot, _drag == Drag.Start ? _before.Start : _before.End - 1.0 / App._fps); else Seek(left.Position);
                }
                else if (_drag != Drag.None)
                {
                    _drag = Drag.None;
                    if (_edited && _shot != null) { App.RefreshShotStrip(); App.RefreshProjectDirtyState(); App.Status($"{_shot.Name} · {_shot.Start:0.##}–{_shot.End:0.##} s."); }
                    _shot = null; _edited = false; QueueRedraw();
                }
                AcceptEvent();
            }
            else if (input is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } right && Hit(right.Position) is { } target && !App.IsBusy)
            {
                App.SetPlaying(false); App.GoToShot(target.Shot.Shot, target.Shot.Start); ShowMenu(target.Shot.Shot, right.Position); AcceptEvent();
            }
            else if (input is InputEventMouseMotion motion)
            {
                if (_drag == Drag.None)
                {
                    var over = Hit(motion.Position); MouseDefaultCursorShape = over is { Part: Drag.Start or Drag.End } ? CursorShape.Hsize : CursorShape.Arrow;
                    TooltipText = over is { } shot ? $"{shot.Shot.Shot.Name} · shot {shot.Shot.Index + 1} of {App._shots.Count} in the film\nDrag to film another part of the scene, drag an edge to trim. Double-click for details; right-click to change its order in the film." : ""; return;
                }
                if (_drag == Drag.Seek) Seek(motion.Position); else if (_edited || Math.Abs(motion.Position.X - _pressX) > (_drag == Drag.Slide ? 5 : 1)) Change(motion.Position.X, motion.ShiftPressed);
                AcceptEvent();
            }
        }

        // A camera from the Cut workspace: onto a shot it films that shot, beside the shots it makes a new one.
        public override bool _CanDropData(Vector2 at, Variant data)
        {
            _dropOn = ""; _dropAt = double.NaN; if (App.IsBusy || CameraIn(data) == null || at.X < App.TimeColumnIn(this).Position.X) { QueueRedraw(); return false; }
            if (Hit(at) is { } hit) _dropOn = hit.Shot.Shot.Id; else _dropAt = App.TimeAt(App.TimeColumnIn(this), at.X); QueueRedraw(); return true;
        }
        public override void _DropData(Vector2 at, Variant data)
        {
            _dropOn = ""; _dropAt = double.NaN; QueueRedraw(); if (CameraIn(data) is not { } camera) return;
            if (Hit(at) is { } hit) App.UseCameraInShot(hit.Shot.Shot, camera); else App.AddShotInGap(camera, App.TimeAt(App.TimeColumnIn(this), at.X));
        }
        CameraEntry? CameraIn(Variant data)
        {
            if (data.VariantType != Variant.Type.Dictionary) return null; var values = data.AsGodotDictionary(); if (!values.TryGetValue("cut_camera", out var id)) return null;
            string wanted = id.AsString(); return App._cameras.FirstOrDefault(c => c.Id == wanted);
        }
        public override void _Notification(int what) { if (what is (int)NotificationDragEnd or (int)NotificationMouseExit && (_dropOn != "" || !double.IsNaN(_dropAt))) { _dropOn = ""; _dropAt = double.NaN; QueueRedraw(); } }

        /// <summary>Edges catch the other shots and the In/Out points; Shift moves freely.</summary>
        void Change(float x, bool free)
        {
            double perPixel = App._animationTimeRange.Span / App.TimeColumnIn(this).Size.X, frame = 1.0 / App._fps, change = (x - _pressX) * perPixel, start = _before.Start, end = _before.End;
            var catches = App._shots.Where(s => s != _shot).SelectMany(s => new[] { s.Start, s.End }).Concat(App._workArea.Enabled ? new[] { App._workArea.Start, App._workArea.End } : Array.Empty<double>()).ToArray();
            double Caught(double edge) { var near = catches.Where(c => !free && Math.Abs(c - edge) < 7 * perPixel).OrderBy(c => Math.Abs(c - edge)).ToArray(); return near.Length > 0 ? near[0] - edge : double.NaN; }
            double Frame(double time) => Math.Round(time * App._fps) / App._fps;
            if (_drag == Drag.Slide)
            {
                double length = end - start, byStart = Caught(start + change), byEnd = Caught(end + change);
                if (!double.IsNaN(byStart) && !(Math.Abs(byEnd) < Math.Abs(byStart))) change += byStart; else if (!double.IsNaN(byEnd)) change += byEnd;
                start = Math.Clamp(Frame(start + change), 0, Math.Max(0, App._duration - length)); end = start + length;
            }
            else
            {
                double edge = (_drag == Drag.Start ? start : end) + change, caught = Caught(edge); edge = Frame(double.IsNaN(caught) ? edge : edge + caught);
                if (_drag == Drag.Start) start = Math.Clamp(edge, 0, end - frame); else end = Math.Clamp(edge, start + frame, App._duration);
            }
            if (Math.Abs(start - _shot!.Start) < 1e-9 && Math.Abs(end - _shot.End) < 1e-9) return;
            if (!_edited) { App.PushUndo(); _edited = true; }
            _shot.Start = start; _shot.End = end;
            App.SetTime(_drag == Drag.End ? end - frame : start); QueueRedraw();
        }

        void ShowMenu(ShotData shot, Vector2 position)
        {
            var menu = new PopupMenu(); AddChild(menu); int index = App._shots.IndexOf(shot);
            foreach (var (id, text) in new[] { (0, "Edit shot…"), (1, App._states.Count == 0 ? "Use the active camera" : "Use the active camera and state"), (2, "Use the In/Out range"), (8, "Animate this shot"), (6, "Earlier in the film"), (7, "Later in the film"), (3, "Duplicate"), (4, "Export this shot…"), (5, "Remove") }) menu.AddItem(text, id);
            menu.SetItemDisabled(2, !App._workArea.Enabled); menu.SetItemDisabled(4, index == 0); menu.SetItemDisabled(5, index == App._shots.Count - 1);
            menu.IdPressed += id =>
            {
                switch (id)
                {
                    case 0: App.EditShotDetails(shot); break;
                    case 8: App.AnimateShot(shot); break;
                    case 1: App.EditShots($"{shot.Name} uses {App.ActiveCameraName}{(App._states.Count == 0 ? "" : " in " + App.StateName(App._workingStateId))}.", () => { shot.CameraId = App.ActiveCameraId; shot.StateId = App._workingStateId; }); break;
                    case 2: App.EditShots($"{shot.Name} · {App._workArea.Start:0.##}–{App._workArea.End:0.##} s.", () => { shot.Start = App._workArea.Start; shot.End = App._workArea.End; }); break;
                    case 3: App.DuplicateShot(shot); break;
                    case 4: App.OpenShotExportFor(shot); break;
                    case 5: App.RemoveShot(shot); break;
                    case 6: App.MoveShotInFilm(shot, index - 1); break;
                    case 7: App.MoveShotInFilm(shot, index + 1); break;
                }
            };
            menu.PopupHide += menu.QueueFree;
            menu.Position = (Vector2I)(GetScreenPosition() + position); menu.Popup();
        }
    }
}
