using Godot;
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    /// <summary>New people have their left on their left; people of older projects keep the sides they were made with.</summary>
    async Task RunSidesChecksAndQuit()
    {
        int checks = 0; void Check(bool value, string message) { Require(value, "Sides: " + message); checks++; GD.Print("PASS Sides: " + message); }
        async Task Settle(int frames = 4) { for (int i = 0; i < frames; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        string root = Path.GetFullPath(ProjectSettings.GlobalizePath("res://output/sides-checks/run-" + Guid.NewGuid().ToString("N")[..10])); Directory.CreateDirectory(root);
        Entry Item(string id) => _entries.First(e => e.Data.Id == id); RiggedActor Person(string id) => (RiggedActor)Item(id).Node;
        Vector3 Turned(Vector3 v) => new(-v.X, v.Y, v.Z);
        // The farthest any joint of the new figure is from the mirror image of the old one, both standing at the origin.
        float Apart(params double[] times) => times.Max(t => { SetTime(t); return Person("old").PoseBoneNames.Max(b => (Person("new").GetPoseJointPosition(b)).DistanceTo(Turned(Person("old").GetPoseJointPosition(b)))); });
        void Clear() { if (_entries.Count > 0) Agent(_entries.Select(e => (object)new { op = "remove_item", id = e.Data.Id }).ToArray()); }
        void Both()
        {
            NewSceneCore(); Clear(); _durationField.Value = 8;
            AddObject("actor", Vector3.Zero, "Old", true, false).Data.Id = "old"; AddObject("actor", Vector3.Zero, "New").Data.Id = "new"; SetTime(0);
        }
        try
        {
            await Settle(); Both();
            var left = Person("new").GetPoseJointPosition("LeftHand"); var right = Person("new").GetPoseJointPosition("RightHand");
            Check(Person("new").VisibleFaceDirectionWorld().Z < -.5f && left.X < -.1f && right.X > .1f && Item("new").Data.TrueSides, $"a new figure faces -Z with the left hand at -X {left} and the right at +X {right}");
            Check(Person("old").GetPoseJointPosition("LeftHand").X > .1f && !Item("old").Data.TrueSides && Apart(0) < 1e-5f, "a figure of an older project stays as it was, and the new one is its mirror image");

            // ---- Motions ----
            var human = MotionCatalog.All.Where(m => m.ActorFamily == "human").ToArray(); float most = 0, travel = 0; string worst = ""; int moved = 0;
            foreach (var motion in human.Where((m, i) => i % 9 == 0 || m.Name.Contains("wave", StringComparison.OrdinalIgnoreCase)))
            {
                foreach (string id in new[] { "old", "new" })
                {
                    Item(id).Data.MotionClips.Clear(); Item(id).Data.MotionClips.Add(new() { MotionPath = MotionCatalog.MaterializeSource(motion), Name = motion.Name, Duration = Math.Min(8, motion.Duration), SourceOffset = motion.SourceOffset, SourceScale = motion.SourceScale }); RebuildTrack(Item(id));
                }
                float apart = Apart(0, .4, 1.3, 2.7); moved++; if (apart > most) { most = apart; worst = motion.Name; } travel = Math.Max(travel, Math.Abs(Person("new").GetPoseRootOffset().X));
            }
            Check(most < .002f && travel > .2f, $"{moved} motions of the library are mirror images of what they were, {most * 1000:0.000} mm apart at most ({worst}), sideways travel {travel:0.00} m included");
            // The recording itself says where its left is.
            var walk = human.First(m => m.Id.Contains("walk")); var file = BvhMotion.FromFile(MotionCatalog.MaterializeSource(walk)); GD.Print("SIDES source " + walk.Name + " · " + file.Joints.Count + " joints");
            foreach (string id in new[] { "old", "new" }) { Item(id).Data.MotionClips.Clear(); RebuildTrack(Item(id)); }
            string synthetic = ProjectSettings.GlobalizePath("res://samples/synthetic-walk-gesture.bvh");
            foreach (string id in new[] { "old", "new" }) { Item(id).Data.MotionClips.Add(new() { MotionPath = synthetic, Name = "Synthetic", Duration = 4 }); RebuildTrack(Item(id)); }
            Check(Apart(0, .5, 1.5) < .002f, "a file whose own sides are swapped gives a figure with the right ones too");

            // ---- Poses ----
            Both(); int posed = 0; most = 0;
            foreach (var pose in PoseCatalog.All.Where(p => p.Pose.RigModelId == null)) { ApplyPoseToEntry(Item("old"), pose); ApplyPoseToEntry(Item("new"), pose); most = Math.Max(most, Apart(0)); posed++; }
            Check(most < 1e-4f, $"{posed} poses of the library keep their left and right hand");
            Check(Item("new").Data.StaticPose!.TrueSides && !Item("old").Data.StaticPose!.TrueSides, "a stored pose says which sides it has");
            Select(Item("new")); var own = SaveCapturedPose("Sides check"); try { ApplyPoseToEntry(Item("old"), own); Check(Apart(0) < 1e-4f, "a pose saved from a new figure goes to an old one"); ApplyPoseToEntry(Item("new"), FindLibraryPose(own.Id)!); Check(Apart(0) < 1e-4f, "and back to a new one"); } finally { await Settle(8); DeleteSavedPose(own); }

            Both(); Select(Item("old")); StartPoseEditing(); SetTime(1); BeginPoseGesture(); UpdatePoseEffectorWorld("RightHand", new Vector3(-.35f, 1.5f, -.3f)); EndPoseGesture(); CopyPoseAtCurrentFrame();
            Select(Item("new")); StartPoseEditing(); PastePoseAtCurrentFrame(); Check(Apart(1) < 1e-3f && Person("new").GetPoseJointPosition("RightHand").DistanceTo(new(.35f, 1.5f, -.3f)) < .01f, "Copy pose and Paste pose go from an old figure to a new one, " + Person("new").GetPoseJointPosition("RightHand"));
            StopPoseEditing();

            // ---- Saved animations ----
            Both(); Select(Item("old")); Agent(new { op = "reach", id = "old", hand = "RightHand", time = 1, position = new[] { -.3, 1.4, -.4 }, back = 2 }); Select(Item("old"));
            var saved = SaveSelectedAnimation("Sides check");
            try { Select(Item("new")); SetTime(saved.SourceStart); Require(ApplySavedAnimation(saved.Id), "the saved animation is applied"); Select(Item("old")); SetTime(saved.SourceStart); Require(ApplySavedAnimation(saved.Id), "to the old one as well"); Check(Apart(0, .7, 1, 1.5, 3) < .002f, "a saved animation of an old figure moves the same hand of a new one"); }
            finally { SavedAnimationLibrary.Delete(saved.Id, SavedAnimationDirectory); }

            // ---- Files, copies, Undo ----
            Both(); ApplyPoseToEntry(Item("new"), PoseCatalog.All.First(p => p.Pose.RigModelId == null)); string path = Path.Combine(root, "sides.goprevis"); SaveTo(path); string text = File.ReadAllText(path);
            LoadProjectFromPath(path); await Settle(); Check(Person("new").TrueSides && !Person("old").TrueSides && System.Text.RegularExpressions.Regex.Matches(text, "TrueSides").Count == 2, "saved and opened; the file mentions only the new figure and its pose");
            foreach (string id in new[] { "old", "new" }) { Select(Item(id)); DuplicateSelected(); Check(((RiggedActor)_selected!.Node).TrueSides == (id == "new") && _selected.Data.TrueSides == (id == "new"), "a copy of the " + id + " figure keeps its sides"); }
            Undo(); Undo(); Check(Person("new").TrueSides && !Person("old").TrueSides, "Undo keeps them");
            await ApplyAiPlan(JsonSerializer.Deserialize<AiScenePlan>("{\"summary\":\"check\",\"objects\":[{\"id\":\"made\",\"assetId\":\"human-average\",\"position\":[3,0,0]}]}", AiDirectorClient.Json)!, false); Check(Person("made").TrueSides && Person("made").GetPoseJointPosition("RightHand").X > .1f, "AI Director makes figures with the right sides");
            Agent(new { op = "add_object", id = "agents", assetId = "human-average", position = new[] { -3, 0, 0 } }); Check(Person("agents").TrueSides, "agents as well");
            Check(AiSceneContext(false).Split("swappedSides\":true").Length == 2, "agents and AI Director are told which figure has the sides swapped");

            // ---- What looks at the sides ----
            Both(); Item("old").Data.Position = new[] { 5f, 0, 0 }; SetTime(0);
            foreach (string id in new[] { "old", "new" })
            {
                Select(Item(id)); ApplyCameraFraming("over-shoulder-left"); float at = Item(id).Node.GlobalPosition.X, l = _shot.GlobalPosition.X - at; Select(Item(id)); ApplyCameraFraming("over-shoulder-right"); float r = _shot.GlobalPosition.X - at;
                Check(l < -.15f && r > .15f, $"Over shoulder left and right of the {id} figure are at its left and right ({l:0.00}, {r:0.00} m)");
            }
            Item("new").Data.Rotation = new[] { 0f, 180, 0 }; Item("old").Data.Visible = false; Item("old").Data.Position = new[] { 50f, 0, 0 }; _shot.ClearKeys(); _shot.SetPose(new Vector3(0, 1.2f, 4), new Vector3(0, 1, 0)); SyncCameraFromRig(_cameras.First(c => c.Rig == _shot)); SetTime(0);
            if (DisplayServer.GetName() != "headless")
            {
                await ExportShotAsync(new() { OutputDirectory = Path.Combine(root, "shot"), Width = 640, Height = 360, Fps = 1, EndSeconds = 1, IncludeColor = true, IncludeDepth = false, IncludePose = true, ExportMp4 = false, ExportPngSequence = true });
                var people = Directory.GetFiles(Path.Combine(root, "shot"), "*.json", SearchOption.AllDirectories).Select(f => JsonNode.Parse(File.ReadAllText(f))).First(j => j is JsonObject o && o.ContainsKey("people"))!["people"]!.AsArray();
                double Pixel(string name) => people.SelectMany(p => (p!["Joints"] ?? p["joints"])!.AsArray()).Where(j => (string?)(j!["Name"] ?? j["name"]) == name).Select(j => (j!["Pixel"] ?? j["pixel"])![0]!.GetValue<double>()).First();
                Check(new[] { "shoulder", "wrist", "hip", "ankle", "eye", "ear" }.All(part => Pixel("right_" + part) < Pixel("left_" + part) - 1), "in the pose export a person who faces the camera has the right side on the left of the picture");
            }

            // ---- The elbow ----
            Both(); float hidden = 0, deep = 0, off = 0; string where = "", worstDeep = "";
            foreach (string id in new[] { "old", "new" }) foreach (string hand in new[] { "LeftHand", "RightHand" })
            {
                var actor = Person(id); var shown = actor.CaptureEvaluatedPose(); string side = hand[..^4]; float outward = Math.Sign(actor.GetPoseJointPosition(side + "UpperArm").X);
                for (float x = -.12f; x <= .2f; x += .04f) for (float y = 1.1f; y <= 1.45f; y += .05f) for (float z = -.24f; z >= -.4f; z -= .04f)
                {
                    var target = new Vector3(x * outward, y, z); var reach = actor.SolveReach(shown, hand, target, actor.FingerTip(hand), null, true); actor.SetStaticPose(reach.Pose); var elbow = actor.GetPoseJointPosition(side + "LowerArm"); actor.SetStaticPose(null);
                    off = Math.Max(off, reach.Missing); if (Math.Abs(elbow.X) < .2f && elbow.Z > hidden) { hidden = elbow.Z; where = $"{id} {hand} {target} elbow {elbow}"; }
                    if (actor.InTorso(reach, hand) is var d && d > deep) { deep = d; worstDeep = $"{id} {hand} {target}"; }
                }
            }
            GD.Print($"SIDES elbow behind the torso {hidden:0.000} m ({where}) · arm in the torso {deep:0.000} m ({worstDeep}) · off {off:0.0000}");
            Check(hidden < .01f && deep < .03f && off < .001f, "with the fingers anywhere in front of the chest the elbow is not behind the torso and the arm not in it");
            foreach (string id in new[] { "old", "new" })
            {
                // The mug of the paid run: held at the chest near the middle, on either side of it.
                float most2 = 0; string at = ""; Vector3 elbowThere = default;
                foreach (float x in new[] { -.1f, -.05f, 0, .05f, .1f })
                {
                    Both(); float own2 = Math.Sign(Person(id).GetPoseJointPosition("RightUpperArm").X); AddObject("cylinder", new Vector3(own2 * .2f, 1, -.42f)).Data.Id = "mug"; Item("mug").Data.Scale = new[] { .12f, .14f, .12f }; SetTime(0);
                    Agent(new { op = "reach", id, hand = "RightHand", time = 1, targetId = "mug" }, new { op = "attach_object", id = "mug", time = 1, targetId = id, bone = "RightHand" }, new { op = "reach", id, hand = "RightHand", time = 2, targetId = id, bone = "Chest", position = new[] { x, .03, -.24 } });
                    SetTime(2); var actor = Person(id); var pose = actor.CaptureEvaluatedPose(); float d = actor.InTorso(new(pose, default, default, 0, 0, default, default, 0), "RightHand"); var elbow = actor.GetPoseJointPosition("RightLowerArm"); GD.Print($"SIDES {id} mug at {x * own2:0.00} outwards · in torso {d:0.000} · elbow {elbow}");
                    if (elbow.Z > .02f && Math.Abs(elbow.X) < .2f) d += 1; if (d >= most2) { most2 = d; at = x + ""; elbowThere = elbow; }
                    if (id == "new" && DisplayServer.GetName() != "headless" && x is -.05f or .05f)
                    {
                        Item("old").Data.Visible = false; SetTime(2); // Both stand at the same place.
                        var picture = await AgentInspectView(new() { ["mode"] = "perspective", ["time"] = 2.0, ["width"] = 640, ["position"] = new JsonArray(.9, 1.5, -1.9), ["target"] = new JsonArray(0.0, 1.15, 0.0) }, default);
                        File.WriteAllBytes(Path.Combine(root, "mug" + x.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".png"), Convert.FromBase64String(picture.DataUrl.Split(',')[1]));
                    }
                }
                Check(most2 < .04f, $"the {id} figure holds a mug at the chest without the arm in the body, {most2:0.000} m at most (x {at}, elbow {elbowThere})");
            }

            // ---- Covers ----
            var clock = System.Diagnostics.Stopwatch.StartNew(); var covers = PoseCatalog.All.Where(p => p.Pose.RigModelId == null).Select(p => (p, GD.Load<Texture2D>("res://assets/content/thumbnails/" + p.Id + ".png"))).Where(c => c.Item2 != null).ToArray(); double load = clock.Elapsed.TotalMilliseconds; clock.Restart();
            var turnedOver = covers.Select(c => CoverWithTrueSides(c.p, null, c.Item2)).ToArray(); GD.Print($"SIDES {covers.Length} covers loaded {load:0} ms, turned over {clock.Elapsed.TotalMilliseconds:0} ms");
            if (DisplayServer.GetName() != "headless") { var a = covers[0].Item2.GetImage(); if (a.IsCompressed()) a.Decompress(); var b = turnedOver[0].GetImage(); Check(a.GetPixel(20, 70).IsEqualApprox(b.GetPixel(a.GetWidth() - 21, 70)) && a.GetPixel(a.GetWidth() / 2 + 20, 60).IsEqualApprox(b.GetPixel(a.GetWidth() / 2 - 21, 60)), "covers of poses show the side the figure will have"); }
            GD.Print($"SIDES_OK {checks} checks · {root}"); GetTree().Quit(0);
        }
        catch (Exception error) { GD.PrintErr("SIDES_FAILED " + error); GetTree().Quit(1); }

        JsonNode Agent(params object[] operations) => JsonNode.Parse(McpEdit(new() { ["expectedRevision"] = McpDocumentRevision(), ["operations"] = JsonSerializer.SerializeToNode(operations) }, default)["content"]![0]!["text"]!.GetValue<string>())!;
    }
}
