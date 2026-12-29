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
    async Task RunFilmCameraChecksAndQuit()
    {
        try { await RunFilmCameraChecks(); GetTree().Quit(0); }
        catch (Exception error) { GD.PushError("FILM_CAMERA_FAILED " + error); GetTree().Quit(1); }
    }

    /// <summary>Sensors, depth of field measured against the thin lens formula, film frame rates and scenes beyond the former limits.</summary>
    async Task RunFilmCameraChecks()
    {
        int checks = 0; bool window = DisplayServer.GetName() != "headless";
        void Check(bool value, string message) { Require(value, "Film camera: " + message); checks++; GD.Print("PASS Film camera: " + message); }
        async Task Settle(int frames = 4) { for (int i = 0; i < frames; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        string root = Path.GetFullPath(ProjectSettings.GlobalizePath("res://output/film-camera-checks/run-" + Guid.NewGuid().ToString("N")[..10])); Directory.CreateDirectory(root);

        // ---- Sensors ----
        NewSceneCore(); await Settle(); var camera = _cameras[0]; SelectCamera(camera);
        camera.Animation = new(); camera.LensKeys.Clear(); camera.Rig.ClearKeys(); camera.AnimationInitialized = true; camera.BasePosition = new Vector3(0, 1, 0); camera.BaseRotation = Vector3.Zero; camera.BaseLens = 50; SetTime(0);
        double Fov(double sensor, double lens) => Mathf.RadToDeg(2 * Math.Atan(sensor / (2 * lens)));
        Check(Math.Abs(camera.Rig.ShotCamera.Fov - Fov(36, 50)) < .01, "a full-frame camera keeps its angle of view");
        _opticsExpanded = true; RefreshCameraOpticsInspector(); int undo = _documentStore.UndoCount;
        int super35 = Array.FindIndex(CameraOpticsData.Sensors, s => s.Name == "Super 35"); _opticsSensor.Select(super35); _opticsSensor.EmitSignal(OptionButton.SignalName.ItemSelected, super35); await Settle();
        Check(Math.Abs(camera.Rig.ShotCamera.Fov - Fov(24.89, 50)) < .01 && _documentStore.UndoCount == undo + 1, "Super 35 narrows the same 50 mm lens"); Undo(); await Settle(); camera = _cameras[0]; SelectCamera(camera);
        Check(Math.Abs(camera.Rig.ShotCamera.Fov - Fov(36, 50)) < .01, "Undo returns the sensor");
        _lens.Value = 600; Check(camera.Rig.FocalLengthMm == 600 && Math.Abs(camera.Rig.ShotCamera.Fov - Fov(36, 600)) < .01, "a 600 mm lens can be used"); _lens.Value = 50;
        var (near, far) = CameraOpticsData.SharpRange(50, 2.8, 3, 36); Check(near is > 2.7 and < 2.85 && far is > 3.15 and < 3.35, FormattableString.Invariant($"the sharp range of 50 mm f/2.8 at 3 m is {near:0.00}–{far:0.00} m"));

        // ---- Focus ----
        var target = AddObject("box", new Vector3(0, 1, -4)); SelectCamera(camera);
        EditCameraOptics(data => { data.DepthOfField = true; data.FocusTargetId = target.Data.Id; }); double focused = camera.Rig.FocusDistance;
        target.Data.Position = new float[] { 0, 1, -7 }; SetTime(0); Check(Math.Abs(camera.Rig.FocusDistance - focused - 3) < .01, "the focus stays on a moving object");
        _opticsTarget.Select(0); _opticsTarget.EmitSignal(OptionButton.SignalName.ItemSelected, 0); Check(camera.Optics.FocusTargetId == "" && Math.Abs(camera.Optics.FocusDistance - focused - 3) < .01, "leaving the object keeps the focus distance");
        var pull = AnimationBindings(camera.Id).Single(b => b.Path == "Optics.FocusDistance"); PropertyCurveRuntime.Upsert(pull.EnsureCurve(), 0, 2).Interpolation = "Linear"; PropertyCurveRuntime.Upsert(pull.EnsureCurve(), 2, 6).Interpolation = "Linear";
        SetTime(1); Check(Math.Abs(camera.Rig.FocusDistance - 4) < .05, "a focus pull is keyed like any other property"); SetTime(0); Check(Math.Abs(camera.Rig.FocusDistance - 2) < .01, "the pull starts at its first key");
        string saved = Path.Combine(root, "optics.goprevis"); SaveTo(saved); LoadProjectFromPath(saved); await Settle(); camera = _cameras[0]; SetTime(2);
        Check(camera.Optics.DepthOfField && Math.Abs(camera.Rig.FocusDistance - 6) < .01 && !_projectDirty, "sensor and focus are saved with the project");

        if (window)
        {
            NewSceneCore(); await Settle(); camera = _cameras[0]; camera.Animation = new(); camera.LensKeys.Clear(); camera.Rig.ClearKeys(); camera.AnimationInitialized = true; camera.BasePosition = new Vector3(0, 100, 0); camera.BaseRotation = Vector3.Zero; camera.BaseLens = 50;
            void Wall(float x, float y, float z, float size, float[] color) { var wall = AddObject("box", Vector3.Zero); wall.Data.Scale = new[] { size, size, .1f }; wall.Data.Position = new[] { x, y, z }; wall.Data.Appearance.ColorOverride = color; ApplyObjectAppearance(wall); }
            // One edge in the focal plane, one far behind it. Both run vertically through the picture.
            Wall(-1.2f, 100.4f, -4, 1, new float[] { .9f, .9f, .9f }); Wall(10, 95, -30, 20, new float[] { .9f, .9f, .9f }); Select(null); SetTime(0);
            const int W = 1600, H = 900;
            async Task<Image> Shot(string name)
            {
                var plan = new FrameRenderPlan { Directory = root, Width = W, Height = H, Fps = 24, Passes = new[] { "color" }, Png = false };
                await using var renderer = new FrameRenderer(this, plan); var pixels = await renderer.PictureAsync(0, camera, CancellationToken.None);
                var image = Image.CreateFromData(W, H, false, Image.Format.Rgb8, pixels); image.SavePng(Path.Combine(root, name + ".png")); return image;
            }
            ApplyProjectSetup(new ProjectSetupData { Width = W, Height = H }); SetTime(0);
            using var sharp = await Shot("focus-off");
            camera.Optics = new() { DepthOfField = true, Aperture = 1.4f, FocusDistance = 4 }; SetTime(0); using var soft = await Shot("focus-on");
            async Task<string> Plain()
            {
                var view = new SubViewport { Size = new Vector2I(W, H), World3D = _sceneViewport.World3D, RenderTargetUpdateMode = SubViewport.UpdateMode.Once }; AddChild(view);
                var other = new Camera3D { Current = true, CullMask = 3 }; view.AddChild(other); other.GlobalTransform = camera.Rig.GlobalTransform; await Settle(2); await DrawnFrame();
                using var picture = view.GetTexture().GetImage(); view.QueueFree(); return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(picture.GetData()));
            }
            if (!_pilot) TogglePilot(); SetTime(0); string blurredElsewhere = await Plain(); camera.Optics.DepthOfField = false; SetTime(0); Check(blurredElsewhere == await Plain(), "the working view and other cameras are not blurred"); camera.Optics.DepthOfField = true; SetTime(0);
            // Width of the step between 10 and 90 percent along a row, in linear light.
            double Step(Image image, int row, int from, int to)
            {
                double Level(int x) => image.GetPixel(x, row).SrgbToLinear().G; double a = Level(from), b = Level(to); int first = from, last = to;
                for (int x = from; x <= to; x++) { double t = (Level(x) - a) / (b - a); if (t < .1) first = x; if (t < .9) last = x; }
                return last - first;
            }
            int focusEdge = W / 2 + (int)((-1.2 + .5) / 3.95 * 50 / 36 * W), farRow = H * 3 / 4, focusRow = (int)(H / 2 - .4 / 3.95 * 50 / 36 * W);
            double predicted = .05 * .05 / (1.4 * (4 - .05)) * (29.95 - 4) / 29.95 / .036 * W / 2, measured = Step(soft, farRow, W / 2 - 160, W / 2 + 160) / 1.374;
            GD.Print(FormattableString.Invariant($"FILM_CAMERA blur radius predicted={predicted:0.0}px measured={measured:0.0}px sharp={Step(sharp, farRow, W / 2 - 160, W / 2 + 160):0}px in focus={Step(soft, focusRow, focusEdge - 40, focusEdge + 40):0}px"));
            Check(Step(sharp, farRow, W / 2 - 160, W / 2 + 160) is >= 0 and <= 3, "without depth of field every edge is sharp");
            Check(measured > predicted * .75 && measured < predicted * 1.3, "the blur of a distant edge follows the lens formula");
            Check(Math.Abs(soft.GetPixel(focusEdge - 40, focusRow).G - soft.GetPixel(focusEdge + 40, focusRow).G) > .2 && Step(soft, focusRow, focusEdge - 40, focusEdge + 40) is >= 0 and <= 3, "the edge in focus stays sharp");
            Color flatA = sharp.GetPixel(W * 7 / 8, farRow), flatB = soft.GetPixel(W * 7 / 8, farRow); Check(Math.Abs(flatA.G - flatB.G) < 2.1 / 255, "a blurred even surface keeps its brightness");
            var data = await ExportShotAsync(new ShotExportSettings { OutputDirectory = Path.Combine(root, "passes"), Width = 640, Height = 360, Fps = 24, EndSeconds = 1 / 24.0, ExportMp4 = false, IncludePose = false, IncludeNormal = true });
            using var normal = Image.LoadFromFile(Path.Combine(data.Directory, "normal", "000000.png")); int crisp = 0; for (int x = 260; x < 380; x++) if (normal.GetPixel(x, 270).ToHtml(false) != normal.GetPixel(x + 1, 270).ToHtml(false)) crisp++;
            Check(crisp <= 4, "control passes stay sharp");
            if (!_pilot) TogglePilot(); SetTime(0); await Settle(); await DrawnFrame(); GetViewport().GetTexture().GetImage().SavePng(Path.Combine(root, "pilot.png")); TogglePilot();
        }

        // ---- Lens shift ----
        NewSceneCore(); await Settle(); camera = _cameras[0]; SelectCamera(camera); camera.Animation = new(); camera.LensKeys.Clear(); camera.Rig.ClearKeys(); camera.AnimationInitialized = true;
        camera.BasePosition = new Vector3(0, 100, 0); camera.BaseRotation = new Vector3(0, 20, 0); camera.BaseLens = 26.94f; EditCameraOptics(data => { data.ShiftX = -.08f; data.ShiftY = .146f; });
        const int ShiftW = 2816, ShiftH = 1584; ApplyProjectSetup(new ProjectSetupData { Width = ShiftW, Height = ShiftH }); SetTime(0);
        var setup = CameraProjectionMath.ResolveCameraSetup(camera.Rig.ShotCamera, camera.Rig.FocalLengthMm, ShiftW, ShiftH, ProjectAspect, null, camera.Rig.SensorWidthMm, camera.Rig.Shift);
        var axis = CameraProjectionMath.ProjectWorldPoint(setup, camera.Rig.GlobalPosition - camera.Rig.GlobalBasis.Z * 10);
        Check(Math.Abs(axis.PixelX - (.5 + .08) * ShiftW) < .01 && Math.Abs(axis.PixelY - (ShiftH / 2.0 + .146 * ShiftW)) < .01, "a shift moves the picture by its part of the width, with the signs of Blender");
        var ray = CameraProjectionMath.UnprojectPixelRayDirection(setup, 300, 200); var there = CameraProjectionMath.ProjectWorldPoint(setup, camera.Rig.GlobalPosition + ray * 7);
        Check(Math.Abs(there.PixelX - 300) < .05 && Math.Abs(there.PixelY - 200) < .05, "a pixel and its ray agree");
        var matrix = CameraProjectionMath.PerspectiveProjectionMatrix(setup); double w4 = -there.ViewSpace.Z, clipX = (matrix[0] * there.ViewSpace.X + matrix[2] * there.ViewSpace.Z) / w4, clipY = (matrix[5] * there.ViewSpace.Y + matrix[6] * there.ViewSpace.Z) / w4;
        Check(Math.Abs(clipX - there.NdcX) < 1e-4 && Math.Abs(clipY - there.NdcY) < 1e-4, "the exported matrix describes the same picture");
        if (!_pilot) TogglePilot(); SetTime(0); await Settle(); var known = camera.Rig.GlobalPosition + ray * 7; var onScreen = _editorCamera.ScreenPoint(known);
        Check(_editorCamera.PickRayNormal(onScreen).DistanceTo(ray) < .001 && _editorCamera.PickPosition(onScreen, (float)w4).DistanceTo(known) < .01, "clicks in the camera view meet what is under the pointer"); TogglePilot();
        Check(_editorCamera.Projection == Camera3D.ProjectionType.Perspective, "the working view has no shift");
        if (window)
        {
            foreach (var (px, py) in new[] { (260.0, 240.0), (2500.0, 1300.0), (1408.0, 792.0) })
            {
                var spot = AddObject("sphere", Vector3.Zero); spot.Data.Scale = new[] { .05f, .05f, .05f }; spot.Data.Appearance.ColorOverride = new float[] { 1, 1, 1 }; ApplyObjectAppearance(spot);
                SetTime(0); var middle = PlacementWorldBounds(spot).GetCenter(); var goal = camera.Rig.GlobalPosition + CameraProjectionMath.UnprojectPixelRayDirection(setup, px, py) * 6;
                spot.Data.Position = Array3(goal - middle); SetTime(0); var expected = CameraProjectionMath.ProjectWorldPoint(setup, PlacementWorldBounds(spot).GetCenter());
                await using var renderer = new FrameRenderer(this, new FrameRenderPlan { Directory = root, Width = ShiftW, Height = ShiftH, Fps = 24, Passes = new[] { "color" }, Png = false });
                var pixels = await renderer.PictureAsync(0, camera, CancellationToken.None); long count = 0, sumX = 0, sumY = 0; byte ground = pixels[1];
                for (int y = 0; y < ShiftH; y++) for (int x = 0; x < ShiftW; x++) if (Math.Abs(pixels[(y * ShiftW + x) * 3 + 1] - ground) > 25) { count++; sumX += x; sumY += y; }
                double atX = sumX / (double)Math.Max(1, count) + .5, atY = sumY / (double)Math.Max(1, count) + .5;
                GD.Print(FormattableString.Invariant($"FILM_CAMERA shift expected={expected.PixelX:0.00},{expected.PixelY:0.00} rendered={atX:0.00},{atY:0.00} pixels={count}"));
                Check(count > 50 && Math.Abs(atX - expected.PixelX) < 1 && Math.Abs(atY - expected.PixelY) < 1, $"a point at {px:0}, {py:0} is rendered within one pixel of its calculated place"); Select(spot); DeleteSelected(); SelectCamera(camera);
            }
        }
        string shiftFile = Path.Combine(root, "shift.goprevis"); SaveTo(shiftFile); LoadProjectFromPath(shiftFile); Check(_cameras[0].Rig.Shift.DistanceTo(new Vector2(-.08f, .146f)) < 1e-6, "the shift is saved with the project");

        string gltf = Path.Combine(root, "lens.gltf"); await WriteAnimatedSceneAsync(gltf); var states = JsonNode.Parse(File.ReadAllText(gltf))!["extras"]!["goprevis"]!["optics"]!.AsObject().First().Value![0]!["state"]!.AsArray().Select(v => v!.GetValue<double>()).ToArray();
        Check(states.Length == 6 && Math.Abs(states[4] + .08) < 1e-5 && Math.Abs(states[5] - .146) < 1e-5, "an animated scene carries the lens for Blender");

        // ---- For agents ----
        var edit = JsonNode.Parse("""{"operations":[{"op":"add_camera","id":"gate-000","name":"Gate","position":[0,2,8],"focalLength":26.94},{"op":"set_camera_optics","id":"gate-000","sensorWidth":24.89,"shiftY":0.146,"depthOfField":true,"aperture":2,"focusDistance":6}]}""")!.AsObject();
        edit["expectedRevision"] = McpDocumentRevision(); McpEdit(edit, CancellationToken.None); var gate = _cameras.First(c => c.Id == "gate-000");
        Check(gate.Rig.Shift.Y == .146f && Math.Abs(gate.Rig.SensorWidthMm - 24.89) < 1e-4 && gate.Rig.DepthOfField && gate.Rig.FocusDistance == 6, "an agent creates a camera with its sensor, shift and focus in one batch");

        // ---- Film frame rates ----
        NewSceneCore(); await Settle(); ChangeProjectFps(23.976); Check(_fps == 24000 / 1001.0 && _fpsChoice.GetItemText(_fpsChoice.Selected) == "23.976", "23.976 is the exact film rate 24000/1001");
        _durationField.Value = 60; SetTime(1000 / _fps); Check(_timeLabel.Text == "00:41:16", "its timecode counts 24 frames per second");
        string film = Path.Combine(root, "film.goprevis"); SaveTo(film); LoadProjectFromPath(film); Check(_fps == 24000 / 1001.0, "the film rate survives saving");
        if (window)
        {
            var result = await ExportShotAsync(new ShotExportSettings { OutputDirectory = Path.Combine(root, "film"), Width = 320, Height = 180, Fps = _fps, EndSeconds = 1, IncludeDepth = false, IncludePose = false, ExportPngSequence = false });
            Check(result.FrameCount == 24 && Math.Abs(result.Videos["color"].Fps - 24000 / 1001.0) < 1e-6, "the video has the exact rate");
            ApplyProjectSetup(new ProjectSetupData { Width = 9600, Height = 1200 });
            var wide = await ExportShotAsync(new ShotExportSettings { OutputDirectory = Path.Combine(root, "wide"), Width = 9600, Height = 1200, Fps = 24, EndSeconds = 1 / 24.0, IncludeDepth = false, IncludePose = false, ExportMp4 = false });
            using var picture = Image.LoadFromFile(Path.Combine(wide.Directory, "color", "000000.png")); Check(picture.GetSize() == new Vector2I(9600, 1200), "a picture wider than 8192 pixels is rendered");
        }

        // ---- Long scenes ----
        NewSceneCore(); await Settle(); _durationField.Value = 1500; Check(_duration == 1500 && _scrub.MaxValue == 1500 && Math.Abs(_animationTimeRange.End - 1500) < .01, "a scene can be longer than ten minutes");
        camera = _cameras[0]; UpsertLens(camera, 1400, 85); SetTime(1450); Check(Math.Abs(camera.Rig.FocalLengthMm - 85) < .01, "it is animated to its end");
        string longScene = Path.Combine(root, "long.goprevis"); SaveTo(longScene); LoadProjectFromPath(longScene); Check(_duration == 1500, "its length survives saving");
        if (window)
        {
            LoadProjectFromPath(ProjectSettings.GlobalizePath("res://examples/city-street-15s.goprevis")); await Settle(); camera = _cameras.First(c => c.Rig == _shot); SelectCamera(camera); SetTime(3);
            var person = _entries.Where(e => e.Node is RiggedActor).OrderBy(e => e.Node.GlobalPosition.DistanceTo(camera.Rig.GlobalPosition)).First();
            EditCameraOptics(data => { data.DepthOfField = true; data.Aperture = 1.4f; data.FocusTargetId = person.Data.Id; }); UpsertLens(camera, 3, 85); SetTime(3); _opticsExpanded = true; RefreshCameraOpticsInspector(); if (!_pilot) TogglePilot();
            await Settle(8); await DrawnFrame(); GetViewport().GetTexture().GetImage().SavePng(Path.Combine(root, "street.png")); TogglePilot();
        }
        GD.Print($"FILM_CAMERA_OK checks={checks} output={root}");
    }
}
