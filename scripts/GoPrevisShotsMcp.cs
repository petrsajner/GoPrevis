using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis;

/// <summary>The cut for agents: single shots, what the user sees, pictures of the whole film and its export.</summary>
public partial class GoPrevisApp
{
    // ---- Editing ----

    static ShotData StagedShot(ProjectData doc, string id) => doc.Shots.FirstOrDefault(s => s.Id == id) ?? throw new ArgumentException("Unknown shot: " + id + ". get_scene lists the shots with their IDs.");

    /// <summary>One change of one shot. The other shots stay as they are.</summary>
    /// <returns>What the agent should know about the result.</returns>
    static JsonObject? StageShot(ProjectData doc, string kind, string id, JsonObject op)
    {
        string? Known(string key)
        {
            string? value = op[key]?.GetValue<string>(); if (key == "stateId" && value == "scene") value = "";
            if (string.IsNullOrEmpty(value)) return key == "stateId" ? value : null;
            bool found = key == "cameraId" ? doc.Cameras.Any(c => c.Id == value) : doc.States.Any(s => s.Id == value);
            return found ? value : throw new ArgumentException($"Unknown {(key == "cameraId" ? "camera" : "state")} for a shot: {value}");
        }
        void Unused(string shotId) { if (doc.Shots.Any(s => s.Id == shotId)) throw new ArgumentException("There already is a shot with the ID " + shotId + ". Use edit_shot to change it."); }
        double frame = 1 / Math.Max(.001, doc.Fps);
        ShotData shot;
        switch (kind)
        {
            case "add_shot":
                AiId(id); Unused(id); double from = doc.Shots.Count > 0 && doc.Shots[^1].End < doc.Duration - frame ? doc.Shots[^1].End : 0;
                shot = new ShotData { Id = id, Name = ShotSequence.NextName(doc.Shots), Start = from, End = doc.Duration }; doc.Shots.Add(shot); break;
            case "edit_shot": shot = StagedShot(doc, id); break;
            case "split_shot":
                var first = StagedShot(doc, id); double time = Math.Round(McpNumber(op, "time") * doc.Fps) / doc.Fps;
                if (time < first.Start + frame * .5 || time > first.End - frame * .5) throw new ArgumentException(FormattableString.Invariant($"The time {time:0.###} s is not inside {first.Name}, which films {first.Start:0.###}–{first.End:0.###} s of the scene."));
                shot = first.Copy(); shot.Id = op["newId"]?.GetValue<string>() is { Length: > 0 } given ? given : Guid.NewGuid().ToString("N"); AiId(shot.Id); Unused(shot.Id);
                shot.Name = ShotSequence.NextName(doc.Shots); shot.Notes = ""; shot.Start = time; first.End = time; doc.Shots.Insert(doc.Shots.IndexOf(first) + 1, shot); break;
            case "remove_shot": doc.Shots.Remove(StagedShot(doc, id)); return null;
            default: throw new ArgumentException("Unknown shot operation: " + kind);
        }
        if (op["name"]?.GetValue<string>() is { } name) shot.Name = name;
        if (op["notes"]?.GetValue<string>() is { } notes) shot.Notes = notes;
        if (Known("cameraId") is { } camera) shot.CameraId = camera;
        if (Known("stateId") is { } state) shot.StateId = state;
        if (op.ContainsKey("start")) shot.Start = McpNumber(op, "start");
        if (op.ContainsKey("end")) shot.End = McpNumber(op, "end");
        if (shot.End <= shot.Start) throw new ArgumentException(FormattableString.Invariant($"{shot.Name} must end after it starts ({shot.Start:0.###}–{shot.End:0.###} s)."));
        if (op["place"]?.GetValue<int>() is { } place) { doc.Shots.Remove(shot); doc.Shots.Insert(Math.Clamp(place - 1, 0, doc.Shots.Count), shot); }
        var result = new JsonObject { ["op"] = kind, ["id"] = shot.Id, ["name"] = shot.Name, ["place"] = doc.Shots.IndexOf(shot) + 1, ["start"] = shot.Start, ["end"] = shot.End };
        if (shot.End > doc.Duration + frame * .5) result["note"] = FormattableString.Invariant($"The scene ends at {doc.Duration:0.###} s, so the film shows only the part that exists. set_shot changes the length of the scene.");
        return result;
    }

    /// <summary>A removed camera leaves its shots without one. The agent learns which.</summary>
    static JsonObject? ShotsWithoutCamera(ProjectData doc, string cameraId) => doc.Shots.Where(s => s.CameraId == cameraId).Select(s => s.Id).ToArray() is { Length: > 0 } left
        ? new JsonObject { ["op"] = "remove_item", ["id"] = cameraId, ["note"] = "Shots of the cut were filmed by this camera. Give them another one with edit_shot.", ["shots"] = new JsonArray(left.Select(s => (JsonNode?)s).ToArray()) } : null;

    // ---- Which shot is meant ----

    /// <summary>The shot named by shotId or the one that plays at filmTime, with the scene time in it; null when neither is given.</summary>
    (PlacedShot Shot, double Time)? McpShot(JsonObject args)
    {
        string? id = args["shotId"]?.GetValue<string>(); bool film = args["filmTime"] != null; if (string.IsNullOrEmpty(id) && !film) return null;
        if (id != null && film) throw new ArgumentException("Give shotId or filmTime, not both.");
        var placed = PlacedShots();
        if (film)
        {
            double time = McpNumber(args, "filmTime"), length = ShotSequence.Length(placed); if (placed.Count == 0) throw new ArgumentException("The project has no shots yet. add_shot makes one.");
            if (time < 0 || time > length + 1e-6) throw new ArgumentException(FormattableString.Invariant($"The film lasts {length:0.###} s."));
            var playing = placed.LastOrDefault(p => p.CutStart <= time + 1e-6, placed[0]); return (playing, Math.Min(playing.Start + time - playing.CutStart, playing.End - 1 / _fps));
        }
        int index = placed.FindIndex(p => p.Shot.Id == id); if (index < 0) throw new ArgumentException("Unknown shot: " + id + ". get_scene lists the shots with their IDs.");
        return (placed[index], args["time"]?.GetValue<double>() ?? FrameInShot(placed[index], .5));
    }
    /// <summary>A whole frame of a shot; 0 is the first one, 1 the last one.</summary>
    double FrameInShot(PlacedShot shot, double part) => shot.Start + Math.Round((ShotSequence.Frames(shot.Start, shot.End, _fps) - 1) * part) / _fps;

    string DescribeShotFrame(PlacedShot item, double time) => FormattableString.Invariant($"{item.Index + 1} {item.Shot.Name} · {ShotCamera(item.Shot).Name}{(item.Shot.StateId == "" ? "" : " · " + StateName(item.Shot.StateId))} · scene {time:0.###} s · film {item.CutStart + time - item.Start:0.###} s");

    // ---- What the user sees ----

    JsonObject McpWorkspace(JsonObject args)
    {
        string? asked = args["workspace"]?.GetValue<string>(), workspace = asked == null ? null : WorkspaceName(asked) ?? throw new ArgumentException("The workspaces are " + string.Join(", ", Workspaces.Select(w => w.Name)) + ".");
        string? picture = args["cameraPicture"]?.GetValue<string>() ?? (asked?.Equals("Camera", StringComparison.OrdinalIgnoreCase) == true ? "Large" : null);
        if (picture != null) picture = CameraPictures.FirstOrDefault(p => p.Equals(picture, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException("The camera picture is " + string.Join(", ", CameraPictures) + ".");
        string? source = args["pictureSource"]?.GetValue<string>(); bool? film = source == null ? null : source.Equals("Film", StringComparison.OrdinalIgnoreCase) ? true : source.Equals("Camera", StringComparison.OrdinalIgnoreCase) ? false : throw new ArgumentException("The picture shows Camera or Film.");
        if (film == true && _shots.Count == 0) throw new ArgumentException("There are no shots yet, so the film has no picture. Make them with edit_shots, or use pictureSource Camera.");
        var shot = McpShot(args); double? time = args["time"] == null && args["filmTime"] == null ? null : shot?.Time ?? McpNumber(args, "time");
        if (workspace == null && shot == null && time == null && picture == null && film == null) throw new ArgumentException("Say what to show: workspace, cameraPicture, pictureSource, shotId, filmTime or time.");
        if (time is { } at) AiTime(at, _duration, "Playhead");
        StopHistoryPlayback(); if (picture != null || film != null) ChooseCameraPicture(picture ?? (UiPrefs.MonitorOpen ? CameraPicture : "Small"), film);
        if (shot is { } chosen)
        {
            double show = time ?? (ShotHolds(chosen.Shot.Shot, _time) ? _time : chosen.Shot.Start);
            if (workspace == "Animate") { GoToShot(chosen.Shot.Shot, show); AnimateShot(chosen.Shot.Shot); }
            else { if (workspace != null) ApplyWorkspacePreset(workspace); if (CutMode) LookThroughCamera(); GoToShot(chosen.Shot.Shot, show); }
        }
        else { if (workspace != null) ApplyWorkspacePreset(workspace); if (time is { } moment) { SetTime(moment); if (CutMode) FollowCut(); } }
        return McpResult(new { workspace = _workspacePreset, cameraPicture = CameraPicture, pictureSource = FilmPicture ? "Film" : "Camera", currentShotId = CurrentShot?.Id, activeCameraId = ActiveCameraId, selectedId = McpSelection, time = _time, revision = McpDocumentRevision() });
    }

    // ---- Pictures of the film ----

    /// <summary>Pictures of shots through their own cameras and states, on sheets of up to 24. The caption says what is where.</summary>
    async Task<List<AiPreviewImage>> CaptureCutSheets(IReadOnlyList<PlacedShot> shots, int frames, int cell, CancellationToken cancellation)
    {
        int height = Math.Max(2, (int)Math.Round(cell / ProjectAspect)), columns = frames >= 4 ? frames : 4 / frames * frames, perSheet = Math.Max(1, 24 / columns) * columns;
        var sheets = new List<AiPreviewImage>(); var images = new List<Image>(); var captions = new List<string>();
        var view = new SubViewport { Size = new Vector2I(cell, height), World3D = _sceneViewport.World3D, RenderTargetUpdateMode = SubViewport.UpdateMode.Once, PositionalShadowAtlasSize = 2048, Msaa3D = Viewport.Msaa.Msaa2X }; AddChild(view);
        void Finish()
        {
            if (images.Count == 0) return;
            sheets.Add(new($"Shots of the cut, {Math.Min(columns, images.Count)} pictures in a row, left to right, then down" + (frames > 1 ? $"; {frames} for each shot in time order" : "") + ":\n" + string.Join("\n", captions), ImageSheet(images, columns)));
            foreach (var image in images) image.Dispose(); images.Clear(); captions.Clear();
        }
        try
        {
            var camera = new Camera3D { Current = true, CullMask = 1 }; view.AddChild(camera);
            foreach (var item in shots)
                for (int i = 0; i < frames; i++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    var rig = ShotCamera(item.Shot).Rig; double time = FrameInShot(item, frames == 1 ? .5 : i / (frames - 1.0));
                    _sceneView = new(item.Shot.StateId, ShotCamera(item.Shot).Id, null); SetTime(time);
                    rig.CopyLensTo(camera); camera.GlobalTransform = rig.ShotCamera.GlobalTransform;
                    using (var focus = CaptureFocus(view, camera, rig)) images.Add(await CaptureShotImage(view, cancellation));
                    captions.Add(DescribeShotFrame(item, time)); if (images.Count == perSheet) Finish();
                }
            Finish(); return sheets;
        }
        finally { foreach (var image in images) image.Dispose(); view.QueueFree(); _sceneView = null; }
    }
    static string ImageSheet(IReadOnlyList<Image> frames, int columns)
    {
        int width = frames[0].GetWidth(), height = frames[0].GetHeight(); columns = Math.Min(columns, frames.Count);
        using var sheet = Image.CreateEmpty(width * columns, height * ((frames.Count + columns - 1) / columns), false, Image.Format.Rgba8); sheet.Fill(new Color("1d1d23"));
        for (int i = 0; i < frames.Count; i++) { if (frames[i].GetFormat() != Image.Format.Rgba8) frames[i].Convert(Image.Format.Rgba8); sheet.BlitRect(frames[i], new Rect2I(0, 0, width, height), new Vector2I(i % columns * width, i / columns * height)); }
        return "data:image/png;base64," + Convert.ToBase64String(sheet.SavePngToBuffer());
    }

    async Task<JsonObject> McpPreviewCut(JsonObject args, CancellationToken cancellation)
    {
        if (DisplayServer.GetName() == "headless") throw new InvalidOperationException("Pictures of the cut need the graphics renderer.");
        if (_propertyEditBefore != null) throw new InvalidOperationException("Finish the current property edit before previewing the cut.");
        var placed = PlacedShots(); if (placed.Count == 0) throw new ArgumentException("The project has no shots yet. add_shot makes one.");
        if (args["shotIds"] is JsonArray { Count: > 0 } ids)
        {
            var wanted = ids.Select(n => n?.GetValue<string>() ?? "").ToList(); if (wanted.FirstOrDefault(id => placed.All(p => p.Shot.Id != id)) is { } unknown) throw new ArgumentException("Unknown shot: " + unknown + ".");
            placed = placed.Where(p => wanted.Contains(p.Shot.Id)).ToList();
        }
        int frames = args["framesPerShot"]?.GetValue<int>() ?? 1, cell = args["width"]?.GetValue<int>() ?? 320; if (frames < 1 || cell < 2) throw new ArgumentException("framesPerShot and width must be positive.");
        double previous = _time; bool playing = _playing; _mcpPreviewBusy = true;
        try
        {
            StopHistoryPlayback(); var content = new JsonArray(); const string prefix = "data:image/png;base64,";
            foreach (var sheet in await CaptureCutSheets(placed, frames, cell, cancellation))
            {
                content.Add(new JsonObject { ["type"] = "image", ["mimeType"] = "image/png", ["data"] = sheet.DataUrl[prefix.Length..] });
                content.Add(new JsonObject { ["type"] = "text", ["text"] = sheet.Caption });
            }
            return new JsonObject { ["content"] = content };
        }
        finally { SetTime(previous); _mcpPreviewBusy = false; if (playing) SetPlaying(true); }
    }

    // ---- Export ----

    AnimatedExportJob? _cutExportJob;

    JsonObject McpStartCutExport(JsonObject args)
    {
        RequireMcpProjectRevision(args); if (IsBusy || _projectTransitionActive) throw new InvalidOperationException("Finish the current operation before starting an export.");
        if (_shots.Count == 0) throw new ArgumentException("The project has no shots yet. add_shot makes one.");
        string format = args["format"]?.GetValue<string>() ?? "film", path = RequireAbsoluteLocalDirectory(McpText(args, "path"), "path");
        if (format is not ("film" or "storyboard" or "edl")) throw new ArgumentException("format is film, storyboard or edl.");
        if (format != "edl" && DisplayServer.GetName() == "headless") throw new InvalidOperationException("This export needs the graphics renderer.");
        if (Path.GetDirectoryName(path) is { } parent && !Directory.Exists(parent)) throw new DirectoryNotFoundException("The folder does not exist: " + parent);
        if (File.Exists(path) || Directory.Exists(path)) throw new IOException("Choose an unused " + (format == "film" ? "folder: " : "filename: ") + path);
        ShotExportSettings? settings = null;
        if (format == "film")
        {
            var (passes, depth16) = ParseBatchPasses(args["passes"], false);
            settings = new()
            {
                OutputDirectory = path, Width = args["width"]?.GetValue<int>() ?? ProjectResolution.X, Height = args["height"]?.GetValue<int>() ?? ProjectResolution.Y, Fps = McpRate(args, "fps") ?? _fps, StartSeconds = 0, EndSeconds = _duration,
                ExportMp4 = true, ExportPngSequence = args["exportPng"]?.GetValue<bool>() ?? false, Depth16Bit = depth16,
                IncludeColor = passes.Contains("color"), IncludeDepth = passes.Contains("depth"), IncludePose = passes.Contains("pose"), IncludeNormal = passes.Contains("normal"), IncludeSegmentation = passes.Contains("segmentation")
            };
            settings.Validate(_duration);
        }
        var job = new AnimatedExportJob { Path = path, Message = "Preparing the shots" }; _animatedExportJob = job; _ = RunCutExport(job, format, settings);
        return McpResult(job.Describe());
    }
    async Task RunCutExport(AnimatedExportJob job, string format, ShotExportSettings? settings)
    {
        using var cancel = new CancellationTokenSource(); bool window = DisplayServer.GetName() != "headless", film = format == "film";
        try
        {
            if (!film) job.Message = format == "edl" ? "Writing the edit list" : "Drawing the storyboard";
            if (film)
            {
                _cutExportJob = job; _exportCancellation = cancel; if (_shotExportProgressDialog == null) BuildShotExportDialog();
                _shotExportCurtain!.Show(); _shotExportCurtain.GrabFocus(); _shotExportProgressDialog!.GetOkButton().Disabled = false; _shotExportProgress.Value = 0; _shotExportProgressDialog.PopupCentered(new Vector2I(490, 150));
                var cut = await ExportAllShotsAsync(settings!, cancel.Token);
                job.Message = $"Exported {cut.Shots.Count} shots and the film: " + string.Join(", ", cut.Cuts.Append(cut.EdlPath).Select(Path.GetFileName)) + ShotExportSoundNote();
            }
            else if (format == "storyboard") { _exportCancellation = cancel; job.Message = $"Storyboard with {_shots.Count} shots on {await ExportStoryboardAsync(job.Path, cancel.Token)} page(s)"; }
            else { WriteEdl(job.Path, _fps); job.Message = $"Edit list with {_shots.Count} shots"; }
            job.Progress = 100; job.State = "completed"; Status(job.Message + " · " + job.Path);
        }
        catch (OperationCanceledException) { job.State = "cancelled"; job.Message = "Export cancelled. The shots finished before that stay in the folder."; Status(job.Message); }
        catch (Exception error) { job.State = "failed"; job.Message = error.Message; Status("Export failed: " + error.Message); }
        finally { _cutExportJob = null; _exportCancellation = null; if (window && film) { _shotExportProgressDialog?.Hide(); _shotExportCurtain?.Hide(); } }
    }
}
