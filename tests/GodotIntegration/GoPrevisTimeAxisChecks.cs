using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    /// <summary>One time axis: the same moment stands at the same place in every lane, and real mouse events reach the right lane.</summary>
    async Task RunTimeAxisChecksAndQuit()
    {
        int checks = 0; void Check(bool value, string message) { Require(value, "Time axis: " + message); checks++; GD.Print("PASS Time axis: " + message); }
        async Task Settle(int frames = 4) { for (int i = 0; i < frames; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        string root = Path.GetFullPath(ProjectSettings.GlobalizePath("res://output/time-axis-checks/run-" + Guid.NewGuid().ToString("N")[..10])); Directory.CreateDirectory(root);
        async Task Snap(string name) { await Settle(); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); GetViewport().GetTexture().GetImage().SavePng(Path.Combine(root, name + ".png")); }
        void Mouse(Vector2 at, bool down, MouseButton button = MouseButton.Left, bool shift = false, bool twice = false) => GetViewport().PushInput(new InputEventMouseButton { ButtonIndex = button, Pressed = down, Position = at, GlobalPosition = at, ShiftPressed = shift, DoubleClick = twice, ButtonMask = down && button == MouseButton.Left ? MouseButtonMask.Left : 0 }, true);
        void Move(Vector2 at, Vector2 by, bool held, bool shift = false) => GetViewport().PushInput(new InputEventMouseMotion { Position = at, GlobalPosition = at, Relative = by, ShiftPressed = shift, ButtonMask = held ? MouseButtonMask.Left : 0 }, true);
        // The editor draws shot pictures when the real mouse rests; it cannot see that these events hold a button.
        async Task Pictures() { for (int i = 0; i < 400 && (_shotPicturesRunning || _shotPictureVersion != _documentStore.ContentVersion || _shots.Any(s => !_shotPictures.TryGetValue(s.Id, out var p) || p.Key != ShotPictureKey(s))); i++) await Settle(1); }
        async Task Click(Vector2 at, MouseButton button = MouseButton.Left) { Move(at, new(1, 0), false); Mouse(at, true, button); await Settle(1); Mouse(at, false, button); await Settle(3); }
        async Task Drag(Vector2 from, Vector2 to, bool shift = false)
        {
            await Pictures(); Move(from, new(1, 0), false); _shotPictureWait = 0; Mouse(from, true, shift: shift); await Settle(1);
            for (int i = 1; i <= 6; i++) { _shotPictureWait = 0; Move(from.Lerp(to, i / 6f), (to - from) / 6, true, shift); await Settle(1); }
            Mouse(to, false, shift: shift); await Settle(3);
        }
        float X(Control lane, double time) => lane.GlobalPosition.X + TimeX(TimeColumnIn(lane), time);
        Vector2 At(Control lane, double time, float y) => new(X(lane, time), lane.GlobalPosition.Y + y);
        bool Near(double a, double b, double within = 1e-6) => Math.Abs(a - b) <= within;
        float KeyLine(double time) => TimeX(_animationDope!.TimeColumn, time);
        int Row(string key) => _animationRows.FindIndex(r => r.Key == key);
        Vector2 RowAt(string key, float x, float y = 12) => _animationDope!.GlobalPosition + new Vector2(x, Row(key) * AnimationTrackCanvas.RowHeight + y);
        try
        {
            GetWindow().Mode = Window.ModeEnum.Windowed; GetWindow().Size = new(2600, 1500); await Settle(8);
            NewSceneCore(); foreach (var old in _entries.ToArray()) { Select(old); DeleteSelected(); }
            _duration = 8; _durationField.Value = 8; _animationTimeRange.SetDocument(8, _fps); _animationTimeRange.FitShot(); SetAnimationWorkspaceMode("Dope sheet"); ChooseAnimationRows(0);
            string walk = MotionCatalog.MaterializeSource(MotionCatalog.Find("human-walk-gesture")!);
            var anna = AddObject("actor", Vector3.Zero, "Anna"); var clip = new MotionClipData { MotionPath = walk, Name = "Walk", Start = 1, Duration = 3, SourceScale = .01f, Loop = false }; anna.Data.MotionClips = new() { clip }; RebuildTrack(anna);
            var box = AddObject("box", new(2, .5f, 0), "Moving box"); AddObject("box", new(4, .5f, 0), "Still box"); await Settle();
            void KeyX(Entry entry, double time, double value) { var channel = AnimationBindings().First(c => c.TargetId == entry.Data.Id && c.Path == "Transform.Position.X"); PropertyCurveRuntime.Upsert(channel.EnsureCurve(), time, value); }
            KeyX(box, 1, 0); KeyX(box, 5, 3); KeyX(anna, 2, 0); KeyX(anna, 6, 2); Select(null); await Settle(); RefreshAnimationWorkspace(); await Settle();

            // ---- What is listed ----
            string annaRow = "target:" + anna.Data.Id, boxRow = "target:" + box.Data.Id;
            Check(Row(annaRow) >= 0 && Row(boxRow) >= 0 && _animationRows.All(r => r.Label != "Still box"), "the timeline lists what moves and leaves still objects out");
            Check(_animationRows[Row(annaRow)].Lane == "Motion" && _animationRows[Row(boxRow)].Lane == "", "a motion clip lies on the row of its character");

            // ---- One place for one moment ----
            var tone = new byte[44 + 44100 * 2]; using (var w = new BinaryWriter(new MemoryStream(tone))) { w.Write("RIFF"u8); w.Write(36 + 88200); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(22050); w.Write(44100); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(88200); }
            string wav = Path.Combine(root, "Steps.wav"); File.WriteAllBytes(wav, tone); var sound = (await AddSoundAsync(wav, 2))!;
            SetTime(0); AddShot(); SetTime(4); SplitShotAtPlayhead(); await Settle();
            void Aligned(string when)
            {
                foreach (double time in new[] { _animationTimeRange.Start, _animationTimeRange.Start + _animationTimeRange.Span * .37, _animationTimeRange.End })
                {
                    float x = X(_timeRuler!, time);
                    Check(Near(X(_shotStrip!, time), x, .6) && Near(X(_soundLane!, time), x, .6) && Near(X(_animationNavigator!, time), x, .6), $"ruler, shots, sounds and the time window agree at {time:0.##} s {when}");
                }
                Check(Near(_shotStrip!.GlobalPosition.X + _shotStrip.Box(PlacedShots()[1]).Position.X, X(_timeRuler!, 4), .6) && Near(_soundLane!.GlobalPosition.X + _soundLane.Box(sound).Position.X, X(_timeRuler!, 2), .6), "a shot and a sound begin at their time on the ruler " + when);
            }
            void Keys(string when)
            {
                var channel = AnimationBindings().First(c => c.TargetId == box.Data.Id && c.Path == "Transform.Position.X"); ExpandAnimationChannel(channel); _animationStructureHash = 0; RefreshAnimationWorkspace();
                var key = channel.Curve()!.Keys.First(k => k.Time == 5);
                Check(Near(_animationDope!.GlobalPosition.X + _animationDope.KeyRect(channel.Identity, key.Id).GetCenter().X, X(_timeRuler!, 5), .6), "a key stands under its time on the ruler " + when);
                Check(Near(_timeline.GlobalPosition.X + _timeline.MotionClipRect(anna.Data.Id, clip.Id).Position.X, X(_timeRuler!, 1), .6), "a motion clip begins under its time on the ruler " + when);
            }
            Aligned("over the keys"); Keys("in the whole scene"); await Snap("keys");
            _animationTimeRange.SetWindow(.5, 5.5); await Settle(); Aligned("zoomed in"); Keys("zoomed in");
            SetAnimationWorkspaceMode("Graph"); await Settle(); Aligned("over the curves"); Check(Near(_animationGraph!.GlobalPosition.X + _animationGraph.PlotRect.Position.X, X(_timeRuler!, .5), .6), "the curves begin where the ruler begins"); _animationSelectedChannels.Clear(); _animationSelectedChannels.Add(box.Data.Id + ":Transform.Position.X"); RefreshAnimationWorkspace(); await Settle(); _animationGraph.FitValues(); await Snap("curves");
            SetAnimationWorkspaceMode("Clips"); await Settle(); Aligned("over separate tracks"); Check(Near(_timeline.GlobalPosition.X + _timeline.MotionClipRect(anna.Data.Id, clip.Id).Position.X, X(_timeRuler!, 1), .6), "separate tracks use the same ruler"); await Snap("tracks");
            SetAnimationWorkspaceMode("Dope sheet"); _animationTimeRange.FitShot(); ExpandAnimationRows(2); await Settle(); Aligned("back over the keys");

            // ---- Ruler ----
            await Drag(At(_timeRuler!, 1, 14), At(_timeRuler!, 3, 14)); Check(Near(_time, 3), "dragging the ruler moves the playhead");
            var drawn = new System.Collections.Generic.HashSet<Control>(); foreach (var lane in new Control[] { _timeRuler!, _shotStrip!, _soundLane!, _timeline, _animationNavigator! }) lane.Connect(CanvasItem.SignalName.Draw, Callable.From(() => { drawn.Add(lane); }));
            await Pictures(); await Settle(); drawn.Clear(); SetTime(2.5); await Settle(); Check(drawn.Count == 5, "the playhead moves in every lane at once"); SetTime(3);
            await Drag(At(_timeRuler!, 3, 14), At(_timeRuler!, 4, 14) + new Vector2(5, 0), true); Check(Near(_time, 4), "Shift on the ruler catches the cut between two shots");
            var middle = At(_shotStrip!, 4, 20); double span = _animationTimeRange.Span; Move(middle, new(1, 0), false); Mouse(middle, true, MouseButton.WheelUp); Mouse(middle, false, MouseButton.WheelUp); await Settle();
            Check(_animationTimeRange.Span < span && Near(X(_timeRuler!, 4), middle.X, 1.5), "the wheel over the shots zooms all lanes around the pointer"); Aligned("after the wheel"); _animationTimeRange.FitShot(); await Settle();
            ApplyWorkArea(new WorkAreaData { Enabled = true, Start = 2, End = 6 }); await Settle(); int undo = _documentStore.UndoCount;
            await Drag(At(_timeRuler!, 6, 4), At(_timeRuler!, 7, 4)); Check(Near(_workArea.End, 7) && Near(_workArea.Start, 2) && _documentStore.UndoCount == undo + 1, "the Out end in the ruler can be dragged in one Undo step");
            Undo(); Check(Near(_workArea.End, 6), "Undo returns the Out point"); ApplyWorkArea(new WorkAreaData { Enabled = false, Start = 0, End = 8 });

            // ---- Shots ----
            undo = _documentStore.UndoCount; float y = _shotStrip!.Box(PlacedShots()[1]).GetCenter().Y; string second = _shots[1].Id;
            await Drag(At(_shotStrip, 8, y) - new Vector2(2, 0), At(_shotStrip, 7, y) - new Vector2(2, 0)); Check(Near(_shots[1].End, 7) && Near(_shots[1].Start, 4) && _documentStore.UndoCount == undo + 1, "the end of a shot is trimmed on the axis");
            await Drag(At(_shotStrip, 5.5, y), At(_shotStrip, 6.5, y)); Check(Near(_shots[1].Start, 5) && Near(_shots[1].End, 8) && _shots[1].Id == second, "a shot slides to another part of the scene");
            await Drag(At(_shotStrip, 6, y), At(_shotStrip, 3, y)); await Settle(); Check(Near(_shots[1].Start, 2) && _shotStrip.Box(PlacedShots()[1]).Position.Y > _shotStrip.Box(PlacedShots()[0]).Position.Y + 20, "two shots of the same moment stand below each other"); await Snap("two-cameras");
            Undo(); Undo(); await Settle(); Check(Near(_shots[1].Start, 4) && Near(_shots[1].End, 7), "every move of a shot is one Undo step");
            sound = _sounds.Single(); undo = _documentStore.UndoCount; float sy = _soundLane!.Box(sound).GetCenter().Y;
            await Drag(At(_soundLane, 3, sy), At(_soundLane, 5, sy)); Check(Near(_sounds.Single().Start, 4, .06) && _documentStore.UndoCount == undo + 1, "a sound moves on the same axis");

            // ---- Motions and keys on one row ----
            anna = _entries.First(e => e.Data.Id == anna.Data.Id); box = _entries.First(e => e.Data.Id == box.Data.Id); clip = anna.Data.MotionClips.Single(); Select(null); ExpandAnimationRows(2); await Settle();
            var order = _animationRows.Where(r => r.Depth == 0).Select(r => r.Key).ToArray(); undo = _documentStore.UndoCount;
            await Drag(RowAt(annaRow, KeyLine(1.5), 6), RowAt(annaRow, KeyLine(2.5), 6)); clip = _entries.First(e => e.Data.Id == anna.Data.Id).Data.MotionClips.Single();
            Check(Near(clip.Start, 2, .05) && _documentStore.UndoCount == undo + 1 && _selected?.Data.Id == anna.Data.Id, "the clip is dragged on the character's row and selects the character");
            Check(_animationRows.Where(r => r.Depth == 0).Select(r => r.Key).SequenceEqual(order) && !_animationRows[Row(annaRow)].Expanded, "a click in the timeline leaves the rows where they are");
            Undo(); await Settle(); clip = _entries.First(e => e.Data.Id == anna.Data.Id).Data.MotionClips.Single(); Check(Near(clip.Start, 1), "Undo returns the clip");
            await Click(RowAt(annaRow, KeyLine(2), 18)); Check(_animationDope!.SelectedKeyCount == 1 && Near(_animationDope.SelectedTime ?? -1, 2), "a key at the lower edge is chosen above the clip");
            await Drag(RowAt(annaRow, KeyLine(2), 18), RowAt(annaRow, KeyLine(3), 18));
            Check(AnimationBindings().First(c => c.TargetId == anna.Data.Id && c.Path == "Transform.Position.X").Curve()!.Keys.Any(k => Near(k.Time, 3, .03)) && Near(_entries.First(e => e.Data.Id == anna.Data.Id).Data.MotionClips.Single().Start, 1), "dragging that key leaves the clip in place"); await Snap("clip-and-keys"); Undo(); await Settle();
            await Click(RowAt(boxRow, KeyLine(1))); Mouse(RowAt(boxRow, KeyLine(5)), true, shift: true); Mouse(RowAt(boxRow, KeyLine(5)), false, shift: true); await Settle(); Check(_animationDope.SelectedKeyCount == 2, "Shift adds another key to the selection");
            var last = _animationDope.SelectedKeyTimes().Max(); await Drag(new Vector2(X(_timeRuler!, last), _timeRuler!.GlobalPosition.Y + _timeRuler.Size.Y - 4), new Vector2(X(_timeRuler!, last + 1), _timeRuler.GlobalPosition.Y + _timeRuler.Size.Y - 4));
            Check(Near(_animationDope.SelectedKeyTimes().Max(), last + 1, .05), "the gold handles in the ruler retime the selected keys"); Undo(); await Settle();

            // ---- Selection from the scene and hidden properties ----
            var still = _entries.First(e => e.Data.Name == "Still box"); string stillRow = "target:" + still.Data.Id; Select(still); await Settle();
            Check(Row(stillRow) == 0 && _animationRows[0].Expanded && _animationRows.Any(r => r.Key == stillRow + "/more"), "an object selected in the scene is ready to be keyed on the first row");
            int shown = _animationRows.Count; await Click(RowAt(stillRow + "/more", 60)); Check(_animationRows.Count > shown && _animationRows[Row(stillRow + "/more")].Label.Contains("Fewer", StringComparison.Ordinal), "+ Animate property… lists every property");
            _animationDope.GetParent<ScrollContainer>().ScrollVertical = Row(stillRow + "/more") * 24; await Settle(); await Click(RowAt(stillRow + "/more", 60)); Check(_animationRows.Count == shown, "the same row hides them again");
            Select(null); await Settle(); Check(Row(stillRow) < 0, "a still object leaves the timeline with the selection");
            _animationDope.GetParent<ScrollContainer>().ScrollVertical = 0; await Settle(); await Click(RowAt(annaRow, 120)); Check(_selected?.Data.Id == anna.Data.Id, "a click on the name selects the character");
            await Click(RowAt(annaRow, 12)); Check(_animationRows[Row(annaRow)].Expanded && _animationRows.Any(r => r.TargetId == anna.Data.Id && r.Depth == 1), "the arrow opens the properties"); await Click(RowAt(annaRow, 12)); Check(!_animationRows[Row(annaRow)].Expanded, "and closes them");
            foreach (int choice in new[] { 1, 2, 3, 4, 0 }) { ChooseAnimationRows(choice); await Settle(2); Check(_animationShowMenu!.GetPopup().IsItemChecked(choice), "Show menu: " + _animationShowMenu.GetPopup().GetItemText(choice)); }
            _animationSearch!.Text = "walk"; _animationSearch.EmitSignal(LineEdit.SignalName.TextChanged, "walk"); await Settle(); Check(Row(annaRow) >= 0 && Row(boxRow) < 0, "the search finds a character by its motion"); _animationSearch.Text = ""; _animationSearch.EmitSignal(LineEdit.SignalName.TextChanged, ""); await Settle();

            // ---- Copying a clip on the keys ----
            anna = _entries.First(e => e.Data.Id == anna.Data.Id); Select(anna); CopyMotionClip(anna, anna.Data.MotionClips.Single()); SetTime(5); await Settle(); _animationDope.GrabFocus();
            Check(HandleAnimationWorkspaceShortcut(new InputEventKey { Keycode = Key.V, CtrlPressed = true, Pressed = true }) && _entries.First(e => e.Data.Id == anna.Data.Id).Data.MotionClips.Any(c => Near(c.Start, 5, .05)), "Ctrl+V over the keys pastes the copied clip at the playhead");
            anna = _entries.First(e => e.Data.Id == anna.Data.Id); undo = _documentStore.UndoCount; _timeline.DeleteAllMotion(anna); await Settle(); Check(_entries.First(e => e.Data.Id == anna.Data.Id).Data.MotionClips.Count == 0 && _documentStore.UndoCount == undo + 1 && Row(annaRow) >= 0 && _animationRows[Row(annaRow)].Lane == "", "deleting all motion clips keeps the row for the keys"); Undo(); await Settle();

            // ---- Saved project and small windows ----
            string file = Path.Combine(root, "axis.goprevis"); SaveTo(file); NewSceneCore(); await Settle(); LoadProjectFromPath(file); await Settle(8); clip = _entries.First(e => e.Data.Name == "Anna").Data.MotionClips.First(c => c.Start == 1); anna = _entries.First(e => e.Data.Name == "Anna"); box = _entries.First(e => e.Data.Name == "Moving box"); sound = _sounds.Single(); sound.Start = 2;
            Check(_shots.Count == 2 && _sounds.Count == 1 && Row("target:" + anna.Data.Id) >= 0, "an opened project shows its shots, sounds and motions at once"); Aligned("after opening");
            foreach (var size in new[] { new Vector2I(1100, 700), new Vector2I(1600, 900), new Vector2I(2600, 1500) })
            {
                GetWindow().ContentScaleFactor = 1; GetWindow().Size = size; await Settle(10); var view = GetViewportRect(); string at = $"at {size.X} × {size.Y}";
                foreach (var control in new Control[] { _timeRuler!, _shotStripPanel!, _soundPanel!, _animationNavigator!, _shotsToggle!, _animationShowMenu!, _animationSearch!, _workAreaToggle! }) Check(control.IsVisibleInTree() && view.Grow(1).Encloses(control.GetGlobalRect()), (control.Name.ToString().StartsWith('@') ? control.GetType().Name : control.Name) + " stays in the window " + at);
                Check(_shotsToggle!.Size.X >= _shotsToggle.GetThemeFont("font").GetStringSize(_shotsToggle.Text, fontSize: 11).X + 8, "the Shots button shows its whole text " + at);
                Check(_animationDopePanel!.Size.Y >= 48, "at least two rows are visible " + at); Aligned(at); await Snap("window-" + size.X);
            }
            GD.Print("TIME_AXIS_OK checks=" + checks + " output=" + root); GetTree().Quit(0);
        }
        catch (Exception error) { await Snap("failure"); GD.PrintErr("TIME_AXIS_FAILED " + error); GetTree().Quit(1); }
    }
}
