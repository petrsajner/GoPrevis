using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    async Task RunShotsChecksAndQuit()
    {
        try { await RunShotsChecks(); GetTree().Quit(0); }
        catch (Exception error) { GD.PushError("SHOTS_FAILED " + error); GetTree().Quit(1); }
    }

    /// <summary>The shot strip, playback of the cut, export of all shots, the storyboard and the edit list.</summary>
    async Task RunShotsChecks()
    {
        int checks = 0; bool window = DisplayServer.GetName() != "headless";
        void Check(bool value, string message) { Require(value, "Shots: " + message); checks++; GD.Print("PASS Shots: " + message); }
        async Task Settle(int frames = 4) { for (int i = 0; i < frames; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        bool Near(double a, double b) => Math.Abs(a - b) < 1e-6;
        string root = Path.GetFullPath(ProjectSettings.GlobalizePath("res://output/shots-checks/run-" + Guid.NewGuid().ToString("N")[..10])); Directory.CreateDirectory(root);
        async Task Photo(string name) { if (window) { await Settle(); await DrawnFrame(); GetViewport().GetTexture().GetImage().SavePng(Path.Combine(root, name)); } }

        NewSceneCore(); _duration = 4; _durationField.Value = 4; await Settle();
        AddFromLibrary("box"); AddFromLibrary("chair"); await Settle();
        string cameraA = ActiveCameraId; _shot.GlobalPosition = new Vector3(0, 1.6f, 6); _shot.GlobalRotationDegrees = Vector3.Zero; _shot.CaptureKey(0); SyncCameraFromRig(_cameras[0]);
        AddCameraFromView(false); string cameraB = ActiveCameraId; _shot.GlobalPosition = new Vector3(5, 2, 0); _shot.GlobalRotationDegrees = new Vector3(-10, 90, 0); _shot.CaptureKey(0); SyncCameraFromRig(_cameras[1]);
        _shot.GlobalPosition = new Vector3(4, 2, 1); _shot.CaptureKey(4); SyncCameraFromRig(_cameras[1]); SetActiveCamera(cameraA);

        // ---- Making shots ----
        Check(_shots.Count == 0 && _shotStripPanel!.CustomMinimumSize.Y < 30, "a scene without shots gives the lane one slim row");
        AddShot();
        Check(_shots.Count == 1 && _shots[0].Name == "SH010" && _shots[0].CameraId == cameraA && Near(_shots[0].Start, 0) && Near(_shots[0].End, 4) && _shotStripPanel!.Visible && _shotStripPanel.CustomMinimumSize.Y > 40, "the first shot covers the scene and opens the lane");
        SetActiveCamera(cameraB); SetTime(1.5); SplitShotAtPlayhead();
        Check(_shots.Count == 2 && Near(_shots[0].End, 1.5) && _shots[1].Name == "SH020" && _shots[1].CameraId == cameraB && Near(_shots[1].Start, 1.5) && Near(_shots[1].End, 4), "a cut at the playhead continues with the active camera");
        ApplyWorkArea(new WorkAreaData { Enabled = true, Start = 1, End = 1.5 }); SetActiveCamera(cameraA); AddShot(); ApplyWorkArea(new WorkAreaData { Enabled = false, Start = 0, End = 4 });
        Check(_shots.Count == 3 && _shots[2].Name == "SH030" && Near(_shots[2].Start, 1) && Near(_shots[2].End, 1.5), "a shot takes the In/Out range");
        var placed = PlacedShots();
        Check(Near(placed[1].CutStart, 1.5) && Near(placed[2].CutStart, 4) && Near(ShotSequence.Length(placed), 4.5), "shots follow one another in the cut");
        Undo(); Check(_shots.Count == 2, "Undo removes the last shot"); Redo(); Check(_shots.Count == 3 && _shots[2].Name == "SH030", "Redo brings it back");
        await Settle(); await Photo("strip.png");

        // ---- Mouse in the strip ----
        async Task Drag(int shot, double fromTime, double toTime, float nudge = 0)
        {
            var column = TimeColumnIn(_shotStrip!); float from = TimeX(column, fromTime) + nudge, to = TimeX(column, toTime) + nudge, y = _shotStrip!.Box(PlacedShots().First(p => p.Shot == _shots[shot])).GetCenter().Y;
            _shotStrip._GuiInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = new Vector2(from, y) });
            for (int i = 1; i <= 4; i++) _shotStrip._GuiInput(new InputEventMouseMotion { Position = new Vector2(Mathf.Lerp(from, to, i / 4f), y) });
            _shotStrip._GuiInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = new Vector2(to, y) }); await Settle(1);
        }
        await Drag(1, 3, 3);
        Check(_currentShotId == _shots[1].Id && ActiveCameraId == cameraB && Near(_time, 3), "a click in the strip shows the shot's camera and time");
        int undo = _documentStore.UndoCount; await Drag(1, 4, 3.5, -2);
        Check(Near(_shots[1].End, 3.5) && Near(_shots[1].Start, 1.5) && _documentStore.UndoCount == undo + 1 && Near(_time, 3.5 - 1.0 / 24), "dragging an edge trims the shot in one Undo step and shows its last frame");
        var order = _shots.Select(s => s.Name).ToArray(); undo = _documentStore.UndoCount; await Drag(2, 1.25, 2.5);
        Check(Near(_shots[2].Start, 2.25) && Near(_shots[2].End, 2.75) && _shots.Select(s => s.Name).SequenceEqual(order) && _documentStore.UndoCount == undo + 1, "dragging a shot films another part of the scene and keeps its number"); Undo();
        MoveShotInFilm(_shots[2], 0);
        Check(_shots[0].Name == "SH030" && _shots[1].Name == "SH010" && _shots[2].Name == "SH020", "a shot can be moved earlier in the film"); Undo();
        Check(_shots.Select(s => s.Name).SequenceEqual(order), "Undo restores the order");
        _shots[1].Notes = "Příliš žluťoučký kůň. The kitten looks up, then runs behind the chair."; RefreshProjectDirtyState();

        // ---- Saving ----
        string file = Path.Combine(root, "shots.goprevis"); SaveTo(file); Check(!_projectDirty, "saving clears the unsaved state");
        SetActiveCamera(cameraA); RefreshProjectDirtyState(); long version = _documentStore.ContentVersion; SetActiveCamera(cameraB); RefreshProjectDirtyState();
        Check(_documentStore.ContentVersion == version, "looking through another camera is not an edit of the scene");
        NewSceneCore(); Check(_shots.Count == 0, "a new scene has no shots");
        LoadProjectFromPath(file); await Settle();
        Check(_shots.Count == 3 && _shots[1].Notes.StartsWith("Příliš", StringComparison.Ordinal) && Near(_shots[1].End, 3.5) && _shotStripPanel!.Visible, "shots are saved with the project");

        // ---- Playing the cut ----
        SetActiveCamera(cameraA); SetTime(0); _currentShotId = ""; var view = _editorCamera.GlobalTransform; undo = _documentStore.UndoCount;
        TogglePlayCut(); Check(_playingCut && _playing && _pilot && ActiveCameraId == cameraA, "Play cut looks through the first shot's camera");
        AdvanceCut(1.4 - _time); Check(ActiveCameraId == cameraA && Near(_time, 1.4), "the first shot plays its range");
        AdvanceCut(.2); Check(ActiveCameraId == cameraB && Near(_time, 1.6) && _currentShotId == _shots[1].Id, "the cut goes on with the next camera without losing time");
        AdvanceCut(1.95); Check(ActiveCameraId == cameraA && Near(_time, 1.05), "a shot may return to an earlier part of the scene");
        AdvanceCut(5); Check(!_playingCut && !_playing && !_pilot && ActiveCameraId == cameraA && Near(_time, 0), "the end of the cut stops at its first frame");
        Check(_editorCamera.GlobalTransform.IsEqualApprox(view) && _documentStore.UndoCount == undo, "playback leaves the working view and the history alone");
        TogglePlayCut(); await Settle(3); SetPlaying(false); Check(!_playingCut && !_pilot, "pausing ends the cut playback");

        // ---- Agents ----
        var edit = new JsonObject { ["expectedRevision"] = McpDocumentRevision(), ["operations"] = new JsonArray(new JsonObject { ["op"] = "set_shots", ["id"] = "scene", ["shots"] = new JsonArray(
            new JsonObject { ["cameraId"] = cameraB, ["start"] = 0.0, ["end"] = 1.0, ["name"] = "Opening" }, new JsonObject { ["cameraId"] = cameraA, ["start"] = 2.0, ["end"] = 3.0, ["notes"] = "Reply" }) }) };
        McpEdit(edit, CancellationToken.None);
        Check(_shots.Count == 2 && _shots[0].Name == "Opening" && _shots[1].Name == "SH010" && _shots[1].Notes == "Reply" && McpScene(new()).ToJsonString().Contains("Opening", StringComparison.Ordinal), "an agent can write and read the shot list"); Undo();
        Check(_shots.Count == 3, "one Undo returns the shots an agent replaced");

        // ---- Edit list ----
        string edl = Path.Combine(root, "cut.edl"); WriteEdl(edl, _fps); string text = File.ReadAllText(edl);
        Check(text.Contains("001  SH010    V     C        00:00:00:00 00:00:01:12 01:00:00:00 01:00:01:12", StringComparison.Ordinal) && text.Contains("002  SH020    V     C        00:00:00:00 00:00:02:00 01:00:01:12 01:00:03:12", StringComparison.Ordinal) && text.Contains("* FROM CLIP NAME: SH030.mp4", StringComparison.Ordinal), "the edit list places every shot on the film's timeline");

        if (window)
        {
            // ---- Pictures in the strip ----
            SetTime(2.25); for (int i = 0; i < 400 && _shotPictures.Count < 3; i++) await Settle(1); for (int i = 0; i < 100 && _shotPicturesRunning; i++) await Settle(1);
            Check(_shotPictures.Count == 3 && Near(_time, 2.25) && !_renderingFrames, "the strip draws a picture of every shot and returns to the same time"); await Photo("strip-pictures.png");

            // ---- All shots and the cut ----
            await OpenShotExportAsync(AllShotsChoice); await Photo("dialog.png");
            Check(SelectedAllShots() && _shotExportCamera.Disabled && !SelectedShotExportAllCameras() && _shotExportSummary.Text.StartsWith("3 shots", StringComparison.Ordinal), "the export dialog offers all shots and the cut");
            _shotExportRange.Select(_shotExportRange.GetItemIndex(FirstShotChoice + 1)); UpdateShotExportSummary();
            Check(SelectedShotExportCameraId() == cameraB && SelectedShotExportRange() == (1.5, 3.5), "one shot can be chosen with its camera and range"); _shotExportDialog!.Hide();
            string folder = Path.Combine(root, "all");
            var result = await ExportAllShotsAsync(new ShotExportSettings { OutputDirectory = folder, Width = 320, Height = 180, Fps = 24, IncludePose = false, ExportPngSequence = true });
            Check(result.Shots.Select(s => s.FrameCount).SequenceEqual(new[] { 36, 48, 12 }) && File.Exists(Path.Combine(folder, "SH020.mp4")) && File.Exists(Path.Combine(folder, "SH010", "depth.mp4")) && File.Exists(result.EdlPath), "every shot has its folder, its video and a place in the edit list");
            var probe = await ShotVideoEncoder.ProbeAsync(Path.Combine(folder, "cut.mp4"));
            Check(result.Cuts.Count == 2 && probe.FrameCount == 96 && Near(Math.Round(probe.DurationSeconds, 2), 4) && Near(probe.Fps, 24), "the cut holds every frame of the shots at the project rate");
            var decode = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ShotVideoEncoder.FindBinary("ffmpeg"), $"-v error -i \"{Path.Combine(folder, "cut.mp4")}\" -vf \"select=eq(n\\,36)+eq(n\\,95)\" -fps_mode passthrough \"{Path.Combine(root, "cut-%d.png")}\"") { UseShellExecute = false, CreateNoWindow = true })!; await decode.WaitForExitAsync();
            double Difference(string a, string b)
            {
                using var x = Image.LoadFromFile(a); using var y = Image.LoadFromFile(b); x.Convert(Image.Format.Rgb8); y.Convert(Image.Format.Rgb8); var p = x.GetData(); var q = y.GetData(); return p.Zip(q, (m, n) => Math.Abs(m - n)).Average();
            }
            Check(Difference(Path.Combine(root, "cut-1.png"), Path.Combine(folder, "SH020", "color", "000000.png")) < 3 && Difference(Path.Combine(root, "cut-2.png"), Path.Combine(folder, "SH030", "color", "000011.png")) < 3, "the cut changes camera exactly on the first frame of a shot");
            Check(Near(_time, 2.25) && !_exportBusy && _exportPart == null, "the export returns to the editor's time");

            // ---- Storyboard ----
            string pdf = Path.Combine(root, "storyboard.pdf"); int pages = await ExportStoryboardAsync(pdf); var bytes = File.ReadAllBytes(pdf); string raw = Encoding.Latin1.GetString(bytes);
            Check(pages == 1 && raw.StartsWith("%PDF-1.5", StringComparison.Ordinal) && raw.Contains("/Count 1", StringComparison.Ordinal) && bytes.Length > 40000 && Near(_time, 2.25) && !_exportBusy, "the storyboard is a PDF with the shots on one page");
            int start = raw.IndexOf("/DCTDecode", StringComparison.Ordinal); start = raw.IndexOf("stream\n", start, StringComparison.Ordinal) + 7; File.WriteAllBytes(Path.Combine(root, "page.jpg"), bytes[start..raw.IndexOf("\nendstream", start, StringComparison.Ordinal)]);
            _shots[0].Notes = string.Join(' ', Enumerable.Repeat("A very long note that describes the action in the shot.", 120));
            for (int i = 0; i < 9; i++) _shots.Add(new ShotData { Name = "X" + i, CameraId = cameraA, Start = i * .1, End = i * .1 + .5 });
            Check(await ExportStoryboardAsync(pdf) >= 3, "long notes and more shots continue on further pages");
        }
        GD.Print($"SHOTS_OK checks={checks} output={root}");
    }
}
