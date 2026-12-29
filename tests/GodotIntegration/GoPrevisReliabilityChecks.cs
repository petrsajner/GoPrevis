using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    async Task RunReliabilityChecksAndQuit()
    {
        try { await RunReliabilityChecks(); GetTree().Quit(0); }
        catch (Exception error) { GD.PushError("RELIABILITY_FAILED " + error); GetTree().Quit(1); }
    }

    /// <summary>Files that disappear, damaged files, failed imports and exact control passes.</summary>
    async Task RunReliabilityChecks()
    {
        int checks = 0;
        void Check(bool value, string message) { Require(value, "Reliability: " + message); checks++; GD.Print("PASS Reliability: " + message); }
        async Task Settle(int frames = 4) { for (int i = 0; i < frames; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        string root = Path.GetFullPath(ProjectSettings.GlobalizePath("res://output/reliability-checks/run-" + Guid.NewGuid().ToString("N")[..10]));
        string sources = Path.Combine(root, "sources"); Directory.CreateDirectory(sources);
        string Source(string name) => Path.Combine(sources, name);
        Entry Named(string name) => _entries.Single(e => e.Data.Name == name);
        bool HasModel(string name) => Named(name).ModelProblem == null && Descendants(Named(name).Node).OfType<MeshInstance3D>().Any(m => (m.Layers & 1u) != 0);

        // ---- Sources that disappear ----
        void WriteGltf(string file, string node, float size)
        {
            string bin = Path.ChangeExtension(file, ".bin");
            using (var writer = new BinaryWriter(File.Create(bin))) foreach (float v in new[] { 0, 0, 0, size, 0, 0, 0, size, 0 }) writer.Write(v);
            File.WriteAllText(file, $$"""
                {"asset":{"version":"2.0"},"scene":0,"scenes":[{"nodes":[0]}],"nodes":[{"name":"{{node}}","mesh":0}],
                 "meshes":[{"primitives":[{"attributes":{"POSITION":0} }]}],"buffers":[{"uri":"{{Path.GetFileName(bin)}}","byteLength":36}],
                 "bufferViews":[{"buffer":0,"byteOffset":0,"byteLength":36}],
                 "accessors":[{"bufferView":0,"componentType":5126,"count":3,"type":"VEC3","min":[0,0,0],"max":[{{size}},{{size}},0]}]}
                """);
        }
        NewSceneCore();
        File.Copy(ContentCatalog.MaterializeSource(ContentCatalog.Find("animal-husky")!), Source("dog.glb"));
        File.Copy(MotionCatalog.MaterializeSource(MotionCatalog.Find("human-walk-gesture")!), Source("walk.bvh"));
        WriteGltf(Source("sign.gltf"), "Sign", 1);
        using (var pixels = Image.CreateEmpty(8, 8, false, Image.Format.Rgb8)) { pixels.Fill(Colors.Red); pixels.SavePng(Source("plate.png")); pixels.SavePng(Source("paint.png")); }
        foreach (string file in new[] { "dog.glb", "sign.gltf" }) RestoreObject(new ObjectData { Kind = "imported", Name = Path.GetFileNameWithoutExtension(file), ModelPath = Source(file) }, "");
        InitializeNativeClip(Named("dog"));
        var walker = AddObject("actor", new Vector3(2, 0, 0), "Walker"); AppendMotion(walker, Source("walk.bvh"), .01f);
        var sign = Named("sign");
        string part = sign.Node.GetPathTo(Descendants(sign.Node).OfType<MeshInstance3D>().First(m => m.Mesh != null)).ToString();
        sign.Data.Appearance.PartOverrides = new() { new PartOverrideData { PartPath = part, AlbedoTexturePath = Source("paint.png") } }; ApplyObjectAppearance(sign);
        _cameras[0].Reference = new CameraReferenceData { Path = Source("plate.png"), Enabled = true };
        PropertyCurveRuntime.Upsert(Named("dog").Data.PropertyAnimation.Channels["Transform.Position.X"] = new(), 1, 3);

        string project = Path.Combine(root, "Shot.goprevis"), assets = Path.Combine(root, "Shot.assets");
        SaveTo(project); int bundled = Directory.GetFiles(assets).Length;
        SaveTo(project); Check(Directory.GetFiles(assets).Length == bundled && bundled == 5, $"saving again adds no duplicate files ({bundled})");
        Directory.Move(sources, sources + "-gone");
        PushUndo(); AddObject("box", Vector3.One, "After delete"); SaveTo(project);
        Check(JsonSerializer.Deserialize<ProjectData>(File.ReadAllText(project))!.Objects.Any(o => o.Name == "After delete") && Directory.GetFiles(assets).Length == bundled,
            "a project saves from its bundled copies after the original files are deleted");
        Check(MissingFiles().Count == 0, "bundled copies stand in for deleted originals, nothing is reported missing");
        PushUndo(); DeleteSelectedByName("dog"); PushUndo(); DeleteSelectedByName("Walker"); Undo(); Undo();
        Check(HasModel("dog") && ((RiggedActor)Named("Walker").Node).MotionTrackClipCount == 1, "Undo rebuilds a deleted model and motion from the bundled copies");
        string copy = Path.Combine(root, "elsewhere", "Copy.goprevis"); Directory.CreateDirectory(Path.GetDirectoryName(copy)!); SaveTo(copy); LoadProjectFromPath(copy);
        Check(HasModel("dog") && HasModel("sign") && MissingFiles().Count == 0 && !_projectDirty, "Save As elsewhere carries every file along and reopens clean");
        void DeleteSelectedByName(string name) { var entry = Named(name); _entries.Remove(entry); _objectAppearanceStates.Remove(entry.Data.Id, out _); _world.RemoveChild(entry.Node); entry.Node.QueueFree(); Select(null); }

        // ---- A project without its files ----
        SaveTo(project); LoadProjectFromPath(project);
        string gone = Path.Combine(root, "moved"); Directory.CreateDirectory(gone);
        var stored = JsonSerializer.Deserialize<ProjectData>(File.ReadAllText(project))!;
        foreach (string file in Directory.GetFiles(assets)) File.Move(file, Path.Combine(gone, Path.GetFileName(file)));
        var before = JsonSerializer.Serialize(Snapshot());
        NewSceneCore(); string empty = Path.Combine(root, "empty"); Directory.CreateDirectory(empty);
        LoadProjectFromPath(project); await Settle();
        Check(_entries.Count == stored.Objects.Count && Named("dog").ModelProblem != null && Named("sign").ModelProblem != null && _entries.Any(e => e.Data.Name == "After delete"),
            "a project opens when its files are missing and keeps every object");
        Check(JsonSerializer.Serialize(Snapshot()) == before && !_projectDirty, "opening without files changes nothing in the project");
        Check(MissingFiles().Count == 5 && _missingDialog!.Visible && _missingList!.ItemCount == 5, "the dialog lists all five missing files");
        if (DisplayServer.GetName() != "headless") Check(new[] { _missingChoose!, _missingSearch!, _missingRetry! }.All(b => b.IsVisibleInTree() && b.GetGlobalRect().End.Y <= _missingDialog!.GetOkButton().GetGlobalRect().Position.Y && b.GetGlobalRect().End.X <= _missingDialog.Size.X), "every button of the dialog is visible");
        if (DisplayServer.GetName() != "headless") { await DrawnFrame(); GetViewport().GetTexture().GetImage().SavePng(Path.Combine(root, "missing-files.png")); }
        for (double t = 0; t < _duration; t += _duration / 4) SetTime(t);
        Select(Named("dog")); UpdateSelection(); FrameSelected(); await Settle();
        Check(Named("dog").Node.Position.IsFinite(), "a stand-in can be animated, selected and framed");
        SaveTo(project); LoadProjectFromPath(project);
        Check(JsonSerializer.Serialize(Snapshot()) == before && File.ReadAllText(project).Contains("Shot.assets/", StringComparison.Ordinal), "saving with missing files keeps their references, clips and keys");
        PushUndo(); Named("Walker").Data.MotionClips[0].Start = .5; RebuildTrack(Named("Walker"));
        Check(Named("Walker").Data.MotionClips.Count == 1, "a clip without its file can still be edited"); Undo();
        SelectEntries(new[] { Named("dog") }, ""); DuplicateSelected();
        Check(_entries.Count(e => e.ModelProblem != null) == 3, "a stand-in can be duplicated"); Undo();

        string dogFile = Path.Combine(gone, Path.GetFileName(stored.Objects.Single(o => o.Name == "dog").ModelPath!)), renamed = Path.Combine(root, "renamed", "deep"); Directory.CreateDirectory(renamed);
        File.Move(dogFile, Path.Combine(renamed, "dog.glb")); int history = _undo.Count;
        await SearchMissingFilesAsync(empty); Check(MissingFiles().Count == 5 && _undo.Count == history, "a folder without the files changes nothing");
        await SearchMissingFilesAsync(Path.Combine(root, "renamed"));
        Check(HasModel("dog") && Named("dog").NativeTrack != null && Named("dog").Data.MotionClips.Count == 1 && MissingFiles().Count == 4, "a folder search finds a renamed model by the name of its object");
        Undo(); Check(Named("dog").ModelProblem != null, "Undo takes the found file back"); Redo(); Check(HasModel("dog"), "Redo loads it again");
        foreach (string file in Directory.GetFiles(gone)) File.Move(file, Path.Combine(assets, Path.GetFileName(file)));
        RelinkFiles(new Dictionary<string, string>()); await Settle();
        Check(MissingFiles().Count == 0 && HasModel("sign") && ((RiggedActor)Named("Walker").Node).MotionTrackClipCount == 1 && !_missingDialog!.Visible, "files that return to their place load with Check again");
        SaveTo(project); LoadProjectFromPath(project); Check(HasModel("dog") && MissingFiles().Count == 0, "found files are bundled by the next save");

        // Two objects share one file; replacing it for one must not change the other.
        Directory.CreateDirectory(sources); WriteGltf(Source("first.gltf"), "First", 1); WriteGltf(Source("second.gltf"), "Second", 5);
        NewSceneCore(); foreach (string name in new[] { "Left", "Right" }) RestoreObject(new ObjectData { Kind = "imported", Name = name, ModelPath = Source("first.gltf") }, "");
        string shared = Path.Combine(root, "Shared.goprevis"); SaveTo(shared); LoadProjectFromPath(shared);
        var swap = SnapshotObject(Named("Left")); swap.ModelPath = Source("second.gltf");
        var old = Named("Left"); _entries.Remove(old); _world.RemoveChild(old.Node); old.Node.QueueFree(); RestoreObject(swap, "");
        SaveTo(shared); LoadProjectFromPath(shared);
        float Width(string name) => PropFactory.CalculateBounds(Named(name).Node).Size.X;
        Check(Math.Abs(Width("Left") - 5) < .01 && Math.Abs(Width("Right") - 1) < .01, "saving a replaced model leaves other users of the old file alone");

        // ---- Damaged files ----
        string damaged = Path.Combine(root, "Damaged.goprevis"); NewSceneCore();
        File.WriteAllText(Source("bad.glb"), "not a model"); File.WriteAllText(Source("bad.bvh"), "not a motion"); File.WriteAllText(Source("bad.png"), "not an image");
        File.Copy(MotionCatalog.MaterializeSource(MotionCatalog.Find("human-walk-gesture")!), Source("good.bvh"));
        var broken = new ProjectData { Duration = 8 };
        broken.Objects.Add(new() { Kind = "imported", Name = "Bad model", ModelPath = "sources/bad.glb" });
        broken.Objects.Add(new() { Kind = "actor", Name = "Actor", MotionClips = new() {
            new() { Name = "bad", MotionPath = "sources/bad.bvh", Duration = 1, SourceScale = .01f }, new() { Name = "good", MotionPath = "sources/good.bvh", Start = 1, Duration = 1, SourceScale = .01f } } });
        broken.Objects.Add(new() { Kind = "box", Name = "Box", Appearance = new() { PartOverrides = new() { new() { PartPath = "Mesh", AlbedoTexturePath = "sources/bad.png" } } } });
        File.WriteAllText(damaged, JsonSerializer.Serialize(broken)); LoadProjectFromPath(damaged);
        Check(_entries.Count == 3 && ((RiggedActor)Named("Actor").Node).MotionTrackClipCount == 1 && MissingFiles().Count(f => f.Problem != null) >= 2, "damaged files are reported and everything else loads, including the healthy clip");

        // ---- Failed imports ----
        NewSceneCore(); PushUndo(); AddObject("box", Vector3.Zero, "Undone"); Undo();
        int worldChildren = _world.GetChildCount();
        void Rejected(string file, Action import) { _message.Hide(); try { import(); } catch (Exception ex) when (ex is InvalidDataException or FormatException) { return; } Require(false, file + " was accepted"); }
        Rejected("bad.bvh", () => ImportMotionClip(Source("bad.bvh"), .01f));
        ImportModel(); _fileDialog.EmitSignal(FileDialog.SignalName.FileSelected, Source("bad.glb"));
        Check(_message.Visible && _entries.Count == 0 && _world.GetChildCount() == worldChildren && _redo.Count == 1, "a failed import reports the error and leaves the scene and Redo alone"); _message.Hide();
        ImportModel(); _fileDialog.EmitSignal(FileDialog.SignalName.FileSelected, Source("first.gltf"));
        Check(_entries.Count == 1 && _redo.Count == 0, "a working import adds the model"); Undo(); Check(_entries.Count == 0, "Undo removes the imported model");
        ImportMotion(); _fileDialog.EmitSignal(FileDialog.SignalName.FileSelected, Source("good.bvh"));
        Check(_entries.Single().Data.MotionClips.Count == 1, "a motion import creates its actor"); Undo(); Check(_entries.Count == 0, "Undo removes the actor and its motion in one step");

        // ---- Scene archive (capturing the posed preview needs the renderer) ----
        if (DisplayServer.GetName() != "headless")
        {
        File.WriteAllBytes(Source("prop.glb"), File.ReadAllBytes(ContentCatalog.MaterializeSource(ContentCatalog.Find("animal-husky")!)));
        RestoreObject(new ObjectData { Kind = "imported", Name = "prop", ModelPath = Source("prop.glb") }, "");
        string pack = Path.Combine(root, "Scene.goprevispack"); SaveTo(pack); File.Delete(Source("prop.glb")); string packCache = Path.Combine(ArchiveCache, "assets");
        if (Directory.Exists(packCache)) Directory.Delete(packCache, true);
        SaveTo(pack); Check(MissingFiles().Count == 0 && HasModel("prop"), "an archive saves again after the original file is deleted");
        LoadProjectFromPath(pack); Check(HasModel("prop"), "the archive reopens with its model");
        RestoreObject(new ObjectData { Kind = "imported", Name = "Lost", ModelPath = Path.Combine(root, "nowhere", "lost.glb") }, "", standIn: true);
        SaveTo(pack); LoadProjectFromPath(pack);
        Check(HasModel("prop") && Named("Lost").ModelProblem != null && Path.GetFileName(MissingFiles().Single().Path) == "lost.glb", "an archive keeps an object whose file is missing");
        }

        // ---- Cameras, playback, saving while busy ----
        ShowCategory("Cameras"); string[] Cards() => _cameraStripButtons.Select(c => c.Card.Text[2..].Split("  ·")[0]).ToArray();
        AddCameraFromView(false); AddCameraFromView(false); Check(Cards().SequenceEqual(_cameras.Select(c => c.Name)), "new cameras appear in the camera list");
        LoadProjectFromPath(project); await Settle();
        Check(Cards().SequenceEqual(_cameras.Select(c => c.Name)), "opening another project replaces the camera list");
        foreach (var card in _cameraStripButtons.Select(c => c.Card).ToArray()) if (IsInstanceValid(card)) card.EmitSignal(BaseButton.SignalName.Pressed);
        Check(_selectedCamera == _cameras[^1], "every camera card selects its camera");
        AddCameraFromView(false); Undo(); Check(Cards().SequenceEqual(_cameras.Select(c => c.Name)), "Undo updates the camera list");

        SetTime(_duration); SetPlaying(true); Check(_playing && _time == 0, "Play at the end of the shot starts from the beginning");
        SetPlaying(false); SetTime(_duration / 2); SetPlaying(true); Check(Math.Abs(_time - _duration / 2) < .001, "Play in the middle continues from there"); SetPlaying(false);

        AddObject("box", Vector3.Zero, "Saved later"); _exportBusy = true;
        _UnhandledInput(new InputEventKey { Pressed = true, CtrlPressed = true, Keycode = Key.S }); string told = _status.Text; bool waited = !File.ReadAllText(project).Contains("Saved later");
        _exportBusy = false; await Settle();
        Check(waited && told.Contains("will be saved") && File.ReadAllText(project).Contains("Saved later"), "Ctrl+S during an export says so and saves when the export ends");
        _exportBusy = true; OpenProject(); Check(_status.Text.Contains("exporting"), "other commands say why they are not available during an export"); _exportBusy = false;

        // ---- Undo and auto-save ----
        Select(Named("Saved later")); int undoBefore = _undo.Count; _speed.Value = 2; _loop.ButtonPressed = !_loop.ButtonPressed;
        Check(_undo.Count == undoBefore + 2, "speed and loop of an object without clips are Undo steps");
        RefreshProjectDirtyState(); long version = _documentStore.ContentVersion; Named("Saved later").Data.Speed = 3; RefreshProjectDirtyState();
        Check(_documentStore.ContentVersion > version && _projectDirty, "auto-save notices an edit without an Undo step");
        ChangeProjectFps(_fps == 25 ? 30 : 25); Check(Math.Abs(_clipStart.Step - 1.0 / _fps) < 1e-9 && Math.Abs(_pathKeyTime.Step - 1.0 / _fps) < 1e-9, "time fields follow the frame rate");

        // ---- Exact control passes ----
        if (DisplayServer.GetName() != "headless") checks += await RunExactPassChecks(Path.Combine(root, "passes"));
        NewSceneCore();
        GD.Print("RELIABILITY_OK checks=" + checks + " output=" + root);
    }

    async Task<int> RunExactPassChecks(string folder)
    {
        int checks = 0;
        void Check(bool value, string message) { Require(value, "Exact passes: " + message); checks++; GD.Print("PASS Exact passes: " + message); }
        NewSceneCore();
        // Many small objects test many mask colours; the Null must not take one.
        AddNullHelper();
        for (int i = 0; i < 40; i++) { var box = AddObject("box", new Vector3(-4 + i % 10 * .9f, i / 10 * 1.1f, -5), "Box " + i); box.Data.Scale = new[] { .3f, .3f, .3f }; box.Node.Scale = Vector3.One * .3f; }
        var camera = _cameras[0]; camera.BasePosition = new Vector3(0, 2, 5); camera.BaseRotation = Vector3.Zero; camera.Animation = new(); camera.LensKeys = new(); camera.Rig.ClearKeys(); SetTime(0);
        var result = await ExportShotAsync(new ShotExportSettings
        {
            OutputDirectory = folder, Width = 960, Height = 540, Fps = 24, EndSeconds = 1 / 24.0, ExportMp4 = false, IncludeSegmentation = true, IncludeNormal = true, IncludePose = false, CameraId = camera.Id, DepthNear = 1, DepthFar = 20
        });
        using var manifest = JsonDocument.Parse(File.ReadAllText(result.ManifestPath));
        var legend = manifest.RootElement.GetProperty("segmentationLegend").EnumerateArray().Select(e => e.GetProperty("hex").GetString()!).ToHashSet();
        using var mask = Image.LoadFromFile(Path.Combine(result.Directory, "segmentation", "000000.png"));
        using var depth = Image.LoadFromFile(Path.Combine(result.Directory, "depth", "000000.png"));
        using var normal = Image.LoadFromFile(Path.Combine(result.Directory, "normal", "000000.png"));
        var seen = new HashSet<string>(); int foreign = 0, covered = 0, depthError = 0, normalError = 0, facing = 0;
        var view = camera.Rig.ShotCamera; float tan = Mathf.Tan(Mathf.DegToRad(view.Fov) / 2);
        for (int y = 0; y < mask.GetHeight(); y++)
            for (int x = 0; x < mask.GetWidth(); x++)
            {
                var pixel = mask.GetPixel(x, y); if (pixel.R8 + pixel.G8 + pixel.B8 == 0) continue;
                covered++; string hex = "#" + pixel.ToHtml(false).ToUpperInvariant();
                if (!legend.Contains(hex)) { foreign++; continue; }
                seen.Add(hex);
                var n = normal.GetPixel(x, y);
                if (n.B8 < 254) continue; // Only faces that look straight at the camera have one known depth.
                facing++; normalError = Math.Max(normalError, Math.Max(Math.Abs(n.R8 - 128), Math.Abs(n.G8 - 128)));
                double z = double.MaxValue; foreach (var entry in _entries.Where(e => e.Data.Kind == "box").Take(1)) z = 5 - (PropFactory.CalculateBounds(entry.Node).End.Z * entry.Node.Scale.Z + entry.Node.Position.Z);
                depthError = Math.Max(depthError, Math.Abs(depth.GetPixel(x, y).R8 - (int)Math.Round((20 - z) / 19 * 255)));
            }
        GD.Print($"covered={covered} foreign={foreign} seen={seen.Count} facing={facing} depthError={depthError} normalError={normalError}");
        Check(covered > 1000 && foreign == 0 && seen.Count == 40, "every pixel of the mask has exactly the colour of its legend entry");
        Check(facing > 500 && normalError <= 1, "normals of faces towards the camera are exact");
        Check(depthError <= 1, "depth values match the measured distance");
        var (_, shared) = SegmentationColors(); Check(shared.Count == 40, "a Null takes no colour in any export");

        string frame = Path.Combine(folder, "still.png"), notes = Path.ChangeExtension(frame, ".json"); File.WriteAllText(notes, "{\"mine\":true}");
        await RenderFrame(frame); Check(File.ReadAllText(notes) == "{\"mine\":true}" && File.Exists(Path.ChangeExtension(frame, ".goprevis.json")), "exporting a frame leaves a file of the user's alone");
        return checks;
    }
}
