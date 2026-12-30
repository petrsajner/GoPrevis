using Godot;
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    /// <summary>The cut in the hands of agents: MCP tools through the real entry, and AI Director plans as JSON. No provider is asked.</summary>
    async Task RunAgentCutChecksAndQuit()
    {
        int checks = 0; string root = ProjectSettings.GlobalizePath("res://output/agent-cut/run-" + Guid.NewGuid().ToString("N")[..10]); Directory.CreateDirectory(root);
        void Check(bool value, string message) { Require(value, "Agent cut: " + message); checks++; GD.Print("PASS Agent cut: " + message); }
        async Task Frames(int count) { for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        async Task<JsonObject> Call(string tool, object? arguments = null) => (JsonObject)await HandleMcpRequest("tools/call", JsonSerializer.SerializeToElement(new { name = tool, arguments = arguments ?? new { } }), CancellationToken.None);
        string Text(JsonObject result) => string.Join("\n", result["content"]!.AsArray().Where(c => c!["type"]!.GetValue<string>() == "text").Select(c => c!["text"]!.GetValue<string>()));
        byte[][] Pictures(JsonObject result) => result["content"]!.AsArray().Where(c => c!["type"]!.GetValue<string>() == "image").Select(c => Convert.FromBase64String(c!["data"]!.GetValue<string>())).ToArray();
        async Task<JsonObject> Data(string tool, object? arguments = null) { var result = await Call(tool, arguments); Require(result["isError"] == null, tool + ": " + Text(result)); return JsonNode.Parse(Text(result))!.AsObject(); }
        async Task<string> Refused(string tool, object arguments) { var result = await Call(tool, arguments); Require(result["isError"]?.GetValue<bool>() == true, tool + " should have been refused"); return Text(result); }
        async Task<JsonObject> Edit(params object[] operations) => await Data("apply_edits", new { expectedRevision = McpDocumentRevision(), operations });
        async Task<string> EditRefused(params object[] operations) => await Refused("apply_edits", new { expectedRevision = McpDocumentRevision(), operations });
        async Task<JsonObject> Finished(string job) { for (int i = 0; i < 6000; i++) { var status = await Data("get_scene_export_status", new { jobId = job }); if (status["state"]!.GetValue<string>() != "running") return status; await Frames(1); } throw new TimeoutException("export"); }
        bool Near(double a, double b) => Math.Abs(a - b) < .002;
        string Order() => string.Join(" ", _shots.Select(s => s.Id));
        int code = 1;
        try
        {
            await Frames(5); while (_cameras.Count < 2) CreateCamera("Side", null, false); string wide = _cameras[0].Id, side = _cameras[1].Id; _cameras[0].Name = "Wide"; _cameras[1].Name = "Side"; SetActiveCamera(wide);
            _duration = 8; _fps = 24; _shots.Clear(); await Edit(new { op = "set_state", id = "night", name = "Night" });

            // ---- Single shots ----
            var made = await Edit(new { op = "add_shot", id = "a", cameraId = wide, end = 2 }, new { op = "add_shot", id = "b", cameraId = side, end = 5, name = "Reply", notes = "She turns", stateId = "night" }, new { op = "add_shot", id = "c", cameraId = wide });
            Check(Order() == "a b c" && _shots[0].Name == "SH010" && _shots[1] is { Name: "Reply", Notes: "She turns", StateId: "night", Start: 2, End: 5 } && Near(_shots[2].Start, 5) && Near(_shots[2].End, 8), "shots are added one after another without counting times");
            Check(made["results"]!.AsArray().Count == 3 && made["results"]![1]!["place"]!.GetValue<int>() == 2, "the answer names the new shots and their places");
            await Edit(new { op = "edit_shot", id = "b", cameraId = wide, notes = "Changed" }); Check(_shots[1] is { Name: "Reply", Notes: "Changed", StateId: "night", Start: 2, End: 5 } && _shots[1].CameraId == wide && Order() == "a b c", "one change leaves the rest of the shot and the other shots alone");
            Undo(); Check(_shots[1].CameraId == side, "one Undo returns it");
            await Edit(new { op = "edit_shot", id = "c", place = 1, start = 5.5 }); Check(Order() == "c a b" && Near(_shots[0].Start, 5.5) && Near(_shots[0].End, 8), "a shot moves in the film and is trimmed"); Undo();
            var split = await Edit(new { op = "split_shot", id = "b", time = 3.51, newId = "b2", cameraId = wide }); Check(Order() == "a b b2 c" && Near(_shots[1].End, 3.5) && Near(_shots[2].Start, 3.5) && Near(_shots[2].End, 5) && _shots[2].CameraId == wide && _shots[2].StateId == "night" && split["results"]![0]!["id"]!.GetValue<string>() == "b2", "a shot is cut on a whole frame and goes on with another camera");
            await Edit(new { op = "remove_shot", id = "b2" }, new { op = "edit_shot", id = "b", end = 5 }); Check(Order() == "a b c" && Near(_shots[1].End, 5), "shot changes go together in one batch");
            var past = await Edit(new { op = "edit_shot", id = "c", end = 20 }); Check(past["results"]![0]!["note"]!.GetValue<string>().Contains("8 s", StringComparison.Ordinal), "a shot past the end of the scene is kept and the answer says so"); Undo();
            var camera = await Edit(new { op = "add_camera", id = "extra", name = "Extra", position = new[] { 0, 2, 6 } }, new { op = "edit_shot", id = "c", cameraId = "extra" }); Check(_shots[2].CameraId == "extra", "a new camera can be used in a shot in the same batch");
            var gone = await Edit(new { op = "remove_item", id = "extra" }); Check(gone["results"]![0]!["shots"]![0]!.GetValue<string>() == "c", "removing a camera names the shots it filmed"); Undo(); Undo();
            Check((await EditRefused(new { op = "edit_shot", id = "zz", end = 1 })).Contains("Unknown shot: zz", StringComparison.Ordinal) && (await EditRefused(new { op = "add_shot", id = "a", cameraId = wide })).Contains("edit_shot", StringComparison.Ordinal) && (await EditRefused(new { op = "split_shot", id = "a", time = 6 })).Contains("not inside", StringComparison.Ordinal) && (await EditRefused(new { op = "edit_shot", id = "a", cameraId = "none" })).Contains("Unknown camera", StringComparison.Ordinal) && Order() == "a b c", "a mistake says what is wrong and changes nothing");
            await Edit(new { op = "add_shot", id = "dry", cameraId = wide }); Undo(); var dry = await Data("apply_edits", new { expectedRevision = McpDocumentRevision(), dryRun = true, operations = new object[] { new { op = "remove_shot", id = "a" } } }); Check(dry["dryRun"]!.GetValue<bool>() && Order() == "a b c", "a dry run leaves the cut alone");

            // ---- What agents read ----
            var scene = await Data("get_scene"); Check(scene["workspace"]!.GetValue<string>() == _workspacePreset && Near(scene["filmDuration"]!.GetValue<double>(), 8) && scene["shots"]![1]!["place"]!.GetValue<int>() == 2 && Near(scene["shots"]![1]!["cutStart"]!.GetValue<double>(), 2), "get_scene tells the workspace, the length of the film and the place of each shot");
            var guide = GoPrevis.Mcp.EditorToolCatalog.List()["tools"]!.AsArray().Select(t => t!["name"]!.GetValue<string>()).ToArray(); Check(new[] { "preview_cut", "set_workspace", "export_cut" }.All(guide.Contains), "the tools are offered");

            // ---- The editor window ----
            string before = McpContentRevision(); var view = _editorCamera.GlobalTransform; int undo = _documentStore.UndoCount;
            var shown = await Data("set_workspace", new { workspace = "cut", shotId = "b" }); await Frames(3);
            Check(CutMode && shown["currentShotId"]!.GetValue<string>() == "b" && ActiveCameraId == side && _workingStateId == "night" && Near(_time, 2) && _pilot, "the user sees the shot in Cut with its camera and state");
            await Data("set_playhead", new { time = 6 }); await Frames(3); Check(CurrentShot?.Id == "c" && ActiveCameraId == wide && Near(_time, 6), "moving the playhead shows the shot that plays there");
            await Data("set_workspace", new { filmTime = 3 }); await Frames(3); Check(CurrentShot?.Id == "b" && Near(_time, 3), "a moment of the film is shown");
            await Data("select_item", new { id = wide }); await Frames(3); Check(ActiveCameraId == wide && CurrentShot?.Id == "b" && Near(_time, 3), "another camera can be looked through without changing the shot");
            await Edit(new { op = "edit_shot", id = "b", cameraId = wide }); await Frames(3); Check(CutMode && CurrentShot?.Id == "b" && ActiveCameraId == wide && _cutShotCamera!.Selected == 0, "an edit made by an agent shows in the open Cut workspace"); Undo(); await Frames(3);
            await Data("set_workspace", new { workspace = "Animate", shotId = "b" }); await Frames(3); Check(!CutMode && _workspacePreset == "Animate" && _selectedCamera?.Id == side && Near(_animationTimeRange.Start, 2) && Near(_animationTimeRange.End, 5), "a shot opens in Animate on its part of the scene");
            await Data("set_workspace", new { workspace = "Set", cameraPicture = "Large", time = 0 }); await Frames(3); Check(SetMode && CameraMonitorBeside && Near(_time, 0) && _editorCamera.GlobalTransform.IsEqualApprox(view), "Set returns with its view and a large camera picture"); await Data("set_workspace", new { cameraPicture = "Small" }); Check(!CameraMonitorBeside && FilmPicture && _cameraMonitor!.Visible, "the picture alone can be changed"); await Data("set_workspace", new { workspace = "layout" }); Check(SetMode, "the name from earlier versions still works");
            Check((await Refused("set_workspace", new { workspace = "Edit" })).Contains("Set, Animate, Cut", StringComparison.Ordinal) && (await Refused("set_workspace", new { })).Contains("Say what to show", StringComparison.Ordinal), "a wrong name lists the right ones");
            await Data("set_workspace", new { pictureSource = "Camera" }); Check(_cameraMonitor!.Visible && !FilmPicture, "the picture shows the active camera"); await Data("set_workspace", new { cameraPicture = "Off" }); Check(!_cameraMonitor.Visible, "Off closes it");
            await Data("set_workspace", new { pictureSource = "Film" }); Check(_cameraMonitor.Visible && FilmPicture && (await Refused("set_workspace", new { pictureSource = "Edit" })).Contains("Camera or Film", StringComparison.Ordinal), "Film opens it with the cut");
            SetActiveCamera(wide); SetWorkingState("");

            // ---- Pictures ----
            bool window = DisplayServer.GetName() != "headless";
            if (window)
            {
                SetTime(1); var sheet = await Call("preview_cut"); Require(sheet["isError"] == null, Text(sheet)); File.WriteAllBytes(Path.Combine(root, "cut.png"), Pictures(sheet)[0]);
                using (var picture = new Image()) { picture.LoadPngFromBuffer(Pictures(sheet)[0]); Check(picture.GetWidth() == 960 && Text(sheet).Contains("2 Reply · Side · Night · scene 3.", StringComparison.Ordinal) && Near(_time, 1) && ActiveCameraId == wide && _workingStateId == "" && _sceneView == null, "the film is seen at a glance and the editor stays where it was"); }
                Check(Text(await Call("preview_cut", new { shotIds = new[] { "b" }, framesPerShot = 2 })).Contains("scene 2 s", StringComparison.Ordinal), "the first and last frame of a chosen shot");
                var byShot = await Call("preview_frame", new { shotId = "b", width = 320 }); var byCamera = await Call("preview_frame", new { cameraId = side, stateId = "night", time = FrameInShot(PlacedShots()[1], .5), width = 320 }); var byFilm = await Call("preview_frame", new { filmTime = 2, width = 320 });
                double Difference(byte[] a, byte[] b) { using var x = new Image(); using var y = new Image(); x.LoadPngFromBuffer(a); y.LoadPngFromBuffer(b); x.Convert(Image.Format.Rgb8); y.Convert(Image.Format.Rgb8); return x.GetData().Zip(y.GetData(), (m, n) => Math.Abs(m - n)).Average(); }
                Check(Difference(Pictures(byShot)[0], Pictures(byCamera)[0]) < .5 && Text(byFilm).StartsWith("2 Reply · Side", StringComparison.Ordinal) && Near(_time, 1), "preview_frame shows a shot with its camera and state, or a moment of the film");

                // ---- Export ----
                string film = Path.Combine(root, "film"); var started = await Data("export_cut", new { expectedRevision = McpDocumentRevision(), path = film, width = 320, height = 180 });
                Check((await Refused("apply_edits", new { expectedRevision = McpDocumentRevision(), operations = new object[] { new { op = "remove_shot", id = "a" } } })).Contains("exporting", StringComparison.Ordinal), "the scene waits until the film is written");
                var done = await Finished(started["jobId"]!.GetValue<string>()); var probe = await ShotVideoEncoder.ProbeAsync(Path.Combine(film, "cut.mp4"));
                Check(done["state"]!.GetValue<string>() == "completed" && probe.FrameCount == 192 && File.Exists(Path.Combine(film, "cut.edl")) && !Directory.Exists(Path.Combine(film, "SH010", "depth")) && !_exportBusy && !_shotExportProgressDialog!.Visible, "the edited film is exported: " + done["message"]);
                string pdf = Path.Combine(root, "board.pdf"); done = await Finished((await Data("export_cut", new { expectedRevision = McpDocumentRevision(), path = pdf, format = "storyboard" }))["jobId"]!.GetValue<string>()); Check(done["state"]!.GetValue<string>() == "completed" && new FileInfo(pdf).Length > 20000, "the storyboard is exported");
                Check((await Refused("export_cut", new { expectedRevision = McpDocumentRevision(), path = film })).Contains("unused folder", StringComparison.Ordinal), "a used folder is not overwritten");
                string stopped = Path.Combine(root, "stopped"); var job = await Data("export_cut", new { expectedRevision = McpDocumentRevision(), path = stopped, width = 320, height = 180 }); await Frames(3); await Data("cancel_scene_export", new { jobId = job["jobId"]!.GetValue<string>() }); Check((await Finished(job["jobId"]!.GetValue<string>()))["state"]!.GetValue<string>() == "cancelled" && !_exportBusy, "an export can be stopped");
                string batch = Path.Combine(root, "batch"); var render = await Data("render_batch", new { expectedRevision = McpDocumentRevision(), outputDirectory = batch, width = 160, height = 90, jobs = new object[] { new { id = "reply", shotId = "b" } } });
                JsonObject state; do { await Frames(2); state = await Data("get_render_batch_status", new { jobId = render["jobId"]!.GetValue<string>() }); } while (state["state"]!.GetValue<string>() is "running" or "pending");
                var item = JsonNode.Parse(File.ReadAllText(Path.Combine(batch, "batch-manifest.json")))!["jobs"]![0]!; Check(item["cameraId"]!.GetValue<string>() == side && item["stateId"]!.GetValue<string>() == "night" && item["completedFrames"]!.GetValue<int>() == 72, "render_batch takes camera, state and range from a shot");
            }
            string edl = Path.Combine(root, "cut.edl"); var list = await Finished((await Data("export_cut", new { expectedRevision = McpDocumentRevision(), path = edl, format = "edl" }))["jobId"]!.GetValue<string>()); Check(list["state"]!.GetValue<string>() == "completed" && File.ReadAllText(edl).Contains("Reply", StringComparison.Ordinal), "the edit list is exported");

            // ---- AI Director ----
            AiScenePlan Plan(object plan) => JsonSerializer.SerializeToNode(plan)!.Deserialize<AiScenePlan>(AiDirectorClient.Json)!;
            var context = JsonNode.Parse(AiSceneContext(false))!; Check(Near(context["shots"]![1]!["filmStart"]!.GetValue<double>(), 2), "AI Director reads the cut");
            var schema = AiToolSchema.For(typeof(AiScenePlan))["properties"]!["shots"]!["anyOf"]!; Check(schema[0]!["items"]!["required"]!.AsArray().Count == 7 && schema[1]!["type"]!.GetValue<string>() == "null", "a plan carries shots, or null to keep them");
            await ApplyAiPlan(Plan(new { summary = "move", objects = new object[] { new { id = "crate", assetId = "box" } } }), false); Check(Order() == "a b c" && _shots[1].Notes == "She turns", "a plan without shots keeps the cut"); Undo();
            var cut = Plan(new { summary = "cut", cameras = new object[] { new { id = "close", name = "Close", position = new[] { 1.0, 1.6, 2.5 }, lookAtPoint = new[] { 0, 1, 0 } } }, shots = new object[] { new { id = "b", cameraId = side, start = 0, end = 3 }, new { id = "n1", cameraId = "close", start = 3, end = 6, notes = "Closer" }, new { id = "n2", cameraId = "close", start = 6, end = 9 } } });
            var review = ReviewAiPlan(cut, false); Check(review.Valid && review.Operations.Any(o => o.Contains("Closer", StringComparison.Ordinal) || o.StartsWith("Shot 2 ", StringComparison.Ordinal)) && review.Warnings.Any(w => w.Code == "shot_past_scene_end") && review.Warnings.Any(w => w.Code == "cut_without_change"), "the review lists the shots and what looks wrong");
            if (window) { var rehearsed = await PreviewAiPlan(cut, false, CancellationToken.None); File.WriteAllBytes(Path.Combine(root, "ai-cut.png"), Convert.FromBase64String(rehearsed.Images[1].DataUrl.Split(',')[1])); Check(rehearsed.Images.Count == 2 && rehearsed.Images[1].Caption.Contains("Close", StringComparison.Ordinal) && Order() == "a b c", "the rehearsal shows every shot through its own camera and changes nothing"); }
            undo = _documentStore.UndoCount; await ApplyAiPlan(cut, false); Check(Order() == "b n1 n2" && _shots[0] is { Name: "Reply", Notes: "She turns", StateId: "night", Start: 0, End: 3 } && _shots[1].CameraId == "close" && _shots[1].Name.StartsWith("SH", StringComparison.Ordinal) && _shots[1].Name != _shots[2].Name, "a plan writes the cut and keeps what it left out of a known shot");
            Undo(); Check(Order() == "a b c" && _documentStore.UndoCount == undo, "one Undo returns the cut");
            await ApplyAiPlan(Plan(new { summary = "none", shots = Array.Empty<object>() }), false); Check(_shots.Count == 0, "an empty list clears the cut"); Undo();
            Check(ReviewAiPlan(Plan(new { summary = "x", removeIds = new[] { side } }), false).Errors.Any(e => e.Code == "shot_without_camera"), "removing the camera of a shot is reported before the plan is used");
            string wrong = ""; try { CompileAiPlan(Plan(new { summary = "x", shots = new object[] { new { id = "q", cameraId = "nobody", start = 0, end = 1 } } }), false); } catch (ArgumentException error) { wrong = error.Message; }
            Check(wrong.Contains("nobody", StringComparison.Ordinal), "an unknown camera is named");
            var session = new AiGenerationSession(); session.Stage(cut); session.Stage(Plan(new { summary = "more", objects = new object[] { new { id = "crate", assetId = "box" } } })); Check(session.Draft!.Shots!.Count == 3 && session.Draft.Objects.Count == 1, "a staged cut stays when another section follows");
            await ApplyAiPlan(Plan(new { summary = "new", duration = 4, cameras = new object[] { new { id = "k1", position = new[] { 0, 2, 6 } }, new { id = "k2", position = new[] { 4, 2, 4 } } }, shots = new object[] { new { id = "s1", cameraId = "k1", start = 0, end = 2 }, new { id = "s2", cameraId = "k2", start = 2, end = 4 } } }), true); Check(Order() == "s1 s2" && _cameras.Count == 2 && _shots[0].Name == "SH010", "a new scene comes with its cut"); Undo();
            string help = AiProgramGuide.Json(); Check(help.Contains("dialogueCut", StringComparison.Ordinal), "the guide has an example of a cut");
            GD.Print($"AGENT-CUT-TEST PASSED ({checks} checks) {root}"); code = 0;
        }
        catch (Exception error) { GD.PrintErr("AGENT-CUT-TEST FAILED: " + error); }
        GetTree().Quit(code);
    }
}
