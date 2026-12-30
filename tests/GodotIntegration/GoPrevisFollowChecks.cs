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
    /// <summary>A finial that follows the top of a dome: connecting, dragging, Undo, saving, agents, losing the point.</summary>
    async Task RunFollowChecksAndQuit()
    {
        int checks = 0; string folder = ProjectSettings.GlobalizePath("res://output/follow-checks/" + Guid.NewGuid().ToString("N")[..10]);
        void Check(bool condition, string label) { Require(condition, "Follow: " + label); checks++; GD.Print("PASS " + label); }
        async Task Frames(int count = 3) { for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        JsonNode Call(string tool, object arguments)
        {
            var args = JsonSerializer.SerializeToNode(arguments, AiDirectorClient.Json)!.AsObject();
            return JsonNode.Parse((tool == "get_scene" ? McpScene(args) : tool == "sample_scene" ? McpSampleScene(args) : McpEdit(args, default))["content"]![0]!["text"]!.GetValue<string>())!;
        }
        JsonNode Edit(params object[] operations) => Call("apply_edits", new { expectedRevision = McpDocumentRevision(), operations });
        JsonNode Read(string id) => Call("get_scene", new { query = id, includeBase = true })["objects"]!.AsArray().Single(o => o!["id"]!.GetValue<string>() == id)!;
        string Refused(params object[] operations) { string revision = McpDocumentRevision(); try { Edit(operations); } catch (ArgumentException error) { Require(McpDocumentRevision() == revision, "a refused operation changes nothing"); return error.Message; } return ""; }
        Entry Of(string id) => _entries.Single(e => e.Data.Id == id);
        (float Low, float High) Y(string id) { var b = PlacementWorldBounds(Of(id)); return (b.Position.Y, b.End.Y); }
        bool Near(float a, double b) => Math.Abs(a - b) < .001;
        bool Stand(double height, double lift = 0) => Near(Y("dome").Low, 4.88 + lift) && Near(Y("dome").High, 4.88 + height + lift) && Near(Y("finial").Low, 4.84 + height + lift) && Near(Y("finial").High, 5.444 + height + lift);
        string Places() => $"dome {Y("dome")} finial {Y("finial")}";
        void Pick(string id) { Select(Of(id)); UpdateFollowInspector(); }
        void Choose(string axis = "Y") { _followExpanded = true; UpdateFollowInspector(); _followAxis!.Select("XYZ".IndexOf(axis, StringComparison.Ordinal)); }
        try
        {
            Directory.CreateDirectory(folder); NewSceneCore(); await Frames();
            var spike = new { vertices = new[] { new[] { -.24, 0, -.24 }, new[] { .24, 0, -.24 }, new[] { .24, 0, .24 }, new[] { -.24, 0, .24 }, new[] { 0, .604, 0 } }, triangles = new[] { 0, 1, 2, 0, 2, 3, 0, 4, 1, 1, 4, 2, 2, 4, 3, 3, 4, 0 } };
            Edit(new { op = "create_group", id = "roof", position = new[] { 0, 4.39, 0 } }, new { op = "create_shape", id = "dome", name = "Dome", type = "dome", shape = new { radius = 2.24, height = 1.5, ribs = 24 }, position = new[] { 0, .49, 0 }, parent = "roof" },
                new { op = "create_mesh", id = "finial", name = "Finial", geometry = spike, position = new[] { .1, 1.95, .2 }, rotation = new[] { 0, 30, 0 }, parent = "roof" });
            Check(Stand(1.5), "the pavilion stands as in the assignment: " + Places());

            // Connecting in Properties.
            var pose = Of("finial").Node.GlobalTransform; Pick("finial"); Choose(); int history = _documentStore.UndoCount;
            Check(_followBox!.Visible && _followSource!.GetItemText(_followSource.Selected) == "Dome" && _followPoint!.GetItemText(0) == "Top" && !_followConnect!.Disabled, "Properties offer the top of the dome");
            _followConnect!.EmitSignal(BaseButton.SignalName.Pressed); await Frames();
            var follow = Of("finial").Data.Follows.Single();
            Check(Math.Abs(follow.Offset + .04) < 1e-4 && follow.SourceId == "dome" && Of("finial").Node.GlobalTransform.IsEqualApprox(pose) && _documentStore.UndoCount == history + 1, "connecting works out the offset and moves nothing: " + follow.Offset);
            Check(_followHeader!.Text.Contains("Dome · Top", StringComparison.Ordinal) && _fields["Position1"].TooltipText.Contains("Dome · Top", StringComparison.Ordinal) && _fields["Position1"].GetLineEdit().HasThemeColorOverride("font_color") && !_fields["Position0"].GetLineEdit().HasThemeColorOverride("font_color") && Near((float)_fields["Position1"].Value, 1.95), "the driven value names its source and shows the place in the parent");

            if (DisplayServer.GetName() != "headless") { await Frames(20); GetViewport().GetTexture().GetImage().SavePng(Path.Combine(folder, "connected.png")); GD.Print("PICTURE " + folder); }

            // Dragging and typing the height.
            Pick("dome"); history = _documentStore.UndoCount; BeginNumericGesture(); _shapeFields["height"].Value = 1.7;
            Check(Stand(1.7), "the finial follows while the mouse drags: " + Places()); _shapeFields["height"].Value = 1.85; EndNumericGesture(); FinishShapeDrag();
            Check(Stand(1.85) && _documentStore.UndoCount == history + 1, "and stands after it: " + Places());
            Undo(); Check(Stand(1.5), "one Undo takes both back: " + Places()); Redo(); Check(Stand(1.85), "Redo repeats both: " + Places()); Undo();
            Pick("dome"); _shapeFields["height"].Value = 1.85; Check(Stand(1.85), "a typed height does the same: " + Places());
            var before = Of("finial").Node.GlobalTransform; _shapeFields["ribs"].Value = 25; Check(Of("finial").Node.GlobalTransform.IsEqualApprox(before) && Of("dome").Data.Shape!.Values["ribs"] == 25, "another number of ribs does not move it");
            Check(Near(Of("finial").Node.GlobalPosition.X, .1) && Near(Of("finial").Node.GlobalPosition.Z, .2) && Near(Of("finial").Node.GlobalRotationDegrees.Y, 30) && Of("finial").Data.Parent!.TargetId == "roof", "X, Z, rotation and parent stay");

            Check(_followBox!.GetGlobalRect().Position.Y > _fields["Scale2"].GetGlobalRect().Position.Y && _followBox.GetIndex() < _parentingBox!.GetIndex(), "the box is right under the transform");

            // By hand: the driven axis moves its offset, the others move as always.
            Pick("finial"); EditSelectedTransform("Position", 0, .3f); Check(Near(Of("finial").Node.GlobalPosition.X, .3) && Stand(1.85), "typing X keeps the height: " + Places());
            EditSelectedTransform("Position", 1, 2.4f); Check(Near(Of("finial").Node.GlobalPosition.Y, 6.79) && Math.Abs(Of("finial").Data.Follows[0].Offset - .06) < 1e-4, "typing Y changes the offset: " + Of("finial").Data.Follows[0].Offset); Undo(); Undo();
            Pick("finial"); PushUndo(); SetSelectedTransformFromGizmo("Position", Of("finial").Node.GlobalPosition + new Vector3(.5f, -.1f, 0)); Check(Math.Abs(Of("finial").Data.Follows[0].Offset + .14) < 1e-4 && Near(Of("finial").Node.GlobalPosition.X, .6), "so does the gizmo"); Undo();
            Pick("finial"); ((SpinBox)_followRows!.FindChild("OffsetY", true, false)).Value = -.1; Check(Near(Y("finial").Low, 6.63), "the offset can be typed"); Undo(); Check(Stand(1.85), "and undone: " + Places());
            KeySelectedTransformAxis("Position", 1); Check(KeyedPositionAxes(Snapshot(), Of("finial").Data).Count == 0, "no key goes onto the followed axis"); CaptureSelectedTransformKey("Position"); Check(!Of("finial").Data.PropertyAnimation.Channels.ContainsKey("Transform.Position.Y") && Stand(1.85), "a key for all axes leaves it out"); Undo();

            // The shared parent, also turned and scaled.
            Pick("roof"); EditSelectedTransform("Position", 1, 5.39f); Check(Stand(1.85, 1), "moving the roof moves both once: " + Places()); Undo();
            Edit(new { op = "set_item", id = "roof", rotation = new[] { 0, 0, 90 }, scale = new[] { 2, 2, 2 } }); var world = Of("roof").Node.GlobalTransform * new Vector3(.1f, .49f + 1.85f - .04f, .2f);
            Check(Of("finial").Node.GlobalPosition.DistanceTo(world) < .001f, "the point is taken in the space of the parent: " + Of("finial").Node.GlobalPosition + " " + world); Undo();

            // Saved and opened, read and changed by an agent.
            string file = Path.Combine(folder, "Pavilion.goprevis"); SaveTo(file); LoadProjectFromPath(file); Check(Stand(1.85) && Of("finial").Data.Follows.Count == 1 && !_projectDirty, "saved and opened: " + Places());
            RefreshProjectDirtyState(); Check(!_projectDirty, "opening it is no change");
            var read = Read("finial")["follows"]!.AsArray().Single()!; Check(read["sourceId"]!.GetValue<string>() == "dome" && read["point"]!.GetValue<string>() == "top" && Math.Abs(read["offset"]!.GetValue<double>() + .04) < 1e-4 && Near(read["value"]!.GetValue<float>(), 2.3) && Near(Read("finial")["base"]!["position"]![1]!.GetValue<float>(), 2.3), "an agent reads it: " + read.ToJsonString());
            Edit(new { op = "set_item", id = "dome", shape = new { height = 1.6 }, name = "Cupola" }); Check(Stand(1.6), "an agent changes the height and the name: " + Places());
            var sample = Call("sample_scene", new { revision = McpDocumentRevision(), times = new[] { 0.0 }, objectIds = new[] { "dome", "finial" }, cameraIds = Array.Empty<string>() }); Check(Near(sample["samples"]![0]!["objects"]!.AsArray().Single(o => o!["id"]!.GetValue<string>() == "finial")!["position"]![1]!.GetValue<float>(), 6.44), "sample_scene gives the same place");
            Edit(new { op = "follow_point", id = "finial", sourceId = "dome" }); Check(Of("finial").Data.Follows.Count == 1 && Stand(1.6), "following the same point again keeps the offset and adds nothing");
            Edit(new { op = "follow_point", id = "finial", sourceId = "dome", offset = .1 }); Check(Near(Y("finial").Low, 6.58), "an agent changes the offset"); Undo();
            var told = Edit(new { op = "set_item", id = "finial", position = new[] { 0, 9, 0 } }); Check(Near(Y("finial").Low, 6.44) && Near(Of("finial").Node.GlobalPosition.X, 0) && told["results"]![0]!["note"]!.GetValue<string>().Contains("Cupola · Top", StringComparison.Ordinal), "a place given by an agent moves the free axes and says so"); Undo();
            Edit(new { op = "set_property", id = "finial", path = "Transform.Position.Y", value = 2.5 }); Check(Near(Of("finial").Node.GlobalPosition.Y, 6.89), "set_property moves the offset"); Undo();
            Check(Refused(new { op = "key_property", id = "finial", path = "Transform.Position.Y", time = 1, value = 2 }).Contains("follows a point", StringComparison.Ordinal), "a key on it is refused with the reason");

            // Conflicts and circles.
            Check(Refused(new { op = "follow_point", id = "dome", sourceId = "dome" }).Contains("same object", StringComparison.Ordinal) && Refused(new { op = "follow_point", id = "roof", sourceId = "dome" }).Contains("circle", StringComparison.Ordinal) && Refused(new { op = "set_item", id = "dome", parent = "finial" }).Contains("follows it", StringComparison.Ordinal), "a circle is refused and changes nothing");
            Check(ParentChoiceMakesCycle("dome", "finial") && !ParentChoiceMakesCycle("finial", "dome") && Refused(new { op = "follow_point", id = "finial", sourceId = "roof", axis = "X" }).Contains("no named points", StringComparison.Ordinal), "nor can the dome be put into what follows it");
            Edit(new { op = "create_shape", id = "other", name = "Other", type = "dome", shape = new { height = 3 }, position = new[] { 8, 0, 0 } }, new { op = "add_object", id = "cup", assetId = "box", position = new[] { 8, 5, 0 } }, new { op = "key_property", id = "cup", path = "Transform.Position.Y", time = 1, value = 6 });
            Check(Refused(new { op = "follow_point", id = "finial", sourceId = "other" }).Contains("already follows Cupola · Top", StringComparison.Ordinal) && Refused(new { op = "follow_point", id = "cup", sourceId = "other" }).Contains("has keys", StringComparison.Ordinal), "another point and keys are named before they are replaced");
            Pick("cup"); Choose(); for (int i = 0; i < _followSource!.ItemCount; i++) if (_followSource.GetItemText(i) == "Other") _followSource.Select(i); UpdateFollowPoints(); FollowChosenPoint(); Check(Of("cup").Data.Follows.Count == 0 && _followDialog!.Visible && _followDialog.DialogText.Contains("has keys", StringComparison.Ordinal), "Properties ask first");
            float shown = Of("cup").Node.GlobalPosition.Y; _followDialog!.Hide(); _followDialog.EmitSignal(AcceptDialog.SignalName.Confirmed); Check(Of("cup").Data.Follows.Count == 1 && KeyedPositionAxes(Snapshot(), Of("cup").Data).Count == 0 && Near(Of("cup").Node.GlobalPosition.Y, shown), "then the keys give way and nothing jumps at the playhead"); Undo(); Check(KeyedPositionAxes(Snapshot(), Of("cup").Data).SequenceEqual(new[] { "Y" }), "Undo brings the keys back");
            Edit(new { op = "follow_point", id = "cup", sourceId = "other", offset = 0, overwrite = true }); float top = Of("cup").Node.GlobalPosition.Y; Check(Near(top, 3), "an object without a parent follows in the world: " + top);
            Edit(new { op = "key_property", id = "other", path = "Transform.Position.Y", time = 2, value = 4 }, new { op = "key_property", id = "other", path = "Transform.Position.Y", time = 0, value = 0 }); SetTime(1); Check(Near(Of("cup").Node.GlobalPosition.Y, 5), "it follows a moving source: " + Of("cup").Node.GlobalPosition.Y);
            string still = McpContentRevision(); SetTime(2); Check(McpContentRevision() == still && Near(Of("cup").Node.GlobalPosition.Y, 7), "playing changes nothing in the project: " + Of("cup").Node.GlobalPosition.Y + " " + (McpContentRevision() == still)); SetTime(0);
            Edit(new { op = "follow_point", id = "other", sourceId = "dome", axis = "Z" }); Edit(new { op = "set_item", id = "roof", position = new[] { 0, 4.39, 1 } }); Check(Near(Of("cup").Node.GlobalPosition.Y, 3) && Near(Of("other").Node.GlobalPosition.Z, 1), "one can follow another that follows"); Undo(); Undo();

            // Parents, copies.
            var stands = Of("finial").Node.GlobalTransform; AttachObjectParent(Of("finial"), "other"); Check(Of("finial").Node.GlobalTransform.IsEqualApprox(stands), "another parent leaves it standing"); Undo();
            DetachObjectParent(Of("finial")); Check(Of("finial").Node.GlobalTransform.IsEqualApprox(stands) && Math.Abs(Of("finial").Data.Follows[0].Offset + .04) < 1e-3, "so does none"); Undo();
            Edit(new { op = "set_item", id = "finial", parent = "" }); Check(Of("finial").Node.GlobalTransform.IsEqualApprox(stands), "and by an agent"); Undo();
            Pick("roof"); DuplicateSelected(); var copy = _entries.Single(e => e.Data.Name == "Finial" && e.Data.Id != "finial"); var copied = _entries.Single(e => e.Data.Id == copy.Data.Follows.Single().SourceId);
            Check(copied.Data.Id != "dome" && copied.Data.Parent!.TargetId == copy.Data.Parent!.TargetId, "a copied group follows its own dome"); Undo();
            var subset = Edit(new { op = "copy_object", id = "second", sourceId = "roof", position = new[] { 20, 4.39, 0 } }); Check(Of("second.finial").Data.Follows.Single().SourceId == "second.dome" && Near(Y("second.finial").Low, 6.44), "so does one copied by an agent"); Undo();

            // Without the point.
            Pick("dome"); ConvertShapeToModel(); Check(Of("dome").Data.Shape != null && _followDialog!.Visible && _followDialog.DialogText.Contains("Position Y of Finial", StringComparison.Ordinal), "converting the dome warns"); _followDialog.Hide();
            ConvertShapeToModel(true); Check(Of("dome").Data.Shape == null && Of("finial").Data.Follows.Count == 0 && Stand(1.6), "converted: the finial stays: " + Places()); Undo(); Check(Of("dome").Data.Shape != null && Of("finial").Data.Follows.Count == 1 && Stand(1.6), "Undo connects it again");
            Pick("dome"); DeleteSelected(); Check(_entries.Any(e => e.Data.Id == "dome") && _followDialog.Visible, "deleting warns as well"); _followDialog.Hide(); DeleteSelected(true);
            Check(_entries.All(e => e.Data.Id != "dome") && Of("finial").Data.Follows.Count == 0 && Near(Y("finial").Low, 6.44), "deleted: the finial stays"); Undo(); Check(Stand(1.6) && Of("finial").Data.Follows.Count == 1, "Undo brings both back");
            var preview = Call("apply_edits", new { expectedRevision = McpDocumentRevision(), dryRun = true, operations = new[] { new { op = "remove_item", id = "dome" } } }); Check(preview["results"]![0]!["disconnected"]![0]!["id"]!.GetValue<string>() == "finial" && Of("finial").Data.Follows.Count == 1, "a dry run tells an agent what would be disconnected");
            Edit(new { op = "set_item", id = "dome", shape = new { height = 1.7 } }, new { op = "remove_item", id = "dome" }); Check(Of("finial").Data.Follows.Count == 0 && Near(Y("finial").Low, 6.54), "removed in the same batch as a change, the last place counts: " + Y("finial")); Undo();
            Pick("dome"); PushUndo(); DetachChildrenOf("roof"); Check(Stand(1.6), "without the group both stand"); SetTime(0); Check(Stand(1.6), "and still follow: " + Places()); Undo();

            // Another model for the source, and an exported part of the scene.
            var swapped = Edit(new { op = "replace_model", id = "dome", scope = "this", geometry = spike }); Check(Of("finial").Data.Follows.Count == 0 && Near(Y("finial").Low, 6.44) && swapped["results"]!.AsArray().Any(r => r!["disconnected"] != null), "another model in place of the dome disconnects and says so"); Undo(); Check(Stand(1.6) && Of("finial").Data.Follows.Count == 1, "Undo connects it again");
            string part = Path.Combine(folder, "Part.goprevis"); McpExportSelectionProject(new JsonObject { ["expectedRevision"] = McpDocumentRevision(), ["path"] = part, ["objectIds"] = new JsonArray("finial"), ["preserveIds"] = false, ["recenterToLocalOrigin"] = true, ["includeChildren"] = false });
            var exported = JsonSerializer.Deserialize<ProjectData>(File.ReadAllText(part))!; var finial = exported.Objects.Single(o => o.Name == "Finial");
            Check(finial.Follows.Single() is var kept && exported.Objects.Single(o => o.Id == kept.SourceId).Shape?.Type == "dome", "an exported finial takes its dome along");
            LoadProjectFromPath(part); Check(Near(PlacementWorldBounds(_entries.Single(e => e.Data.Name == "Finial")).Position.Y - PlacementWorldBounds(_entries.Single(e => e.Data.Shape != null)).End.Y, -.04), "and stands on it there"); LoadProjectFromPath(file); Edit(new { op = "set_item", id = "dome", shape = new { height = 1.6 } });

            // What moves in time: whatever ends or starts following leaves the finial where it stands at the playhead, on a key and between keys.
            object Key(string id, string path, double time, double value) => new { op = "key_property", id, path = "Transform." + path, time, value };
            Edit(Key("dome", "Position.Y", 0, .49), Key("dome", "Position.Y", 1, .79), Key("dome", "Position.Y", 2, .49), Key("dome", "Rotation.X", 0, 0), Key("dome", "Rotation.X", 1, 20), Key("finial", "Position.X", 0, .1), Key("finial", "Position.X", 2, .5));
            void Keeps(string label, Action act, bool ends = true)
            {
                foreach (double time in new[] { 0, .5, 1, 1.37 })
                {
                    SetTime(time); var before = Of("finial").Node.GlobalPosition; act(); SetTime(time); var after = Of("finial").Node.GlobalPosition;
                    Check(before.DistanceTo(after) < .001f && Of("finial").Data.Follows.Count == (ends ? 0 : 1), $"{label} at {time} s: {before} {after}"); Undo(); SetTime(time); Check(Of("finial").Node.GlobalPosition.DistanceTo(before) < .001f, "and Undo at " + time);
                }
            }
            JsonNode Dry(params object[] operations) => Call("apply_edits", new { expectedRevision = McpDocumentRevision(), dryRun = true, operations });
            Keeps("the source is removed", () => { float own = FieldValue(Of("finial"), "Position").Y; string revision = McpDocumentRevision(); var dry = Dry(new { op = "remove_item", id = "dome" }); Require(McpDocumentRevision() == revision && Of("finial").Data.Follows.Count == 1, "a dry run changes nothing"); var real = Edit(new { op = "remove_item", id = "dome" }); foreach (var answer in new[] { dry, real }) Require(Near(answer["results"]![0]!["disconnected"]![0]!["keeps"]!.GetValue<float>(), own), "the answer says the same place"); });
            Keeps("an agent disconnects", () => Edit(new { op = "unfollow_point", id = "finial" }));
            Keeps("the source gets another model", () => Edit(new { op = "replace_model", id = "dome", scope = "this", geometry = spike }));
            Keeps("the same in the editor", () => ReplaceModel("dome", Of("finial").Data.ModelPath!, false));
            Keeps("AI Director removes the source", () => ReplaceDocument(CompileAiPlan(new AiScenePlan { Summary = "", RemoveIds = { "dome" } }, false)));
            Keeps("disconnected in Properties", () => { Pick("finial"); StopFollowing("Y"); });
            SetTime(1); Edit(new { op = "set_item", id = "dome", shape = new { height = 1.9 } }); var higher = Of("finial").Node.GlobalPosition; Undo(); SetTime(1);
            Edit(new { op = "set_item", id = "dome", shape = new { height = 1.9 } }, new { op = "remove_item", id = "dome" }); Check(Of("finial").Node.GlobalPosition.DistanceTo(higher) < .001f, "after a change in the same batch it keeps the changed place"); Undo();
            string calm = McpContentRevision(); SetTime(1); Check(Refused(new { op = "set_item", id = "dome", shape = new { height = 1.9 } }, new { op = "remove_item", id = "dome" }, new { op = "remove_item", id = "nobody" }) != "" && McpContentRevision() == calm && _entries.Any(e => e.Data.Id == "dome"), "a batch that fails after that leaves the scene as it was");
            Edit(new { op = "unfollow_point", id = "finial" }); Edit(Key("finial", "Position.Y", 0, 2.05), Key("finial", "Position.Y", 1, 3), Key("finial", "Position.Y", 2, 2.05));
            Keeps("following in place of keys", () => Edit(new { op = "follow_point", id = "finial", sourceId = "dome", overwrite = true }), false); LoadProjectFromPath(file); Edit(new { op = "set_item", id = "dome", shape = new { height = 1.6 } });

            // A group that moves in time is removed: its parts stay, and their own motion goes on from there.
            Edit(new { op = "create_group", id = "lift", position = new[] { 1, 2, 3 }, rotation = new[] { 0, 90, 0 } }, new { op = "add_object", id = "still", assetId = "box", position = new[] { 1, 0, 0 }, parent = "lift" }, new { op = "add_object", id = "walker", assetId = "box", position = new[] { 0, 0, 1 }, rotation = new[] { 0, 10, 0 }, parent = "lift" },
                new { op = "create_shape", id = "cap", type = "dome", parent = "lift" }, new { op = "create_mesh", id = "tip", geometry = spike, parent = "lift" }, new { op = "add_object", id = "held", assetId = "box", position = new[] { 5, 0, 0 } }, new { op = "follow_point", id = "tip", sourceId = "cap", offset = -.05 },
                Key("lift", "Position.Y", 0, 2), Key("lift", "Position.Y", 1, 4), Key("walker", "Position.Y", 0, 0), Key("walker", "Position.Y", 2, 1), Key("walker", "Scale.X", 0, 1), Key("walker", "Scale.X", 2, 2), new { op = "attach_object", id = "held", targetId = "lift", time = 0 });
            var parts = new[] { "still", "walker", "cap", "tip", "held" };
            foreach (var (label, act) in new (string, Func<Task>)[] { ("an agent", () => { Edit(new { op = "remove_item", id = "lift" }); return Task.CompletedTask; }), ("hand", () => { Pick("lift"); DeleteSelected(true); return Task.CompletedTask; }), ("AI Director", () => ApplyAiPlan(new AiScenePlan { Summary = "", RemoveIds = { "lift" } }, false)) })
                foreach (double time in new[] { 0, .5, 1, 1.37 })
                {
                    SetTime(time); var stood = parts.ToDictionary(id => id, id => Of(id).Node.GlobalTransform); await act(); SetTime(time);
                    foreach (string id in parts) Check(Of(id).Node.GlobalTransform.IsEqualApprox(stood[id]) || Of(id).Node.GlobalPosition.DistanceTo(stood[id].Origin) < .001f && Of(id).Node.GlobalBasis.X.DistanceTo(stood[id].Basis.X) < .001f && Of(id).Node.GlobalBasis.Z.DistanceTo(stood[id].Basis.Z) < .001f, $"group removed by {label} at {time} s, {id} stays: {stood[id].Origin} {Of(id).Node.GlobalPosition}");
                    float from = Of("walker").Node.GlobalPosition.Y; SetTime(2); float to = Of("walker").Node.GlobalPosition.Y; Check(Near(to - from, (2 - time) / 2), "its own motion goes on"); Undo(); SetTime(time); Check(parts.All(id => Of(id).Node.GlobalPosition.DistanceTo(stood[id].Origin) < .001f), "Undo brings the group back");
                }
            // The same parts leave the moving group or go into another one that is turned, scaled and moves as well.
            Edit(new { op = "create_group", id = "shelf", position = new[] { -3, 1, 0 }, rotation = new[] { 0, 30, 0 }, scale = new[] { 2, 2, 2 } }, Key("shelf", "Position.X", 0, -3), Key("shelf", "Position.X", 1, 5), Key("walker", "Rotation.Y", 0, 10), Key("walker", "Rotation.Y", 2, 90));
            foreach (var (label, act) in new (string, Action<string>)[] { ("out of the group", id => Edit(new { op = "set_item", id, parent = "" })), ("into another", id => Edit(new { op = "set_item", id, parent = "shelf" })), ("into one of the same batch", id => Edit(new { op = "create_group", id = "fresh", parent = "shelf" }, new { op = "set_item", id, name = id, parent = "fresh" })), ("out by hand", id => DetachObjectParent(Of(id))) })
                foreach (string id in new[] { "still", "walker", "cap", "tip" })
                    foreach (double time in new[] { 0, .5, 1, 1.37 })
                    {
                        SetTime(time); var stood = Of(id).Node.GlobalTransform; int followed = Of(id).Data.Follows.Count; act(id); SetTime(time); var now = Of(id).Node.GlobalTransform;
                        Check(now.Origin.DistanceTo(stood.Origin) < .001f && now.Basis.X.DistanceTo(stood.Basis.X) < .002f && now.Basis.Z.DistanceTo(stood.Basis.Z) < .002f && Of(id).Data.Follows.Count == followed, $"{id} {label} at {time} s stays: {stood} {now}"); Undo(); SetTime(time);
                    }
            SetTime(1); var twin = Of("walker").Node.GlobalPosition; Edit(new { op = "copy_object", id = "twin", sourceId = "walker", parent = "shelf" }); Check(Of("twin").Node.GlobalPosition.DistanceTo(twin) < .001f, "a copy for another group stands where its source does"); Undo();
            SetTime(1); var rest = Of("still").Node.GlobalPosition; string whole = McpDocumentRevision(); Dry(new { op = "set_item", id = "still", color = new[] { 1, 0, 0 } }, new { op = "remove_item", id = "lift" }); Check(McpDocumentRevision() == whole && Of("still").Data.Parent!.TargetId == "lift" && Of("still").Node.GlobalPosition.DistanceTo(rest) < .001f, "a dry run leaves the group");
            LoadProjectFromPath(file); Edit(new { op = "set_item", id = "dome", shape = new { height = 1.6 } });

            // Disconnecting.
            Pick("finial"); StopFollowing("Y"); Check(Of("finial").Data.Follows.Count == 0 && Stand(1.6), "disconnected it stays"); Pick("dome"); _shapeFields["height"].Value = 1.9; Check(Near(Y("finial").Low, 6.44) && Near(Y("dome").High, 6.78), "and the dome changes alone"); Undo(); Undo(); Check(Of("finial").Data.Follows.Count == 1, "Undo connects it again");
            Edit(new { op = "unfollow_point", id = "finial" }); Check(Of("finial").Data.Follows.Count == 0 && Stand(1.6), "an agent disconnects as well"); Undo();
            GD.Print($"FOLLOW-TEST PASSED ({checks} checks)"); GetTree().Quit();
        }
        catch (Exception error) { GD.PrintErr("FOLLOW-TEST FAILED: " + error); GetTree().Quit(1); }
    }
}
