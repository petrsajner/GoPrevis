using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    /// <summary>The Cut workspace with real mouse and key events: cameras, cutting, properties, playback, small windows and the way back.</summary>
    async Task RunCutChecksAndQuit()
    {
        int checks = 0; void Check(bool value, string message) { Require(value, "Cut: " + message); checks++; GD.Print("PASS Cut: " + message); }
        async Task Settle(int frames = 4) { for (int i = 0; i < frames; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        string root = Path.GetFullPath(ProjectSettings.GlobalizePath("res://output/cut-checks/run-" + Guid.NewGuid().ToString("N")[..10])); Directory.CreateDirectory(root);
        async Task Snap(string name) { await Settle(); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); GetViewport().GetTexture().GetImage().SavePng(Path.Combine(root, name + ".png")); }
        void Mouse(Vector2 at, bool down, bool twice = false, MouseButton button = MouseButton.Left) => GetViewport().PushInput(new InputEventMouseButton { ButtonIndex = button, Pressed = down, DoubleClick = twice, Position = at, GlobalPosition = at, ButtonMask = down ? MouseButtonMask.Left : 0 }, true);
        void Move(Vector2 at, Vector2 by, bool held) => GetViewport().PushInput(new InputEventMouseMotion { Position = at, GlobalPosition = at, Relative = by, ButtonMask = held ? MouseButtonMask.Left : 0 }, true);
        async Task Press(Key key) { foreach (bool down in new[] { true, false }) { GetViewport().PushInput(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = down }, true); await Settle(2); } }
        async Task Pictures() { for (int i = 0; i < 500 && (_shotPicturesRunning || _shotPictureVersion != _documentStore.ContentVersion || CutMode && _shotPicturePlayhead != _time || _shots.Any(s => !_shotPictures.TryGetValue(s.Id, out var p) || p.Key != ShotPictureKey(s)) || CamerasWithoutPicture().Count > 0); i++) await Settle(1); }
        async Task Click(Vector2 at, bool twice = false) { _shotPictureWait = 0; Move(at, new(1, 0), false); Mouse(at, true); await Settle(1); Mouse(at, false); await Settle(2); if (twice) { Mouse(at, true, true); await Settle(1); Mouse(at, false); await Settle(3); } }
        async Task Drag(Vector2 from, Vector2 to)
        {
            await Pictures(); Move(from, new(1, 0), false); _shotPictureWait = 0; Mouse(from, true); await Settle(1);
            for (int i = 1; i <= 8; i++) { _shotPictureWait = 0; Move(from.Lerp(to, i / 8f), (to - from) / 8, true); await Settle(1); }
            Mouse(to, false); await Settle(4);
        }
        // Godot drops at the real mouse, which belongs to whoever works at the computer; the same calls get the place directly.
        async Task Drop(CameraEntry camera, Vector2 to)
        {
            var data = _cutCameras!._GetDragData(_cutCameras.CardBox(camera.Id).GetCenter()); var at = to - _shotStrip!.GlobalPosition;
            Check(_shotStrip._CanDropData(at, data) && !_shotStrip._CanDropData(at, "text"), "the lane takes a camera and nothing foreign"); _shotStrip._DropData(at, data); await Settle();
        }
        bool Near(double a, double b, double within = 1e-6) => Math.Abs(a - b) <= within;
        Vector2 Card(CameraEntry camera) => _cutCameras!.GlobalPosition + _cutCameras.CardBox(camera.Id).GetCenter();
        Vector2 Lane(double time) => _shotStrip!.GlobalPosition + new Vector2(TimeX(TimeColumnIn(_shotStrip), time), 40);
        Vector2 Ruler(double time) => _timeRuler!.GlobalPosition + new Vector2(TimeX(TimeColumnIn(_timeRuler), time), 12);
        string Film() => string.Join(" ", _shots.Select(s => _cameras.First(c => c.Id == s.CameraId).Name[^1..] + s.Start.ToString("0.##") + "-" + s.End.ToString("0.##")));
        CameraEntry a = null!, b = null!, c = null!; Entry box = null!;
        // Undo builds the cameras and objects again.
        async Task Step(Action step, int frames = 6) { step(); await Settle(frames); (a, b, c) = (_cameras.First(k => k.Name == a.Name), _cameras.First(k => k.Name == b.Name), _cameras.First(k => k.Name == c.Name)); box = _entries.First(e => e.Data.Name == "Box"); }
        try
        {
            GetWindow().Mode = Window.ModeEnum.Windowed; GetWindow().Size = new(2600, 1500); await Settle(8);
            NewSceneCore(); foreach (var old in _entries.ToArray()) { Select(old); DeleteSelected(); }
            _durationField.Value = 8; box = AddObject("box", new(0, .5f, 0), "Box"); AddObject("cylinder", new(2, .5f, 0), "Post");
            a = _cameras[0]; b = CreateCamera("Camera B", null, false); c = CreateCamera("Camera C", null, false); b.BasePosition = new(-5, 2, 5); b.BaseRotation = new(-12, -45, 0); c.BasePosition = new(0, 9, .1f); c.BaseRotation = new(-89, 0, 0); SetTime(0); await Settle();
            ShowCategory("Models"); Select(box); _orbitTarget = new(1, 1, 1); _yaw = 1; _distance = 7; UpdateOrbit(); await Settle(); var view = _editorCamera.GlobalTransform;

            // ---- Coming in with nothing cut ----
            ApplyWorkspacePreset("Cut"); await Settle(8);
            Check(_cutCameraPanel!.IsVisibleInTree() && _cutShotPanel!.IsVisibleInTree() && _cutTitlePanel!.IsVisibleInTree() && !_layoutInspectorBody!.Visible && !_layoutOutlinerSection.Visible && !_viewportToolbarPanel!.Visible && !_layoutLibraryDock.Visible, "the workspace shows cameras, the picture and the shot, and puts the scene tools away");
            Check(!_animationDopePanel!.Visible && !_animationGraphPanel!.Visible && !_animationToolbarMain!.IsVisibleInTree() && _timeRuler!.IsVisibleInTree() && _shotStrip!.IsVisibleInTree(), "only the ruler, shots and sounds stay on the time axis");
            Check(_pilot && _selected == null && !_cutShotFields!.Visible && _cutTitle!.Text == "No shots yet", "the picture is seen through a camera and an empty film says so");
            Check(_cutCameras!.InView().Count() == 3, "every camera has its picture card"); await Pictures(); Check(_cameraPictures.Count == 3 && _cameraPictures.Values.All(p => p.Picture.GetSize().X > 100) && _cameraPictures[c.Id].Picture.GetImage().GetData().SequenceEqual(_cameraPictures[b.Id].Picture.GetImage().GetData()) == false, "the cards show what the cameras see");
            await Press(Key.C); Check(_shots.Count == 0 && _status.Text.Contains("shot"), "C without a shot says what to do first");

            // ---- Cutting ----
            await Drop(a, Lane(3)); Check(Film() == "A0-8" && CurrentShot == _shots[0] && _cutShotFields.Visible, "a camera dragged into the empty lane makes a shot of the whole scene");
            await Click(Ruler(3)); Check(Near(_time, 3, .05) && CurrentShot == _shots[0], "the ruler moves the playhead inside the shot"); double cut = _time;
            await Click(Card(b)); Check(_shot == b.Rig && Near(_time, cut) && Film() == "A0-8" && _cutUseButton!.Visible && _cutUseButton.Text == "Use in shot 1" && _cutTitleCamera!.Text.EndsWith("not in this shot"), "a click looks through another camera and leaves the film as it is");
            await Press(Key.C); Check(_shots.Count == 2 && _shots[1].CameraId == b.Id && Near(_shots[0].End, cut) && Near(_shots[1].Start, cut) && CurrentShot == _shots[1] && !_cutUseButton.Visible, "C cuts to the camera in view at the playhead");
            await Click(Card(c)); await Press(Key.C); Check(_shots.Count == 2 && _shots[1].CameraId == c.Id, "at the first frame of a shot C changes its camera instead of making an empty shot");
            await Click(Card(b), true); Check(_shots[1].CameraId == b.Id && _shots.Count == 2, "a double-click puts the camera into the current shot");
            await Drop(c, Lane(1)); Check(_shots[0].CameraId == c.Id && CurrentShot == _shots[0] && _shot == c.Rig && Near(_time, _shots[0].End - 1 / _fps, .05), "a camera dropped onto a shot films it, and the shot is shown");
            await Step(Undo); Check(_shots[0].CameraId == a.Id && _shots.Count == 2 && _pilot, "Undo returns the camera"); await Step(Redo); Check(_shots[0].CameraId == c.Id, "Redo changes it again"); await Step(Undo);
            Check(_cutCameras.CardBox(c.Id).Position.Y > _cutCameras.HeaderBox("In the cut").End.Y && _cutCameras.CardBox(c.Id).Position.Y > _cutCameras.CardBox(a.Id).Position.Y, "cameras in the film come first");

            // ---- The playhead chooses the shot ----
            await Click(Ruler(1)); Check(CurrentShot == _shots[0] && _shot == a.Rig, "moving the playhead into another shot shows its camera");
            await Click(Ruler(6)); Check(CurrentShot == _shots[1] && _shot == b.Rig && _cutTitle.Text == "Shot 2 · SH020" && _cutFilmTime!.Text == $"Film {FilmTime(_time)} / 00:08:00", "the title follows with the number, name and film time");
            await Press(Key.Bracketleft); Check(Near(_time, cut, .001), "[ goes to the previous cut"); await Press(Key.Bracketright); Check(Near(_time, 8), "] goes to the next one");

            // ---- Properties ----
            await Click(Lane(6)); await Settle(); long version = _documentStore.ContentVersion; _cutShotName!.GrabFocus(); _cutShotName.SelectAll();
            foreach (char letter in "Closer") { GetViewport().PushInput(new InputEventKey { Unicode = letter, Pressed = true }, true); await Settle(1); }
            Check(_shots[1].Name == "Closer" && _shots.Count == 2 && _cutTitle.Text == "Shot 2 · Closer", "typing renames the shot at once, and its letters are not shortcuts");
            _cutShotNotes!.GrabFocus(); await Settle(); _cutShotNotes.Text = "Příliš žluťoučký kůň"; _cutShotNotes.EmitSignal(TextEdit.SignalName.TextChanged); await Settle(); Check(_shots[1].Notes == "Příliš žluťoučký kůň", "notes are written into the shot"); _cutShotNotes.ReleaseFocus();
            await Step(Undo); Check(_shots[1].Notes == "" && _shots[1].Name == "Closer" && _cutShotNotes.Text == "", "one Undo takes the notes back"); await Step(Undo); Check(_shots[1].Name == "SH020" && _cutShotName.Text == "SH020", "the next one the whole name"); await Step(Redo); await Step(Redo);
            _cutShotEnd!.Value = 7; await Settle(); Check(Near(_shots[1].End, 7) && Near(_cutShotLength!.Value, 7 - cut, .01), "the end trims the shot and the length follows"); _cutShotLength.Value = 2; await Settle(); Check(Near(_shots[1].End, cut + 2, .03), "the length moves the end");
            _cutShotStart!.Value = 7.5; await Settle(); Check(Near(_shots[1].Start, 7.5, .03) && _shots[1].End > _shots[1].Start && Near(_time, _shots[1].Start, .05), "a beginning after the end keeps one frame and the playhead in the shot"); await Step(Undo); Check(Near(_shots[1].Start, cut), "and can be taken back");
            _cutShotPlace!.Value = 1; await Settle(); Check(_shots[0].Name == "Closer" && _cutShotTitle!.Text == "Shot 1 of 2", "the film order changes without moving the scene"); await Step(Undo);
            _cutShotCamera!.EmitSignal(OptionButton.SignalName.ItemSelected, _cameras.IndexOf(c)); await Settle(); Check(CurrentShot!.CameraId == c.Id && _shot == c.Rig, "the camera can be chosen by its name too");

            // ---- Room at the end, sounds, play ----
            SetTime(7); await Settle(); Check(ShotAtPlayhead() == null && _cutTitle.Text == "No shot at the playhead", "a place without a shot is named"); LookAtCutCamera(a); AddShot(); await Settle(); Check(_shots.Count == 3 && Near(_shots[2].Start, cut + 2, .03) && Near(_shots[2].End, 8), "+ Shot fills the empty part at the playhead");
            var tone = new byte[44 + 44100 * 2]; using (var w = new BinaryWriter(new MemoryStream(tone))) { w.Write("RIFF"u8); w.Write(36 + 88200); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(22050); w.Write(44100); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(88200); }
            string wav = Path.Combine(root, "Steps.wav"); File.WriteAllBytes(wav, tone); var sound = (await AddSoundAsync(wav, 2))!; await Settle(8);
            Check(_soundLane!.IsVisibleInTree() && Near(_soundLane.GlobalPosition.X + _soundLane.Box(sound).Position.X, Ruler(2).X, .6) && Near(_shotStrip.GlobalPosition.X + _shotStrip.Box(PlacedShots()[1]).Position.X, Ruler(cut).X, .6), "shots and sounds stand under the same time on the ruler");
            Check(_shotStrip.Box(PlacedShots()[0]).Size.Y > 90, "the pictures of the film use the room of the timeline"); await Pictures(); await Snap("film");
            SetTime(cut - .4); await Settle(); await Press(Key.Space); Check(_playingCut && _playing && _cutIndex == 0 && _time > cut - .41, "Space plays the film from the playhead"); for (int i = 0; i < 400 && _cutIndex == 0; i++) await Settle(1); Check(_playingCut && _shot == c.Rig && _pilot, "the picture changes to the camera of the next shot");
            await Press(Key.Space); await Settle(); Check(!_playing && _pilot && CurrentShot == _shots[1], "Space stops it in the shot that was playing"); SetTime(cut + .2); await Settle(); LookAtCutCamera(b); TogglePlayCut(); await Settle(3); int before = _shots.Count; await Press(Key.C); Check(_shots.Count == before + 1 && _playingCut, "C cuts while the film plays and it goes on"); SetPlaying(false); await Step(Undo);

            // ---- Look around, new camera ----
            await Click(_cutViewButton!.GlobalPosition + _cutViewButton.Size / 2); Check(!_pilot && _editorCamera.GlobalTransform.IsEqualApprox(view), "Look around returns to the working view"); int cameras = _cameras.Count;
            NewCutCamera(); await Settle(6); var made = _cameras[^1]; Check(_cameras.Count == cameras + 1 && _pilot && _shot == made.Rig && made.Rig.GlobalPosition.DistanceTo(view.Origin) < .01f, "+ From view makes a camera there and looks through it");
            var position = box.Node.GlobalPosition; await Drag(_sceneContainer.GlobalPosition + _sceneContainer.Size / 2, _sceneContainer.GlobalPosition + _sceneContainer.Size / 2 + new Vector2(160, 40)); Check(_selected == null && box.Node.GlobalPosition == position, "a drag over the picture does not move the scene");
            _cutCameraSearch!.Text = "camera b"; _cutCameraStamp = 0; await Settle(); Check(_cutCameras.InView().Single() == b, "search finds a camera by its name"); _cutCameraSearch.Text = "closer"; _cutCameraStamp = 0; await Settle(); Check(_cutCameras.InView().Single().Id == _shots.First(s => s.Name == "Closer").CameraId, "and by the name of its shot"); _cutCameraSearch.Text = "nothing like it"; _cutCameraStamp = 0; await Settle(); Check(!_cutCameras.InView().Any(), "no match leaves an empty list"); _cutCameraSearch.Text = ""; _cutCameraStamp = 0;

            // ---- Many cameras, folders ----
            for (int i = 1; i <= 20; i++) CreateCamera($"Garden · view {i}", null, false); for (int i = 1; i <= 4; i++) CreateCamera("Roof " + (char)('q' + i), null, false); await Settle(6);
            Check(_cutCameras.HeaderBox("Garden").Size.Y > 0 && _cutCameras.CardBox(_cameras.First(k => k.Name == "Garden · view 3").Id).Size.Y == 0, "many cameras are folded by how their names begin, and the project gets no folders"); Check(_folders.Count == 0, "no folder was added");
            await Click(_cutCameras.GlobalPosition + _cutCameras.HeaderBox("Garden").GetCenter()); Check(_cutCameras.CardBox(_cameras.First(k => k.Name == "Garden · view 3").Id).Size.Y > 0, "a click opens the group");
            string kept = Film(); CreateFolder("Mine", "", SceneFolders.Cameras, new[] { "cam:" + made.Id }); await Settle(6); Check(_cutCameras.HeaderBox("Mine").Size.Y > 0 && Film() == kept, "folders of the scene tree group the cameras");

            // ---- To animation and back ----
            GoToShot(_shots[1], _shots[1].Start + .5); await Settle(); double inside = _time; AnimateShot(_shots[1]); await Settle(6);
            Check(!CutMode && _workspacePreset == "Animate" && _selectedCamera == ShotCamera(_shots[1]) && Near(_time, inside) && Near(_animationTimeRange.Start, _shots[1].Start, .05) && Near(_animationTimeRange.End, _shots[1].End, .05), "Animate this shot opens its part of the scene with its camera selected");
            Check(!_pilot && _editorCamera.GlobalTransform.IsEqualApprox(view) && _animationDopePanel.Visible && _layoutInspectorBody.Visible && _viewportToolbarPanel.Visible && _shotButtons!.Visible && _category == "Models" && _previewViewport.RenderTargetUpdateMode == SubViewport.UpdateMode.Disabled, "leaving Cut puts everything back, the working view too");
            Select(box); ApplyWorkspacePreset("Cut"); await Settle(6); Check(_selected == null && Near(_animationTimeRange.Start, 0) && Near(_animationTimeRange.End, 8), "coming back shows the whole film"); ApplyWorkspacePreset("Layout"); await Settle(6); Check(_selected == box, "the selection returns with the scene");
            await Pictures(); ChooseCameraPicture("Small"); await Settle(); Check(FilmPicture && _previewViewport.RenderTargetUpdateMode == SubViewport.UpdateMode.Always, "the picture of the film can be opened beside the working view"); ChooseCameraPicture("Off");

            // ---- Delete, small windows, files ----
            ApplyWorkspacePreset("Cut"); await Settle(4); GoToShot(_shots[2], _shots[2].Start); await Settle(); int count = _shots.Count; await Press(Key.Delete); Check(_shots.Count == count - 1 && _cameras.Count > 20, "Delete takes the shot out of the film and nothing else"); await Step(Undo);
            GetWindow().ContentScaleFactor = 1; foreach (var size in new[] { new Vector2I(1100, 700), new Vector2I(1280, 720), new Vector2I(1920, 1080) })
            {
                GetWindow().Size = size; await Settle(10); float right = 0, bottom = 0; foreach (var control in new Control[] { _cutCameraPanel, _cutShotPanel, _cutTitlePanel, _shotStripPanel!, _soundPanel!, _cutTransport!, _sceneContainer, _cutViewButton }) { var end = control.GlobalPosition + control.Size; right = Math.Max(right, end.X); bottom = Math.Max(bottom, end.Y); }
                Check(right <= size.X + 1 && bottom <= size.Y + 1 && _sceneContainer.Size.Y > 200 && _cutCameraScroll!.Size.Y > 100, $"everything fits a window of {size.X}×{size.Y}"); await Snap($"window-{size.X}");
            }
            string project = Path.Combine(root, "Cut.goprevis"); kept = Film(); SaveTo(project); NewSceneCore(); await Settle(6); Check(_shots.Count == 0 && CutMode && !_cutShotFields.Visible, "a new scene starts with an empty film"); LoadProjectFromPath(project); await Settle(10);
            Check(Film() == kept && CutMode && _pilot && CurrentShot != null && _shot == ShotCamera(CurrentShot).Rig && _shots.Any(s => s.Name == "Closer"), "an opened project shows its film straight away");
            GoToShot(_shots[0], 0); _cameras.Single(k => k.Id == _shots[0].CameraId); _shots[0].CameraId = "gone"; await Settle(6); Check(_cutShotCamera.Text == "Camera missing", "a shot whose camera is gone says so and works on");
            foreach (string preset in new[] { "Set", "Cut", "Animate", "Cut", "Animate" }) { ApplyWorkspacePreset(preset); await Settle(2); } Check(_layoutInspectorBody.Visible && !_cutCameraPanel.Visible, "the workspaces can be changed in any order");
            GD.Print($"CUT_CHECKS_OK {checks} checks"); GetTree().Quit(0);
        }
        catch (Exception error) { GD.PrintErr("CUT_CHECKS_FAILED: " + error); GetTree().Quit(1); }
    }
}
