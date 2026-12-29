using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    sealed class AnimatedExportJob
    {
        public string Id { get; } = Guid.NewGuid().ToString("N");
        public required string Path { get; init; }
        public string State { get; set; } = "running";
        public string Message { get; set; } = "Preparing scene";
        public int Progress { get; set; }
        public object Describe() => new { jobId=Id, state=State, progress=Progress, path=Path, message=Message };
    }
    AnimatedExportJob? _animatedExportJob;
    static string BlenderPathSetting => ProjectSettings.GlobalizePath("user://settings/blender-path.txt");
    string? ConfiguredBlender()
    {
        string? preferred=File.Exists(BlenderPathSetting)?File.ReadAllText(BlenderPathSetting).Trim():null;
        return BlenderSceneExporter.FindExecutable(preferred);
    }

    void ConfigureAnimatedExportMenu(PopupMenu fileMenu)
    {
        var formats=new PopupMenu {Name="AnimatedSceneFormats"};
        formats.AddItem("Blender scene (.blend)…",0);
        formats.AddItem("Binary glTF (.glb)…",1);
        formats.AddItem("glTF (.gltf)…",2);
        formats.AddSeparator();
        formats.AddItem("Locate Blender…",3);
        formats.IdPressed+=id=>
        {
            if(OperationRunning())return;
            if(id==3){ChooseBlenderExecutable(path=>Status("Blender executable saved: "+path));return;}
            string ext=id switch {0=>".blend",1=>".glb",_=>".gltf"};
            if(ext==".blend" && ConfiguredBlender()==null)
            {
                ChooseBlenderExecutable(path=>ChooseAnimatedExportPath(ext,path));
            }
            else ChooseAnimatedExportPath(ext,ext==".blend"?ConfiguredBlender():null);
        };
        fileMenu.AddSubmenuNodeItem("Export animated 3D scene",formats);
    }
    void ChooseBlenderExecutable(Action<string> next)
    {
        string binary=OperatingSystem.IsWindows()?"blender.exe":"blender";
        ChooseFile("Locate Blender 4.5 or newer",FileDialog.FileModeEnum.OpenFile,
            new[]{binary+" ; Blender executable"},selected=>
            {
                string path=Path.GetFullPath(selected);
                if(!File.Exists(path)||!string.Equals(Path.GetFileName(path),binary,StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("Select the Blender executable.");
                Directory.CreateDirectory(Path.GetDirectoryName(BlenderPathSetting)!);
                File.WriteAllText(BlenderPathSetting,path);
                next(path);
            });
    }
    void ChooseAnimatedExportPath(string ext,string? blender)
    {
        string name=ext==".blend"?"Blender scene":"Animated glTF scene";
        ChooseFile("Export animated 3D scene",FileDialog.FileModeEnum.SaveFile,new[]{"*"+ext+" ; "+name},file=>
        {
            if(!file.EndsWith(ext,StringComparison.OrdinalIgnoreCase))file+=ext;
            RunSafeAsync(()=>WriteAnimatedSceneAsync(file,blender,overwrite:true),"Animated scene export");
        });
        if(!string.IsNullOrWhiteSpace(_projectPath))_fileDialog.CurrentDir=Path.GetDirectoryName(_projectPath)!;
        _fileDialog.CurrentFile=ProjectDisplayName+ext;
        _fileDialog.GetLineEdit().SelectAll();
    }

    // Conventional export uses the full timeline even when preview playback loops a work area.
    Task WriteAnimatedSceneAsync(string outputPath,string? blenderExecutable=null,bool overwrite=false,CancellationToken cancellation=default)
    {
        if(IsBusy||_projectTransitionActive)throw new InvalidOperationException("Finish the current operation before starting an export.");
        string path=Path.GetFullPath(outputPath);
        string extension=Path.GetExtension(path).ToLowerInvariant();
        if(extension is not (".blend" or ".glb" or ".gltf"))throw new ArgumentException("Choose a .blend, .glb or .gltf file.");
        string directory=Path.GetDirectoryName(path)!;
        if(!Directory.Exists(directory))throw new DirectoryNotFoundException("The export folder does not exist.");
        if(!overwrite&&File.Exists(path))throw new IOException("Choose an unused output filename.");
        if(extension==".blend")
        {
            blenderExecutable??=ConfiguredBlender();
            if(blenderExecutable==null)throw new FileNotFoundException("Blender is required for .blend. Locate it from File → Export animated 3D scene → Blender scene, or export GLB.");
        }
        var job=new AnimatedExportJob {Path=path};
        _animatedExportJob=job;
        return ExecuteAnimatedExportAsync(job,extension,blenderExecutable,overwrite,cancellation);
    }

    async Task ExecuteAnimatedExportAsync(AnimatedExportJob job,string ext,string? blender,bool overwrite,CancellationToken cancellation)
    {
        string stage=Path.Combine(Path.GetDirectoryName(job.Path)!,".goprevis-3d-"+Guid.NewGuid().ToString("N"));
        int frames=Math.Max(1,checked((int)Math.Ceiling(_duration*_fps-1e-8)));
        double originalTime=_time;
        bool wasPlaying=_playing;
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        _exportCancellation=cancel;
        _exportBusy=true;
        _dirtyTrackingSuspended++;
        void Progress(string message,int percent)
        {
            job.Message=message;job.Progress=percent;
            if(_shotExportProgressDialog?.Visible==true)
            {
                _shotExportProgressText.Text=message;
                _shotExportProgress.Value=percent;
            }
        }
        try
        {
            SetPlaying(false);RefreshHistoryControls();
            if(DisplayServer.GetName()!="headless")
            {
                if(_shotExportProgressDialog==null)BuildShotExportDialog();
                _shotExportProgressDialog!.Title="Exporting animated 3D scene";
                _shotExportProgressDialog.GetOkButton().Disabled=false;
                _shotExportCurtain!.Show();_shotExportCurtain.GrabFocus();
                _shotExportProgressDialog.PopupCentered(new Vector2I(490,150));
            }
            Progress("Preparing geometry, rigs and cameras…",0);
            await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            cancel.Token.ThrowIfCancellationRequested();
            Directory.CreateDirectory(stage);
            string baseGlb=Path.Combine(stage,"geometry.glb");
            string result=Path.Combine(stage,"shot"+ext);
            string animated=ext==".blend"?Path.Combine(stage,"shot.glb"):result;
            SetTime(0);
            using (var geometry=BuildAnimatedExportGeometry(ProjectAspect))
            {
                geometry.BuildBaseGlb(baseGlb);
                using var writer=new AnimatedGltfWriter(baseGlb,_fps,_duration,ProjectResolution.X,ProjectResolution.Y);
                geometry.Bind(writer);
                var slice=Stopwatch.StartNew();
                for(int i=0;i<frames;i++)
                {
                    cancel.Token.ThrowIfCancellationRequested();
                    double t=i/(double)_fps;
                    SetTime(t);
                    writer.BeginFrame((float)t);
                    geometry.Sample(writer);
                    if(slice.ElapsedMilliseconds>=32||i+1==frames)
                    {
                        Progress($"Sampling frame {i+1} of {frames}",(i+1)*78/frames);
                        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                        slice.Restart();
                    }
                }
                Progress("Writing animated glTF…",80);
                await Task.Run(()=>writer.Complete(animated,cancel.Token),cancel.Token);
            }
            if(ext==".blend")
            {
                Progress("Blender is packing the scene and animation…",90);
                await BlenderSceneExporter.ConvertAsync(blender!,animated,result,cancel.Token);
            }
            cancel.Token.ThrowIfCancellationRequested();
            File.Move(result,job.Path,overwrite);
            job.State="completed";
            Progress($"Exported {frames} frames to {Path.GetFileName(job.Path)}",100);
            Status(job.Message);
        }
        catch(OperationCanceledException)
        {
            job.State="cancelled";job.Message="Animated scene export cancelled.";
            Status(job.Message);
        }
        catch(Exception e)
        {
            job.State="failed";job.Message=e.Message;
            throw;
        }
        finally
        {
            try
            {
                SetTime(originalTime);
                if(_shotExportProgressDialog!=null)
                {
                    _shotExportProgressDialog.Hide();
                    _shotExportProgressDialog.Title="Exporting shot";
                    _shotExportCurtain?.Hide();
                }
            }
            finally
            {
                _exportBusy=false;_exportCancellation=null;_dirtyTrackingSuspended--;
                SetPlaying(wasPlaying);RefreshHistoryControls();
                if(Directory.Exists(stage))
                {
                    try {Directory.Delete(stage,true);}
                    catch(IOException e){GD.PushWarning("Could not clean export staging files: "+e.Message);}
                }
            }
        }
    }

    JsonObject McpStartAnimatedExport(JsonObject args)
    {
        RequireMcpProjectRevision(args);
        string path=McpText(args,"path");
        if(!Path.IsPathFullyQualified(path)||path.StartsWith(@"\\",StringComparison.Ordinal)||path.StartsWith("//",StringComparison.Ordinal)
            ||OperatingSystem.IsWindows()&&path.AsSpan(2).Contains(':'))throw new ArgumentException("Choose an absolute local output path.");
        Task task=WriteAnimatedSceneAsync(path);
        _=ReportMcpAnimatedExportFailure(task);
        return McpResult(_animatedExportJob!.Describe());
    }
    async Task ReportMcpAnimatedExportFailure(Task task)
    {
        try { await task; }
        catch(Exception ex){Status("Animated scene export failed: "+ex.Message);}
    }
    JsonObject McpAnimatedExportStatus(JsonObject args,bool cancel)
    {
        if(_animatedExportJob==null||McpText(args,"jobId")!=_animatedExportJob.Id)
            throw new ArgumentException("Unknown export job. Use the jobId returned by export_animated_scene.");
        if(cancel&&_animatedExportJob.State=="running")_exportCancellation?.Cancel();
        return McpResult(_animatedExportJob.Describe());
    }
}
