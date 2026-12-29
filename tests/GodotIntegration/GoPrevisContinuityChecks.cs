using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    async Task RunContinuitySuiteAndQuit(string name, Func<Action<bool, string>, Task> suite)
    {
        int checks = 0; void Check(bool value, string message) { Require(value, name + ": " + message); checks++; GD.Print($"PASS {name}: " + message); }
        try { await suite(Check); GD.Print($"{name.ToUpperInvariant().Replace(' ', '_')}_OK checks={checks}"); GetTree().Quit(0); }
        catch (Exception error) { GD.PushError(name.ToUpperInvariant() + "_FAILED " + error); GetTree().Quit(1); }
    }
    static string ContinuityFolder() { string root = Path.GetFullPath(ProjectSettings.GlobalizePath("res://output/continuity-checks/run-" + Guid.NewGuid().ToString("N")[..10])); Directory.CreateDirectory(root); return root; }
    async Task SettleFrames(int frames = 4) { for (int i = 0; i < frames; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    JsonNode AgentEdit(string operations, bool dryRun = false) => AgentAnswer(McpEdit(new JsonObject { ["expectedRevision"] = McpDocumentRevision(), ["operations"] = JsonNode.Parse(operations), ["dryRun"] = dryRun }, CancellationToken.None));
    static JsonNode AgentAnswer(JsonObject result) => JsonNode.Parse(result["content"]![0]!["text"]!.GetValue<string>())!;
    string AgentRefusal(string operations) { try { AgentEdit(operations); return ""; } catch (Exception error) { return error.Message; } }

    /// <param name="parts">Node path, size and place of a box each.</param>
    static void WriteBoxes(string path, params (string Path, Vector3 Size, Vector3 At)[] parts)
    {
        var root = new Node3D { Name = "Set" };
        foreach (var (nodePath, size, at) in parts)
        {
            Node3D parent = root; string[] names = nodePath.Split('/');
            foreach (string name in names[..^1]) { var next = parent.GetNodeOrNull<Node3D>(name); if (next == null) { next = new Node3D { Name = name }; parent.AddChild(next); } parent = next; }
            var mesh = new BoxMesh { Size = size }; var solid = new ArrayMesh(); solid.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, mesh.GetMeshArrays()); solid.SurfaceSetMaterial(0, new StandardMaterial3D { AlbedoColor = new Color(.6f, .5f, .4f) });
            parent.AddChild(new MeshInstance3D { Name = names[^1], Mesh = solid, Position = at });
        }
        using var document = new GltfDocument(); using var state = new GltfState(); document.AppendFromScene(root, state); document.WriteToFilesystem(state, path); root.Free();
    }
    static readonly (string, Vector3, Vector3)[] FirstSet = { ("Wall", new(6, 3, .2f), new(0, 1.5f, -3)), ("Curtain", new(1, 2, .05f), new(-2, 1, 0)), ("Gate", new(1.5f, 2.2f, .1f), new(2, 1.1f, -1)) };

    // ---- GP-008 ----

    async Task RunReplaceModelChecks(Action<bool, string> Check)
    {
        string root = ContinuityFolder(), file = Path.Combine(root, "set.glb"), second = Path.Combine(root, "set-2.glb"), third = Path.Combine(root, "set-3.glb"), project = Path.Combine(root, "scene.goprevis");
        WriteBoxes(file, FirstSet);
        // The curtain is longer and sits in a group under another name; a pole has taken over its old name.
        WriteBoxes(second, ("Room/Wall", new(6, 3, .2f), new(0, 1.5f, -3)), ("Room/Curtain", new(.1f, 3, .1f), new(-2.6f, 1.5f, 0)), ("Room/Drape", new(1, 2, .05f), new(-1.8f, 1, 0)), ("Room/Gate", new(1.5f, 2.6f, .1f), new(2, 1.3f, -1)));
        WriteBoxes(third, ("Wall", new(6, 3, .2f), new(0, 1.5f, -3)), ("Gate", new(1.5f, 2.2f, .1f), new(2, 1.1f, -1)));
        NewSceneCore(); await SettleFrames(); _durationField.Value = 4; SaveTo(project); Entry Item(string id) => _entries.First(e => e.Data.Id == id);
        MeshInstance3D Part(string id, string name) => AgentMeshes(Item(id)).First(m => m.Name == name); bool Has(string id, string name) => AgentMeshes(Item(id)).Any(m => m.Name == name);

        AgentEdit("""[{"op":"import_glb","id":"a","file":"set.glb","position":[1,0,2],"rotation":[0,30,0]},{"op":"import_glb","id":"b","file":"set.glb","position":[20,0,0]},{"op":"import_glb","id":"c","file":"set.glb","position":[-20,0,0]},{"op":"add_object","id":"cup","assetId":"sphere","position":[0,0,0],"scale":[0.1,0.1,0.1]},{"op":"add_camera","id":"cam","name":"K01","position":[0,1.6,8]}]""");
        string curtain = Item("a").Node.GetPathTo(Part("a", "Curtain")).ToString();
        AgentEdit($$"""[{"op":"set_part_visibility","id":"b","part":"{{curtain}}","visible":false},{"op":"override_part_material","id":"a","part":"{{curtain}}","color":[1,0,0]},{"op":"set_state","id":"s7","name":"Scene 7"},{"op":"set_state_change","id":"c","stateId":"s7","part":"{{curtain}}","visible":false},{"op":"key_property","id":"a","path":"Transform.Position.X","value":1,"time":0},{"op":"key_property","id":"a","path":"Transform.Position.X","value":3,"time":2},{"op":"attach_object","id":"cup","time":0,"targetId":"a","part":"{{curtain}}","position":[0,0,0]}]""");
        SetTime(1); var place = Item("a").Node.GlobalTransform; var held = Item("cup").Node.GlobalPosition; Check(Math.Abs(held.X - Part("a", "Curtain").GlobalPosition.X) < 1e-4, "the cup hangs on the curtain");
        Check(Item("a").Data.ModelSource?.Path == file && Item("a").Data.ModelPath != file && Item("a").Data.ModelPath == Item("b").Data.ModelPath, "three imports share one stored copy of the file");
        File.Copy(third, file, true); SetTime(0); Undo(); Redo(); Check(Has("a", "Curtain"), "overwriting the source file does not change the scene, not even over Undo"); WriteBoxes(file, FirstSet);

        string before = ProjectContentHash(); var plan = AgentEdit("""[{"op":"replace_model","id":"a","file":"set-2.glb"}]""", true);
        var told = plan["results"]![0]!; Check(told["objects"]!.AsArray().Count == 3 && told["uses"]!.AsArray().Count == 4 && told["parts"]!["moved"]!.AsArray().Any(p => p!["to"]!.GetValue<string>().EndsWith("Drape")) && ProjectContentHash() == before, "a dry run names three objects, four uses and the renamed curtain and changes nothing");
        AgentEdit("""[{"op":"replace_model","id":"a","file":"set-2.glb"}]"""); SetTime(1);
        Check(new[] { "a", "b", "c" }.All(id => Has(id, "Drape")) && Item("a").Node.GlobalTransform.IsEqualApprox(place), "one replacement reaches every object and keeps place and keys");
        Color Shown(string id, string name) => ((BaseMaterial3D)Part(id, name).GetActiveMaterial(0)).AlbedoColor;
        Check(!Part("b", "Drape").IsVisibleInTree() && Part("b", "Curtain").IsVisibleInTree() && Shown("a", "Drape").R > .99f && Shown("a", "Curtain").R < .7f, "visibility and material follow the curtain, not the pole that has its old name");
        Check(Math.Abs(Item("cup").Node.GlobalPosition.X - Part("a", "Drape").GlobalPosition.X) < 1e-4, "the cup hangs on the new curtain");
        SetWorkingState("s7"); Check(!Part("c", "Drape").IsVisibleInTree() && Part("c", "Curtain").IsVisibleInTree(), "the state hides the new curtain too"); SetWorkingState("");
        Undo(); SetTime(1); Check(Has("a", "Curtain") && !Has("a", "Drape") && ProjectContentHash() == before, "one Undo brings everything back"); Redo();

        SaveTo(project); LoadProjectFromPath(project); await SettleFrames(); SetTime(1); Check(Has("b", "Drape") && !Part("b", "Drape").IsVisibleInTree() && Item("a").Data.ModelSource?.Path == second, "the same after saving and opening");
        string revision = Path.Combine(root, "revision", "earlier.goprevis"); Directory.CreateDirectory(Path.GetDirectoryName(revision)!); SaveTo(revision); SaveTo(project);
        string lost = AgentRefusal("""[{"op":"replace_model","id":"a","file":"set-3.glb"}]"""); SetTime(1);
        Check(lost.Contains("Drape") && lost.Contains("material of") && lost.Contains("hold of") && lost.Contains("Nothing was changed") && Has("a", "Drape"), "a model without a used part is refused, with the part and its uses: " + lost);
        // A second round after an edit by hand.
        Select(Item("a")); ReplaceModel("a", FirstSetFile(root), false); SetTime(1); Check(Has("a", "Curtain") && Has("b", "Drape") && Shown("a", "Curtain").R > .99f, "a single object can have its own version");
        PushUndo(); Item("b").Data.Rotation = new float[] { 0, 45, 0 }; SetTime(1); var turned = Item("b").Node.GlobalTransform;
        AgentEdit("""[{"op":"set_property","id":"cam","path":"Transform.Position.X","value":0.5}]"""); AgentEdit("""[{"op":"replace_model","id":"b","file":"set-3.glb","drop":["Room/Drape"]}]"""); SetTime(1);
        Check(!Has("b", "Drape") && !Has("c", "Drape") && Has("a", "Curtain") && Item("b").Node.GlobalTransform.IsEqualApprox(turned) && Math.Abs(_cameras.First(c => c.Id == "cam").Rig.GlobalPosition.X - .5f) < 1e-4, "settings given up on purpose let it through; the turn and the camera set by hand stay");
        SaveTo(project); File.Delete(second); File.Delete(third); LoadProjectFromPath(revision); await SettleFrames(); SetTime(1); Check(_entries.All(e => e.ModelProblem == null) && Has("a", "Drape") && Has("c", "Drape"), "an earlier saved revision opens on its own, with its own models");
        LoadProjectFromPath(project); await SettleFrames(); string archive = Path.Combine(root, "scene.goprevispack"); SaveTo(archive); LoadProjectFromPath(archive); await SettleFrames(); Check(_entries.All(e => e.ModelProblem == null) && Has("a", "Curtain") && !Has("b", "Drape"), "and so does the archive");
        // By hand, through the dialog.
        WriteBoxes(second, ("Wall", new(6, 3, .2f), new(0, 1.5f, -3)), ("Cloth", new(1.2f, 1.8f, .05f), new(-1, 1, 1)), ("Gate", new(1.5f, 2.2f, .1f), new(2, 1.1f, -1))); ShowModelReplacement("a", second); await SettleFrames();
        Check(_replaceDialog!.Visible && _replaceChoices.Count == 1 && !_replaceAll!.Visible, "the dialog asks about the one part it did not recognise"); ConfirmModelReplacement(); Check(_replaceDialog.Visible, "it waits for the answer");
        var choice = _replaceChoices[0].Choice; choice.Select(Enumerable.Range(0, choice.ItemCount).First(i => choice.GetItemText(i) == "Cloth")); ConfirmModelReplacement(); await SettleFrames();
        Check(!_replaceDialog.Visible && Has("a", "Cloth") && Shown("a", "Cloth").R > .99f, "the chosen part takes the material over");
    }
    static string FirstSetFile(string root) { string path = Path.Combine(root, "set-1.glb"); if (!File.Exists(path)) WriteBoxes(path, FirstSet); return path; }

    // ---- GP-009 ----

    async Task RunStatesChecks(Action<bool, string> Check)
    {
        string root = ContinuityFolder(), project = Path.Combine(root, "states.goprevis"); WriteBoxes(Path.Combine(root, "set.glb"), FirstSet); WriteBoxes(Path.Combine(root, "open.glb"), ("Wall", new(6, 3, .2f), new(0, 1.5f, -3)), ("OpenGate", new(.1f, 2.2f, 1.5f), new(1.3f, 1.1f, -.3f)));
        NewSceneCore(); await SettleFrames(); _durationField.Value = 4; SaveTo(project); Entry Item(string id) => _entries.First(e => e.Data.Id == id); bool Seen(string id) => Item(id).Node.IsVisibleInTree();
        AgentEdit("""[{"op":"import_glb","id":"set","file":"set.glb"},{"op":"add_object","id":"bell","assetId":"sphere","position":[0,2,0]},{"op":"add_object","id":"stool","assetId":"box","position":[0,0,1]},{"op":"add_object","id":"roof","assetId":"box","position":[2,3,-1]},{"op":"add_object","id":"lamp","assetId":"point_light","position":[0,3,2]},{"op":"add_camera","id":"k34","name":"K34","position":[0,1.6,8]},{"op":"add_camera","id":"k06","name":"K06","position":[3,1.6,8]}]""");
        AgentEdit("""[{"op":"key_property","id":"bell","path":"Transform.Position.X","value":0,"time":0},{"op":"key_property","id":"bell","path":"Transform.Position.X","value":2,"time":4}]""");
        AgentEdit("""[{"op":"set_state","id":"s7","name":"Scene 7"},{"op":"set_state","id":"s15","name":"Scene 15"},{"op":"set_state_change","id":"bell","stateId":"s15","visible":false},{"op":"set_state_change","id":"stool","stateId":"s15","position":[0,0,3]},{"op":"set_state_change","id":"lamp","stateId":"s15","values":{"Light.Energy":4}},{"op":"set_state_change","id":"scene","stateId":"s15","values":{"Scene.Brightness":0.5}},{"op":"set_state_change","id":"set","cameraId":"k06","part":"Set/Gate","visible":false},{"op":"set_state_change","id":"roof","cameraId":"k06","visible":false}]""");
        Check(_states.Count == 2 && _stateChanges.Count == 6, "two states and six changes");
        MeshInstance3D Gate() => AgentMeshes(Item("set")).First(m => m.Name == "Gate"); float Energy() => Item("lamp").Node.GetNode<Light3D>("Light").LightEnergy;
        string Look()
        {
            var rig = _cameras.First(c => c.Id == ActiveCameraId).Rig; var setup = CameraProjectionMath.ResolveCameraSetup(rig.ShotCamera, rig.FocalLengthMm, 1920, 1080, ProjectAspect, "keep_width", rig.SensorWidthMm, rig.Shift);
            string Pixel(Vector3 p) { var s = CameraProjectionMath.ProjectWorldPoint(setup, p); return FormattableString.Invariant($"{s.PixelX:0.####},{s.PixelY:0.####}"); }
            return string.Join("|", _entries.Select(e => e.Data.Id + Seen(e.Data.Id) + Pixel(e.Node.GlobalPosition))) + Energy() + (_shownSceneSettings ?? _sceneSettings).Brightness + Gate().IsVisibleInTree();
        }
        SetActiveCamera("k34"); SetWorkingState("s7"); SetTime(1); string a = Look(); Check(Seen("bell") && Math.Abs(Item("bell").Node.Position.X - .5f) < 1e-4, "in scene 7 the bell hangs and moves by its keys");
        SetWorkingState("s15"); Check(!Seen("bell") && Item("stool").Node.Position.IsEqualApprox(new Vector3(0, 0, 3)) && Energy() == 4 && _shownSceneSettings?.Brightness == .5f && _sceneSettings.Brightness != .5f, "in scene 15 only the stool stays, moved, in other light, and the shared scene does not change");
        SetWorkingState("s7"); Check(Look() == a, "back in scene 7 camera, visibility, light and projection are the same");
        SetActiveCamera("k06"); Check(!Gate().IsVisibleInTree() && !Seen("roof"), "for K06 the gate inside the import and its roof are gone"); SetActiveCamera("k34"); Check(Gate().IsVisibleInTree() && Seen("roof") && Look() == a, "for K34 both are back");
        SaveTo(project); LoadProjectFromPath(project); await SettleFrames(); SetTime(1); Check(_workingStateId == "s7" && Look() == a, "and after saving and opening"); SetWorkingState("s15"); SetWorkingState("s7"); Check(Look() == a, "and once more A, B, A");

        // Where a value comes from.
        SetWorkingState("s15"); var scene = AgentAnswer(McpScene(new())); var bell = scene["objects"]!.AsArray().First(o => o!["id"]!.GetValue<string>() == "bell")!; Check(!bell["visible"]!.GetValue<bool>() && bell["hiddenBy"]!["by"]!.GetValue<string>() == "state" && VisibilitySource(Item("bell")).Contains("Scene 15"), "the agent and the outliner say that scene 15 hides the bell");
        var energy = AgentAnswer(McpProperties(new JsonObject { ["id"] = "lamp", ["query"] = "Light.Energy" }))["properties"]![0]!; Check(energy["value"]!.GetValue<double>() == 4 && energy["shared"]!.GetValue<double>() == 1 && energy["overriddenBy"]!["scope"]!.GetValue<string>() == "Scene 15", "a property tells the value shown, the shared one and what decides");
        var note = AgentEdit("""[{"op":"set_property","id":"lamp","path":"Light.Energy","value":2}]"""); Check(Energy() == 4 && note["results"]![0]!["note"]!.GetValue<string>().Contains("Scene 15"), "a shared value written under a state is kept and reported"); SetWorkingState("s7"); Check(Energy() == 2, "and shows where no state holds it");
        var compare = AgentAnswer(McpStates(new JsonObject { ["compare"] = JsonNode.Parse("""[{"stateId":"s7","cameraId":"k34"},{"stateId":"s15","cameraId":"k06"}]""") }))["comparison"]!.AsArray(); Check(compare.Count == 8 && compare.Any(d => d!["part"]?.GetValue<string>().EndsWith("Gate") == true && d["second"]!.GetValue<string>() == "hidden"), "the differences between a state and a camera are listed");

        // By hand.
        SetWorkingState("s15"); _stateEditScope = 1; PushUndo(); SetTime(1); Select(Item("stool")); Check(WriteStateTransform(Item("stool"), "Rotation", new Vector3(0, 90, 0)), "with “Only in Scene 15” a turn goes into the state"); SetTime(1); Check(Math.Abs(Item("stool").Node.RotationDegrees.Y - 90) < .01 && Item("stool").Data.Rotation[1] == 0, "and the shared stool keeps its rotation");
        ToggleObjectVisibility(Item("roof")); Check(!Seen("roof") && Item("roof").Data.Visible, "hiding works the same way"); ChangeSceneSetting(s => s.GroundVisible = false); Check(_shownSceneSettings?.GroundVisible == false && _sceneSettings.GroundVisible, "and scene settings"); Select(Item("lamp")); ChangeSceneLight(l => l.Color = new[] { 1f, 0, 0 }); Check(Item("lamp").Node.GetNode<Light3D>("Light").LightColor.G < .01f && Item("lamp").Data.Light!.Color[1] > .5f && _lightColor.Color.G < .01f, "and lights");
        Select(Item("stool")); SetSelectedObjectColor(new Color(0, 0, 1)); Check(_stateChanges.Any(c => c.TargetId == "stool" && c.Values.GetValueOrDefault("Color.B") == 1) && Item("stool").Data.Appearance.ColorOverride == null, "and colors"); _stateEditScope = 0; RefreshStateControls();
        SetWorkingState("s7"); Check(Seen("roof") && _shownSceneSettings?.GroundVisible != false && Item("stool").Node.RotationDegrees.Y < .01, "scene 7 knows nothing of it");
        SetWorkingState("s15"); var hides = _stateChanges.First(c => c.TargetId == "bell"); EditStates("off", () => hides.Enabled = false); Check(Seen("bell") && Item("bell").Data.PropertyAnimation.Channels["Transform.Position.X"].Keys.Count == 2, "a change switched off shows the bell with its animation"); Undo(); Check(!Seen("bell") && _workingStateId == "s15", "Undo switches it on again");

        // Another model.
        AgentEdit("""[{"op":"set_state_change","id":"set","stateId":"s15","file":"open.glb"}]"""); bool Open() => AgentMeshes(Item("set")).Any(m => m.Name == "OpenGate"); Check(Open(), "in scene 15 the gate is open"); SetWorkingState("s7"); Check(!Open() && Gate().IsVisibleInTree(), "in scene 7 it is closed"); SetWorkingState("s15"); Check(Open(), "and open again");
        SaveTo(project); LoadProjectFromPath(project); await SettleFrames(); Check(Open() && Directory.GetFiles(Path.ChangeExtension(project, ".assets")).Any(f => Path.GetFileName(f).StartsWith("state-")), "the other model is saved with the project");
        string archive = Path.Combine(root, "states.goprevispack"); SaveTo(archive); foreach (string model in Directory.GetFiles(root, "*.glb")) File.Move(model, model + ".away"); LoadProjectFromPath(archive); await SettleFrames(); Check(Open() && _entries.All(e => e.ModelProblem == null), "and with the archive"); foreach (string model in Directory.GetFiles(root, "*.away")) File.Move(model, model[..^5]);
        LoadProjectFromPath(project); await SettleFrames();

        // Shots.
        AgentEdit("""[{"op":"set_shots","id":"scene","shots":[{"id":"one","cameraId":"k34","start":0,"end":1,"stateId":"s7"},{"id":"two","cameraId":"k06","start":1,"end":2,"stateId":"s15"}]}]"""); GoToShot(_shots[0], 0); Check(_workingStateId == "s7" && ActiveCameraId == "k34", "a shot shows its camera and its state"); GoToShot(_shots[1], 1); Check(_workingStateId == "s15" && !Seen("bell"), "the next one another");
        GoToShot(_shots[0], 0); TogglePlayCut(); AdvanceCut(1.1); Check(_workingStateId == "s15" && !Seen("bell"), "the played cut changes the state with the shot"); SetPlaying(false);

        // Measuring and rendering elsewhere leave the editor alone.
        SetWorkingState("s7"); SetActiveCamera("k34"); SetTime(1); string editor = Look(), hash = ProjectContentHash();
        var sample = AgentAnswer(McpSampleScene(new JsonObject { ["times"] = new JsonArray(1.0), ["objectIds"] = new JsonArray("bell", "stool"), ["stateId"] = "s15" }))["samples"]![0]!["objects"]!; Check(!sample[0]!["visible"]!.GetValue<bool>() && Math.Abs(sample[1]!["position"]![2]!.GetValue<double>() - 3) < 1e-4, "sample_scene measures another state");
        var query = AgentAnswer(await McpQueryVisibility(new JsonObject { ["time"] = 1.0, ["cameraIds"] = new JsonArray("k34", "k06"), ["objectIds"] = new JsonArray("roof") }, CancellationToken.None))["results"]![0]!["cameras"]!; Check(query[0]!["objects"]![0]!["effectivelyVisible"]!.GetValue<bool>() && !query[1]!["objects"]![0]!["effectivelyVisible"]!.GetValue<bool>(), "query_visibility gives every camera its own exceptions");
        Check(Look() == editor && ProjectContentHash() == hash && _sceneView == null, "and the editor stays as it was");
        // A copy of a part of the scene.
        string subset = Path.Combine(root, "subset.goprevis"); McpExportSelectionProject(new JsonObject { ["expectedRevision"] = McpDocumentRevision(), ["path"] = subset, ["objectIds"] = new JsonArray("stool", "bell"), ["cameraIds"] = new JsonArray("k34"), ["preserveIds"] = false, ["localOrigin"] = new JsonArray(0.0, 0.0, 1.0) });
        LoadProjectFromPath(subset); await SettleFrames(); SetWorkingState("s15"); Check(_states.Count == 2 && _entries.Count(e => e.Node.IsVisibleInTree()) == _entries.Count - 1 && _entries.First(e => e.Data.Name.Contains("stool")).Node.Position.IsEqualApprox(new Vector3(0, 0, 2)), "a part of the scene takes its states along");
        LoadProjectFromPath(project); await SettleFrames(); Select(Item("bell")); DeleteSelected(); Check(_stateChanges.All(c => c.TargetId != "bell"), "a deleted object leaves no changes behind"); Undo(); Check(_stateChanges.Any(c => c.TargetId == "bell"), "Undo brings them back with it");
        AgentEdit("""[{"op":"remove_state","id":"s15"}]"""); Check(_states.Count == 1 && _stateChanges.All(c => c.StateId != "s15") && _shots.All(s => s.StateId != "s15") && _workingStateId is "" or "s7", "a removed state leaves shots in the shared scene"); Undo();
        // The dialog and the row under the camera.
        SetWorkingState("s15"); OpenStatesDialog(); await SettleFrames(); Check(_statesDialog!.Visible && _stateTree!.GetRoot().GetChildCount() == 3 && _stateRow!.Visible, "the dialog lists the states and the camera exceptions"); AddState(); await SettleFrames(); Check(_states.Count == 3 && _workingStateId == _states[2].Id && _stateChoice!.GetItemText(_stateChoice.Selected) == _states[2].Name, "a new state is shown at once"); _statesDialog.Hide(); ToggleHiddenHere("", ActiveCameraId);
        Select(Item("stool")); string camera = ActiveCameraId; ToggleHiddenHere("", camera); Check(!Seen("stool") && HiddenHere(Item("stool"), "", camera), "hidden for one camera from the menu"); ToggleHiddenHere("", camera); Check(Seen("stool"), "and shown again");
        SetWorkingState("s15"); Select(Item("set")); { var menu = new PopupMenu(); AddStateMenuItems(menu); var items = Enumerable.Range(0, menu.ItemCount).Select(menu.GetItemText).ToList(); menu.Free(); Check(items.Contains("Hide only in Scene 15") && items.Contains("Replace model…") && items.Contains("Own model again in Scene 15") && items.Contains("Other model in Scene 15…") && items.Any(i => i.StartsWith("Must stay visible for")), "the right-click menu offers what fits the object"); }
        HandleStateMenu(MenuOwnModel); Check(!Open(), "from the menu the gate has its own model again"); Undo(); Check(Open(), "and Undo opens it"); HandleStateMenu(MenuHideInState); Check(!Seen("set"), "the menu hides in the state"); Undo();
        if (DisplayServer.GetName() == "headless") return;

        SetWorkingState("s7"); SetActiveCamera("k34"); SetTime(1); editor = Look(); string output = Path.Combine(root, "render"); var args = JsonNode.Parse("""{"width":320,"height":180,"passes":["color"],"jobs":[{"id":"a","cameraId":"k34","times":[1],"stateId":"s7"},{"id":"b","cameraId":"k34","times":[1],"stateId":"s15"},{"id":"a2","cameraId":"k34","times":[1],"stateId":"s7"}]}""")!.AsObject(); args["expectedRevision"] = McpDocumentRevision(); args["outputDirectory"] = output;
        McpStartBatchRender(args); while (_batchRenderJob!.State == "running") await SettleFrames(1); byte[] Picture(string job) => File.ReadAllBytes(Path.Combine(output, job, "color", "000000.png"));
        Check(_batchRenderJob.State == "completed" && Picture("a").SequenceEqual(Picture("a2")) && !Picture("a").SequenceEqual(Picture("b")), "a batch renders both states, the first one twice the same"); Check(Look() == editor && _workingStateId == "s7", "and the editor stays as it was"); await FinishShotPicturesAsync();
    }

    // ---- GP-012 ----

    async Task RunContinuityChecks(Action<bool, string> Check)
    {
        string root = ContinuityFolder(), project = Path.Combine(root, "checks.goprevis"); WriteBoxes(Path.Combine(root, "set.glb"), ("Curtain", new(1, 3, .05f), new(0, 1.5f, 0)), ("Wall", new(8, 3, .2f), new(0, 1.5f, -4)));
        NewSceneCore(); await SettleFrames(); _durationField.Value = 4; SaveTo(project); Entry Item(string id) => _entries.First(e => e.Data.Id == id);
        ApplySample(ProjectSettings.GlobalizePath("res://samples/synthetic-walk-gesture.bvh")); var actor = _entries.First(e => e.Node is RiggedActor); actor.Data.Id = "anna"; actor.Data.Name = "Anna"; actor.Data.Position = new float[] { 2, 0, -2 };
        AgentEdit("""[{"op":"import_glb","id":"set","file":"set.glb","position":[-3,0,2]},{"op":"add_object","id":"cup","assetId":"sphere","position":[0,1,-1],"scale":[0.1,0.1,0.1]},{"op":"add_object","id":"far","assetId":"box","position":[50,0,-1]},{"op":"add_camera","id":"k36","name":"K36","position":[0,1,8]}]""");
        AgentEdit("""[{"op":"key_property","id":"set","path":"Transform.Position.X","value":-3,"time":0},{"op":"key_property","id":"set","path":"Transform.Position.X","value":3,"time":4}]""");
        AgentEdit("""[{"op":"set_check","id":"cup36","name":"Cup in K36","cameraId":"k36","start":0,"end":4,"points":[{"objectId":"cup"}]}]"""); SetTime(.5); string hash = ProjectContentHash();
        var report = AgentAnswer(await McpCheckContinuity(new(), CancellationToken.None)); var row = report["checks"]![0]!; var first = row["first"]!;
        // The curtain, half a metre wide to each side, reaches the line of sight in the middle of the shot.
        int bad = first["frame"]!.GetValue<int>(); Check(!report["passed"]!.GetValue<bool>() && first["reason"]!.GetValue<string>() == "covered" && first["blockerId"]!.GetValue<string>() == "set" && first["blockerPart"]!.GetValue<string>().EndsWith("Curtain") && bad is > 38 and <= 41, "the curtain is caught and named, first in frame " + bad);
        bool Covered(int frame) { SetTime(frame / _fps); var eye = _cameras.First(c => c.Id == "k36").Rig.GlobalPosition; var to = new Vector3(0, 1, -1); using var geometry = BuildRaycastSceneSnapshot(true); return TraceGeometryRay(geometry, eye, to - eye, .001, eye.DistanceTo(to) - .015, new() { "cup" }, false).OpaqueHit != null; }
        Check(Covered(bad) && !Covered(bad - 1), "a ray traced for each frame agrees with the first bad one"); Check(row["failures"]!.AsArray().Count == 1 && first["pixel"]!.AsArray().Count == 2 && Math.Abs(first["depthMetres"]!.GetValue<double>() - 9) < .01 && first["blockerDistanceMetres"]!.GetValue<double>() < 9, "with its section, place in the picture and depth");
        Check(_sceneView == null && _checks[0].Result is { Passed: false } && row["frames"]!.GetValue<int>() == 97, "every frame of the range was looked at");
        AgentEdit("""[{"op":"set_check","id":"cup36","allowBlockers":["set"]}]"""); Check(AgentAnswer(await McpCheckContinuity(new(), CancellationToken.None))["passed"]!.GetValue<bool>(), "a cover allowed on purpose passes"); AgentEdit("""[{"op":"set_check","id":"cup36","allowBlockers":[]}]""");
        AgentEdit("""[{"op":"key_property","id":"set","path":"Transform.Position.Z","value":-3,"time":0}]"""); var fixedReport = AgentAnswer(await McpCheckContinuity(new(), CancellationToken.None)); Check(fixedReport["passed"]!.GetValue<bool>(), "with the curtain behind the cup it passes");
        string print = fixedReport["checks"]![0]!["fingerprint"]!.GetValue<string>(); var again = AgentAnswer(await McpCheckContinuity(new(), CancellationToken.None))["checks"]![0]!; Check(again["fingerprint"]!.GetValue<string>() == print && !again["sceneChangedSinceLastCheck"]!.GetValue<bool>(), "the same scene gives the same fingerprint");
        AgentEdit("""[{"op":"set_property","id":"far","path":"Transform.Position.Z","value":-2}]"""); Check(!AgentAnswer(await McpCheckContinuity(new(), CancellationToken.None))["checks"]![0]!["sceneChangedSinceLastCheck"]!.GetValue<bool>(), "a change out of the picture does not matter"); AgentEdit("""[{"op":"set_property","id":"cup","path":"Transform.Position.Y","value":1.2}]"""); Check(AgentAnswer(await McpCheckContinuity(new(), CancellationToken.None))["checks"]![0]!["sceneChangedSinceLastCheck"]!.GetValue<bool>(), "a change in the picture is noticed");
        string bone = ((RiggedActor)Item("anna").Node).PoseBoneNames.First(b => b.Contains("Head"));
        AgentEdit($$"""[{"op":"set_state","id":"empty","name":"Empty"},{"op":"set_state_change","id":"cup","stateId":"empty","visible":false},{"op":"set_check","id":"kinds","cameraId":"k36","start":0,"end":0,"stateId":"empty","points":[{"objectId":"cup"},{"objectId":"far"},{"name":"behind","position":[0,1,20]},{"objectId":"anna","bone":"{{bone}}"},{"objectId":"set","part":"Set/Wall"}]},{"op":"set_check","id":"never","cameraId":"k36","start":0,"end":0,"expect":"hidden","points":[{"objectId":"cup"}]}]""");
        var kinds = AgentAnswer(await McpCheckContinuity(new JsonObject { ["ids"] = new JsonArray("kinds", "never") }, CancellationToken.None))["checks"]!; string Reasons(JsonNode check) => string.Join(",", check["failures"]!.AsArray().Select(f => f!["reason"]!.GetValue<string>()));
        Check(Reasons(kinds[0]!) == "hidden,out_of_frame,behind_camera" && Reasons(kinds[1]!) == "visible", "hidden, outside, behind the camera and visible against the wish are told apart: " + Reasons(kinds[0]!) + " / " + Reasons(kinds[1]!));
        SaveTo(project); LoadProjectFromPath(project); await SettleFrames(); Check(_checks.Count == 3 && _checks.First(c => c.Id == "never").Result?.Passed == false, "checks and results are saved");
        // By hand.
        SetActiveCamera("k36"); SetTime(0); Select(Item("cup")); OpenChecksDialog(); await RunChecksByHand(_checks.ToList()); await SettleFrames(); Check(_checkTree!.GetRoot().GetChildCount() == 3, "the dialog lists the checks"); _checkTree.GetRoot().GetChild(1).Select(0); ShowCheckFailure(); Check(_workingStateId == "empty", "going to the bad frame shows its camera and state"); _checksDialog!.Hide(); SetWorkingState("");
        Select(Item("cup")); AddCheckForSelection(); var dialog = GetChildren().OfType<ConfirmationDialog>().Last(d => d.Visible); dialog.EmitSignal(AcceptDialog.SignalName.Confirmed); dialog.Hide(); for (int i = 0; i < 200 && _checks[^1].Result == null; i++) await SettleFrames(1); Check(_checks.Count == 4 && _checks[^1].Name == "cup in K36" && _checks[^1].Result?.Passed == true, "a check added from the right-click menu is run at once"); _checksDialog!.Hide();
        PushUndo(); Item("set").Data.PropertyAnimation.Channels.Clear(); Item("set").Data.Position = new float[] { 0, 0, 2 }; SetTime(0); OpenChecksDialog(); await RunChecksByHand(new() { _checks[^1] }); _checkTree.GetRoot().GetChild(3).Select(0); AllowCheckBlocker(); await RunChecksByHand(new() { _checks[^1] }); Check(_checks[^1].Result?.Passed == true && _checks[^1].AllowedBlockers.Single() == "set", "and a cover can be allowed by hand"); _checksDialog.Hide(); Undo(); Undo();
        if (DisplayServer.GetName() == "headless") return;

        // The empty set and the action from one camera, and which pictures get old.
        string output = Path.Combine(root, "render"); JsonObject Job() { var args = JsonNode.Parse("""{"width":320,"height":180,"passes":["color"],"jobs":[{"id":"action","cameraId":"k36","frames":[0,24]},{"id":"empty","cameraId":"k36","frames":[0,24],"hide":["actors"]}]}""")!.AsObject(); args["expectedRevision"] = McpDocumentRevision(); args["outputDirectory"] = output; return args; }
        McpStartBatchRender(Job()); while (_batchRenderJob!.State == "running") await SettleFrames(1); Check(_batchRenderJob.State == "completed", "both are rendered: " + _batchRenderJob.Message); var manifest = JsonNode.Parse(File.ReadAllText(_batchRenderJob.ManifestPath))!["jobs"]!;
        Check(manifest[0]!["cameraSamples"]!.ToJsonString() == manifest[1]!["cameraSamples"]!.ToJsonString() && !File.ReadAllBytes(Path.Combine(output, "action", "color", "000000.png")).SequenceEqual(File.ReadAllBytes(Path.Combine(output, "empty", "color", "000000.png"))) && Item("anna").Node.IsVisibleInTree(), "with the same projection and without Anna in the empty one");
        async Task<JsonNode> Outdated() => AgentAnswer(await McpFindOutdated(new JsonObject { ["manifest"] = output }, CancellationToken.None)); Check((await Outdated())["upToDate"]!.GetValue<bool>(), "right after rendering everything is up to date");
        SaveTo(project); LoadProjectFromPath(project); await SettleFrames(); Check((await Outdated())["upToDate"]!.GetValue<bool>(), "also after opening the project again");
        PushUndo(); Item("anna").Data.Position = new float[] { 1.5f, 0, -2 }; SetTime(0); var old = (await Outdated())["jobs"]!; Check(old[0]!["outdated"]!.AsArray().Count == 2 && old[0]!["because"]!.AsArray().Single()!.GetValue<string>() == "Anna" && old[1]!["outdated"]!.AsArray().Count == 0, "Anna moved: only the pictures with Anna are old, and it says why");
        await RunHeldFrameChecks(Check, root); await RunDistantShadowChecks(Check, root);
    }

    async Task RenderJobs(string output, string settings, string jobs)
    {
        var args = JsonNode.Parse("{" + settings + ",\"passes\":[\"color\"],\"jobs\":" + jobs + "}")!.AsObject(); args["expectedRevision"] = McpDocumentRevision(); args["outputDirectory"] = output;
        McpStartBatchRender(args); while (_batchRenderJob!.State == "running") await SettleFrames(1); Require(_batchRenderJob.State == "completed", _batchRenderJob.Message);
    }

    /// <summary>A held value jumps on one frame, whichever way the time of the frame was worked out (GP-013).</summary>
    async Task RunHeldFrameChecks(Action<bool, string> Check, string root)
    {
        foreach (double rate in new[] { 12, 24, 23.976 })
        {
            string folder = Path.Combine(root, "held-" + rate.ToString(System.Globalization.CultureInfo.InvariantCulture)), project = Path.Combine(folder, "held.goprevis"); Directory.CreateDirectory(folder);
            NewSceneCore(); await SettleFrames(); ChangeProjectFps(rate); _durationField.Value = 12; SaveTo(project); var keys = new JsonArray();
            AgentEdit("""[{"op":"add_object","id":"cup","assetId":"sphere","position":[0,1,0]},{"op":"add_camera","id":"k","name":"K","position":[0,1,8]}]""");
            foreach (string id in new[] { "k", "cup" }) for (int frame = 0; frame < 130; frame++) keys.Add(new JsonObject { ["op"] = "key_property", ["id"] = id, ["path"] = "Transform.Position.X", ["value"] = frame * (id == "k" ? .01 : .02), ["time"] = frame / _fps, ["easing"] = "Hold" });
            AgentEdit(keys.ToJsonString()); string output = Path.Combine(folder, "render"), manifest = Path.Combine(output, "batch-manifest.json"), all = string.Join(",", Enumerable.Range(0, 130).Select(i => i.ToString())); double start = 49 / _fps;
            await RenderJobs(output, "\"width\":64,\"height\":36", "[{\"id\":\"frames\",\"cameraId\":\"k\",\"frames\":[" + all + "]},{\"id\":\"range\",\"cameraId\":\"k\",\"start\":" + JsonSerializer.Serialize(start) + ",\"end\":" + JsonSerializer.Serialize(start + 60 / _fps) + "}]");
            var jobs = JsonNode.Parse(File.ReadAllText(manifest))!["jobs"]!; double Across(JsonNode sample) => sample["position"]![0]!.GetValue<double>();
            bool Follows(int job, int first) => jobs[job]!["cameraSamples"]!.AsArray().Select((s, i) => Math.Abs(Across(s!) - (first + i) * .01)).Max() < 1e-4;
            Check(Follows(0, 0) && Follows(1, 49), $"{rate} fps: every rendered frame shows its own key, also counted from the start of a range");
            Check(jobs[0]!["views"]!.AsArray().Select((v, i) => v!["timeSeconds"]!.GetValue<double>() == i / _fps).All(same => same), $"{rate} fps: the manifest keeps the exact time of the frame");
            async Task<int> Old() => AgentAnswer(await McpFindOutdated(new JsonObject { ["manifest"] = output }, CancellationToken.None))["jobs"]!.AsArray().Sum(j => j!["outdated"]!.AsArray().Count);
            Check(await Old() == 0, $"{rate} fps: no picture is out of date without a change");
            var rounded = JsonNode.Parse(File.ReadAllText(manifest))!; foreach (var job in rounded["jobs"]!.AsArray()) foreach (var view in job!["views"]!.AsArray()) view!["timeSeconds"] = Math.Round(view["timeSeconds"]!.GetValue<double>(), 9); File.WriteAllText(manifest, rounded.ToJsonString());
            Check(await Old() == 0, $"{rate} fps: nor in a manifest of 0.33.0 with rounded times");
            SetTime(Math.Round(49 / _fps, 6)); Check(Math.Abs(_entries.First(e => e.Data.Id == "cup").Node.Position.X - .98) < 1e-4, $"{rate} fps: a time copied with six decimals means the same frame");
            SetTime(0); AgentEdit("""[{"op":"set_property","id":"cup","path":"Transform.Position.Y","value":1.5}]"""); Check(await Old() == 190, $"{rate} fps: a real change marks every picture");
        }
    }

    /// <summary>A building far towards the sun shades the picture as the ray to the sun says, and small shadows stay (GP-014).</summary>
    async Task RunDistantShadowChecks(Action<bool, string> Check, string root)
    {
        string folder = Path.Combine(root, "shadow"); Directory.CreateDirectory(folder); NewSceneCore(); await SettleFrames(); while (_entries.Count > 0) { Select(_entries[0]); DeleteSelected(); } SaveTo(Path.Combine(folder, "shadow.goprevis")); Entry Item(string id) => _entries.First(e => e.Data.Id == id); int number = 0;
        AgentEdit("""[{"op":"add_object","id":"floor","assetId":"box","position":[0,-1,0],"scale":[30,1,30]},{"op":"add_object","id":"post","assetId":"box","position":[0.8,0,3],"scale":[0.05,0.4,0.05]},{"op":"add_object","id":"block","assetId":"box","position":[0,0,0],"scale":[60,60,60]},{"op":"add_object","id":"sun","assetId":"directional_light","position":[0,3,0],"rotation":[-24,20,0]},{"op":"add_camera","id":"k","name":"K","position":[0,1.6,6],"rotation":[-20,0,0]}]""");
        async Task<Image> Picture() { string output = Path.Combine(folder, "p" + number++); await RenderJobs(output, "\"width\":640,\"height\":360", """[{"id":"a","cameraId":"k","frames":[0]}]"""); return Image.LoadFromFile(Path.Combine(output, "a", "color", "000000.png")); }
        static double Ground(Image image) { double sum = 0; for (int y = 230; y < 340; y += 5) for (int x = 60; x < 260; x += 5) sum += image.GetPixel(x, y).Luminance; return sum / (22 * 40); }
        static int Post(Image image) { double ground = Ground(image); int count = 0; for (int y = 200; y < 275; y++) for (int x = 380; x < 600; x++) if (image.GetPixel(x, y).Luminance < ground * .75) count++; return count; }
        void Put(string id, string path, double value) => AgentEdit(new JsonArray(new JsonObject { ["op"] = "set_property", ["id"] = id, ["path"] = path, ["value"] = value }).ToJsonString());
        Put("scene", "Scene.Brightness", .8); Put("sun", "Light.Energy", .7); Put("sun", "Light.Shadows", 0); var lamp = Item("sun").Node.GetNode<Light3D>("Light"); Check(Math.Abs(_lighting.Brightness - .8f) < 1e-5 && Math.Abs(lamp.LightEnergy - .7f) < 1e-5 && !lamp.ShadowEnabled, "a value written by an agent reaches the light and the scene at once"); Put("sun", "Light.Shadows", 1); Put("scene", "Scene.Brightness", 1);
        foreach (bool own in new[] { true, false })
        {
            string name = own ? "a light of the scene" : "the studio light"; Put("sun", "Light.Enabled", own ? 1 : 0); Put("scene", "Scene.StudioKeyEnabled", own ? 0 : 1); await SettleFrames();
            var light = own ? Item("sun").Node.GetNode<DirectionalLight3D>("Light") : _lighting.GetNode<DirectionalLight3D>("Directional_light");
            void Place(float distance) { var at = light.GlobalBasis.Z * distance; Put("block", "Transform.Position.X", at.X); Put("block", "Transform.Position.Y", at.Y - 30); Put("block", "Transform.Position.Z", at.Z); if (!own) light.LightEnergy = 1; }
            Place(-3000); var open = await Picture(); light.DirectionalShadowPancakeSize = 20; var before = await Picture(); light.DirectionalShadowPancakeSize = StudioLighting.ShadowCasterReach;
            Check(Post(before) > 60 && Math.Abs(Post(open) - Post(before)) <= 75, $"{name}: the shadow of a post 5 cm wide stays the same within a pixel per row ({Post(before)} and {Post(open)} pixels)");
            if (own) Put("sun", "Light.Enabled", 0); else Put("scene", "Scene.StudioKeyEnabled", 0); var dark = await Picture(); if (own) Put("sun", "Light.Enabled", 1); else Put("scene", "Scene.StudioKeyEnabled", 1);
            foreach (float distance in new[] { 76f, 400f, 2500f }) { Place(distance); var shaded = await Picture(); Check(Ground(open) - Ground(shaded) > .03 && Math.Abs(Ground(shaded) - Ground(dark)) < .01, FormattableString.Invariant($"{name}: a building {distance} m towards the sun shades the ground ({Ground(open):0.000} lit, {Ground(shaded):0.000} shaded, {Ground(dark):0.000} without the light)")); }
        }
    }
}
