using Godot;
using System;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    /// <summary>One paid request with the model and connection of the user. Records what the model did; the scene stays for a look.</summary>
    async Task RunAiGroupingLiveAndQuit()
    {
        string folder = ProjectSettings.GlobalizePath("res://output/ai-grouping-live/run-" + Guid.NewGuid().ToString("N")[..10]); System.IO.Directory.CreateDirectory(folder); int code = 1;
        try
        {
            var own = AiConnectionSettings.Load(ProjectSettings.GlobalizePath("user://settings/ai-connections.json")); OpenAiDirector();
            AiSettings.ProfileId = own.ProfileId; AiSettings.CustomModel = own.CustomModel; AiSettings.UseVividia = own.UseVividia; AiSettings.MaxEstimatedUsd = 2; AiSettings.MaxRequests = 25; RefreshAiConnection(); _aiModeChoice.Select(1);
            Require(AiCredentials.Read(AiSettings.Provider, AiSettings.UseVividia) != null, "no key for " + AiSettings.Provider); GD.Print("LIVE model " + AiSettings.Provider + " " + AiSettings.Model);
            _aiPrompt.Text = "Vytvoř 6sekundový záběr. Na zemi stojí malý altán: střecha je skupina, ve které je kupole o poloměru 2 m a výšce 1,2 m a na jejím vrcholu špice, která na vrcholu zůstane, i když se výška kupole později změní. Střecha leží na čtyřech sloupech vysokých 2,5 m, které jsou ve stejné skupině. Vedle altánu stojí stůl a na něm hrnek. U stolu stojí postava, v čase 2 s vezme hrnek do pravé ruky, zvedne ho k hrudi a drží ho do konce záběru. Statická kamera zabírá altán i postavu.";
            await BuildAiShot(); System.IO.File.WriteAllText(System.IO.Path.Combine(folder, "session.json"), JsonSerializer.Serialize(_aiSession, _json));
            GD.Print("LIVE usage " + AiUsageText(_aiSession!).Replace("\n", " ") + " actions " + string.Join(",", _aiSession!.Actions)); GD.Print("LIVE result " + _aiResult.Text.Replace("\n", " | "));
            if (_aiLastResult is { } result)
            {
                System.IO.File.WriteAllText(System.IO.Path.Combine(folder, "plan.json"), JsonSerializer.Serialize(result.Plan, AiDirectorClient.Json)); SaveTo(System.IO.Path.Combine(folder, "altan")); _aiDialog!.Hide();
                foreach (var entry in _entries) GD.Print($"LIVE object {entry.Data.Id} · {AiAssetId(entry.Data)} · parent {entry.Data.Parent?.TargetId} · at {entry.Node.GlobalPosition} · shape {(entry.Data.Shape == null ? "" : string.Join(" ", entry.Data.Shape.Values.Select(v => v.Key + "=" + v.Value)))} · follows {string.Join(" ", entry.Data.Follows.Select(f => f.Axis + ":" + f.SourceId + "." + f.Point + "+" + f.Offset))} · held {string.Join(" ", entry.Data.Attachments.Select(k => k.Time + ":" + k.TargetId + "." + k.BoneName))}");
                foreach (double time in new[] { 0, 1.9, 2.5, 4, 5.9 }) { SetTime(time); for (int i = 0; i < 4; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(folder, "at-" + time.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".png")); }
                await ExportShotAsync(new() { OutputDirectory = System.IO.Path.Combine(folder, "shot"), Width = 960, Height = 540, Fps = 4, EndSeconds = _duration, IncludeColor = true, IncludeDepth = false, IncludePose = false, ExportMp4 = false, ExportPngSequence = true }); code = 0;
            }
        }
        catch (Exception error) { GD.PrintErr("LIVE failed " + error); }
        GD.Print("LIVE folder " + folder); GetTree().Quit(code);
    }

    /// <summary>AI Director with groups, shapes, follows, hand-overs, states and shots. Plans come as JSON, as a model sends them; no provider is asked.</summary>
    async Task RunAiGroupingChecksAndQuit()
    {
        int checks = 0;
        void Check(bool value, string message) { Require(value, "AI grouping: " + message); checks++; GD.Print("PASS AI grouping: " + message); }
        bool Near(Vector3 a, double x, double y, double z) => a.DistanceTo(new Vector3((float)x, (float)y, (float)z)) < .002f;
        Entry Of(string id) => _entries.First(e => e.Data.Id == id); Vector3 At(string id) => Of(id).Node.GlobalPosition;
        void Edit(params object[] operations) => McpEdit(new() { ["expectedRevision"] = McpDocumentRevision(), ["operations"] = JsonSerializer.SerializeToNode(operations) }, default);
        AiScenePlan Plan(object objects) => new JsonObject { ["summary"] = "check", ["objects"] = JsonSerializer.SerializeToNode(objects) }.Deserialize<AiScenePlan>(AiDirectorClient.Json)!;
        async Task Do(object objects) => await ApplyAiPlan(Plan(objects), false);
        async Task<string> Refused(object objects) { string before = McpContentRevision(); try { await Do(objects); } catch (ArgumentException error) { Check(McpContentRevision() == before, "a refused plan changes nothing: " + error.Message); return error.Message; } return ""; }
        try
        {
            for (int i = 0; i < 5; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

            // Everything new in one plan, in any order.
            await Do(new object[] {
                new { id = "finial", assetId = "box", scale = new[] { .2, .2, .2 }, parentId = "roof", follows = new[] { new { axis = "Y", sourceId = "dome", point = "top", offset = 0 } } },
                new { id = "roof", assetId = "group", name = "Roof", position = new[] { 1, 4, 0 }, rotation = new[] { 0, 90, 0 } },
                new { id = "dome", parentId = "roof", position = new[] { 0, .5, 0 }, shape = new { type = "dome", values = new object[] { new { name = "radius", value = 3 }, new { name = "height", value = 2 } } } },
                new { id = "vase", assetId = "box", parentId = "roof", position = new[] { 2, 0, 0 } } });
            Check(Of("roof").Data.Kind == "null" && Near(At("roof"), 1, 4, 0), "a group"); Check(Of("dome").Data.Shape!.Values["height"] == 2 && Near(At("dome"), 1, 4.5, 0), "a dome with values in the group");
            Check(Near(At("vase"), 1, 4, -2), "a new object is placed inside its group " + At("vase")); Check(Near(At("finial"), 1, 6.5, 0), "the finial stands on the top " + At("finial"));
            Undo(); Check(_entries.All(e => e.Data.Id != "roof"), "one Undo takes everything back"); Redo();

            await Do(new[] { new { id = "dome", shape = new { type = "dome", values = new[] { new { name = "height", value = 3 } } } } });
            Check(Of("dome").Data.Shape!.Values["radius"] == 3 && Near(At("finial"), 1, 7.5, 0), "one value changes, the rest stays and the finial goes along");
            await Do(new[] { new { id = "vase", position = new[] { 3, 0, 1 }, rotation = new[] { 0, 45, 0 } } }); Check(Near(At("vase"), 2, 4, -3) && Mathf.Abs(Of("vase").Node.GlobalRotationDegrees.Y - 135) < .1f, "an object moves and turns inside its group " + At("vase"));
            await Do(new[] { new { id = "desk", assetId = "table", position = new[] { 9, 0, 9 } } }); await Do(new[] { new { id = "vase", placeOnId = "desk" } });
            var top = PlacementWorldBounds(Of("desk")); Check(Mathf.Abs(PlacementWorldBounds(Of("vase")).Position.Y - top.End.Y) < .05f && Of("vase").Data.Parent!.TargetId == "roof", "an object of a group is placed on a table");
            var stood = At("vase"); await Do(new[] { new { id = "vase", parentId = "" } }); Check(At("vase").DistanceTo(stood) < .002f && Of("vase").Data.Parent == null, "out of the group it stays"); Undo(); Undo();
            await Do(new[] { new { id = "roof2", copyObjectId = "roof", position = new[] { -8, 0, 0 } } });
            Check(Near(At("roof2.dome"), -8, .5, 0) && Of("roof2.dome").Data.Shape!.Values["height"] == 3 && Of("roof2.finial").Data.Follows[0].SourceId == "roof2.dome", "a group is copied with its dome, values and follow");
            await Do(new[] { new { id = "dome3", copyObjectId = "dome", parentId = "", position = new[] { 20, 0, 0 } } }); Check(Near(At("dome3"), 20, 0, 0) && Of("dome3").Data.Shape != null, "a dome is copied out of its group"); Undo();

            // Into and out of a group that moves, at the playhead.
            Edit(new { op = "key_property", id = "roof2", path = "Transform.Position.Y", time = 0, value = 0 }, new { op = "key_property", id = "roof2", path = "Transform.Position.Y", time = 2, value = 4 });
            SetTime(1); stood = At("roof2.vase"); await Do(new[] { new { id = "roof2.vase", parentId = "" } }); SetTime(1); Check(At("roof2.vase").DistanceTo(stood) < .002f, "out of a moving group it stays where it stood at the playhead"); Undo();
            SetTime(1); stood = At("desk"); await Do(new[] { new { id = "desk", parentId = "roof2" } }); SetTime(1); Check(At("desk").DistanceTo(stood) < .002f, "into a moving group as well"); SetTime(2); Check(At("desk").DistanceTo(stood + Vector3.Up * 2) < .002f, "and then moves with it"); Undo();

            // Keys written in the editor go along with a new place, and corrections add to them.
            await Do(new[] { new { id = "roof2", position = new[] { -8, 10, 0 } } }); SetTime(2); float high = At("roof2").Y; SetTime(0); Check(Mathf.Abs(high - At("roof2").Y - 4) < .002f && Near(At("roof2"), -8, 10, 0), "motion from the editor goes along with a new place"); Undo();
            await Do(new[] { new { id = "roof2", keys = new[] { new { channel = "Position", time = 2, value = new[] { 0, 7, 0 } } } } }); SetTime(2); Check(Near(At("roof2"), -8, 7, 0), "a key of a plan counts on an object animated in the editor " + At("roof2")); Undo(); SetTime(0);

            // Follows.
            Check((await Refused(new[] { new { id = "dome", follows = new[] { new { axis = "Y", sourceId = "finial" } } } })) != "", "a circle is explained");
            Check((await Refused(new[] { new { id = "vase", follows = new[] { new { axis = "Y", sourceId = "nobody" } } } })).Contains("nobody"), "an unknown source is named");
            stood = At("finial"); await Do(new[] { new { id = "finial", follows = new[] { new { axis = "Y", sourceId = "" } } } }); Check(Of("finial").Data.Follows.Count == 0 && At("finial").DistanceTo(stood) < .002f, "disconnected it stays"); Undo();
            var review = ReviewAiPlan(Plan(new[] { new { id = "finial", position = new[] { 0, 9, 0 }, keys = new[] { new { channel = "Position", time = 0, value = new[] { 0, 1, 0 } } } } }), false);
            Check(review.Valid && review.Warnings.Any(w => w.Code == "followed_position") && review.Warnings.Any(w => w.Code == "followed_keys"), "the review says what a follow keeps");

            // Hand-overs.
            await Do(new object[] { new { id = "person", assetId = "human-average", position = new[] { 5, 0, 0 } }, new { id = "cup", assetId = "box", scale = new[] { .1, .1, .1 }, position = new[] { 5, 1, 1 }, handOvers = new object[] { new { action = "Attach", time = 1, targetId = "person", bone = "RightHand", position = new[] { 0, 0, 0 }, until = 3 } } } });
            SetTime(.5); Check(Near(At("cup"), 5, 1, 1), "before it is taken it stands"); SetTime(2); var hand = ((RiggedActor)Of("person").Node); var palm = hand.GlobalTransform * hand.GetPoseJointPosition("RightHand"); Check(At("cup").DistanceTo(palm) < .02f, "the hand holds it " + At("cup") + palm);
            SetTime(4); Check(Near(At("cup"), 5, 1, 1) || AttachmentAt(Of("cup").Data, 4)!.TargetId == "", "then it is free again"); SetTime(2);
            await Do(new[] { new { id = "cup", position = new[] { 0, .5, 0 } } }); SetTime(2); var held = AnimatedObjectManual(Of("cup"), "Position", 2); Check(Near(held, 0, .5, 0), "a held object moves in the hand " + held); SetTime(.5); Check(Near(At("cup"), 5, 1, 1), "and stays elsewhere"); Undo(); SetTime(0);
            stood = At("cup"); await Do(new[] { new { id = "cup", position = new[] { 6, 1, 1 } } }); Check(Near(At("cup"), 6, 1, 1), "free at the playhead it moves in the world"); Undo();
            await Do(new[] { new { id = "cup", handOvers = new[] { new { action = "Remove", time = 1 } } } }); SetTime(2); Check(AttachmentAt(Of("cup").Data, 2)?.TargetId is null or "", "a hand-over is removed"); Undo(); SetTime(0);
            Check((await Refused(new[] { new { id = "cup", parentId = "roof" } })).Contains("handOvers"), "a parent of a held object is explained"); Check((await Refused(new[] { new { id = "cup", handOvers = new[] { new { action = "Attach", time = 1, targetId = "person", bone = "Tail" } } } })).Contains("RightHand"), "a wrong bone is answered with the real ones");

            // A draft for the preview leaves nothing behind.
            string untouched = StableAiSceneSignature(); int steps = _undo.Count; bool shown = await InAiDraft(Plan(new object[] { new { id = "vase", parentId = "" }, new { id = "dome", follows = new object[0], shape = new { type = "dome", values = new[] { new { name = "ribs", value = 12 } } } }, new { id = "cup", handOvers = new[] { new { action = "Release", time = 2 } } } }), false, () => Task.FromResult(Of("vase").Data.Parent == null && Of("dome").Data.Shape!.Values["ribs"] == 12), default);
            Check(shown && StableAiSceneSignature() == untouched && _undo.Count == steps, "a draft shows the plan and leaves the scene and Undo as they were");

            // Keys that nothing would read.
            Check((await Refused(new[] { new { id = "dome", propertyKeys = new[] { new { path = "Shape.Height", time = 0, value = 2 } } } })).Contains("Transform.Scale"), "an unknown value is named"); Check((await Refused(new[] { new { id = "finial", propertyKeys = new[] { new { path = "Transform.Position.Y", time = 0, value = 2 } } } })).Contains("follows"), "a key on a followed value is explained");
            await Do(new[] { new { id = "dome", propertyKeys = new[] { new { path = "Visible", time = 0, value = 1, easing = "Hold" } } } }); Check(Of("dome").Data.PropertyAnimation.Channels.ContainsKey("Visible"), "a known value is keyed"); Undo();

            // What the model is told.
            Edit(new { op = "set_state", id = "ruin", name = "Ruin" }, new { op = "set_state_change", id = "vase", stateId = "ruin", values = new { Visible = 0 } }); _shots.Add(new() { Name = "010", CameraId = _cameras[0].Id, Start = 0, End = 4 });
            var scene = JsonNode.Parse(AiSceneContext(false))!; JsonNode Told(string id) => scene["objects"]!.AsArray().First(o => o!["id"]!.GetValue<string>() == id)!;
            Check(Told("roof")["assetId"]!.GetValue<string>() == "group" && Told("vase")["parentId"]!.GetValue<string>() == "roof" && Told("vase")["position"]![0]!.GetValue<float>() == 3, "groups and places in them");
            Check(Told("dome")["shape"]!["values"]!["height"]!.GetValue<double>() == 3 && Told("finial")["follows"]![0]!["sourceId"]!.GetValue<string>() == "dome" && Told("cup")["handOvers"]!.AsArray().Any(h => h!["bone"]!.GetValue<string>() == "RightHand"), "values, follows and hand-overs");
            Check(scene["states"]![0]!["name"]!.GetValue<string>() == "Ruin" && scene["stateChanges"]!.AsArray().Count == 1 && scene["shots"]![0]!["name"]!.GetValue<string>() == "010" && scene["shapes"]![0]!["values"]!.AsArray().Count == 8, "states, shots and the values a dome has");
            var schema = AiToolSchema.For(typeof(AiScenePlan))["properties"]!["objects"]!["items"]!["properties"]!; Check(new[] { "parentId", "copyObjectId", "shape", "follows", "handOvers" }.All(name => schema[name] != null), "the tool offers the fields"); AiProgramGuide.Json();
            Check(!AiSceneContext(true).Contains("Ruin"), "a new scene tells nothing of the old one");
            await ApplyAiPlan(Plan(new[] { new { id = "only", assetId = "box" } }), true); Check(_entries.Count == 1 && _states.Count == 0 && _stateChanges.Count == 0 && _shots.Count == 0, "a new scene has no states and shots of the old one"); Undo(); Check(_states.Count == 1 && _shots.Count == 1, "Undo returns them");
            GD.Print($"AI-GROUPING-TEST PASSED ({checks} checks)"); GetTree().Quit(0);
        }
        catch (Exception error) { GD.PrintErr("AI-GROUPING-TEST FAILED: " + error); GetTree().Quit(1); }
    }
}
