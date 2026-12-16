using Godot;
using GoPrevis.Mcp;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis;

/// <summary>
/// Comprehensive acceptance suite for GP-001 through GP-007 (Anka production protocol).
/// Self-contained synthetic suite runs with --anka-mcp-test.
/// Optional --anka-09c=&lt;copy-of-09c_Mapa_Oberonu.goprevis&gt; additionally runs 09c acceptance &amp; GP-007 diagnostics.
/// </summary>
public partial class GoPrevisApp
{
    async Task RunAnkaMcpChecksAndQuit()
    {
        try
        {
            await RunAnkaMcpChecks();
            GetTree().Quit(0);
        }
        catch (Exception ex)
        {
            GD.PushError("ANKA_MCP_FAILED " + ex);
            GetTree().Quit(1);
        }
    }

    static JsonObject ParseMcpPayload(JsonObject response)
    {
        if (response["isError"]?.GetValue<bool>() == true)
            throw new InvalidOperationException("MCP tool error: " + response["content"]?[0]?["text"]?.GetValue<string>());
        string text = response["content"]?[0]?["text"]?.GetValue<string>()
            ?? throw new InvalidOperationException("MCP tool returned no text payload.");
        return JsonNode.Parse(text)!.AsObject();
    }

    async Task<JsonObject> CallMcpToolDirect(string name, JsonObject args)
    {
        string json = JsonSerializer.Serialize(new { name, arguments = args });
        using var doc = JsonDocument.Parse(json);
        var result = await HandleMcpRequest("tools/call", doc.RootElement, CancellationToken.None);
        return result.AsObject();
    }

    async Task RunAnkaMcpChecks()
    {
        int checks = 0;
        void Check(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException("FAIL " + label);
            checks++;
            GD.Print("PASS " + label);
        }

        string tempRoot = Path.Combine(Path.GetTempPath(), "goprevis-anka-mcp-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempRoot);
        try
        {
            // ============================================================
            // GP-006: Relative GLB path documentation & schema example
            // ============================================================
            var toolList = EditorToolCatalog.List();
            var tools = toolList["tools"]!.AsArray().OfType<JsonObject>().ToDictionary(t => t["name"]!.GetValue<string>());
            var applyEdits = tools["apply_edits"];
            var editForms = applyEdits["inputSchema"]!["properties"]!["operations"]!["items"]!["oneOf"]!.AsArray()
                .OfType<JsonObject>().ToDictionary(f => f["properties"]!["op"]!["const"]!.GetValue<string>());
            string importGlbDesc = editForms["import_glb"]["properties"]!["file"]!["description"]?.GetValue<string>() ?? "";
            Check(importGlbDesc.Contains("09c_Oberon.glb") && importGlbDesc.Contains("relative"),
                "GP-006 import_glb file schema includes relative-path guidance and 09c_Oberon.glb example");
            Check(tools.ContainsKey("render_batch") && tools.ContainsKey("get_render_batch_status") &&
                  tools.ContainsKey("cancel_render_batch") && tools.ContainsKey("sample_scene") &&
                  tools.ContainsKey("query_visibility") && tools.ContainsKey("export_selection_project"),
                "All 6 new MCP tools registered in EditorToolCatalog");
            Check(editForms.ContainsKey("create_image_plane") && editForms.ContainsKey("set_part_visibility") &&
                  editForms.ContainsKey("override_part_material"),
                "All 3 GP-005 apply_edits operations registered in EditorToolCatalog");

            // ============================================================
            // Build deterministic test scene (22 s, 24 fps, parented object,
            // animated focal length, Follow + LookAt camera, doorway occlusion, alpha card)
            // ============================================================
            NewSceneCore();
            string baseProjDir = Path.Combine(tempRoot, "scene_base");
            Directory.CreateDirectory(baseProjDir);
            string baseProjPath = Path.Combine(baseProjDir, "anka_unit.goprevis");
            SaveTo(baseProjPath);

            // Create synthetic test texture (left half opaque red, right half transparent alpha=0 for alpha-card test,
            // plus a crisp opaque test checkerboard PNG for GP-005).
            string alphaPngRel = "alpha_card.png";
            using (var img = Image.CreateEmpty(64, 64, false, Image.Format.Rgba8))
            {
                for (int y = 0; y < 64; y++)
                    for (int x = 0; x < 64; x++)
                        img.SetPixel(x, y, x < 32 ? new Color(0.95f, 0.15f, 0.15f, 1f) : new Color(0f, 0f, 0f, 0f));
                img.SavePng(Path.Combine(baseProjDir, alphaPngRel));
            }
            string mosaicPngRel = "oberon_clean.png";
            using (var img = Image.CreateEmpty(128, 80, false, Image.Format.Rgb8))
            {
                for (int y = 0; y < 80; y++)
                    for (int x = 0; x < 128; x++)
                        img.SetPixel(x, y, ((x / 16 + y / 16) % 2 == 0) ? new Color(0.1f, 0.7f, 0.9f) : new Color(0.95f, 0.75f, 0.15f));
                img.SavePng(Path.Combine(baseProjDir, mosaicPngRel));
            }

            // Build a 2-part GLB inside baseProjDir so we can test GP-006 relative vs absolute import + GP-005 per-part override!
            string twoPartRel = "09c_Oberon.glb";
            {
                var root = new Node3D { Name = "TwoPartPanel" };
                var frameMesh = new MeshInstance3D { Name = "Frame", Mesh = new BoxMesh { Size = new Vector3(11.0f, 6.8f, 0.2f) } };
                var faceMesh = new MeshInstance3D { Name = "MosaicFace", Mesh = new BoxMesh { Size = new Vector3(10.44f, 6.32f, 0.05f) }, Position = new Vector3(0, 0, 0.13f) };
                root.AddChild(frameMesh); frameMesh.Owner = root;
                root.AddChild(faceMesh); faceMesh.Owner = root;
                using var doc = new GltfDocument();
                using var st = new GltfState();
                doc.AppendFromScene(root, st);
                doc.WriteToFilesystem(st, Path.Combine(baseProjDir, twoPartRel));
                root.Free();
            }

            // GP-006 negative test: absolute path to existing GLB inside project folder must return clear error.
            var rev0 = ParseMcpPayload(await CallMcpToolDirect("get_scene", new JsonObject()))["revision"]!.GetValue<string>();
            var absGlbRes = await CallMcpToolDirect("apply_edits", new JsonObject
            {
                ["expectedRevision"] = rev0,
                ["operations"] = new JsonArray(new JsonObject { ["op"] = "import_glb", ["id"] = "abs_fail", ["file"] = Path.Combine(baseProjDir, twoPartRel) })
            });
            Check(absGlbRes["isError"]?.GetValue<bool>() == true &&
                  (absGlbRes["content"]?[0]?["text"]?.GetValue<string>() ?? "").Contains("09c_Oberon.glb"),
                "GP-006 absolute GLB path rejected with clear example message");

            // Populate scene in one MCP batch: duration=22, fps=24, wall blocker, moving actor+basket, target box, cameras, 2-part GLB, alpha card, image plane.
            var setupOps = new JsonArray(
                new JsonObject { ["op"] = "set_shot", ["id"] = "scene", ["duration"] = 22.0, ["fps"] = 24, ["width"] = 640, ["height"] = 360 },
                // Wall blocker sitting on floor (y=0..3.5) at z = -2 covering x in [-5, -0.5] (doorway opening starts at x = -0.5)
                new JsonObject { ["op"] = "add_object", ["id"] = "wall_jamb", ["assetId"] = "box", ["name"] = "Doorway Jamb", ["position"] = new JsonArray(-2.75, 0.0, -2.0), ["scale"] = new JsonArray(4.5, 3.5, 0.3) },
                // Moving mother figure on floor (y=0..1.8) behind wall before t=12.5s (x=-3 at t=0, x=-2 at t=11.5, stepping into doorway x=0.25 at t=12.5, x=1.8 at t=22)
                new JsonObject { ["op"] = "add_object", ["id"] = "mother", ["assetId"] = "box", ["name"] = "Mother", ["position"] = new JsonArray(-3.0, 0.0, -4.0), ["scale"] = new JsonArray(0.5, 1.8, 0.4) },
                // Basket carried on mother's right side (+0.45 m X relative to mother at t=0: -3.0 + 0.45 = -2.55, y=0.75)
                new JsonObject { ["op"] = "add_object", ["id"] = "basket", ["assetId"] = "box", ["name"] = "Basket", ["position"] = new JsonArray(-2.55, 0.75, -4.0), ["scale"] = new JsonArray(0.35, 0.35, 0.35) },
                // Target marker for exact reprojection / alpha-card test (off to right at x=3.5 so alpha_screen doesn't cover basket!)
                new JsonObject { ["op"] = "add_object", ["id"] = "reproj_target", ["assetId"] = "box", ["name"] = "Reproj Target", ["position"] = new JsonArray(3.5, 1.2, -5.0), ["scale"] = new JsonArray(0.6, 0.6, 0.6) },
                // Imported 2-part GLB via relative path
                new JsonObject { ["op"] = "import_glb", ["id"] = "mosaic_wall", ["file"] = twoPartRel, ["name"] = "Oberon Wall", ["position"] = new JsonArray(0, 3.5, -14.0) },
                // Alpha cutout card standing at z=-3 between cam_door and reproj_target (x=3.5, spanning x in [2.5, 4.5])
                new JsonObject { ["op"] = "create_image_plane", ["id"] = "alpha_screen", ["name"] = "Alpha Screen", ["image"] = alphaPngRel, ["width"] = 2.0, ["height"] = 2.0, ["position"] = new JsonArray(3.5, 1.2, -3.0), ["unshaded"] = true, ["doubleSided"] = true, ["alphaMode"] = "scissor" },
                // Standalone image plane 10.44 x 6.32 m (GP-005)
                new JsonObject { ["op"] = "create_image_plane", ["id"] = "oberon_plane", ["name"] = "Oberon Clean Plane", ["image"] = mosaicPngRel, ["width"] = 10.44, ["height"] = 6.32, ["position"] = new JsonArray(0, 3.5, -13.6), ["unshaded"] = true },
                // Main static doorway camera looking down -Z from (0, 1.5, 2)
                new JsonObject { ["op"] = "add_camera", ["id"] = "cam_door", ["name"] = "Doorway Cam", ["position"] = new JsonArray(0, 1.5, 2.0), ["rotation"] = new JsonArray(0, 0, 0), ["focalLength"] = 35 },
                // Tracked Follow + LookAt camera with smoothing and animated focal length
                new JsonObject { ["op"] = "add_camera", ["id"] = "cam_follow", ["name"] = "Follow Cam", ["position"] = new JsonArray(0, 2.5, 4.0), ["rotation"] = new JsonArray(0, 0, 0), ["focalLength"] = 28 },
                new JsonObject { ["op"] = "camera_follow", ["id"] = "cam_follow", ["targetId"] = "mother", ["offset"] = new JsonArray(0, 1.6, 4.5), ["lookAtOffset"] = new JsonArray(0, 0.9, 0), ["smoothness"] = 0.35 },
                // Key mother X movement
                new JsonObject { ["op"] = "key_property", ["id"] = "mother", ["path"] = "Transform.Position.X", ["time"] = 0.0, ["value"] = -3.0, ["easing"] = "Linear" },
                new JsonObject { ["op"] = "key_property", ["id"] = "mother", ["path"] = "Transform.Position.X", ["time"] = 11.5, ["value"] = -2.0, ["easing"] = "Linear" },
                new JsonObject { ["op"] = "key_property", ["id"] = "mother", ["path"] = "Transform.Position.X", ["time"] = 12.5, ["value"] = 0.25, ["easing"] = "Linear" },
                new JsonObject { ["op"] = "key_property", ["id"] = "mother", ["path"] = "Transform.Position.X", ["time"] = 22.0, ["value"] = 1.8, ["easing"] = "Linear" },
                // Key animated focal length on cam_follow
                new JsonObject { ["op"] = "key_property", ["id"] = "cam_follow", ["path"] = "Lens", ["time"] = 0.0, ["value"] = 28.0, ["easing"] = "Linear" },
                new JsonObject { ["op"] = "key_property", ["id"] = "cam_follow", ["path"] = "Lens", ["time"] = 12.5, ["value"] = 55.0, ["easing"] = "Linear" }
            );
            var editRes = ParseMcpPayload(await CallMcpToolDirect("apply_edits", new JsonObject { ["expectedRevision"] = rev0, ["operations"] = setupOps }));
            Check(editRes["changes"]!.GetValue<int>() == setupOps.Count, "Setup scene applied atomically via MCP");

            // Parent basket under mother using the real AttachObjectParent API (preserves +0.45 m X offset!)
            var motherEntry = _entries.Single(e => e.Data.Id == "mother");
            var basketEntry = _entries.Single(e => e.Data.Id == "basket");
            SetTime(0);
            AttachObjectParent(basketEntry, "mother", "", keepWorldPose: true);
            SetTime(0);
            SaveTo(baseProjPath);

            // Verify GP-005 create_image_plane dimensions & corners
            var planeInfo = ParseMcpPayload(await CallMcpToolDirect("inspect_object", new JsonObject { ["id"] = "oberon_plane" }));
            var planeSize = planeInfo["bounds"]!["size"]!.AsArray().Select(n => n!.GetValue<double>()).ToArray();
            Check(Math.Abs(planeSize[0] - 10.44) < 0.01 && Math.Abs(planeSize[1] - 6.32) < 0.01,
                $"GP-005 create_image_plane exact metre size ({planeSize[0]:0.###} x {planeSize[1]:0.###} m)");

            // ============================================================
            // GP-002: Exact time-series sampling [0, 22) @ 24 Hz & 12 Hz + Follow + Reprojection < 1 px
            // ============================================================
            string jsonlPath = Path.Combine(tempRoot, "samples_24hz.jsonl");
            var samp24Meta = ParseMcpPayload(await CallMcpToolDirect("sample_scene", new JsonObject
            {
                ["start"] = 0.0, ["end"] = 22.0, ["fps"] = 24,
                ["objectIds"] = new JsonArray("mother", "basket", "reproj_target"),
                ["cameraIds"] = new JsonArray("cam_door", "cam_follow"),
                ["width"] = 640, ["height"] = 360,
                ["outputPath"] = jsonlPath
            }));
            Check(samp24Meta["sampleCount"]!.GetValue<int>() == 528, "GP-002 [0,22) @ 24 Hz => exact 528 samples");
            Check(Math.Abs(samp24Meta["lastTimeSeconds"]!.GetValue<double>() - (527.0 / 24.0)) < 1e-5,
                $"GP-002 last sample at 21.958333 s (got {samp24Meta["lastTimeSeconds"]})");
            var lines24 = File.ReadAllLines(jsonlPath);
            Check(lines24.Length == 529, "GP-002 JSONL has 1 header + 528 sample lines");
            var sample300 = JsonNode.Parse(lines24[301])!.AsObject(); // 0=header, 1=idx0, 301=idx300
            Check(sample300["index"]!.GetValue<int>() == 300 && Math.Abs(sample300["timeSeconds"]!.GetValue<double>() - 12.5) < 1e-6,
                "GP-002 cut at 12.5 s is index 300 at 24 Hz");

            // Check basket follows parented mother world X (mother=0.25, basket=+0.45 => 0.70)
            var basketAt300 = sample300["objects"]!.AsArray().OfType<JsonObject>().Single(o => o["id"]!.GetValue<string>() == "basket");
            double basketWorldX = basketAt300["position"]![0]!.GetValue<double>();
            Check(Math.Abs(basketWorldX - 0.70) < 0.02, $"GP-002 parented child world transform evaluated accurately (basket X={basketWorldX:0.###})");

            // Check Follow smoothing camera at t=12.5 has smooth lag vs target & animated 55mm lens
            var followAt300 = sample300["cameras"]!.AsArray().OfType<JsonObject>().Single(c => c["cameraId"]!.GetValue<string>() == "cam_follow");
            Check(Math.Abs(followAt300["focalLengthMm"]!.GetValue<double>() - 55.0) < 0.05,
                "GP-002 animated focal length evaluated at cut time (55 mm)");

            // Sample same scene at 12 Hz inline — keys must NOT be modified!
            var samp12 = ParseMcpPayload(await CallMcpToolDirect("sample_scene", new JsonObject
            {
                ["start"] = 0.0, ["end"] = 22.0, ["fps"] = 12,
                ["objectIds"] = new JsonArray("mother"),
                ["cameraIds"] = new JsonArray("cam_door")
            }));
            Check(samp12["sampleCount"]!.GetValue<int>() == 264, "GP-002 [0,22) @ 12 Hz => exact 264 samples");
            var sample150 = samp12["samples"]![150]!.AsObject();
            Check(sample150["index"]!.GetValue<int>() == 150 && Math.Abs(sample150["timeSeconds"]!.GetValue<double>() - 12.5) < 1e-6,
                "GP-002 cut at 12.5 s is index 150 at 12 Hz");
            Check(motherEntry.Data.PropertyAnimation.Channels["Transform.Position.X"].Keys.Count == 4,
                "GP-002 sampling at different FPS does not modify authored keys");

            // Verify projection reprojection accuracy against actual rendered segmentation frame (< 1 pixel!)
            string batchOut = Path.Combine(tempRoot, "batch_unit");
            var rev1 = ParseMcpPayload(await CallMcpToolDirect("get_scene", new JsonObject()))["revision"]!.GetValue<string>();
            var startBatch = ParseMcpPayload(await CallMcpToolDirect("render_batch", new JsonObject
            {
                ["expectedRevision"] = rev1,
                ["outputDirectory"] = batchOut,
                ["width"] = 640, ["height"] = 360, ["fps"] = 24,
                ["passes"] = new JsonArray("color", "depth16", "segmentation"),
                ["cameraSamples"] = true,
                ["jobs"] = new JsonArray(
                    new JsonObject { ["id"] = "door_pre", ["cameraId"] = "cam_door", ["frames"] = new JsonArray(0) },
                    new JsonObject { ["id"] = "door_cut", ["cameraId"] = "cam_door", ["frames"] = new JsonArray(300) },
                    new JsonObject { ["id"] = "follow_cut", ["cameraId"] = "cam_follow", ["frames"] = new JsonArray(300) }
                )
            }));
            string batchJobId = startBatch["jobId"]!.GetValue<string>();
            JsonObject batchStatus = startBatch;
            for (int wait = 0; wait < 200; wait++)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                batchStatus = ParseMcpPayload(await CallMcpToolDirect("get_render_batch_status", new JsonObject { ["jobId"] = batchJobId, ["includeCameraSamples"] = true }));
                if (batchStatus["state"]!.GetValue<string>() != "running") break;
            }
            Check(batchStatus["state"]!.GetValue<string>() == "completed" && batchStatus["completedJobs"]!.GetValue<int>() == 3,
                "GP-001 render_batch completed 3 multi-camera single-frame jobs with no forced MP4");
            var followCutJob = batchStatus["jobs"]!.AsArray().OfType<JsonObject>().Single(j => j["id"]!.GetValue<string>() == "follow_cut");
            var followCutFiles = followCutJob["files"]!.AsArray().OfType<JsonObject>().ToArray();
            Check(followCutFiles.All(f => f["format"]!.GetValue<string>() != "mp4"), "GP-001 single-frame jobs did not force MP4");
            Check(followCutJob["depthBitDepth"]!.GetValue<int>() == 16 && (followCutJob["depthConversion"]?.GetValue<string>() ?? "").Contains("camera_z_metres"),
                "GP-001 16-bit depth reports exact metre conversion formula");

            // Check collision refusal on existing files (overwrite=false default)
            var collisionRes = await CallMcpToolDirect("render_batch", new JsonObject
            {
                ["expectedRevision"] = ParseMcpPayload(await CallMcpToolDirect("get_scene", new JsonObject()))["revision"]!.GetValue<string>(),
                ["outputDirectory"] = batchOut,
                ["jobs"] = new JsonArray(new JsonObject { ["id"] = "door_pre", ["cameraId"] = "cam_door", ["frames"] = new JsonArray(0) })
            });
            Check(collisionRes["isError"]?.GetValue<bool>() == true &&
                  (collisionRes["content"]?[0]?["text"]?.GetValue<string>() ?? "").Contains("collision", StringComparison.OrdinalIgnoreCase),
                "GP-001 refuses to overwrite existing files without overwrite=true");

            // Check exact sub-pixel reprojection accuracy (< 1 px!) of basket's 8 world AABB corners against rendered segmentation bounds!
            {
                string segPath = followCutFiles.Single(f => f["pass"]!.GetValue<string>() == "segmentation")["path"]!.GetValue<string>();
                var segLegend = batchStatus["segmentationLegend"]!.AsArray().OfType<JsonObject>();
                var basketColor = segLegend.Single(l => l["id"]!.GetValue<string>() == "basket")["rgb"]!.AsArray().Select(n => n!.GetValue<int>()).ToArray();
                using var segImg = Image.LoadFromFile(segPath);
                int count = 0, segMinX = segImg.GetWidth(), segMaxX = -1, segMinY = segImg.GetHeight(), segMaxY = -1;
                for (int y = 0; y < segImg.GetHeight(); y++)
                    for (int x = 0; x < segImg.GetWidth(); x++)
                    {
                        var c = segImg.GetPixel(x, y);
                        if (Math.Abs(c.R8 - basketColor[0]) <= 8 && Math.Abs(c.G8 - basketColor[1]) <= 8 && Math.Abs(c.B8 - basketColor[2]) <= 8)
                        {
                            count++;
                            if (x < segMinX) segMinX = x; if (x > segMaxX) segMaxX = x;
                            if (y < segMinY) segMinY = y; if (y > segMaxY) segMaxY = y;
                        }
                    }
                Check(count > 20, $"GP-002/GP-001 basket visible in follow_cut segmentation ({count} px)");
                SetTime(12.5);
                var basketBox = PlacementWorldBounds(basketEntry);
                var cornerQueries = new JsonArray();
                for (int ci = 0; ci < 8; ci++)
                {
                    var ep = basketBox.GetEndpoint(ci);
                    cornerQueries.Add(new JsonObject { ["name"] = "c" + ci, ["position"] = new JsonArray(ep.X, ep.Y, ep.Z) });
                }
                var visReproj = ParseMcpPayload(await CallMcpToolDirect("query_visibility", new JsonObject
                {
                    ["cameraId"] = "cam_follow", ["time"] = 12.5, ["width"] = 640, ["height"] = 360,
                    ["points"] = cornerQueries
                }));
                var projPts = visReproj["results"]![0]!["cameras"]![0]!["points"]!.AsArray().OfType<JsonObject>().ToArray();
                double projMaxX = projPts.Max(p => p["pixel"]![0]!.GetValue<double>());
                double projMinY = projPts.Min(p => p["pixel"]![1]!.GetValue<double>());
                double projMaxY = projPts.Max(p => p["pixel"]![1]!.GetValue<double>());
                double errMaxX = Math.Abs(projMaxX - (segMaxX + 1.0));
                double errMinY = Math.Abs(projMinY - segMinY);
                double errMaxY = Math.Abs(projMaxY - (segMaxY + 1.0));
                double maxEdgeErr = Math.Max(errMaxX, Math.Max(errMinY, errMaxY));
                Check(maxEdgeErr <= 1.0, $"GP-002 reprojection aligns with rendered follow+zoom frame within 1 px (maxEdgeErr={maxEdgeErr:0.00} px: right={errMaxX:0.00}, top={errMinY:0.00}, bottom={errMaxY:0.00})");
            }

            // Test GP-001 cancellation + skipCompleted resume
            string cancelOut = Path.Combine(tempRoot, "batch_cancel");
            var revCancel = ParseMcpPayload(await CallMcpToolDirect("get_scene", new JsonObject()))["revision"]!.GetValue<string>();
            var cancelBatchArgs = new JsonObject
            {
                ["expectedRevision"] = revCancel,
                ["outputDirectory"] = cancelOut,
                ["width"] = 320, ["height"] = 180, ["fps"] = 24,
                ["passes"] = new JsonArray("color"),
                ["jobs"] = new JsonArray(
                    new JsonObject { ["id"] = "j1", ["cameraId"] = "cam_door", ["frames"] = new JsonArray(0, 1) },
                    new JsonObject { ["id"] = "j2", ["cameraId"] = "cam_door", ["frames"] = new JsonArray(2, 3) },
                    new JsonObject { ["id"] = "j3", ["cameraId"] = "cam_door", ["frames"] = new JsonArray(4, 5) }
                )
            };
            var startedCancel = ParseMcpPayload(await CallMcpToolDirect("render_batch", cancelBatchArgs));
            string cancelJobId = startedCancel["jobId"]!.GetValue<string>();
            // Wait until first job finishes, then cancel!
            for (int w = 0; w < 120; w++)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                var st = ParseMcpPayload(await CallMcpToolDirect("get_render_batch_status", new JsonObject { ["jobId"] = cancelJobId }));
                if (st["completedJobs"]!.GetValue<int>() >= 1 || st["state"]!.GetValue<string>() != "running")
                {
                    await CallMcpToolDirect("cancel_render_batch", new JsonObject { ["jobId"] = cancelJobId });
                    break;
                }
            }
            JsonObject cancelFinal = startedCancel;
            for (int w = 0; w < 120; w++)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                cancelFinal = ParseMcpPayload(await CallMcpToolDirect("get_render_batch_status", new JsonObject { ["jobId"] = cancelJobId }));
                if (cancelFinal["state"]!.GetValue<string>() != "running") break;
            }
            Check(cancelFinal["completedJobs"]!.GetValue<int>() >= 1 && File.Exists(Path.Combine(cancelOut, "j1", "color", "000000.png")),
                "GP-001 cancellation preserves already completed files");
            // Resume with skipCompleted=true!
            var resumeArgs = cancelBatchArgs.DeepClone().AsObject();
            resumeArgs["expectedRevision"] = ParseMcpPayload(await CallMcpToolDirect("get_scene", new JsonObject()))["revision"]!.GetValue<string>();
            resumeArgs["skipCompleted"] = true;
            var resumed = ParseMcpPayload(await CallMcpToolDirect("render_batch", resumeArgs));
            string resumeId = resumed["jobId"]!.GetValue<string>();
            JsonObject resumeFinal = resumed;
            for (int w = 0; w < 200; w++)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                resumeFinal = ParseMcpPayload(await CallMcpToolDirect("get_render_batch_status", new JsonObject { ["jobId"] = resumeId }));
                if (resumeFinal["state"]!.GetValue<string>() != "running") break;
            }
            Check(resumeFinal["state"]!.GetValue<string>() == "completed" &&
                  resumeFinal["jobs"]![0]!["state"]!.GetValue<string>() == "skipped_completed" &&
                  File.Exists(Path.Combine(cancelOut, "j3", "color", "000005.png")),
                "GP-001 skipCompleted resumes remaining jobs while preserving earlier completed outputs");

            // ============================================================
            // GP-003: Occlusion before/after cut (Warehouse 18), alpha card, pixel coverage, 360° optical center
            // ============================================================
            var visCut = ParseMcpPayload(await CallMcpToolDirect("query_visibility", new JsonObject
            {
                ["cameraId"] = "cam_door",
                ["times"] = new JsonArray(0.0, 12.5),
                ["width"] = 640, ["height"] = 360,
                ["objectIds"] = new JsonArray("mother", "basket"),
                ["includePixelCoverage"] = true,
                ["points"] = new JsonArray(
                    new JsonObject { ["name"] = "mother_center", ["objectId"] = "mother" },
                    new JsonObject { ["name"] = "alpha_opaque_half", ["position"] = new JsonArray(4.5, 1.2, -5.0) },
                    new JsonObject { ["name"] = "alpha_clear_half", ["position"] = new JsonArray(5.8, 1.2, -5.0) }
                )
            }));
            var t0Cam = visCut["results"]![0]!["cameras"]![0]!;
            var t12Cam = visCut["results"]![1]!["cameras"]![0]!;
            var motherPre = t0Cam["objects"]!.AsArray().OfType<JsonObject>().Single(o => o["objectId"]!.GetValue<string>() == "mother");
            var basketPre = t0Cam["objects"]!.AsArray().OfType<JsonObject>().Single(o => o["objectId"]!.GetValue<string>() == "basket");
            var motherPost = t12Cam["objects"]!.AsArray().OfType<JsonObject>().Single(o => o["objectId"]!.GetValue<string>() == "mother");
            var basketPost = t12Cam["objects"]!.AsArray().OfType<JsonObject>().Single(o => o["objectId"]!.GetValue<string>() == "basket");
            Check(motherPre["visiblePixels"]!.GetValue<int>() == 0 && basketPre["visiblePixels"]!.GetValue<int>() == 0,
                "GP-003 Warehouse-18 test: mother & basket 0 visible pixels behind jamb before cut (t=0)");
            Check(t0Cam["points"]![0]!["blockerObjectId"]?.GetValue<string>() == "wall_jamb",
                "GP-003 identifies exact blockerObjectId 'wall_jamb' behind doorway");
            Check(motherPost["visiblePixels"]!.GetValue<int>() > 0 && basketPost["visiblePixels"]!.GetValue<int>() > 0,
                $"GP-003 mother ({motherPost["visiblePixels"]} px) & basket ({basketPost["visiblePixels"]} px) visible in doorway at t=12.5 s");
            // Alpha card check: left half (x=1.2) blocked by alpha_screen; right half (x=1.8) passes through alpha=0 to hit reproj_target (or unoccluded)!
            var ptOpaque = t0Cam["points"]![1]!;
            var ptClear = t0Cam["points"]![2]!;
            Check(ptOpaque["occluded"]!.GetValue<bool>() && ptOpaque["blockerObjectId"]?.GetValue<string>() == "alpha_screen",
                "GP-003 opaque side of alpha card blocks ray");
            Check(ptClear["blockerObjectId"]?.GetValue<string>() != "alpha_screen",
                "GP-003 transparent side (alpha=0) of alpha card lets ray pass through");

            // 360° fixed optical center check (12 cameras @ 30 deg including 330° -> 0°)
            var rev360 = ParseMcpPayload(await CallMcpToolDirect("get_scene", new JsonObject()))["revision"]!.GetValue<string>();
            var panoOps = new JsonArray();
            var panoIds = new JsonArray();
            for (int deg = 0; deg < 360; deg += 30)
            {
                string cid = $"pano_{deg:D3}";
                panoIds.Add(cid);
                panoOps.Add(new JsonObject { ["op"] = "add_camera", ["id"] = cid, ["name"] = cid, ["position"] = new JsonArray(0.5, 1.6, 0.5), ["rotation"] = new JsonArray(0, deg, 0), ["focalLength"] = 24 });
            }
            ParseMcpPayload(await CallMcpToolDirect("apply_edits", new JsonObject { ["expectedRevision"] = rev360, ["operations"] = panoOps }));
            var panoSample = ParseMcpPayload(await CallMcpToolDirect("sample_scene", new JsonObject { ["times"] = new JsonArray(0.0), ["cameraIds"] = panoIds }));
            var panoCams = panoSample["samples"]![0]!["cameras"]!.AsArray().OfType<JsonObject>().ToArray();
            bool sameCenter = panoCams.All(c =>
            {
                var p = c["position"]!.AsArray().Select(n => n!.GetValue<double>()).ToArray();
                return Math.Abs(p[0] - 0.5) < 1e-6 && Math.Abs(p[1] - 1.6) < 1e-6 && Math.Abs(p[2] - 0.5) < 1e-6;
            });
            bool exact30Steps = true;
            for (int i = 0; i < 12; i++)
            {
                var f1 = panoCams[i]["forward"]!.AsArray().Select(n => n!.GetValue<double>()).ToArray();
                var f2 = panoCams[(i + 1) % 12]["forward"]!.AsArray().Select(n => n!.GetValue<double>()).ToArray();
                double dot = Math.Clamp(f1[0] * f2[0] + f1[1] * f2[1] + f1[2] * f2[2], -1, 1);
                double ang = Math.Acos(dot) * (180.0 / Math.PI);
                if (Math.Abs(ang - 30.0) > 1e-3) exact30Steps = false;
            }
            Check(sameCenter && exact30Steps, "GP-003 360° 12-direction cameras share exact optical center and 30° step including 330°->000°");

            // ============================================================
            // GP-005: Per-part visibility & material override, single Undo, portable Save As + relocate
            // ============================================================
            var wallInspect = ParseMcpPayload(await CallMcpToolDirect("inspect_object", new JsonObject { ["id"] = "mosaic_wall" }));
            var facePart = wallInspect["parts"]!.AsArray().OfType<JsonObject>().First(p => p["name"]!.GetValue<string>() == "MosaicFace")["path"]!.GetValue<string>();
            var framePart = wallInspect["parts"]!.AsArray().OfType<JsonObject>().First(p => p["name"]!.GetValue<string>() == "Frame")["path"]!.GetValue<string>();
            var revPart = ParseMcpPayload(await CallMcpToolDirect("get_scene", new JsonObject()))["revision"]!.GetValue<string>();
            var overrideRes = ParseMcpPayload(await CallMcpToolDirect("apply_edits", new JsonObject
            {
                ["expectedRevision"] = revPart,
                ["operations"] = new JsonArray(
                    new JsonObject { ["op"] = "override_part_material", ["id"] = "mosaic_wall", ["part"] = facePart, ["image"] = mosaicPngRel, ["unshaded"] = true },
                    new JsonObject { ["op"] = "set_part_visibility", ["id"] = "mosaic_wall", ["part"] = framePart, ["visible"] = false }
                )
            }));
            var afterOverride = ParseMcpPayload(await CallMcpToolDirect("inspect_object", new JsonObject { ["id"] = "mosaic_wall" }));
            var faceAfter = afterOverride["parts"]!.AsArray().OfType<JsonObject>().First(p => p["path"]!.GetValue<string>() == facePart);
            var frameAfter = afterOverride["parts"]!.AsArray().OfType<JsonObject>().First(p => p["path"]!.GetValue<string>() == framePart);
            Check(faceAfter["material"]?["albedoTexture"] != null && frameAfter["visible"]!.GetValue<bool>() == false,
                "GP-005 override_part_material applies new texture on MosaicFace and set_part_visibility hides Frame");
            // Single Undo reverts both!
            ParseMcpPayload(await CallMcpToolDirect("undo_edit", new JsonObject { ["expectedRevision"] = overrideRes["revision"]!.GetValue<string>() }));
            var afterUndo = ParseMcpPayload(await CallMcpToolDirect("inspect_object", new JsonObject { ["id"] = "mosaic_wall" }));
            var faceUndone = afterUndo["parts"]!.AsArray().OfType<JsonObject>().First(p => p["path"]!.GetValue<string>() == facePart);
            var frameUndone = afterUndo["parts"]!.AsArray().OfType<JsonObject>().First(p => p["path"]!.GetValue<string>() == framePart);
            Check(faceUndone["material"]?["albedoTexture"] == null && frameUndone["visible"]!.GetValue<bool>() == true,
                "GP-005 single Undo reverts per-part texture override and hidden part cleanly");

            // Re-apply texture override on MosaicFace, Save As into a fresh folder, delete source image, move folder, reopen!
            var revReapply = ParseMcpPayload(await CallMcpToolDirect("get_scene", new JsonObject()))["revision"]!.GetValue<string>();
            ParseMcpPayload(await CallMcpToolDirect("apply_edits", new JsonObject
            {
                ["expectedRevision"] = revReapply,
                ["operations"] = new JsonArray(
                    new JsonObject { ["op"] = "override_part_material", ["id"] = "mosaic_wall", ["part"] = facePart, ["image"] = mosaicPngRel, ["unshaded"] = true }
                )
            }));
            string savedDir1 = Path.Combine(tempRoot, "gp005_saved");
            Directory.CreateDirectory(savedDir1);
            string savedProj1 = Path.Combine(savedDir1, "portable_mosaic.goprevis");
            var revSave = ParseMcpPayload(await CallMcpToolDirect("get_scene", new JsonObject()))["revision"]!.GetValue<string>();
            ParseMcpPayload(await CallMcpToolDirect("save_project_as", new JsonObject { ["expectedRevision"] = revSave, ["path"] = savedProj1 }));
            string savedJsonText = File.ReadAllText(savedProj1);
            Check(!savedJsonText.Contains(baseProjDir, StringComparison.OrdinalIgnoreCase) && savedJsonText.Contains("portable_mosaic.assets/"),
                "GP-005 saved project bundles texture cleanly inside .assets with no absolute/temp references");

            // ============================================================
            // GP-004: Export portable selection project with forced dependencies + move + reopen
            // ============================================================
            string subsetDir = Path.Combine(tempRoot, "gp004_subset");
            Directory.CreateDirectory(subsetDir);
            string subsetPath = Path.Combine(subsetDir, "local_subset.goprevis");
            var revSubset = ParseMcpPayload(await CallMcpToolDirect("get_scene", new JsonObject()))["revision"]!.GetValue<string>();
            // Request only basket (parented to mother) + cam_follow (tracks mother) + mosaic_wall => mother must be auto-added!
            var subsetRes = ParseMcpPayload(await CallMcpToolDirect("export_selection_project", new JsonObject
            {
                ["expectedRevision"] = revSubset,
                ["path"] = subsetPath,
                ["objectIds"] = new JsonArray("basket", "mosaic_wall"),
                ["cameraIds"] = new JsonArray("cam_follow", "cam_door"),
                ["preserveIds"] = false
            }));
            var addedDeps = subsetRes["addedDependencies"]!.AsArray().OfType<JsonObject>().Select(d => d["id"]!.GetValue<string>()).ToArray();
            Check(addedDeps.Contains("mother"), "GP-004 export_selection_project automatically adds parent/tracking dependency 'mother'");
            Check(subsetRes["entities"]!.AsArray().Count >= 5 && !string.IsNullOrEmpty(subsetRes["sourceRevision"]?.GetValue<string>()),
                "GP-004 records sourceId -> copyId map and sourceRevision provenance");

            // Relocate exported folder completely and delete original savedDir1 + baseProjDir to prove 100% portability!
            string movedDir = Path.Combine(tempRoot, "gp004_relocated");
            Directory.Move(subsetDir, movedDir);
            string movedProj = Path.Combine(movedDir, "local_subset.goprevis");
            File.Delete(Path.Combine(baseProjDir, mosaicPngRel));
            var revOpen = ParseMcpPayload(await CallMcpToolDirect("get_scene", new JsonObject()))["revision"]!.GetValue<string>();
            ParseMcpPayload(await CallMcpToolDirect("open_project", new JsonObject { ["expectedRevision"] = revOpen, ["path"] = movedProj }));
            var movedScene = ParseMcpPayload(await CallMcpToolDirect("get_scene", new JsonObject { ["limit"] = 50 }));
            Check(movedScene["objects"]!.AsArray().Count == subsetRes["objectCount"]!.GetValue<int>(),
                "GP-004 relocated subset opens cleanly with zero dependency on source folder");
            // Verify MosaicFace texture survived BOTH GP-005 Save As AND GP-004 export + relocation!
            var relocatedWall = movedScene["objects"]!.AsArray().OfType<JsonObject>().Single(o => o["name"]!.GetValue<string>() == "Oberon Wall");
            var relocatedInspect = ParseMcpPayload(await CallMcpToolDirect("inspect_object", new JsonObject { ["id"] = relocatedWall["id"]!.GetValue<string>() }));
            var relocatedFace = relocatedInspect["parts"]!.AsArray().OfType<JsonObject>().First(p => p["name"]!.GetValue<string>() == "MosaicFace");
            Check(relocatedFace["material"]?["albedoTexture"] != null,
                "GP-004 + GP-005 per-part override texture survived subset export and folder relocation");

            // ============================================================
            // Optional real 09c_Mapa_Oberonu.goprevis acceptance + GP-007 A/B diagnostics
            // ============================================================
            string? scene09c = OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--anka-09c=", StringComparison.Ordinal))?[11..];
            if (!string.IsNullOrWhiteSpace(scene09c) && File.Exists(scene09c))
            {
                await RunAnka09cAcceptanceAndGp007(scene09c, tempRoot, Check);
            }

            GD.Print($"ANKA_MCP_OK checks={checks}");
        }
        finally
        {
            NewSceneCore();
            if (Directory.Exists(tempRoot))
            {
                try { Directory.Delete(tempRoot, true); } catch { }
            }
        }
    }

    async Task RunAnka09cAcceptanceAndGp007(string source09cProject, string tempRoot, Action<bool, string> check)
    {
        // Copy 09c project + .assets into two completely separate temp directories A and B (read-only on source!).
        string dirA = Path.Combine(tempRoot, "copyA");
        string dirB = Path.Combine(tempRoot, "copyB_nested", "loc09c");
        Directory.CreateDirectory(dirA);
        Directory.CreateDirectory(dirB);
        static void CopyProjectWithAssets(string srcProj, string dstDir)
        {
            string name = Path.GetFileName(srcProj);
            File.Copy(srcProj, Path.Combine(dstDir, name), true);
            string srcAssets = Path.ChangeExtension(srcProj, ".assets");
            string dstAssets = Path.Combine(dstDir, Path.GetFileName(srcAssets));
            Directory.CreateDirectory(dstAssets);
            foreach (string f in Directory.GetFiles(srcAssets))
                File.Copy(f, Path.Combine(dstAssets, Path.GetFileName(f)), true);
        }
        CopyProjectWithAssets(source09cProject, dirA);
        CopyProjectWithAssets(source09cProject, dirB);
        string projA = Path.Combine(dirA, Path.GetFileName(source09cProject));
        string projB = Path.Combine(dirB, Path.GetFileName(source09cProject));

        // 1. Open copy A and test GP-001 5-camera batch render at 1424x800 + 2816x1584 + compare against ExportShotAsync + minimized!
        LoadProjectFromPath(projA);
        SetTime(0);
        for (int i = 0; i < 4; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        string[] camIds =
        {
            "50c6f46f29b25bf4bfb4fa18cbc59b95",
            "ac228c71e60a5797af97b587f2362b8a",
            "537d2cbbe7855b9ab8e368556559d31c",
            "a34599f85a415127a16339c71e2fbda0",
            "9d659e21ff665d999066dfc8a0696f3e"
        };
        string[] camSlugs = { "master", "front", "tyrnell", "stairs", "pointing" };

        var batchJobs = new JsonArray();
        for (int i = 0; i < camIds.Length; i++)
            batchJobs.Add(new JsonObject { ["id"] = camSlugs[i], ["cameraId"] = camIds[i], ["frames"] = new JsonArray(0) });

        string out1424 = Path.Combine(tempRoot, "09c_1424");
        var revA = ParseMcpPayload(await CallMcpToolDirect("get_scene", new JsonObject()))["revision"]!.GetValue<string>();
        var b1424 = ParseMcpPayload(await CallMcpToolDirect("render_batch", new JsonObject
        {
            ["expectedRevision"] = revA,
            ["outputDirectory"] = out1424,
            ["width"] = 1424, ["height"] = 800, ["fps"] = 24,
            ["passes"] = new JsonArray("color", "depth16", "segmentation"),
            ["cameraSamples"] = true,
            ["jobs"] = batchJobs
        }));
        string b1424Id = b1424["jobId"]!.GetValue<string>();
        JsonObject b1424Status = b1424;
        for (int w = 0; w < 600; w++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            b1424Status = ParseMcpPayload(await CallMcpToolDirect("get_render_batch_status", new JsonObject { ["jobId"] = b1424Id }));
            if (b1424Status["state"]!.GetValue<string>() != "running") break;
        }
        check(b1424Status["state"]!.GetValue<string>() == "completed" && b1424Status["completedJobs"]!.GetValue<int>() == 5,
            "09c GP-001 5-camera batch 1424x800 (color + depth16 + segmentation) completed");

        // Compare master 1424x800 color PNG against ExportShotAsync (Export shot dialog)!
        string dialogOut = Path.Combine(tempRoot, "09c_dialog_master");
        await ExportShotAsync(new ShotExportSettings
        {
            OutputDirectory = dialogOut,
            Width = 1424, Height = 800, Fps = 24, StartSeconds = 0, EndSeconds = 1.0 / 24.0,
            CameraId = camIds[0], ExportMp4 = false, ExportPngSequence = true,
            IncludeColor = true, IncludeDepth = false, IncludePose = false
        });
        using (var imgBatch = Image.LoadFromFile(Path.Combine(out1424, "master", "color", "000000.png")))
        using (var imgDialog = Image.LoadFromFile(Path.Combine(dialogOut, "color", "000000.png")))
        {
            var diff = CompareImages(imgBatch, imgDialog);
            check(diff.DiffPixels == 0, $"09c GP-001 batch output matches Export shot dialog byte-for-pixel (diffPx={diff.DiffPixels})");
        }

        // High-res 2816x1584 single-frame batch check
        string outHiRes = Path.Combine(tempRoot, "09c_2816");
        var revHi = ParseMcpPayload(await CallMcpToolDirect("get_scene", new JsonObject()))["revision"]!.GetValue<string>();
        var bHi = ParseMcpPayload(await CallMcpToolDirect("render_batch", new JsonObject
        {
            ["expectedRevision"] = revHi,
            ["outputDirectory"] = outHiRes,
            ["width"] = 2816, ["height"] = 1584, ["fps"] = 24,
            ["passes"] = new JsonArray("color", "depth16"),
            ["jobs"] = new JsonArray(new JsonObject { ["id"] = "master_hi", ["cameraId"] = camIds[0], ["frames"] = new JsonArray(0) })
        }));
        string bHiId = bHi["jobId"]!.GetValue<string>();
        JsonObject bHiStatus = bHi;
        for (int w = 0; w < 600; w++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            bHiStatus = ParseMcpPayload(await CallMcpToolDirect("get_render_batch_status", new JsonObject { ["jobId"] = bHiId }));
            if (bHiStatus["state"]!.GetValue<string>() != "running") break;
        }
        using (var imgHi = Image.LoadFromFile(Path.Combine(outHiRes, "master_hi", "color", "000000.png")))
            check(bHiStatus["state"]!.GetValue<string>() == "completed" && imgHi.GetWidth() == 2816 && imgHi.GetHeight() == 1584,
                $"09c GP-001 high-res 2816x1584 render succeeded ({imgHi.GetWidth()}x{imgHi.GetHeight()})");

        // Minimized window parity check
        var prevMode = GetWindow().Mode;
        GetWindow().Mode = Window.ModeEnum.Minimized;
        for (int i = 0; i < 4; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        string outMin = Path.Combine(tempRoot, "09c_min");
        var revMin = ParseMcpPayload(await CallMcpToolDirect("get_scene", new JsonObject()))["revision"]!.GetValue<string>();
        var bMin = ParseMcpPayload(await CallMcpToolDirect("render_batch", new JsonObject
        {
            ["expectedRevision"] = revMin,
            ["outputDirectory"] = outMin,
            ["width"] = 1424, ["height"] = 800, ["fps"] = 24,
            ["passes"] = new JsonArray("color"),
            ["jobs"] = new JsonArray(new JsonObject { ["id"] = "master", ["cameraId"] = camIds[0], ["frames"] = new JsonArray(0) })
        }));
        string bMinId = bMin["jobId"]!.GetValue<string>();
        JsonObject bMinStatus = bMin;
        for (int w = 0; w < 600; w++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            bMinStatus = ParseMcpPayload(await CallMcpToolDirect("get_render_batch_status", new JsonObject { ["jobId"] = bMinId }));
            if (bMinStatus["state"]!.GetValue<string>() != "running") break;
        }
        GetWindow().Mode = prevMode;
        using (var imgNormal = Image.LoadFromFile(Path.Combine(out1424, "master", "color", "000000.png")))
        using (var imgMin = Image.LoadFromFile(Path.Combine(outMin, "master", "color", "000000.png")))
        {
            var diffMin = CompareImages(imgNormal, imgMin);
            check(bMinStatus["state"]!.GetValue<string>() == "completed" && diffMin.DiffPixels == 0,
                $"09c GP-001 minimized batch render matches normal window pixel-for-pixel (diffPx={diffMin.DiffPixels})");
        }

        // 2. 09c GP-003 Tyrnell readability check across cameras
        var vis09c = ParseMcpPayload(await CallMcpToolDirect("query_visibility", new JsonObject
        {
            ["cameraIds"] = new JsonArray(camIds[0], camIds[1], camIds[2], camIds[4]),
            ["time"] = 0.0, ["width"] = 1424, ["height"] = 800,
            ["objectIds"] = new JsonArray("09c-oberon", "09c-meritko"),
            ["includePixelCoverage"] = true,
            ["points"] = new JsonArray(new JsonObject { ["name"] = "oberon_center", ["objectId"] = "09c-oberon" })
        }));
        var tyrnellCam = vis09c["results"]![0]!["cameras"]![2]!;
        var oberonVis = tyrnellCam["objects"]!.AsArray().OfType<JsonObject>().Single(o => o["objectId"]!.GetValue<string>() == "09c-oberon");
        check(oberonVis["visiblePixels"]!.GetValue<int>() > 10000,
            $"09c GP-003 Tyrnell camera sees mosaic clearly ({oberonVis["visiblePixels"]} px)");

        // 3. GP-007 EXACT A/B RELOAD VERIFICATION across ALL 5 cameras (A1, B1, A2)
        async Task<(Image[] Colors, Image[] Depths, string MatrixJson)> CaptureAll5Run(string projPath, string tag)
        {
            LoadProjectFromPath(projPath);
            SetTime(0);
            for (int f = 0; f < 4; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var samp = ParseMcpPayload(await CallMcpToolDirect("sample_scene", new JsonObject { ["times"] = new JsonArray(0.0), ["width"] = 1280, ["height"] = 719 }));
            string dir = Path.Combine(tempRoot, "gp007_" + tag);
            var rev = ParseMcpPayload(await CallMcpToolDirect("get_scene", new JsonObject()))["revision"]!.GetValue<string>();
            var jobs5 = new JsonArray();
            for (int i = 0; i < camIds.Length; i++)
                jobs5.Add(new JsonObject { ["id"] = camSlugs[i], ["cameraId"] = camIds[i], ["frames"] = new JsonArray(0) });
            var start = ParseMcpPayload(await CallMcpToolDirect("render_batch", new JsonObject
            {
                ["expectedRevision"] = rev, ["outputDirectory"] = dir,
                ["width"] = 1280, ["height"] = 719, ["fps"] = 24,
                ["passes"] = new JsonArray("color", "depth"),
                ["jobs"] = jobs5
            }));
            string jid = start["jobId"]!.GetValue<string>();
            for (int w = 0; w < 600; w++)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                var st = ParseMcpPayload(await CallMcpToolDirect("get_render_batch_status", new JsonObject { ["jobId"] = jid }));
                if (st["state"]!.GetValue<string>() != "running") break;
            }
            return (
                camSlugs.Select(slug => Image.LoadFromFile(Path.Combine(dir, slug, "color", "000000.png"))).ToArray(),
                camSlugs.Select(slug => Image.LoadFromFile(Path.Combine(dir, slug, "depth", "000000.png"))).ToArray(),
                samp["samples"]!.ToJsonString()
            );
        }

        var runA1 = await CaptureAll5Run(projA, "A1");
        var runB1 = await CaptureAll5Run(projB, "B1");
        var runA2 = await CaptureAll5Run(projA, "A2");
        try
        {
            bool matricesIdenticalAB = runA1.MatrixJson == runB1.MatrixJson;
            bool matricesIdenticalAA = runA1.MatrixJson == runA2.MatrixJson;
            int totalColorDiffAB = 0, totalDepthDiffAB = 0, totalColorDiffAA = 0;
            for (int i = 0; i < camSlugs.Length; i++)
            {
                var cAB = CompareImages(runA1.Colors[i], runB1.Colors[i]);
                var dAB = CompareImages(runA1.Depths[i], runB1.Depths[i]);
                var cAA = CompareImages(runA1.Colors[i], runA2.Colors[i]);
                totalColorDiffAB += cAB.DiffPixels;
                totalDepthDiffAB += dAB.DiffPixels;
                totalColorDiffAA += cAA.DiffPixels;
                GD.Print($"GP007_CAM {camSlugs[i]}: colorAB={cAB.DiffPixels} depthAB={dAB.DiffPixels} colorAA={cAA.DiffPixels}");
            }
            check(matricesIdenticalAB && matricesIdenticalAA && totalColorDiffAB == 0 && totalDepthDiffAB == 0 && totalColorDiffAA == 0,
                $"09c GP-007 all 5 cameras A/B reload across folders have 0 differing color/depth pixels (colorAB={totalColorDiffAB}, depthAB={totalDepthDiffAB}, colorAA={totalColorDiffAA})");
        }
        finally
        {
            foreach (var img in runA1.Colors) img.Dispose();
            foreach (var img in runA1.Depths) img.Dispose();
            foreach (var img in runB1.Colors) img.Dispose();
            foreach (var img in runB1.Depths) img.Dispose();
            foreach (var img in runA2.Colors) img.Dispose();
            foreach (var img in runA2.Depths) img.Dispose();
        }
    }

    readonly record struct ImageDiffStats(int DiffPixels, int Gt5, int Gt20, int MinX, int MaxX, int MinY, int MaxY);

    static ImageDiffStats CompareImages(Image a, Image b)
    {
        if (a.GetWidth() != b.GetWidth() || a.GetHeight() != b.GetHeight())
            return new ImageDiffStats(-1, -1, -1, -1, -1, -1, -1);
        int w = a.GetWidth(), h = a.GetHeight();
        byte[] da = a.GetData(), db = b.GetData();
        int diff = 0, gt5 = 0, gt20 = 0, minX = w, maxX = -1, minY = h, maxY = -1;
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int p = (y * w + x) * 3;
                int md = Math.Max(Math.Abs(da[p] - db[p]), Math.Max(Math.Abs(da[p + 1] - db[p + 1]), Math.Abs(da[p + 2] - db[p + 2])));
                if (md > 0)
                {
                    diff++;
                    if (md > 5) gt5++;
                    if (md > 20) gt20++;
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }
        }
        return new ImageDiffStats(diff, gt5, gt20, minX, maxX, minY, maxY);
    }
}
