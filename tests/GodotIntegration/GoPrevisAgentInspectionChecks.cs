using Godot;
using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    async Task RunAgentInspectionChecksAndQuit()
    {
        string folder = Path.Combine(ProjectSettings.GlobalizePath("res://output/agent-inspection-checks"), "run-" + Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(folder);
        int count = 0;
        void Check(bool passed, string description) { Require(passed, "Agent inspection: " + description); count++; }
        try
        {
            ClearObjects(); ClearCameras();
            var shot = CreateCamera("Entrance shot", new CameraTrackData { Position = new[] { 5f, 1f, 0f }, Rotation = new float[3] }, true);
            var imported = BuildInspectionFixture(folder);
            Select(imported); SetTime(.25);
            string revision = McpDocumentRevision();
            int history = _documentStore.UndoCount;
            string entryId = imported.Data.Id;
            JsonObject Read(string query, int offset = 0, int limit = 20) =>
                AgentInspectObject(new JsonObject { ["id"] = entryId, ["query"] = query, ["offset"] = offset, ["limit"] = limit });
            var first = Read("", limit: 1);
            Check(first["total"]!.GetValue<int>() == 3 && first["nextOffset"]!.GetValue<int>() == 1 &&
                  Read("", offset: 2, limit: 1)["nextOffset"] == null, "all imported surfaces can be paged without editor overlays");
            var panel = Read("blue_enamel")["parts"]!.AsArray().Single()!;
            string partPath = panel["path"]!.GetValue<string>();
            Check(partPath.Contains("EntranceAssembly", StringComparison.Ordinal) && partPath.Contains("DoorLeaf", StringComparison.Ordinal) &&
                AgentMeshPart(imported, partPath).IsInsideTree(), "material search returns a usable relative part path inside the imported GLB hierarchy");
            Check(Math.Abs(panel["world"]!["position"]![0]!.GetValue<float>() - 5f) < .01f &&
                  Math.Abs(panel["geometry"]!["worldBounds"]!["max"]![2]!.GetValue<float>() - 3.1f) < .01f &&
                  panel["geometry"]!["sampleWorldVertices"]!.AsArray().Count > 0, "mesh origin, world surface bounds and samples include both nested and object transforms");
            Check(panel["material"]!["albedoTexture"]!["width"]!.GetValue<int>() == 4 &&
                  !Read("").ToJsonString().Contains(folder, StringComparison.OrdinalIgnoreCase), "inspection describes the GLB texture without disclosing the source path");

            async Task<Color> Capture(JsonObject args, string name)
            {
                args["width"] = 240;
                var result = await AgentInspectView(args, CancellationToken.None);
                byte[] png = Convert.FromBase64String(result.DataUrl.Split(',', 2)[1]);
                File.WriteAllBytes(Path.Combine(folder, name + ".png"), png);
                using var image = new Image();
                Check(image.LoadPngFromBuffer(png) == Godot.Error.Ok && image.GetWidth() == 240, name + " returns an actual PNG at the requested width");
                return image.GetPixel(image.GetWidth() / 2, image.GetHeight() / 2);
            }
            var roof = await Capture(new JsonObject { ["mode"] = "top", ["focusId"] = entryId }, "roof");
            var interior = await Capture(new JsonObject { ["mode"] = "top", ["focusId"] = entryId, ["cutHeight"] = 2.0 }, "cutaway");
            Check(roof.G > roof.R + .25f && interior.R > interior.G + .25f, "a top cutaway excludes the green roof and reveals the red floor at the same world coordinates");
            var reverse = await Capture(new JsonObject { ["mode"] = "reverse_camera", ["cameraId"] = shot.Id, ["time"] = .5 }, "behind-camera");
            Check(reverse.B > reverse.R + .25f, "the reverse view at the existing shot camera sees the blue door behind it");
            var detail = await Capture(new JsonObject { ["mode"] = "front", ["focusId"] = entryId, ["focusPart"] = partPath }, "front-detail");
            Check(detail.B > detail.R + .25f, "a part path can frame a detail of an imported object");
            await Capture(new JsonObject { ["mode"] = "side", ["focusId"] = entryId }, "side");
            var perspective = await Capture(new JsonObject { ["mode"] = "perspective",
                ["position"] = new JsonArray(5.0, 1.0, 0.0), ["target"] = new JsonArray(5.0, 1.0, 3.0) }, "custom-camera");
            Check(perspective.B > perspective.R + .25f, "a custom world-space inspection camera can aim at the same door");

            bool invalid = false;
            try { await AgentInspectView(new JsonObject { ["mode"] = "front", ["focusId"] = entryId, ["focusPart"] = "../", ["time"] = .7 }, CancellationToken.None); }
            catch (ArgumentException) { invalid = true; }
            Check(invalid, "a foreign node path cannot be inspected");
            bool pendingEditPreserved = false;
            _propertyEditBefore = new();
            try { await AgentInspectView(new JsonObject { ["mode"] = "top", ["time"] = .6 }, CancellationToken.None); }
            catch (InvalidOperationException) { pendingEditPreserved = _propertyEditBefore != null && _time == .25; }
            finally { _propertyEditBefore = null; }
            Check(pendingEditPreserved, "a timed inspection cannot commit an in-progress property edit");
            bool cancelled = false;
            using (var cancellation = new CancellationTokenSource())
            {
                var pending = AgentInspectView(new JsonObject { ["mode"] = "side", ["time"] = .8 }, cancellation.Token);
                cancellation.Cancel();
                try { await pending; } catch (OperationCanceledException) { cancelled = true; }
            }
            Check(cancelled && _time == .25 && _selected == imported && _cameras.Count == 1 && ActiveCameraId == shot.Id &&
                _documentStore.UndoCount == history && McpDocumentRevision() == revision, "success, failure and in-flight cancellation preserve time, cameras, project revision, selection and history");
            GD.Print($"AGENT_INSPECTION_OK checks={count} output={folder}"); GetTree().Quit(0);
        }
        catch (Exception ex) { GD.PushError("AGENT_INSPECTION_FAILED " + ex); GetTree().Quit(1); }
    }

    Entry BuildInspectionFixture(string folder)
    {
        string file = Path.Combine(folder, "hierarchical-room.glb");
        var root = new Node3D { Name = "RoomModel" };
        var group = new Node3D { Name = "EntranceAssembly", Position = new Vector3(0, 0, 1) };
        root.AddChild(group); group.Owner = root;
        using var pixels = Image.CreateEmpty(4, 4, false, Image.Format.Rgba8);
        pixels.Fill(Colors.White);
        var texture = ImageTexture.CreateFromImage(pixels);
        void Panel(string name, string materialName, Vector3 size, Vector3 center, Color tint)
        {
            var material = new StandardMaterial3D { ResourceName = materialName, AlbedoColor = tint,
                AlbedoTexture = texture, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
            var panel = new MeshInstance3D { Name = name, Mesh = new BoxMesh { Size = size, Material = material }, Position = center };
            group.AddChild(panel); panel.Owner = root;
        }
        try
        {
            Panel("Floor", "red_tile", new Vector3(8, .1f, 8), new Vector3(0, .1f, 0), Colors.Red);
            Panel("Roof", "green_roof", new Vector3(8, .1f, 8), new Vector3(0, 3, 0), Colors.Lime);
            Panel("DoorLeaf", "blue_enamel", new Vector3(2, 2.4f, .2f), new Vector3(0, 1.3f, 2), Colors.Blue);
            WriteGlb(root, file);
        }
        finally { root.Free(); }
        return RestoreObject(new ObjectData { Kind = "imported", ModelPath = file, Name = "Recorded room",
            Position = new[] { 5f, 0f, 0f }, ModelAnimation = "" }, "");
    }
}
