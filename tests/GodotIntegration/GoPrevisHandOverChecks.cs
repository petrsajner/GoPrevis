using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    async Task RunHandOverChecksAndQuit()
    {
        try { await RunHandOverChecks(); GetTree().Quit(0); }
        catch (Exception error) { GD.PushError("HAND_OVER_FAILED " + error); GetTree().Quit(1); }
    }

    /// <summary>Props that change hands without a jump, and motion calculated elsewhere written into a section of the shot.</summary>
    async Task RunHandOverChecks()
    {
        int checks = 0; void Check(bool value, string message) { Require(value, "Hand-over: " + message); checks++; GD.Print("PASS Hand-over: " + message); }
        async Task Settle(int frames = 4) { for (int i = 0; i < frames; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        string root = Path.GetFullPath(ProjectSettings.GlobalizePath("res://output/hand-over-checks/run-" + Guid.NewGuid().ToString("N")[..10])); Directory.CreateDirectory(root);
        Entry Item(string id) => _entries.First(e => e.Data.Id == id);
        Transform3D At(string id, int frame) { SetTime(frame / _fps); return Item(id).Node.GlobalTransform; }
        Transform3D[] Poses(string id, int from, int to) => Enumerable.Range(from, to - from + 1).Select(f => At(id, f)).ToArray();
        static double Apart(Transform3D a, Transform3D b) => Math.Max(a.Origin.DistanceTo(b.Origin), Math.Max((a.Basis.X - b.Basis.X).Length(), Math.Max((a.Basis.Y - b.Basis.Y).Length(), (a.Basis.Z - b.Basis.Z).Length())));
        static double Worst(Transform3D[] a, Transform3D[] b) => a.Zip(b, Apart).Max();
        JsonNode Agent(string operations) { var edit = new JsonObject { ["expectedRevision"] = McpDocumentRevision(), ["operations"] = JsonNode.Parse(operations) }; return JsonNode.Parse(McpEdit(edit, CancellationToken.None)["content"]![0]!["text"]!.GetValue<string>())!; }
        string Refused(string operations) { try { Agent(operations); return ""; } catch (Exception error) { return error.Message; } }
        void Key(string id, string path, int frame, double value) => PropertyCurveRuntime.Upsert(AnimationBindings(id).First(b => b.Path == path).EnsureCurve(), frame / _fps, value);

        // ---- A walking figure takes a cup and drops it ----
        NewSceneCore(); await Settle(); _durationField.Value = 10; Check(_fps == 24, "the shot runs at 24 frames per second");
        ApplySample(ProjectSettings.GlobalizePath("res://samples/synthetic-walk-gesture.bvh")); var actor = _entries.First(e => e.Node is RiggedActor); actor.Data.Id = "anna"; actor.Data.Name = "Anna";
        var cup = AddObject("cylinder", new Vector3(.4f, .8f, .6f)); cup.Data.Id = "cup"; cup.Data.Name = "Cup"; cup.Data.Rotation = new float[] { 10, 35, -5 }; cup.Data.Scale = new float[] { .1f, .12f, .1f };
        Key("cup", "Transform.Position.X", 0, .4); Key("cup", "Transform.Position.X", 40, .9); Key("cup", "Transform.Position.X", 200, 2);
        Key("anna", "Transform.Position.Z", 0, 0); Key("anna", "Transform.Position.Z", 240, 6); Key("anna", "Transform.Rotation.Y", 0, 0); Key("anna", "Transform.Rotation.Y", 240, 200);
        SetTime(0); var free = Poses("cup", 0, 239); string bone = ((RiggedActor)actor.Node).PoseBoneNames.First(b => b.Contains("Right") && b.Contains("Hand"));
        Transform3D Hand(int frame) { SetTime(frame / _fps); return ParentAnchorTransform(Item("anna"), bone); }

        var answer = Agent($$"""[{"op":"attach_object","id":"cup","time":1,"targetId":"anna","bone":"{{bone}}"}]"""); var held = Poses("cup", 0, 239);
        Check(Worst(free[..25], held[..25]) < 1e-4, "before it is taken the cup moves as before, and it is taken where it is");
        var grip = Hand(24).AffineInverse() * held[24]; Check(Enumerable.Range(24, 216).All(f => Apart(Hand(f) * grip, held[f]) < 1e-3) && held[60].Origin.DistanceTo(held[24].Origin) > .01, "from then on it keeps its place in the hand");
        Check(answer["results"]![0]!["attachments"]!.AsArray().Count == 2 && answer["results"]![0]!["attachments"]![1]!["frame"]!.GetValue<double>() == 24, "the agent reads who holds the cup and from which frame");
        Agent("""[{"op":"release_object","id":"cup","time":2.5}]"""); var dropped = Poses("cup", 0, 239);
        Check(Worst(held[..61], dropped[..61]) < 1e-4 && dropped[60..].All(p => Apart(p, held[60]) < 1e-4), "released, it stays where the hand left it");

        // ---- The fall, calculated in Blender ----
        var fall = Enumerable.Range(0, 21).Select(i => { var start = dropped[60]; float w = i / 20f; var turn = start.Basis.GetRotationQuaternion() * new Quaternion(Vector3.Right, w * 4.2f);
            return (Frame: 60 + i, Place: start.Origin.Lerp(new Vector3(start.Origin.X + .3f, .06f, start.Origin.Z - .2f), w) - new Vector3(0, w * (1 - w) * .4f, 0), Turn: turn.Normalized()); }).ToArray();
        object Blender((int Frame, Vector3 Place, Quaternion Turn) s) => new { frame = s.Frame + 1, position = new[] { s.Place.X * 100, -s.Place.Z * 100, s.Place.Y * 100 }, rotation = new[] { s.Turn.W, s.Turn.X, -s.Turn.Z, s.Turn.Y } };
        string file = Path.Combine(root, "fall.json"); File.WriteAllText(file, JsonSerializer.Serialize(new { units = "cm", axes = "z-up", quaternionOrder = "wxyz", fps = 24, firstFrame = 1, tracks = new[] { new { id = "Cup", samples = fall.Select(Blender) } } }));
        string Quoted(string path) => JsonSerializer.Serialize(path);
        var import = Agent($$"""[{"op":"import_motion","id":"cup","file":{{Quoted(file)}}}]""")["results"]![0]!; var fell = Poses("cup", 0, 239);
        Check(fall.All(s => fell[s.Frame].Origin.DistanceTo(s.Place) < 1e-4 && fell[s.Frame].Basis.GetRotationQuaternion().AngleTo(s.Turn) < 1e-3), "centimetres, Z up, frame 1 and w-first quaternions arrive in the right place");
        Check(Worst(dropped[..61], fell[..61]) < 1e-3 && fell[80..].All(p => Apart(p, fell[80]) < 1e-4), "the hold before is unchanged and the cup lies where it landed");
        Check(import["jumpMetres"]![0]!.GetValue<double>() < 1e-3 && import["samples"]!.GetValue<int>() == 21, "the agent learns how well the section joins");
        float Lowest(int frame) { SetTime(frame / _fps); return PlacementWorldBounds(Item("cup")).Position.Y; }
        float floor = Lowest(80); Check(Enumerable.Range(80, 150).All(f => Math.Abs(Lowest(f) - floor) < 1e-5), "its lowest point stays at one height after the landing");

        // ---- One section and one channel; an edit by hand survives ----
        Key("cup", "Transform.Position.Y", 120, .5); Key("cup", "Transform.Position.Y", 130, .06); var edited = Poses("cup", 0, 239);
        string part = Path.Combine(root, "part.json"); File.WriteAllText(part, JsonSerializer.Serialize(new { fps = 12, tracks = new[] { new { id = "cup", frames = new[] { 34, 35, 36 }, positions = new[] { new[] { 1f, .7f, 1f }, new[] { 1.1f, .6f, 1f }, new[] { 1.2f, .5f, 1f } }, rotations = new[] { new[] { 0f, 0, 0, 1 }, new[] { 0f, 0, 0, 1 }, new[] { 0f, 0, 0, 1 } } } } }));
        Agent($$"""[{"op":"import_motion","id":"scene","file":{{Quoted(part)}},"channels":["position"]}]"""); var patched = Poses("cup", 0, 239);
        Check(patched[68].Origin.IsEqualApprox(new Vector3(1, .7f, 1)) && patched[69].Origin.DistanceTo(new Vector3(1.05f, .65f, 1)) < 1e-4 && patched[72].Origin.IsEqualApprox(new Vector3(1.2f, .5f, 1)), "12 samples per second fill a shot of 24");
        Check(Worst(edited[..68], patched[..68]) < 1e-4 && Worst(edited[73..], patched[73..]) < 1e-4, "outside the section every frame stays, with the edit made by hand");
        Check(Enumerable.Range(0, 240).All(f => patched[f].Basis.GetRotationQuaternion().AngleTo(edited[f].Basis.GetRotationQuaternion()) < 1e-3), "the rotation that was not asked for stays");
        Agent($$"""[{"op":"import_motion","id":"cup","file":{{Quoted(file)}},"start":2.75,"end":3.05,"channels":["position"]}]"""); Check(Worst(Poses("cup", 0, 239), edited) < 1e-3, "the section can be put back from the first file");

        // ---- The time of the release changes ----
        string project = Path.Combine(root, "cup.goprevis"); var beforeMove = Poses("cup", 0, 239);
        SelectAndRefresh(Item("cup")); RetimeHandOver(Item("cup"), Item("cup").Data.Attachments[2], 66 / _fps); var later = Poses("cup", 0, 239);
        Check(Enumerable.Range(24, 43).All(f => Apart(Hand(f) * grip, later[f]) < 1e-3), "released six frames later, the hand carries the cup six frames longer");
        Check(Worst(beforeMove[67..], later[67..]) < 1e-3 && Worst(beforeMove[..60], later[..60]) < 1e-4, "the fall that follows and everything before stay");
        SaveTo(project); LoadProjectFromPath(project); await Settle(); Check(Worst(Poses("cup", 0, 239), later) < 1e-4 && Item("cup").Data.Attachments.Count == 3, "saved and opened again, every frame is the same");
        string archive = Path.Combine(root, "cup.goprevispack"); SaveTo(archive); LoadProjectFromPath(archive); await Settle(); Check(Worst(Poses("cup", 0, 239), later) < 1e-4, "also from an archive"); LoadProjectFromPath(project); await Settle();
        Agent("""[{"op":"move_hand_over","id":"cup","time":2.75,"to":2.25}]"""); var earlier = Poses("cup", 0, 239);
        Check(Enumerable.Range(24, 31).All(f => Apart(Hand(f) * grip, earlier[f]) < 1e-3) && earlier[54].Origin.DistanceTo(earlier[55].Origin) < .1 && Worst(earlier[67..], later[67..]) < 1e-3, "released earlier, it leaves the hand there");
        McpUndo(); Check(Worst(Poses("cup", 0, 239), later) < 1e-4, "one undo returns the previous hand-over");

        // ---- By hand in the inspector, the lane and the dope sheet ----
        Select(Item("cup")); ShowInspectorSection("Object"); SetTime(100 / _fps); await Settle(); Check(_handOverRows!.GetChildCount() == 3 && !_handOverSwitch!.Visible, "the inspector lists who holds the cup");
        SetTime(30 / _fps); Check(_parentTargetChoice!.GetItemText(_parentTargetChoice.Selected) == "Anna" && !ParentChoiceMakesCycle("cup", "anna"), "the inspector follows the playhead"); SetTime(100 / _fps); Check(_parentTargetChoice.Selected == 0, "and says when nobody holds it");
        AttachObjectParent(Item("cup"), "anna", bone); var again = Poses("cup", 0, 239); Check(Worst(again[..101], later[..101]) < 1e-3 && Apart(Hand(150) * (Hand(100).AffineInverse() * again[100]), again[150]) < 1e-3, "choosing a parent at the playhead is another hand-over");
        SetTime(150 / _fps); DetachObjectParent(Item("cup")); again = Poses("cup", 0, 239); Check(again[150..].All(p => Apart(p, again[150]) < 1e-3), "None lets it go at the playhead");
        SetTime(120 / _fps); var wanted = Item("cup").Node.GlobalPosition + new Vector3(.1f, .05f, 0); PushUndo(); SetSelectedTransformFromGizmo("Position", wanted); Check(Item("cup").Node.GlobalPosition.DistanceTo(wanted) < 1e-3, "dragged in the viewport while held, it follows the pointer"); Undo(); await Settle();
        var before = Poses("cup", 0, 239); TrackHandOvers(); double shift = 6 / _fps;
        foreach (var channel in Item("cup").Data.PropertyAnimation.Channels.Values) foreach (var key in channel.Keys.Where(k => k.Time > 99 / _fps)) key.Time += shift;
        FollowMovedKeys(); var shifted = Poses("cup", 0, 239); var times = Item("cup").Data.Attachments.Select(k => Math.Round(k.Time * _fps)).ToArray();
        GD.Print("HAND_OVER shifted " + string.Join(",", times) + $" {Apart(shifted[105], shifted[106])} {Apart(shifted[155], shifted[156])} {Apart(Hand(150) * (Hand(106).AffineInverse() * shifted[106]), shifted[150])} speed {Hand(105).Origin.DistanceTo(Hand(106).Origin)} {Hand(155).Origin.DistanceTo(Hand(156).Origin)}");
        Check(times.SequenceEqual(new[] { 0.0, 24, 66, 106, 156 }) && Apart(shifted[105], shifted[106]) < .05 && Apart(shifted[155], shifted[156]) < Hand(155).Origin.DistanceTo(Hand(156).Origin) && Apart(Hand(150) * (Hand(106).AffineInverse() * shifted[106]), shifted[150]) < 1e-3, "keys moved in the dope sheet take their hand-overs along without a jump");
        DeleteHandOver(Item("cup"), Item("cup").Data.Attachments[4]); DeleteHandOver(Item("cup"), Item("cup").Data.Attachments[3]); Check(Worst(Poses("cup", 0, 105), shifted[..106]) < 1e-3 && Item("cup").Data.Attachments.Count == 3, "a removed hand-over leaves the previous holder");
        SetAnimationWorkspaceMode("Clips"); RefreshTimelineSize(); await Settle(8); Check(_timeline.KeyRowRect("HandOver", "cup").Size.X > 100, "the timeline shows who holds the cup");
        if (DisplayServer.GetName() != "headless") { SetTime(1.5); await Settle(6); GetViewport().GetTexture().GetImage().SavePng(Path.Combine(root, "lane.png")); }

        // ---- Holders of every kind ----
        LoadProjectFromPath(project); await Settle(); var tray = AddObject("cube", new Vector3(1, .5f, 1)); tray.Data.Id = "tray"; tray.Data.Scale = new[] { 2f, .5f, 1f }; Key("tray", "Transform.Rotation.Y", 0, 0); Key("tray", "Transform.Rotation.Y", 200, 170); Key("tray", "Transform.Position.X", 0, 1); Key("tray", "Transform.Position.X", 200, 4);
        var stone = AddObject("sphere", new Vector3(1.4f, .9f, 1.2f)); stone.Data.Id = "stone"; stone.Data.Scale = new[] { .2f, .3f, .4f }; SetTime(0);
        var spot = At("stone", 48); Agent("""[{"op":"attach_object","id":"stone","time":2,"targetId":"tray","until":5}]"""); var ride = Poses("stone", 0, 239);
        Check(Apart(ride[48], spot) < 1e-4 && Apart(ride[119], ride[120]) < .1 && ride[120..].All(p => Apart(p, ride[120]) < 1e-3) && ride[48..121].All(p => p.Basis.Scale.DistanceTo(spot.Basis.Scale) < 1e-3), "a stretched tray carries a stone for a while without stretching or turning it on the way in or out");
        Agent("""[{"op":"attach_object","id":"stone","time":6,"targetId":"tray","position":[0,1,0],"rotation":[0,0,0]}]"""); var tip = At("tray", 180); Check(At("stone", 180).Origin.DistanceTo(tip * new Vector3(0, 1, 0)) < 1e-3, "a point of a prop can be given");
        Agent("""[{"op":"attach_object","id":"stone","time":7,"targetId":"cup"}]"""); Check(Refused("""[{"op":"attach_object","id":"cup","time":7.5,"targetId":"stone"}]""").Contains("cannot be held"), "two objects cannot hold each other at one time");
        SetTime(0); string revision = McpDocumentRevision(); string wrong = Refused("""[{"op":"release_object","id":"stone","time":3},{"op":"attach_object","id":"stone","time":4,"targetId":"anna","bone":"Tail"}]""");
        Check(wrong.Contains("has no bone Tail") && McpDocumentRevision() == revision, "a batch with a wrong bone says so and changes nothing");
        var last = Poses("stone", 0, 239); Select(Item("tray")); DeleteSelected(); Check(Worst(Poses("stone", 0, 239), last) < 2e-3 && Item("stone").Data.Attachments.All(k => k.TargetId != "tray"), "deleting the tray leaves the stone on its way"); Undo(); await Settle();
        var fixedStone = AddObject("cube", new Vector3(1, 2, 1)); fixedStone.Data.Id = "lid"; fixedStone.Data.Rotation = new float[] { 0, 20, 30 }; SetTime(0); Select(fixedStone); _handOverSwitch!.ButtonPressed = false; AttachObjectParent(fixedStone, "tray"); var whole = Poses("lid", 0, 239);
        Agent("""[{"op":"release_object","id":"lid","time":3}]"""); var off = Poses("lid", 0, 239); Check(Worst(whole[..73], off[..73]) < 1e-3 && off[72..].All(p => Apart(p, whole[72]) < 1e-3), "an object attached for the whole shot can be released during it");
        var camera = _cameras[0]; SetTime(48 / _fps); var target = SampleTrackingTarget(Item("lid"), _time); Check(target.Position.DistanceTo(Item("lid").Node.GlobalPosition) < 1e-3, "a camera follows a held object where it really is");
        string subset = Path.Combine(root, "subset.goprevis"); McpExportSelectionProject(new JsonObject { ["expectedRevision"] = McpDocumentRevision(), ["path"] = subset, ["objectIds"] = new JsonArray("stone"), ["preserveIds"] = true }); last = Poses("stone", 0, 239); LoadProjectFromPath(subset); await Settle();
        Check(_entries.Any(e => e.Data.Id == "anna") && _entries.Any(e => e.Data.Id == "cup") && Worst(Poses("stone", 0, 239), last) < 1e-3, "an exported selection brings the holders along");

        // ---- Cameras, wrong files and a whole film ----
        NewSceneCore(); await Settle(); _durationField.Value = 300; camera = _cameras[0]; camera.Id = "K36";
        string shot = Path.Combine(root, "camera.json"); File.WriteAllText(shot, """{"units":"m","axes":"z-up","quaternionOrder":"wxyz","fps":24,"tracks":[{"id":"K36","samples":[{"frame":0,"position":[1,-5,2],"rotation":[0.70710678,0.70710678,0,0]},{"frame":48,"position":[3,-5,2],"rotation":[0.70710678,0.70710678,0,0]}]}]}""");
        Agent($$"""[{"op":"import_motion","id":"K36","file":{{Quoted(shot)}}}]"""); SetTime(1); Check(camera.Rig.GlobalPosition.DistanceTo(new Vector3(2, 2, 5)) < 1e-4 && (-camera.Rig.GlobalBasis.Z).DistanceTo(Vector3.Forward) < 1e-4, "a Blender camera that looks north looks forward here");
        File.WriteAllText(shot, """{"units":"parsec","tracks":[]}"""); Check(Refused($$"""[{"op":"import_motion","id":"K36","file":{{Quoted(shot)}}}]""").Contains("units must be"), "a file with unknown units is explained");
        File.WriteAllText(shot, """{"tracks":[{"id":"nobody","samples":[{"time":0,"position":[0,0,0]}]}]}"""); Check(Refused($$"""[{"op":"import_motion","id":"scene","file":{{Quoted(shot)}}}]""").Contains("nobody"), "a track without an object is named");
        const int Stones = 12, Frames = 3456; for (int i = 0; i < Stones; i++) { var one = AddObject("cube", new Vector3(i, 0, 0)); one.Data.Id = "stone" + i; }
        string film = Path.Combine(root, "film.json"); File.WriteAllText(film, JsonSerializer.Serialize(new { fps = 12, tracks = Enumerable.Range(0, Stones).Select(n => new { id = "stone" + n, frames = Enumerable.Range(0, Frames), positions = Enumerable.Range(0, Frames).Select(f => new[] { n + Math.Sin(f * .05 + n), Math.Abs(Math.Sin(f * .11)), Math.Cos(f * .03) }), rotations = Enumerable.Range(0, Frames).Select(f => new[] { 0, Math.Sin(f * .02), 0, Math.Cos(f * .02) }) }) }));
        var watch = Stopwatch.StartNew(); Agent($$"""[{"op":"import_motion","id":"scene","file":{{Quoted(film)}}}]"""); double seconds = watch.Elapsed.TotalSeconds; var probe = At("stone7", 2000); 
        Check(probe.Origin.DistanceTo(new Vector3((float)(7 + Math.Sin(1000 * .05 + 7)), (float)Math.Abs(Math.Sin(110)), (float)Math.Cos(30))) < 1e-3, "twelve objects with 3,456 frames each are in place");
        watch.Restart(); for (int f = 0; f < 100; f++) SetTime((3000 + f) / _fps); double each = watch.Elapsed.TotalMilliseconds / 100; GD.Print(FormattableString.Invariant($"HAND_OVER film import={seconds:0.00}s frame={each:0.00}ms keys={Item("stone7").Data.PropertyAnimation.Channels["Transform.Position.X"].Keys.Count}"));
        Check(seconds < 20, "the whole film is written in seconds");
        GD.Print($"HAND_OVER_OK checks={checks}");
    }
    void SelectAndRefresh(Entry entry) { Select(entry); ShowInspectorSection("Object"); }
    void McpUndo() => Undo();
}
