using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace GoPrevis;

/// <summary>One time axis for shots, sounds, motions and keys: one ruler, one playhead, one zoom. The same moment has the same place in every lane.</summary>
public partial class GoPrevisApp
{
    TimeRulerView? _timeRuler;
    PanelContainer? _timeAxisPanel;
    Control? _animationToolbarPanel;
    MenuButton? _animationShowMenu;
    ScrollContainer? _clipTracksScroll;
    bool _animationShowEverything, _timeAxisLayoutQueued, _pressInTimeline;
    string _animationLastSelected = "", _animationAutoExpanded = "", _animationTopTarget = "";
    /// <summary>The key clipboard at the moment a motion clip was copied. While it is the same, the clip is what was copied last.</summary>
    PropertyKeyClipboard.Key? _keysWhenMotionCopied;
    readonly HashSet<string> _animationAllProperties = new(StringComparer.Ordinal), _animationCollapsedByUser = new(StringComparer.Ordinal);

    // ---- Shared column ----

    internal static float LaneLabelWidth(float width) => Math.Clamp(width * .23f, 220, 320);

    /// <summary>The part of a lane that shows time, in the lane's own coordinates. Keys, curves or clip tracks below decide where it is.</summary>
    internal Rect2 TimeColumnIn(Control lane)
    {
        var (source, column) = _animationWorkspaceMode switch
        {
            "Graph" => (_animationGraph as Control, _animationGraph?.PlotRect ?? default),
            "Clips" => (_timeline, _timeline.TimeColumn),
            _ => (_animationDope, _animationDope?.TimeColumn ?? default)
        };
        if (source == null || source == lane || !source.IsVisibleInTree() || source.Size.X <= 1)
        {
            // Without rows below, the ruler is the measure for every lane.
            if (_timeRuler is { Size.X: > 1 } ruler && ruler.IsInsideTree() && lane.IsInsideTree() && source != lane)
            { float label = LaneLabelWidth(ruler.Size.X); return new Rect2(ruler.GlobalPosition.X - lane.GlobalPosition.X + label, 0, Math.Max(1, ruler.Size.X - label - 12), lane.Size.Y); }
            if (source == lane) return new Rect2(column.Position.X, 0, column.Size.X, lane.Size.Y);
            float left = LaneLabelWidth(lane.Size.X); return new Rect2(left, 0, Math.Max(1, lane.Size.X - left - 12), lane.Size.Y);
        }
        return new Rect2(source.GlobalPosition.X - lane.GlobalPosition.X + column.Position.X, 0, column.Size.X, lane.Size.Y);
    }
    internal float TimeX(Rect2 column, double time) => column.Position.X + column.Size.X * (float)((time - _animationTimeRange.Start) / _animationTimeRange.Span);
    internal double TimeAt(Rect2 column, float x) => _animationTimeRange.Start + (x - column.Position.X) / column.Size.X * _animationTimeRange.Span;
    double WholeFrame(double time) => Math.Clamp(Math.Round(time * _fps) / _fps, 0, _duration);

    /// <summary>Times worth a line: whole seconds, or whole frames when the window is short. Main ones carry a label.</summary>
    internal List<(double Time, string Label)> TimeMarks(float width)
    {
        var marks = new List<(double, string)>(); double start = _animationTimeRange.Start, end = _animationTimeRange.End, second = width / Math.Max(1e-9, _animationTimeRange.Span);
        int timebase = FrameRates.Timebase(_fps), frames = 0; double step = 0;
        for (int n = 1; n < timebase && frames == 0; n++) if (timebase % n == 0 && n / _fps * second >= 70) frames = n;
        if (frames == 0) step = new[] { 1.0, 2, 5, 10, 15, 30, 60, 120, 300, 600, 1800, 3600 }.FirstOrDefault(s => s * second >= 56, 7200);
        double unit = frames > 0 ? frames / _fps : step;
        for (long i = (long)Math.Ceiling(start / unit - 1e-6); i * unit <= end + 1e-6; i++)
            marks.Add((i * unit, frames > 0 && i * frames % timebase != 0 ? (i * frames % timebase + timebase) % timebase + "f" : TimelineTimeText.Label(frames > 0 ? i * frames / timebase : i * unit, 60)));
        return marks;
    }

    /// <summary>The nearest shot edge, key, clip edge or In/Out point within a few pixels, otherwise the nearest frame.</summary>
    internal double MagnetTime(double time, double perPixel)
    {
        double best = double.NaN, distance = 12 * perPixel;
        void Consider(double candidate) { double d = Math.Abs(candidate - time); if (d < distance) { distance = d; best = candidate; } }
        foreach (var shot in _shots) { Consider(shot.Start); Consider(shot.End); }
        foreach (var row in _animationRows) if (!row.IsGroup) foreach (var channel in AnimationRowChannels(row)) if (channel.Curve() is { } curve) foreach (var key in curve.Keys) Consider(key.Time);
        foreach (var entry in _entries) foreach (var clip in entry.Data.MotionClips) { Consider(clip.Start); Consider(clip.Start + clip.Duration); }
        foreach (var sound in _sounds) { Consider(sound.Start); if (sound.Duration > 0) Consider(sound.End); }
        if (_workArea.Enabled) { Consider(_workArea.Start); Consider(_workArea.End); }
        return double.IsNaN(best) ? WholeFrame(time) : Math.Clamp(best, 0, _duration);
    }

    /// <summary>Wheel zooms and Shift+wheel, the middle button or Space+drag move the time window, the same in every lane.</summary>
    internal bool NavigateTime(Control lane, InputEvent input, ref float panFrom)
    {
        var column = TimeColumnIn(lane);
        if (input is InputEventMouseButton { Pressed: true } button)
        {
            if (button.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown)
            {
                if (button.Position.X < column.Position.X && !button.CtrlPressed) return false;
                bool up = button.ButtonIndex == MouseButton.WheelUp;
                if (button.ShiftPressed) _animationTimeRange.Pan(_animationTimeRange.Span * (up ? -.12 : .12)); else _animationTimeRange.Zoom(up ? .8 : 1.25, TimeAt(column, button.Position.X));
                lane.AcceptEvent(); return true;
            }
            if (button.ButtonIndex != MouseButton.Middle && !(button.ButtonIndex == MouseButton.Left && AnimationNavigationSpaceHeld)) return false;
            panFrom = button.Position.X; MarkAnimationNavigationPan(); lane.AcceptEvent(); return true;
        }
        if (float.IsNaN(panFrom)) return false;
        if (input is InputEventMouseMotion motion) { _animationTimeRange.Pan(-(motion.Position.X - panFrom) / column.Size.X * _animationTimeRange.Span); panFrom = motion.Position.X; lane.AcceptEvent(); return true; }
        if (input is InputEventMouseButton { Pressed: false }) { panFrom = float.NaN; lane.AcceptEvent(); return true; }
        return false;
    }

    // ---- Panel ----

    /// <summary>Ruler, shots, sounds, then the rows of the scene, and the time window at the bottom.</summary>
    Control BuildTimeAxis(Control tracks, params Control[] bodies)
    {
        _clipTracksScroll = (ScrollContainer)tracks; _animationLegacyPanel = tracks; tracks.Visible = false;
        _timeRuler = new TimeRulerView { App = this, CustomMinimumSize = new Vector2(0, 22), SizeFlagsHorizontal = SizeFlags.ExpandFill, ClipContents = true };
        var box = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill }; box.AddThemeConstantOverride("separation", 1);
        foreach (var lane in new[] { _timeRuler, BuildShotLane(), BuildSoundLane(), tracks }.Concat(bodies).Append(BuildTimeNavigator())) box.AddChild(lane);
        foreach (var source in new Control[] { _timeRuler, _animationDope!, _animationGraph!, _timeline }) source.Resized += QueueTimeAxisLayout;
        _timeAxisPanel = CompactPanel(box, 1, 1); _timeAxisPanel.SizeFlagsVertical = SizeFlags.ExpandFill; return _timeAxisPanel;
    }

    /// <summary>Called when anything that decides the time column changes its size. The lanes follow after the containers have settled.</summary>
    void QueueTimeAxisLayout()
    {
        if (_timeAxisLayoutQueued) return; _timeAxisLayoutQueued = true;
        Callable.From(() => { _timeAxisLayoutQueued = false; LayOutTimeAxis(); }).CallDeferred();
    }
    void LayOutTimeAxis()
    {
        if (_timeRuler == null || !IsInsideTree()) return;
        void Label(Control? child, float y, float height) { if (child?.GetParent() is Control lane) { child.Position = new Vector2(4, y); child.Size = new Vector2(Math.Max(1, TimeColumnIn(lane).Position.X - 10), height); } }
        Label(_shotButtons, 2, 21); Label(_animationNavigationControls, 1, 22);
        if (_workAreaToggle?.GetParent() == _timeRuler) { var size = _workAreaToggle.GetCombinedMinimumSize(); _workAreaToggle.Size = new Vector2(size.X, 20); _workAreaToggle.Position = new Vector2(TimeColumnIn(_timeRuler).Position.X - size.X - 6, 1); }
        RedrawTimeAxis();
    }
    void RedrawTimeAxis()
    {
        foreach (var lane in new Control?[] { _timeRuler, _shotStrip, _soundLane, _animationNavigator, _animationDope, _timeline }) lane?.QueueRedraw();
    }

    // ---- What the rows show ----

    /// <summary>Animated things and the selection. A search, a filter or a property shortcut replaces it.</summary>
    bool AnimationShowsRelevant => !_animationShowEverything && _animationAnimatedOnly?.ButtonPressed != true && _animationSelectedOnly?.ButtonPressed != true && _animationPinnedOnly?.ButtonPressed != true
        && string.IsNullOrWhiteSpace(_animationSearch?.Text) && _timelinePropertyReveal == TimelinePropertyReveal.All;
    static readonly (string Text, string Tip)[] AnimationShowChoices =
    {
        ("Animated + selected", "Everything that moves, and the selected object"), ("Everything", "Every property of every object"), ("Animated properties only (U)", "Properties whose keys change a value"),
        ("Selected object only", "All properties of the selected object"), ("Pinned properties only", "Properties marked with a star")
    };
    int AnimationShowChoice => _animationPinnedOnly?.ButtonPressed == true ? 4 : _animationAnimatedOnly?.ButtonPressed == true ? 2 : _animationSelectedOnly?.ButtonPressed == true ? 3 : _animationShowEverything ? 1 : 0;

    MenuButton BuildAnimationShowMenu()
    {
        var menu = new MenuButton { FocusMode = FocusModeEnum.None, TooltipText = "Choose what the timeline lists. U shows only the animated properties of the selection." };
        menu.AddThemeFontSizeOverride("font_size", 11); menu.AddThemeStyleboxOverride("normal", CompactStyle(new Color("222228"), 6, 4)); menu.AddThemeStyleboxOverride("hover", CompactStyle(new Color("303039"), 6, 4));
        var popup = menu.GetPopup();
        for (int i = 0; i < AnimationShowChoices.Length; i++) { popup.AddRadioCheckItem(AnimationShowChoices[i].Text, i); popup.SetItemTooltip(i, AnimationShowChoices[i].Tip); }
        popup.AddSeparator(); popup.AddItem("Expand all", 10); popup.AddItem("Expand animated properties", 11); popup.AddItem("Collapse all", 12);
        popup.AddSeparator(); popup.AddCheckItem("Separate track for every motion, path and pose", 20); popup.AddCheckItem("Shots of the film", 21);
        popup.AboutToPopup += () => popup.SetItemChecked(popup.GetItemIndex(21), _shotStripPanel?.Visible == true);
        popup.IdPressed += id =>
        {
            if (id == 20) SetAnimationWorkspaceMode(_animationWorkspaceMode == "Clips" ? "Dope sheet" : "Clips");
            else if (id == 21) ToggleShotStrip();
            else if (id >= 10) ExpandAnimationRows((int)id - 10);
            else ChooseAnimationRows((int)id);
        };
        _animationShowMenu = menu; return menu;
    }
    void ChooseAnimationRows(int choice)
    {
        ClearTimelinePropertyReveal(); if (_animationSearch != null) _animationSearch.Text = "";
        _animationShowEverything = choice == 1;
        _animationAnimatedOnly!.ButtonPressed = choice == 2; _animationSelectedOnly!.ButtonPressed = choice == 3; _animationPinnedOnly!.ButtonPressed = choice == 4;
        if (_animationWorkspaceMode == "Clips") SetAnimationWorkspaceMode("Dope sheet"); else RefreshAnimationWorkspace();
    }
    /// <summary>0 opens every listed row, 1 the animated properties, 2 closes all.</summary>
    void ExpandAnimationRows(int how)
    {
        ClearTimelinePropertyReveal();
        if (how != 0) _animationExpanded.Clear();
        if (how == 1) { _animationAnimatedOnly!.ButtonPressed = true; foreach (var channel in _animationAllChannels.Where(AnimationIsAnimated)) ExpandAnimationChannel(channel); }
        else if (how == 0)
        {
            bool relevant = AnimationShowsRelevant; var listed = _animationRows.Select(r => r.TargetId).ToHashSet(StringComparer.Ordinal);
            foreach (var channel in _animationAllChannels.Where(c => !relevant || listed.Contains(c.TargetId))) ExpandAnimationChannel(channel);
        }
        _animationAutoExpanded = ""; _animationStructureHash = 0; RefreshAnimationWorkspace();
    }
    void UpdateAnimationShowMenu()
    {
        if (_animationShowMenu == null) return;
        int choice = AnimationShowChoice; bool tracks = _animationWorkspaceMode == "Clips"; var popup = _animationShowMenu.GetPopup();
        _animationShowMenu.Text = "Show: " + (tracks ? "separate tracks" : choice switch { 0 => "animated + selected", 1 => "everything", 2 => "animated only", 3 => "selected only", _ => "pinned only" }) + " ⌄";
        for (int i = 0; i < AnimationShowChoices.Length; i++) popup.SetItemChecked(i, !tracks && i == choice);
        popup.SetItemChecked(popup.GetItemIndex(20), tracks);
    }

    void ToggleAnimationRow(string key)
    {
        bool open = _animationExpanded.Add(key); if (!open) _animationExpanded.Remove(key);
        if (key.StartsWith("target:", StringComparison.Ordinal) && !key.Contains('/')) { if (open) _animationCollapsedByUser.Remove(key); else _animationCollapsedByUser.Add(key); }
        if (_animationAutoExpanded == key) _animationAutoExpanded = "";
        _animationStructureHash = 0; RefreshAnimationWorkspace();
    }

    /// <summary>What an object does besides its keyed properties; each kind has its bar on the object's row.</summary>
    static List<string> AnimationLanes(Entry entry)
    {
        var lanes = new List<string>(3);
        if (entry.Data.MotionClips.Count > 0 || entry.NativeTrack == null && entry.Player != null && entry.Animation != "") lanes.Add("Motion");
        if (entry.Data.Path.Points.Count > 0) lanes.Add("Path");
        if (entry.Data.Attachments.Count > 0) lanes.Add("HandOver");
        return lanes;
    }
    List<string> AnimationLanes(CameraEntry camera) => CameraMovementActive(camera) ? new() { "CameraMove" } : new();
    static string LaneLabel(string lane) => lane switch { "HandOver" => "Held by", "CameraMove" => "Camera move", _ => lane };

    /// <summary>
    /// A selection made in the scene opens its row and brings it into view. One made by a click in the timeline leaves every row where it is, so nothing moves under the pointer.
    /// </summary>
    void FollowAnimationSelection(string selectedId)
    {
        if (selectedId == _animationLastSelected) return;
        _animationLastSelected = selectedId; if (_pressInTimeline) return;
        string key = "target:" + selectedId;
        if (_animationAutoExpanded != "" && _animationAutoExpanded != key) _animationExpanded.Remove(_animationAutoExpanded);
        if (_animationAutoExpanded != key) _animationAutoExpanded = "";
        if (selectedId != "" && !_animationCollapsedByUser.Contains(key) && _animationExpanded.Add(key)) _animationAutoExpanded = key;
        var entry = _entries.FirstOrDefault(e => e.Data.Id == selectedId); var camera = _cameras.FirstOrDefault(c => c.Id == selectedId);
        bool listed = entry != null && AnimationLanes(entry).Count > 0 || camera != null && AnimationLanes(camera).Count > 0 || _animationAllChannels.Any(c => c.TargetId == selectedId && AnimationHasKeys(c));
        _animationTopTarget = listed ? "" : selectedId;
        if (selectedId != "") Callable.From(() => ScrollAnimationRowIntoView(key)).CallDeferred();
    }
    /// <summary>For actions that rebuild the scene and select the same object again: its row stays as it was.</summary>
    void KeepTimelineRows(Action action)
    {
        bool pressed = _pressInTimeline; _pressInTimeline = true;
        try { action(); _animationLastSelected = _selected?.Data.Id ?? _selectedCamera?.Id ?? ""; } finally { _pressInTimeline = pressed; }
    }
    void ScrollAnimationRowIntoView(string key)
    {
        if (!IsInsideTree() || _animationDope?.GetParent() is not ScrollContainer scroll) return;
        int first = _animationRows.FindIndex(r => r.Key == key); if (first < 0) return;
        int last = first; while (last + 1 < _animationRows.Count && _animationRows[last + 1].TargetId == _animationRows[first].TargetId) last++;
        float top = first * AnimationTrackCanvas.RowHeight, bottom = (last + 1) * AnimationTrackCanvas.RowHeight;
        if (top < scroll.ScrollVertical || bottom - top >= scroll.Size.Y) scroll.ScrollVertical = (int)top; else if (bottom > scroll.ScrollVertical + scroll.Size.Y) scroll.ScrollVertical = (int)(bottom - scroll.Size.Y);
    }

    // ---- Ruler ----

    sealed partial class TimeRulerView : Control
    {
        public GoPrevisApp App = null!;
        enum Drag { None, Seek, In, Out }
        Drag _drag;
        float _panFrom = float.NaN;

        public override void _Ready() => TooltipText = "Drag to move the playhead; Shift catches keys, shots and clips. Drag the amber ends to set In and Out (B / N). Wheel zooms, Shift+wheel or the middle button moves the time window.";

        public override void _Draw()
        {
            var font = ThemeDB.FallbackFont; var column = App.TimeColumnIn(this); float left = column.Position.X, right = column.End.X, bottom = Size.Y;
            DrawRect(new Rect2(Vector2.Zero, Size), new Color("1c1c22")); DrawString(font, new Vector2(8, 15), "TIME", fontSize: 10, modulate: App._muted);
            var marks = App.TimeMarks(column.Size.X);
            if (marks.Count > 1)
            {
                double step = marks[1].Time - marks[0].Time; int parts = (marks[1].Time - marks[0].Time) / App._animationTimeRange.Span * column.Size.X > 90 ? 10 : 5;
                for (double t = marks[0].Time - step; t < marks[^1].Time + step; t += step / parts) { float x = App.TimeX(column, t); if (x >= left && x <= right) DrawLine(new Vector2(x, bottom - 4), new Vector2(x, bottom), new Color("45434f")); }
            }
            foreach (var (time, label) in marks)
            {
                float x = App.TimeX(column, time); DrawLine(new Vector2(x, bottom - 9), new Vector2(x, bottom), new Color("6a6676"));
                DrawString(font, new Vector2(Math.Min(x + 6, Size.X - 26), 14), label, fontSize: 10, modulate: label.EndsWith('f') ? App._muted : App._text);
            }
            if (App._workArea.Enabled)
            {
                float from = Math.Clamp(App.TimeX(column, App._workArea.Start), left, right), to = Math.Clamp(App.TimeX(column, App._workArea.End), left, right);
                DrawRect(new Rect2(from, 0, Math.Max(1, to - from), 3), new Color("e3b963"));
                foreach (float x in new[] { from, to }) DrawRect(new Rect2(x - 2, 0, 4, 9), new Color("f4d282"));
            }
            if (App._animationWorkspaceMode == "Dope sheet") App._animationDope!.DrawRetimeHandles(this, column);
            float head = App.TimeX(column, App._time); if (head < left - 1 || head > right + 1) return;
            DrawLine(new Vector2(head, 6), new Vector2(head, bottom), new Color("f2ecff"), 1.5f);
            DrawColoredPolygon(new[] { new Vector2(head - 5, 3), new Vector2(head + 5, 3), new Vector2(head + 5, 8), new Vector2(head, 14), new Vector2(head - 5, 8) }, new Color("f2ecff"));
        }

        public override void _GuiInput(InputEvent input)
        {
            if (App.NavigateTime(this, input, ref _panFrom)) return;
            var column = App.TimeColumnIn(this);
            if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left } button)
            {
                AcceptEvent(); if (!button.Pressed) { _drag = Drag.None; return; }
                if (App._exportBusy || App._aiBusy || button.Position.X < column.Position.X - 8) return;
                if (App._animationWorkspaceMode == "Dope sheet") App._animationDope!.GrabFocus();
                if (App._animationWorkspaceMode == "Dope sheet" && App._animationDope!.BeginRetime(button.Position.X - column.Position.X, button.Position.Y - Size.Y)) return;
                App.StopHistoryPlayback();
                if (App._workArea.Enabled && button.Position.Y <= 10)
                {
                    float from = App.TimeX(column, App._workArea.Start), to = App.TimeX(column, App._workArea.End);
                    if (Math.Abs(button.Position.X - from) <= 7) _drag = Drag.In; else if (Math.Abs(button.Position.X - to) <= 7) _drag = Drag.Out;
                    if (_drag != Drag.None) { App.PushUndo(); return; }
                }
                _drag = Drag.Seek; Follow(button.Position.X, button.ShiftPressed);
            }
            else if (input is InputEventMouseMotion motion && _drag != Drag.None) { Follow(motion.Position.X, motion.ShiftPressed); AcceptEvent(); }
        }
        void Follow(float x, bool magnet)
        {
            var column = App.TimeColumnIn(this); double time = App.TimeAt(column, x), frame = 1.0 / App._fps;
            time = magnet ? App.MagnetTime(time, App._animationTimeRange.Span / column.Size.X) : App.WholeFrame(time);
            if (_drag == Drag.Seek) App.SetTime(time);
            else if (_drag == Drag.In) App.UpdateWorkAreaFromNavigator(Math.Min(time, App._workArea.End - frame), App._workArea.End);
            else App.UpdateWorkAreaFromNavigator(App._workArea.Start, Math.Max(time, App._workArea.Start + frame));
        }
    }
}
