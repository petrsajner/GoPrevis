using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    /// <summary>Set while frames are rendered for files: time changes evaluate the scene only, not the editor panels.</summary>
    bool _renderingFrames;

    /// <summary>What to render. The Export shot dialog, all shots, the storyboard and render_batch use the same renderer.</summary>
    sealed record FrameRenderPlan
    {
        public required string Directory { get; init; }
        public required int Width { get; init; }
        public required int Height { get; init; }
        public required double Fps { get; init; }
        public required IReadOnlyList<string> Passes { get; init; }
        public bool Png { get; init; } = true;
        public bool Mp4 { get; init; }
        public bool Depth16 { get; init; }
        public float DepthNear { get; init; } = .05f;
        public float DepthFar { get; init; } = 30;
        public bool NativeRigs { get; init; }
        public float PoseTolerance { get; init; } = .18f;
        public string AspectFit { get; init; } = "keep_width";
        /// <summary>The scene state to render; null is the one shown in the editor.</summary>
        public string? StateId { get; init; }
        /// <summary>Objects left out of the pictures.</summary>
        public IReadOnlySet<string>? Hidden { get; init; }
        /// <summary>FFmpeg input with the sound of the colour video.</summary>
        public IReadOnlyList<string>? Sound { get; init; }
        public IReadOnlyList<(Node Root, Color Color)> MaskObjects { get; init; } = Array.Empty<(Node, Color)>();
    }

    sealed record RenderedFile(string Path, string Pass, string Format, int Width, int Height);

    /// <summary>
    /// Renders the passes of one frame after another. The picture comes from one drawn frame; the other passes only
    /// change materials, so they are drawn right after it. Files are compressed on worker threads and videos encoded meanwhile.
    /// </summary>
    sealed class FrameRenderer : IAsyncDisposable
    {
        readonly GoPrevisApp _app;
        readonly FrameRenderPlan _plan;
        readonly FrameFileWriter _files;
        readonly Dictionary<string, ShotVideoStream> _videos = new(StringComparer.Ordinal);
        readonly PoseActorSample[] _humans;
        readonly NativePoseActorSample[] _native;
        readonly DisplayServer.VSyncMode _vsync;
        readonly SubViewport.UpdateMode _sceneMode, _previewMode;
        SubViewport? _surface, _data;
        Camera3D? _surfaceCamera, _dataCamera;
        ControlPassRenderer? _surfacePasses, _dataPasses;
        LensFocusEffect? _focus;
        bool _disposed;

        public Camera3D Camera => (_surfaceCamera ?? _dataCamera)!;
        public CameraProjectionMath.CameraSetup Setup { get; private set; }

        public FrameRenderer(GoPrevisApp app, FrameRenderPlan plan)
        {
            _app = app; _plan = plan; _files = new(plan.Width, plan.Height);
            _humans = app._entries.Where(e => e.Node is RiggedActor).Select(e => new PoseActorSample(e.Data.Id, e.Data.Name, (RiggedActor)e.Node)).ToArray();
            _native = plan.NativeRigs ? app._entries.Where(e => e.NativeTrack != null).Select(e => new NativePoseActorSample(e.Data.Id, e.Data.Name, e.NativeTrack!.ModelRoot as Node3D ?? e.Node)).ToArray() : Array.Empty<NativePoseActorSample>();
            foreach (string pass in plan.Passes)
                if (plan.Png || pass == "pose") System.IO.Directory.CreateDirectory(Path.Combine(plan.Directory, pass));
            _vsync = DisplayServer.WindowGetVsyncMode(); _sceneMode = app._sceneViewport.RenderTargetUpdateMode; _previewMode = app._previewViewport.RenderTargetUpdateMode;
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
            app._sceneViewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled; app._previewViewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
            app._renderingFrames = true;
        }

        bool Has(string pass) => _plan.Passes.Contains(pass);

        (SubViewport, Camera3D, ControlPassRenderer) OpenView(bool smoothEdges)
        {
            var view = new SubViewport
            {
                Size = new Vector2I(Setup.RenderWidth, Setup.RenderHeight), World3D = _app._sceneViewport.World3D, RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled,
                PositionalShadowAtlasSize = smoothEdges ? 2048 : ControlPassRenderer.ShadowAtlasSize, Msaa3D = smoothEdges ? Viewport.Msaa.Msaa4X : Viewport.Msaa.Disabled
            };
            _app.AddChild(view);
            var camera = new Camera3D { Current = true, CullMask = 1 }; view.AddChild(camera);
            return (view, camera, new ControlPassRenderer(_app._world, camera, _plan.DepthNear, _plan.DepthFar) { SceneIsFixed = true });
        }

        void OpenSurface()
        {
            (_surface, _surfaceCamera, _surfacePasses) = OpenView(true);
            _surfaceCamera.CullMask |= LensFocusEffect.CaptureLayer; _focus = new(_surface.FindWorld3D(), LensFocusEffect.CaptureLayer, 420);
        }

        static byte[] Pixels(SubViewport view)
        {
            using var image = view.GetTexture().GetImage();
            if (image == null || image.IsEmpty()) throw new IOException("The renderer returned an empty frame.");
            if (image.GetSize() != view.Size) throw new IOException($"The graphics card rendered {image.GetWidth()} × {image.GetHeight()} instead of {view.Size.X} × {view.Size.Y} pixels. Choose a smaller resolution.");
            image.Convert(Image.Format.Rgb8);
            return image.GetData();
        }

        /// <summary>Renders the scene at one time through one camera and queues its files.</summary>
        /// <param name="sample">Runs after the camera is placed and before anything is drawn.</param>
        public async Task<List<RenderedFile>> RenderAsync(double time, int number, CameraEntry shot, CancellationToken cancellation, Action? sample = null)
        {
            cancellation.ThrowIfCancellationRequested();
            var app = _app; app._sceneView = new(_plan.StateId, shot.Id, _plan.Hidden); app.SetTime(time);
            Setup = CameraProjectionMath.ResolveCameraSetup(shot.Rig.ShotCamera, shot.Rig.FocalLengthMm, _plan.Width, _plan.Height, app.ProjectAspect, _plan.AspectFit, shot.Rig.SensorWidthMm, shot.Rig.Shift);
            bool surface = Has("color") || Has("normal"), data = Has("segmentation") || Has("depth") || Has("pose");
            if (surface && _surface == null) OpenSurface();
            if (data && _data == null) (_data, _dataCamera, _dataPasses) = OpenView(false);
            if (_surfaceCamera != null) CameraProjectionMath.ApplyToCaptureCamera(_surfaceCamera, Setup);
            if (_dataCamera != null) CameraProjectionMath.ApplyToCaptureCamera(_dataCamera, Setup);
            sample?.Invoke();

            var files = new List<RenderedFile>();
            string name = number.ToString("D6");
            bool drawn = false;
            async Task<byte[]> Draw(SubViewport view, Action? begin, Action? end)
            {
                cancellation.ThrowIfCancellationRequested();
                begin?.Invoke();
                try
                {
                    view.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
                    if (drawn) RenderingServer.ForceDraw(false);
                    else { await app.ToSignal(app.GetTree(), SceneTree.SignalName.ProcessFrame); await app.DrawnFrame(); drawn = true; }
                    return Pixels(view);
                }
                finally { end?.Invoke(); }
            }
            async Task Save(string pass, byte[] rgb, bool png = true)
            {
                var setup = Setup;
                var framed = CameraProjectionMath.ApplyLetterboxIfNeeded(rgb, setup);
                if (_plan.Png && png)
                {
                    string path = Path.Combine(_plan.Directory, pass, name + ".png");
                    await _files.AddAsync(() => Png16BitWriter.WriteRgb8(path, setup.OutputWidth, setup.OutputHeight, framed), cancellation);
                    files.Add(new(path, pass, "png", setup.OutputWidth, setup.OutputHeight));
                }
                if (_plan.Mp4)
                {
                    if (!_videos.TryGetValue(pass, out var video)) _videos[pass] = video = ShotVideoStream.Open(Path.Combine(_plan.Directory, pass + ".mp4"), _plan.Fps, _plan.Width, _plan.Height, pass == "color" ? _plan.Sound : null);
                    await video.AddAsync(framed, cancellation);
                }
            }

            if (Has("color")) await Save("color", await Draw(_surface!, () => _focus!.Update(shot.Rig), () => _focus!.Update(shot.Rig, false)));
            if (Has("normal")) await Save("normal", await Draw(_surface!, _surfacePasses!.BeginNormalPass, _surfacePasses!.EndNormalPass));
            if (Has("segmentation")) await Save("segmentation", await Draw(_data!, () => _dataPasses!.BeginSegmentationPass(_plan.MaskObjects), _dataPasses!.EndSegmentationPass));
            if (Has("depth") || Has("pose"))
            {
                bool depth16 = Has("depth") && _plan.Depth16 && _plan.Png;
                var depth = await Draw(_data!, depth16 ? _dataPasses!.BeginDepth16Pass : _dataPasses!.BeginDepthPass, _dataPasses!.EndDepthPass);
                if (depth16)
                {
                    var setup = Setup; string path = Path.Combine(_plan.Directory, "depth", name + ".png");
                    await _files.AddAsync(() =>
                    {
                        ControlPassRenderer.UnpackDepth16(depth, out var precise, out _);
                        Png16BitWriter.WriteGrayscale16(path, setup.OutputWidth, setup.OutputHeight, CameraProjectionMath.ApplyLetterbox16IfNeeded(precise, setup));
                    }, cancellation);
                    files.Add(new(path, "depth", "png16", setup.OutputWidth, setup.OutputHeight));
                    if (_plan.Mp4) await Save("depth", await Task.Run(() => { ControlPassRenderer.UnpackDepth16(depth, out _, out var grey); return grey; }, cancellation), png: false);
                }
                else if (Has("depth")) await Save("depth", depth);
                if (Has("pose"))
                {
                    var pose = _dataPasses!.RenderPose(_humans, depth, time, _native, _plan.PoseTolerance);
                    await Save("pose", pose.Pixels);
                    string json = Path.Combine(_plan.Directory, "pose", name + ".json");
                    await _files.AddAsync(() => File.WriteAllText(json, JsonSerializer.Serialize(pose.Annotation, app._json)), cancellation);
                    files.Add(new(json, "pose", "json", Setup.OutputWidth, Setup.OutputHeight));
                }
            }
            return files;
        }

        /// <summary>Renders only the clean picture and returns its RGB pixels.</summary>
        public async Task<byte[]> PictureAsync(double time, CameraEntry shot, CancellationToken cancellation, string? stateId = null)
        {
            cancellation.ThrowIfCancellationRequested();
            _app._sceneView = new(stateId ?? _plan.StateId, shot.Id, _plan.Hidden); _app.SetTime(time);
            Setup = CameraProjectionMath.ResolveCameraSetup(shot.Rig.ShotCamera, shot.Rig.FocalLengthMm, _plan.Width, _plan.Height, _app.ProjectAspect, _plan.AspectFit, shot.Rig.SensorWidthMm, shot.Rig.Shift);
            if (_surface == null) OpenSurface();
            CameraProjectionMath.ApplyToCaptureCamera(_surfaceCamera!, Setup);
            _focus!.Update(shot.Rig);
            _surface!.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
            await _app.ToSignal(_app.GetTree(), SceneTree.SignalName.ProcessFrame); await _app.DrawnFrame();
            return CameraProjectionMath.ApplyLetterboxIfNeeded(Pixels(_surface), Setup);
        }

        /// <summary>Waits for the queued files, so everything reported so far is on the disk.</summary>
        public Task FlushAsync() => _files.FlushAsync();

        /// <summary>Finishes the files and the videos. The result names every encoded pass.</summary>
        public async Task<Dictionary<string, VideoProbeInfo>> FinishAsync(CancellationToken cancellation)
        {
            await _files.FlushAsync();
            var videos = new Dictionary<string, VideoProbeInfo>();
            foreach (string pass in _plan.Passes)
                if (_videos.TryGetValue(pass, out var video)) videos[pass] = await video.FinishAsync(cancellation);
            return videos;
        }

        public async ValueTask DisposeAsync()
        {
            if (_disposed) return; _disposed = true;
            _focus?.Dispose(); _surfacePasses?.Dispose(); _dataPasses?.Dispose(); _surface?.QueueFree(); _data?.QueueFree();
            _app._renderingFrames = false; _app._sceneView = null;
            if (IsInstanceValid(_app._sceneViewport)) { _app._sceneViewport.RenderTargetUpdateMode = _sceneMode; _app._previewViewport.RenderTargetUpdateMode = _previewMode; }
            DisplayServer.WindowSetVsyncMode(_vsync);
            try { await _files.FlushAsync(); } catch (Exception ex) { GD.PushWarning("Some exported frames were not written: " + ex.Message); }
            _files.Dispose();
            foreach (var video in _videos.Values) await video.DisposeAsync();
        }
    }
}
