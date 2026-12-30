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
    /// <summary>A hand comes to a place or an object at a time: by an agent, by AI Director and by a click in the Pose panel.</summary>
    async Task RunReachChecksAndQuit()
    {
        int checks = 0; void Check(bool value, string message) { Require(value, "Reach: " + message); checks++; GD.Print("PASS Reach: " + message); }
        async Task Settle(int frames = 4) { for (int i = 0; i < frames; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        string root = Path.GetFullPath(ProjectSettings.GlobalizePath("res://output/reach-checks/run-" + Guid.NewGuid().ToString("N")[..10])); Directory.CreateDirectory(root);
        Entry Item(string id) => _entries.First(e => e.Data.Id == id); RiggedActor Person(string id = "anna") => (RiggedActor)Item(id).Node;
        JsonNode Agent(params object[] operations) => JsonNode.Parse(McpEdit(new() { ["expectedRevision"] = McpDocumentRevision(), ["operations"] = JsonSerializer.SerializeToNode(operations) }, CancellationToken.None)["content"]![0]!["text"]!.GetValue<string>())!;
        JsonObject Reached(object operation) => (JsonObject)Agent(operation)["results"]![0]!;
        string Refused(object operation) { string before = McpContentRevision(); try { Agent(operation); return ""; } catch (ArgumentException error) { Require(McpContentRevision() == before, "a refused reach changes nothing"); return error.Message; } }
        Vector3 Fingers(double time, string hand = "RightHand", string id = "anna") { SetTime(time); return ReachedPoint(Person(id), hand, RiggedActor.FingerTip(hand)); }
        Vector3 Point(JsonNode result) => new(result["point"]![0]!.GetValue<float>(), result["point"]![1]!.GetValue<float>(), result["point"]![2]!.GetValue<float>());
        Entry Add(string kind, string id, Vector3 at, Vector3 size) { var made = AddObject(kind, at); made.Data.Id = id; made.Data.Name = char.ToUpperInvariant(id[0]) + id[1..]; made.Data.Scale = Array3(size); return made; }
        int shots = 0; var images = new List<Image>();
        async Task Look(Vector3 from, Vector3 to, params double[] times)
        {
            foreach (double time in times)
            {
                var picture = await AgentInspectView(new() { ["mode"] = "perspective", ["time"] = time, ["width"] = 640, ["position"] = JsonSerializer.SerializeToNode(Array3(from)), ["target"] = JsonSerializer.SerializeToNode(Array3(to)) }, default);
                var image = new Image(); byte[] data = Convert.FromBase64String(picture.DataUrl.Split(',')[1]); if (data[0] == 0x89) image.LoadPngFromBuffer(data); else image.LoadJpgFromBuffer(data); images.Add(image);
            }
            int w = images[0].GetWidth(), h = images[0].GetHeight(); using var sheet = Image.CreateEmpty(w * 3, h * ((images.Count + 2) / 3), false, Image.Format.Rgb8); for (int i = 0; i < images.Count; i++) { images[i].Convert(Image.Format.Rgb8); sheet.BlitRect(images[i], new Rect2I(0, 0, w, h), new Vector2I(i % 3 * w, i / 3 * h)); images[i].Dispose(); }
            images.Clear(); sheet.SavePng(Path.Combine(root, "sheet-" + ++shots + ".png"));
        }
        try
        {
            await Settle(); NewSceneCore(); await Settle(); _durationField.Value = 8; bool pictures = DisplayServer.GetName() != "headless";
            Clear();
            var anna = AddObject("actor", Vector3.Zero, "Anna"); anna.Data.Id = "anna"; SetTime(0);
            var ahead = (Person().GlobalBasis * Person().AnimatedForward); ahead.Y = 0; ahead = ahead.Normalized(); var right = (Person().GlobalTransform * Person().GetPoseJointPosition("RightUpperArm") - Person().GlobalTransform * Person().GetPoseJointPosition("LeftUpperArm")); right.Y = 0; right = right.Normalized();
            GD.Print("REACH figure faces " + ahead + " right hand side " + right);
            Add("box", "table", ahead * .75f + Vector3.Up * .375f, Vector3.One); SetTime(0); var tableSize = PlacementWorldBounds(Item("table")).Size; Item("table").Data.Scale = Array3(new Vector3(1.4f, .75f, .8f) / tableSize); SetTime(0);
            Agent(new { op = "set_item", id = "table", position = Array3(ahead * .75f + Vector3.Up * (.375f - (PlacementWorldBounds(Item("table")).GetCenter().Y - Item("table").Node.GlobalPosition.Y))) });
            Add("cylinder", "cup", Vector3.Zero, Vector3.One); SetTime(0); Item("cup").Data.Scale = Array3(new Vector3(.08f, .1f, .08f) / PlacementWorldBounds(Item("cup")).Size); SetTime(0);
            var spot = ahead * .5f + right * .18f + Vector3.Up * .75f; MoveTo(Item("cup"), spot); SetTime(0); var free = Item("cup").Node.GlobalTransform; var box = PlacementWorldBounds(Item("cup"));

            // ---- One reach ----
            var one = Reached(new { op = "reach", id = "anna", time = 2, targetId = "cup" });
            Check(one["reached"]!.GetValue<bool>() && one["hand"]!.GetValue<string>() == "RightHand", "without a hand the closer one reaches the cup " + one.ToJsonString());
            Check(Fingers(2).DistanceTo(Point(one)) < .003f && box.Grow(.003f).HasPoint(Point(one)) && Math.Abs(Point(one).Y - box.GetCenter().Y) < .02f, "the fingers are at the side of the cup");
            var rest = Fingers(0); Check(Fingers(1.4).DistanceTo(rest) < 1e-3f && Fingers(1.7).DistanceTo(rest) > .03f && one["from"]!.GetValue<double>() == 1.4, "the arm starts 0.6 s before and is at rest until then");
            Check(anna.Data.PoseCorrections.Bones.Values.All(k => k.Count <= 2) && Fingers(6).DistanceTo(Point(one)) < .003f, "two keys for each joint; the arm stays");
            SetTime(2); var elbow = Person().GetPoseJointPosition("RightLowerArm"); Check(elbow.Y < Person().GetPoseJointPosition("RightUpperArm").Y - .05f && (elbow - Person().GetPoseJointPosition("RightUpperArm")).Dot(right) > -.03f, "the elbow hangs down and is not in the body");
            Undo(); anna = Item("anna"); Check(anna.Data.PoseCorrections.Bones.Count == 0, "one Undo takes the reach back"); Redo(); anna = Item("anna");

            // ---- Pick up, drink, put down, in one batch ----
            Undo(); var story = Agent(
                new { op = "reach", id = "anna", hand = "RightHand", time = 2, targetId = "cup" },
                new { op = "attach_object", id = "cup", time = 2, targetId = "anna", bone = "RightHand" },
                new { op = "reach", id = "anna", hand = "RightHand", time = 3.5, targetId = "anna", bone = "Head", until = 4 },
                new { op = "reach", id = "anna", hand = "RightHand", time = 5.5, position = Array3(free.Origin + right * .15f), back = 6.5 },
                new { op = "release_object", id = "cup", time = 5.5 })["results"]!.AsArray(); anna = Item("anna");
            Check(new[] { 0, 2, 3 }.All(i => story[i]!["reached"]!.GetValue<bool>()) && story[2]!["carries"]!.GetValue<string>() == "Cup", "pick up, drink and put down " + story[2]!.ToJsonString());
            SetTime(1.9); Check(Item("cup").Node.GlobalPosition.DistanceTo(free.Origin) < 1e-4f, "the cup waits for the hand"); SetTime(3.5); var mouth = Person().GlobalTransform * Person().GetPoseJointPosition("Head") + ahead * .145f + Vector3.Up * .015f;
            Check(PlacementWorldBounds(Item("cup")).GetCenter().DistanceTo(mouth) < .005f && Mathf.RadToDeg(Item("cup").Node.GlobalBasis.Y.AngleTo(free.Basis.Y)) < 1, "the cup is at the mouth and upright"); SetTime(3.8); Check(PlacementWorldBounds(Item("cup")).GetCenter().DistanceTo(mouth) < .005f, "until 4 s it stays there");
            SetTime(3.5); Check(Person().GetPoseBoneRotationDegrees("Spine").Length() < .5f, "to drink the torso straightens again");
            SetTime(5.5); Check(Item("cup").Node.GlobalPosition.DistanceTo(free.Origin + right * .15f) < .005f && Mathf.RadToDeg(Item("cup").Node.GlobalBasis.Y.AngleTo(free.Basis.Y)) < 1, "it is put down 15 cm to the side, upright"); var put = Item("cup").Node.GlobalPosition;
            Check(Fingers(6.5).DistanceTo(rest) < 2e-3f && Item("cup").Node.GlobalPosition.DistanceTo(put) < 1e-4f && Fingers(8).DistanceTo(rest) < 2e-3f, "the arm goes back to its own motion and the cup stays");
            if (pictures) { await Look(ahead * .9f + right * 1.1f + Vector3.Up * 1.5f, ahead * .2f + Vector3.Up * 1.2f, 0, 1.7, 2, 3.5, 5.5, 6.5); await Look(ahead * 1.5f - right * .3f + Vector3.Up * 1.5f, Vector3.Up * 1.2f, 0, 1.7, 2, 3.5, 5.5, 6.5); }
            string file = Path.Combine(root, "cup.goprevis"); SaveTo(file); var saved = Enumerable.Range(0, 33).Select(i => Fingers(i / 4.0)).ToArray(); LoadProjectFromPath(file); await Settle();
            anna = Item("anna"); Check(Enumerable.Range(0, 33).All(i => Fingers(i / 4.0).DistanceTo(saved[i]) < 1e-3f), "saved and opened, the arm moves the same way");
            Check(Refused(new { op = "reach", id = "anna", hand = "RightHand", time = 3, targetId = "cup" }).Contains("already in this hand"), "a hand is not asked to reach for what it holds"); Check(Refused(new { op = "reach", id = "table", time = 1, targetId = "cup" }).Contains("no hands"), "a table has no hands");
            Check(Refused(new { op = "reach", id = "anna", time = 1 }).Contains("targetId") && Refused(new { op = "reach", id = "anna", time = 1, targetId = "nobody" }).Contains("nobody") && Refused(new { op = "reach", id = "anna", time = 3, targetId = "table", until = 2 }).Contains("later"), "a mistake is explained");
            Check(Reached(new { op = "reach", id = "anna", hand = "LeftHand", time = 3, targetId = "cup", lean = false, from = 2.5 })["hand"]!.GetValue<string>() == "LeftHand", "the other hand can take it over"); Undo(); anna = Item("anna");

            // ---- Surfaces, and places that are too far ----
            foreach (var bone in anna.Data.PoseCorrections.Bones.Keys.ToList()) anna.Data.PoseCorrections.Bones.Remove(bone); Item("cup").Data.Attachments.Clear(); Agent(new { op = "remove_item", id = "cup" });
            var flat = Reached(new { op = "reach", id = "anna", hand = "LeftHand", time = 1, targetId = "table" }); var top = PlacementWorldBounds(Item("table")); Check(flat["reached"]!.GetValue<bool>() && Math.Abs(Point(flat).Y - top.End.Y) < .003f, "a hand lies on the table " + flat.ToJsonString());
            var low = Reached(new { op = "reach", id = "anna", hand = "RightHand", time = 1, position = Array3(ahead * .6f + right * .1f + Vector3.Up * .8f) }); Check(low["reached"]!.GetValue<bool>() && low["leanDegrees"]!.GetValue<double>() > 5 && Fingers(1).DistanceTo(Point(low)) < .003f, "a farther place makes the torso lean " + low.ToJsonString());
            if (pictures) await Look(ahead * 1.2f + right * 2f + Vector3.Up * 1.55f, ahead * .3f + Vector3.Up * 1f, 0, .7, 1); Undo(); anna = Item("anna");
            var far = Reached(new { op = "reach", id = "anna", hand = "RightHand", time = 1, position = Array3(ahead * 2 + Vector3.Up * 1.2f) }); Check(!far["reached"]!.GetValue<bool>() && far["note"]!.GetValue<string>().Contains("too far"), "a place too far is said, the arm still points at it " + far.ToJsonString());
            var by = new Vector3(far["moveBy"]![0]!.GetValue<float>(), 0, far["moveBy"]![2]!.GetValue<float>()); Undo(); Agent(new { op = "set_item", id = "anna", position = Array3(by) }); Check(Reached(new { op = "reach", id = "anna", hand = "RightHand", time = 1, position = Array3(ahead * 2 + Vector3.Up * 1.2f) })["reached"]!.GetValue<bool>(), "moved as the answer says, it reaches"); Undo(); Undo();
            Check(Reached(new { op = "reach", id = "anna", time = 1, position = Array3(-ahead * .5f + Vector3.Up) })["note"]!.GetValue<string>().Contains("behind"), "a place behind the figure is said"); Undo();

            // ---- A walking figure and a moving target ----
            NewSceneCore(); await Settle(); _durationField.Value = 4; Clear(); ApplySample(ProjectSettings.GlobalizePath("res://samples/synthetic-walk-gesture.bvh")); anna = _entries.First(e => e.Node is RiggedActor); anna.Data.Id = "anna"; anna.Data.Scale = new[] { 1.1f, 1.1f, 1.1f };
            SetTime(1); var chest = Person().GlobalTransform * Person().GetPoseJointPosition("RightUpperArm"); ahead = Person().GlobalBasis * Person().AnimatedForward; ahead.Y = 0; ahead = ahead.Normalized(); Add("sphere", "ball", chest + ahead * .4f, Vector3.One * .15f);
            void Key(string path, double time, double value) => PropertyCurveRuntime.Upsert(AnimationBindings("ball").First(b => b.Path == path).EnsureCurve(), time, value);
            SetTime(2.5); var later = Person().GlobalTransform * Person().GetPoseJointPosition("RightUpperArm") + ahead * .35f + Vector3.Up * .1f; for (int axis = 0; axis < 3; axis++) { Key("Transform.Position." + "XYZ"[axis], 1, (chest + ahead * .4f)[axis]); Key("Transform.Position." + "XYZ"[axis], 2.5, later[axis]); }
            var own = Enumerable.Range(0, 97).Select(f => Fingers(f / 24.0)).ToArray(); var hold = Reached(new { op = "reach", id = "anna", hand = "RightHand", time = 1, targetId = "ball", position = new[] { 0, 0, 0 }, until = 2.5, back = 3 });
            double off = Enumerable.Range(24, 37).Max(f => { var at = Fingers(f / 24.0); return (double)at.DistanceTo(Item("ball").Node.GlobalPosition); }); int count = anna.Data.PoseCorrections.Bones["RightUpperArm"].Count;
            Check(hold["reached"]!.GetValue<bool>() && off < .012, FormattableString.Invariant($"while the figure walks the hand stays on the moving ball ({off * 1000:0.0} mm, {count} keys for 37 frames)")); Check(count < 37, "only as many keys as needed");
            Check(Enumerable.Range(0, 97).Where(f => f <= 9 || f >= 72).All(f => Fingers(f / 24.0).DistanceTo(own[f]) < 2e-3f), "outside the reach the motion is as recorded");
            if (pictures) await Look(chest + ahead * 1.5f + ahead.Cross(Vector3.Up) * 2f + Vector3.Up * .3f, chest + ahead * .2f - Vector3.Up * .3f, .4, 1, 1.75, 2.5, 3);

            // Curves of the graph editor count before pose keys.
            Undo(); anna = Item("anna"); Agent(new { op = "key_property", id = "anna", path = "Pose.Bones.RightUpperArm.Rotation.X", time = 0, value = 20 }, new { op = "key_property", id = "anna", path = "Pose.Bones.RightUpperArm.Rotation.X", time = 3.5, value = 30 }); anna = Item("anna"); own = Enumerable.Range(0, 97).Select(f => Fingers(f / 24.0)).ToArray();
            hold = Reached(new { op = "reach", id = "anna", hand = "RightHand", time = 1, targetId = "ball", position = new[] { 0, 0, 0 }, until = 2.5, back = 3 }); off = Enumerable.Range(24, 37).Max(f => { var at = Fingers(f / 24.0); return (double)at.DistanceTo(Item("ball").Node.GlobalPosition); });
            Check(hold["reached"]!.GetValue<bool>() && off < .012, FormattableString.Invariant($"also with a curve from the graph editor ({off * 1000:0.0} mm)")); Check(Enumerable.Range(0, 97).Where(f => f <= 9 || f >= 72).All(f => Fingers(f / 24.0).DistanceTo(own[f]) < 4e-3f), "and its motion before and after stays");

            // ---- The Pose panel ----
            NewSceneCore(); await Settle(); _durationField.Value = 6; Clear(); anna = AddObject("actor", Vector3.Zero, "Anna"); anna.Data.Id = "anna"; SetTime(0); ahead = Person().GlobalBasis * Person().AnimatedForward; ahead.Y = 0; ahead = ahead.Normalized();
            Add("box", "shelf", ahead * .55f + Vector3.Up * 1f, new Vector3(.5f, .1f, .3f)); await Settle(); Select(anna); SetTime(2); StartPoseEditing(); SelectPoseBone("LeftHand"); _pitch = .6f; UpdateOrbit(); await Settle(8);
            Check(_poseReachRow.Visible && !_poseReachButton.Disabled, "the Pose panel offers Reach"); BeginReach(); var shelf = PlacementWorldBounds(Item("shelf")); var click = new Vector3(shelf.GetCenter().X, shelf.End.Y, shelf.GetCenter().Z); PoseViewportProject(click, out var pixel);
            if (pictures) { await Settle(); GetViewport().GetTexture().GetImage().SavePng(Path.Combine(root, "panel.png")); }
            _poseReachStay.Value = 1; _poseReachBack.ButtonPressed = true; _sceneContainer.EmitSignal(Control.SignalName.GuiInput, new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = pixel }); GD.Print("REACH " + _status.Text);
            Check(!_reachPicking && _poseBone is "LeftHand" && Fingers(2, "LeftHand").DistanceTo(click) < .01f && Fingers(3, "LeftHand").DistanceTo(click) < .01f, "a click on the shelf brings the left hand there for a second " + Fingers(2, "LeftHand") + " " + click); Check(Fingers(3.6, "LeftHand").DistanceTo(Fingers(0, "LeftHand")) < 2e-3f, "and then it goes back");
            SetTime(2); if (pictures) { await Settle(); GetViewport().GetTexture().GetImage().SavePng(Path.Combine(root, "panel-after.png")); }
            Undo(); Check(Item("anna").Data.PoseCorrections.Bones.Count == 0, "one Undo for the click"); BeginReach(); _UnhandledInput(new InputEventKey { Keycode = Godot.Key.Escape, Pressed = true }); Check(!_reachPicking, "Escape ends choosing"); StopPoseEditing();

            // ---- AI Director ----
            string plan = """{"summary":"cup","objects":[{"id":"person","assetId":"human-average","name":"Person","reaches":[{"hand":"RightHand","time":4,"targetId":"desk","position":[],"back":5},{"hand":"RightHand","time":1.5,"targetId":"mug"},{"hand":"RightHand","time":3,"targetId":"person","bone":"Head"}]},{"id":"desk","assetId":"box","name":"Desk"},{"id":"mug","assetId":"cylinder","name":"Mug","handOvers":[{"action":"Attach","time":1.5,"targetId":"person","bone":"RightHand"},{"action":"Release","time":4}]}]}""";
            var parsed = JsonSerializer.Deserialize<AiScenePlan>(plan, AiDirectorClient.Json)!; var desk = parsed.Objects[1]; desk.Position = Array3(ahead * .7f); desk.Scale = new[] { 1f, .8f, .7f }; var mug = parsed.Objects[2]; mug.Position = Array3(ahead * .45f + Vector3.Up * .8f); mug.Scale = new[] { .08f, .1f, .08f };
            var reviewed = ReviewAiPlan(parsed, true); Check(reviewed.Valid && reviewed.Operations.Any(o => o.Contains("reaches Mug", StringComparison.OrdinalIgnoreCase)), "the review of a plan names the reaches: " + string.Join(" · ", reviewed.Operations)); await ApplyAiPlan(parsed, true); await Settle();
            string measured = JsonSerializer.Serialize(_aiReaches); Check(_aiReaches.Count == 3 && !measured.Contains("\"reached\":false"), "the plan is told what the hands reached " + measured);
            SetTime(3); mouth = Person("person").GlobalTransform * Person("person").GetPoseJointPosition("Head"); Check(Item("mug").Node.GlobalPosition.DistanceTo(mouth) < .17f, "the mug is at the mouth"); SetTime(5); var stands = PlacementWorldBounds(Item("mug")); var board = PlacementWorldBounds(Item("desk"));
            Check(Math.Abs(stands.Position.Y - board.End.Y) < .006f && board.Grow(.01f).HasPoint(stands.GetCenter() with { Y = board.End.Y }), "and then it stands on the desk " + stands); if (pictures) await Look(ahead * 1.2f - ahead.Cross(Vector3.Up) * 1.9f + Vector3.Up * 1.6f, ahead * .3f + Vector3.Up * 1.05f, 0, 1.5, 3, 4, 5);
            GD.Print($"REACH_OK {checks} checks · {root}"); GetTree().Quit(0);
        }
        catch (Exception error) { GD.PushError("REACH_FAILED " + error); GD.Print("REACH folder " + root); GetTree().Quit(1); }

        void Clear() { if (_entries.Count > 0) Agent(_entries.Select(e => (object)new { op = "remove_item", id = e.Data.Id }).ToArray()); }
        void MoveTo(Entry entry, Vector3 bottom) { var b = PlacementWorldBounds(entry); entry.Data.Position = Array3(Vector(entry.Data.Position) + bottom - new Vector3(b.GetCenter().X, b.Position.Y, b.GetCenter().Z)); }
    }
}
