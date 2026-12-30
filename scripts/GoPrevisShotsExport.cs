using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis;

public sealed record CutExportResult(string Directory, IReadOnlyList<ShotExportResult> Shots, IReadOnlyList<string> Cuts, string EdlPath);

/// <summary>Files made from the shots: every shot with the edited film, the storyboard PDF and the edit decision list.</summary>
public partial class GoPrevisApp
{
    /// <summary>The part of the progress bar the running shot fills, and its name.</summary>
    (string Label, double From, double Length)? _exportPart;

    void OpenAllShotsExport()
    {
        if (_shots.Count == 0) { Status("The film has no shots yet. Make them in Cut from the cameras."); return; }
        RunSafeAsync(() => OpenShotExportAsync(AllShotsChoice), "Export shots");
    }
    void OpenShotExportFor(ShotData shot) => RunSafeAsync(() => OpenShotExportAsync(FirstShotChoice + _shots.IndexOf(shot)), "Export shot");

    /// <summary>
    /// Renders every shot into its own folder, joins the finished videos into the cut without encoding them again and writes the edit list.
    /// The colour video of each shot is also saved under the shot's name, which is how editing programs pair it with the edit list.
    /// </summary>
    public async Task<CutExportResult> ExportAllShotsAsync(ShotExportSettings baseSettings, CancellationToken cancellation = default)
    {
        var placed = PlacedShots(); if (placed.Count == 0) throw new InvalidOperationException("The project has no shots.");
        string root = Path.GetFullPath(baseSettings.OutputDirectory);
        if (Directory.Exists(root) || File.Exists(root)) throw new IOException("The export folder already exists. Choose a new folder.");
        Directory.CreateDirectory(root);
        var names = ShotFileNames(placed); var results = new List<ShotExportResult>(); var clips = new List<string>();
        double fps = baseSettings.Fps, total = Math.Max(.001, ShotSequence.Length(placed));
        try
        {
            foreach (var item in placed)
            {
                cancellation.ThrowIfCancellationRequested();
                _exportPart = ($"{item.Shot.Name} ({item.Index + 1} of {placed.Count}) · ", item.CutStart / total, item.Length / total);
                var settings = JsonSerializer.Deserialize<ShotExportSettings>(JsonSerializer.Serialize(baseSettings))!;
                settings.ExportAllCameras = false; settings.CameraId = ShotCamera(item.Shot).Id; settings.StateId = item.Shot.StateId; settings.StartSeconds = item.Start; settings.EndSeconds = item.End;
                settings.OutputDirectory = Path.Combine(root, names[item.Index]);
                results.Add(await ExportShotAsync(settings, cancellation));
                string color = Path.Combine(settings.OutputDirectory, "color.mp4");
                if (File.Exists(color)) File.Copy(color, Path.Combine(root, names[item.Index] + ".mp4"));
            }
        }
        finally { _exportPart = null; }
        var cuts = new List<string>();
        var problems = new List<string>(); string? mix = await WriteSoundMixAsync(placed.Select((item, i) => (item.Start, results[i].FrameCount / fps)).ToList(), problems, cancellation);
        try
        {
            if (mix != null) await WriteWavAsync(mix, Path.Combine(root, "cut.wav"), cancellation);
            if (baseSettings.ExportMp4)
                foreach (string pass in results[0].Videos.Keys)
                {
                    string cut = Path.Combine(root, pass == "color" ? "cut.mp4" : "cut-" + pass + ".mp4");
                    await ShotVideoEncoder.JoinAsync(results.Select(r => Path.Combine(r.Directory, pass + ".mp4")).ToArray(), cut, results.Sum(r => r.FrameCount), pass == "color" && mix != null ? SoundInput(mix) : null, cancellation);
                    cuts.Add(cut);
                }
        }
        finally { if (mix != null) TemporaryFiles.Remove(mix); }
        string edl = Path.Combine(root, "cut.edl"); WriteEdl(edl, fps);
        return new(root, results, cuts, edl);
    }

    /// <summary>A unique file name for every shot, made from its name.</summary>
    static string[] ShotFileNames(IReadOnlyList<PlacedShot> placed)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "cut" };
        return placed.Select(item =>
        {
            string name = SafeExportSlug(item.Shot.Name, "Shot-" + (item.Index + 1)), unique = name;
            for (int n = 2; !used.Add(unique); n++) unique = name + "-" + n;
            return unique;
        }).ToArray();
    }

    // ---- Edit decision list ----

    void ChooseEdlFile()
    {
        if (_shots.Count == 0) { Status("The film has no shots yet. Make them in Cut from the cameras."); return; }
        ChooseFile("Export edit list (EDL)", FileDialog.FileModeEnum.SaveFile, new[] { "*.edl;Edit decision list" }, path =>
        {
            if (!path.EndsWith(".edl", StringComparison.OrdinalIgnoreCase)) path += ".edl";
            WriteEdl(path, _fps); Status("Edit list saved to " + path);
        }, file: ProjectDisplayName + ".edl", purpose: "export");
    }

    void WriteEdl(string path, double fps)
    {
        var placed = PlacedShots(); var names = ShotFileNames(placed);
        File.WriteAllText(path, EdlWriter.Write(ProjectDisplayName, fps, placed.Select(item => new EdlWriter.Event(names[item.Index], names[item.Index] + ".mp4", 0,
            ShotSequence.Frames(item.Start, item.End, fps), string.Join(" · ", new[] { ShotCamera(item.Shot).Name, item.Shot.Notes }.Where(text => text != ""))))));
    }

    // ---- Storyboard ----

    void ChooseStoryboardFile()
    {
        if (_shots.Count == 0) { Status("The film has no shots yet. Make them in Cut from the cameras."); return; }
        ChooseFile("Export storyboard", FileDialog.FileModeEnum.SaveFile, new[] { "*.pdf;PDF document" }, path =>
        {
            if (!path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) path += ".pdf";
            RunSafeAsync(async () => { int pages = await ExportStoryboardAsync(path); Status($"Storyboard with {_shots.Count} shots on {pages} page(s) saved to {path}"); OS.ShellOpen(path); }, "Storyboard");
        }, file: ProjectDisplayName + " storyboard.pdf", purpose: "export");
    }

    sealed record StoryboardPanel(string Title, string Detail, string Notes, ImageTexture Picture);

    /// <summary>Renders the first frame of every shot, and the last one too when its camera moves, and lays them out on A4 pages.</summary>
    public async Task<int> ExportStoryboardAsync(string path, CancellationToken cancellation = default)
    {
        if (OperationRunning()) throw new InvalidOperationException("Wait until the running operation finishes.");
        if (DisplayServer.GetName() == "headless") throw new InvalidOperationException("The storyboard needs the graphics renderer.");
        SetPlaying(false); double original = _time; _exportBusy = true; RefreshHistoryControls();
        var panels = new List<StoryboardPanel>(); FrameRenderer? renderer = null;
        try
        {
            await FinishShotPicturesAsync();
            int width = ProjectAspect >= 1 ? 1280 : Math.Max(64, (int)Math.Round(640 * ProjectAspect) * 2), height = Math.Max(64, (int)Math.Round(width / ProjectAspect / 2) * 2);
            renderer = new FrameRenderer(this, new FrameRenderPlan { Directory = "", Width = width, Height = height, Fps = _fps, Passes = new[] { "color" }, Png = false });
            var placed = PlacedShots();
            foreach (var item in placed)
            {
                Status($"Storyboard · {item.Shot.Name} ({item.Index + 1} of {placed.Count})");
                var camera = ShotCamera(item.Shot);
                async Task<(ImageTexture Picture, Transform3D View, float Lens)> Frame(double time)
                {
                    var pixels = await renderer!.PictureAsync(time, camera, cancellation, item.Shot.StateId);
                    using var image = Image.CreateFromData(width, height, false, Image.Format.Rgb8, pixels);
                    return (ImageTexture.CreateFromImage(image), camera.Rig.ShotCamera.GlobalTransform, camera.Rig.FocalLengthMm);
                }
                var first = await Frame(item.Start); var last = await Frame(item.End - 1.0 / _fps);
                bool moves = !first.View.Origin.IsEqualApprox(last.View.Origin) || first.View.Basis.GetRotationQuaternion().AngleTo(last.View.Basis.GetRotationQuaternion()) > .002f || Math.Abs(first.Lens - last.Lens) > .01f;
                string detail = $"{camera.Name}{(item.Shot.StateId == "" ? "" : " · " + StateName(item.Shot.StateId))} · {first.Lens:0.#} mm · {item.Length:0.##} s · {StoryboardTimecode(item.CutStart)}";
                panels.Add(new(item.Shot.Name + (moves ? "  start" : ""), detail, item.Shot.Notes, first.Picture));
                if (moves) panels.Add(new(item.Shot.Name + "  end", $"{camera.Name} · {last.Lens:0.#} mm", "", last.Picture));
            }
            await renderer.DisposeAsync(); renderer = null;
            var pages = await DrawStoryboardPagesAsync(panels, ProjectDisplayName, $"{placed.Count} shots · {ShotSequence.Length(placed):0.##} s · {_fps:0.###} fps", cancellation);
            await Task.Run(() => PdfWriter.WritePictures(path, pages, ProjectDisplayName + " storyboard"), cancellation);
            return pages.Count;
        }
        finally
        {
            if (renderer != null) await renderer.DisposeAsync();
            _exportBusy = false; if (IsInsideTree()) { SetTime(original); RefreshHistoryControls(); }
        }
    }

    string StoryboardTimecode(double seconds) => EdlWriter.Timecode((long)Math.Round(seconds * _fps), FrameRates.Timebase(_fps));

    async Task<List<PdfWriter.Page>> DrawStoryboardPagesAsync(List<StoryboardPanel> panels, string title, string subtitle, CancellationToken cancellation)
    {
        var size = new Vector2I(2339, 1654); var font = GetThemeDefaultFont();
        var view = new SubViewport { Size = size, Disable3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled }; AddChild(view);
        var pages = new List<PdfWriter.Page>();
        try
        {
            var sheets = StoryboardSheet.Arrange(panels, font, size, ProjectAspect);
            for (int i = 0; i < sheets.Count; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                var sheet = new StoryboardSheet { Font = font, Rows = sheets[i], Title = title, Subtitle = subtitle, PageLabel = $"{i + 1} / {sheets.Count}", Size = size }; view.AddChild(sheet);
                view.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); await DrawnFrame();
                using var image = view.GetTexture().GetImage(); image.Convert(Image.Format.Rgb8);
                pages.Add(new(image.SaveJpgToBuffer(.92f), size.X, size.Y));
                view.RemoveChild(sheet); sheet.QueueFree();
            }
        }
        finally { view.QueueFree(); }
        return pages;
    }

    sealed partial class StoryboardSheet : Control
    {
        const int Margin = 90, Gap = 46, Top = 190, NameSize = 30, TextSize = 24;
        public sealed record Row(List<StoryboardPanel> Panels, Vector2 Picture, float CellWidth, int NotesSize, float NotesHeight);
        public required Font Font; public required List<Row> Rows; public string Title = "", Subtitle = "", PageLabel = "";

        static float Height(Row row) => row.Picture.Y + 88 + row.NotesHeight;

        /// <summary>Three panels in a row and as many rows on a page as fit. A row grows with its notes; the longest notes get smaller letters.</summary>
        public static List<List<Row>> Arrange(List<StoryboardPanel> panels, Font font, Vector2I page, float aspect)
        {
            float cell = (page.X - 2 * Margin - 2 * Gap) / 3f, space = page.Y - Top - Margin, pictureHeight = Math.Min(cell / aspect, space * .72f);
            var picture = new Vector2(pictureHeight * aspect, pictureHeight);
            var pages = new List<List<Row>>(); float used = float.PositiveInfinity;
            foreach (var group in panels.Chunk(3))
            {
                int size = TextSize; float Notes() => group.Max(p => p.Notes == "" ? 0 : font.GetMultilineStringSize(p.Notes, HorizontalAlignment.Left, cell, size).Y);
                while (size > 6 && Notes() > space - picture.Y - 88) size--;
                var row = new Row(group.ToList(), picture, cell, size, Notes());
                if (used + Height(row) > space) { pages.Add(new()); used = 0; }
                pages[^1].Add(row); used += Height(row) + Gap;
            }
            return pages;
        }

        public override void _Draw()
        {
            Color ink = new("1c1b22"), muted = new("6d6a78");
            DrawRect(new Rect2(Vector2.Zero, Size), Colors.White);
            DrawString(Font, new Vector2(Margin, 108), Title, HorizontalAlignment.Left, Size.X * .6f, 44, ink);
            DrawString(Font, new Vector2(Margin, 150), Subtitle, HorizontalAlignment.Left, Size.X * .6f, TextSize, muted);
            DrawString(Font, new Vector2(Size.X - Margin - 300, 108), PageLabel, HorizontalAlignment.Right, 300, TextSize, muted);
            float y = Top;
            foreach (var row in Rows)
            {
                for (int i = 0; i < row.Panels.Count; i++)
                {
                    var panel = row.Panels[i]; float x = Margin + i * (row.CellWidth + Gap);
                    var box = new Rect2(new Vector2(x, y), row.Picture);
                    DrawTextureRect(panel.Picture, box, false); DrawRect(box, new Color("a7a4b2"), false, 2);
                    DrawString(Font, new Vector2(x, box.End.Y + 38), panel.Title, HorizontalAlignment.Left, row.CellWidth, NameSize, ink);
                    DrawString(Font, new Vector2(x, box.End.Y + 72), panel.Detail, HorizontalAlignment.Left, row.CellWidth, TextSize, muted);
                    if (panel.Notes != "") DrawMultilineString(Font, new Vector2(x, box.End.Y + 80 + Font.GetAscent(row.NotesSize)), panel.Notes, HorizontalAlignment.Left, row.CellWidth, row.NotesSize, -1, ink);
                }
                y += Height(row) + Gap;
            }
        }
    }
}
