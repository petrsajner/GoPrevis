using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis;

public sealed record ShotExportResult(string Directory,int FrameCount,IReadOnlyDictionary<string,VideoProbeInfo> Videos,string ManifestPath);

public partial class GoPrevisApp
{
    bool _exportBusy;
    CancellationTokenSource? _exportCancellation;
    ConfirmationDialog? _shotExportDialog;
    AcceptDialog? _shotExportProgressDialog;
    FileDialog? _shotExportFolderDialog;
    LineEdit _shotExportFolder=null!,_shotExportName=null!;
    OptionButton _shotExportFormat=null!,_shotExportResolution=null!,_shotExportFps=null!,_shotExportPoseLayout=null!,_shotExportCamera=null!,_shotExportRange=null!;
    CheckButton _shotExportColor=null!,_shotExportDepth=null!,_shotExportPose=null!,_shotExportNormal=null!,_shotExportSegmentation=null!,_shotExportDepth16=null!;
    SpinBox _shotExportDepthNear=null!,_shotExportDepthFar=null!;
    Label _shotExportSummary=null!,_shotExportProgressText=null!;
    ProgressBar _shotExportProgress=null!;
    ColorRect? _shotExportCurtain;

    /// <summary>Range entries after the full scene and the work area: the whole cut, then one entry for each shot.</summary>
    const int AllShotsChoice=50,FirstShotChoice=100;
    void OpenShotExport()=>RunSafeAsync(()=>OpenShotExportAsync(),"Export shot");
    async Task OpenShotExportAsync(int? range=null)
    {
        if(OperationRunning())return;
        bool first=_shotExportDialog==null;if(first)BuildShotExportDialog();
        _shotExportName.Text=string.IsNullOrEmpty(_projectPath)?"Shot":Path.GetFileNameWithoutExtension(_projectPath);
        _shotExportResolution.SetItemText(0,"Project · "+ProjectResolution.X+" × "+ProjectResolution.Y);_shotExportResolution.Select(0);if(first&&ExportPresets.Last is {} last)ApplyExportPreset(last);
        SelectFps(_shotExportFps,_fps," fps");
        _shotExportPoseLayout.Select(_entries.Any(e=>e.NativeTrack!=null)?1:0);
        _shotExportCamera.Clear();
        int activeCameraIndex=0;
        for(int i=0;i<_cameras.Count;i++){_shotExportCamera.AddItem(_cameras[i].Name,i);if(_cameras[i].Id==ActiveCameraId)activeCameraIndex=i;}
        if(_cameras.Count>1)_shotExportCamera.AddItem("All cameras ("+_cameras.Count+")",-1);
        _shotExportCamera.Select(activeCameraIndex);
        _shotExportRange.SetItemText(0,"Full shot · 0–"+_duration.ToString("0.##")+" s");
        _shotExportRange.SetItemText(1,_workArea.Enabled?"Work area · "+_workArea.Start.ToString("0.##")+"–"+_workArea.End.ToString("0.##")+" s":"Work area (not active)");
        _shotExportRange.SetItemDisabled(1,!_workArea.Enabled);
        while(_shotExportRange.ItemCount>2)_shotExportRange.RemoveItem(2);
        var shots=PlacedShots();
        if(shots.Count>0)_shotExportRange.AddItem($"All shots and the cut · {shots.Count} · {ShotSequence.Length(shots):0.##} s",AllShotsChoice);
        foreach(var item in shots)_shotExportRange.AddItem($"{item.Shot.Name} · {ShotCamera(item.Shot).Name} · {item.Start:0.##}–{item.End:0.##} s",FirstShotChoice+item.Index);
        _shotExportRange.Select(range is int id?Math.Max(0,_shotExportRange.GetItemIndex(id)):_workArea.Enabled?1:0);
        UpdateShotExportSummary();_shotExportDialog!.Size=new Vector2I(560,680);
        // Let wrapped labels measure at the actual dialog width before showing
        // the window, otherwise their zero-width initial height can fill a screen.
        for(int i=0;i<2;i++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
        if(!IsInsideTree()||_aiShuttingDown)return;
        _shotExportDialog.Size=new Vector2I(560,680);_shotExportDialog.PopupCentered(new Vector2I(560,680));
        for(int i=0;i<2;i++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
        if(!IsInsideTree()||_aiShuttingDown)return;
        _shotExportDialog.WrapControls=false;_shotExportDialog.Size=new Vector2I(560,680);_shotExportDialog.MoveToCenter();
    }
    void ApplyShotExportPreset(string preset)
    {
        if(_shotExportFormat==null)return;
        switch(preset)
        {
            case "QuickPreview":
                _shotExportFormat.Select(1); // MP4 videos
                _shotExportResolution.Select(1); // Half resolution
                _shotExportColor.ButtonPressed=true;
                _shotExportDepth.ButtonPressed=false;
                _shotExportPose.ButtonPressed=false;
                _shotExportNormal.ButtonPressed=false;
                _shotExportSegmentation.ButtonPressed=false;
                _shotExportDepth16.ButtonPressed=false;
                break;
            case "AiControlPack":
                _shotExportFormat.Select(0); // MP4 + PNG sequences
                _shotExportResolution.Select(0); // Project resolution
                _shotExportColor.ButtonPressed=true;
                _shotExportDepth.ButtonPressed=true;
                _shotExportPose.ButtonPressed=true;
                _shotExportNormal.ButtonPressed=false;
                _shotExportSegmentation.ButtonPressed=false;
                _shotExportDepth16.ButtonPressed=true;
                break;
            case "FullFivePass":
                _shotExportFormat.Select(0); // MP4 + PNG sequences
                _shotExportResolution.Select(0); // Project resolution
                _shotExportColor.ButtonPressed=true;
                _shotExportDepth.ButtonPressed=true;
                _shotExportPose.ButtonPressed=true;
                _shotExportNormal.ButtonPressed=true;
                _shotExportSegmentation.ButtonPressed=true;
                _shotExportDepth16.ButtonPressed=true;
                break;
        }
        UpdateShotExportSummary();
        Status("Export preset applied: "+(preset switch{"QuickPreview"=>"Quick Preview (MP4)","AiControlPack"=>"AI Control Pack (Color + 16-bit Depth + Pose)",_=>"Full 5-Pass Pro"}));
    }
    CheckButton _shotExportEmptySet=null!;
    void BuildShotExportDialog()
    {
        _shotExportDialog=new ConfirmationDialog{Title="Export shot",Exclusive=true,WrapControls=false};_shotExportDialog.GetOkButton().Text="Export";
        var okBtn=_shotExportDialog.GetOkButton();
        okBtn.AddThemeStyleboxOverride("normal",CompactStyle(new Color("684dcc"),14,6));
        okBtn.AddThemeStyleboxOverride("hover",CompactStyle(new Color("7c61e3"),14,6));
        okBtn.AddThemeColorOverride("font_color",new Color("ffffff"));
        AddChild(_shotExportDialog);
        var box=new VBoxContainer();box.AddThemeConstantOverride("separation",7);_shotExportDialog.AddChild(box);
        var presetQuick=Button("Quick Preview (MP4)",()=>ApplyShotExportPreset("QuickPreview"));presetQuick.TooltipText="Half-res Color MP4 for fast editorial review";presetQuick.SizeFlagsHorizontal=SizeFlags.ExpandFill;presetQuick.AddThemeFontSizeOverride("font_size",11);
        var presetAi=Button("AI Control Pack",()=>ApplyShotExportPreset("AiControlPack"));presetAi.TooltipText="Color + 16-bit Depth + Pose (MP4 + PNG sequences) for AI video generation";presetAi.SizeFlagsHorizontal=SizeFlags.ExpandFill;presetAi.AddThemeFontSizeOverride("font_size",11);
        var presetPro=Button("Full 5-Pass Pro",()=>ApplyShotExportPreset("FullFivePass"));presetPro.TooltipText="All 5 passes: Color, 16-bit Depth, Normal, Mask, and Pose (MP4 + PNG)";presetPro.SizeFlagsHorizontal=SizeFlags.ExpandFill;presetPro.AddThemeFontSizeOverride("font_size",11);
        var presetRow=Row(Text("Presets",11,true),presetQuick,presetAi,presetPro,BuildExportPresetMenu());presetRow.AddThemeConstantOverride("separation",4);
        box.AddChild(presetRow);
        _shotExportSummary=Text("",12,true);_shotExportSummary.AutowrapMode=TextServer.AutowrapMode.WordSmart;box.AddChild(_shotExportSummary);
        _shotExportName=new LineEdit{PlaceholderText="Shot name"};box.AddChild(_shotExportName);
        _shotExportFolder=new LineEdit{Text=Path.Combine(OS.GetSystemDir(OS.SystemDir.Documents),"GoPrevis Exports"),SizeFlagsHorizontal=SizeFlags.ExpandFill};box.AddChild(Row(_shotExportFolder,Button("Browse…",()=>{for(string? folder=_shotExportFolder.Text;!string.IsNullOrEmpty(folder);folder=Path.GetDirectoryName(folder))if(Directory.Exists(folder)){_shotExportFolderDialog!.CurrentDir=folder;break;}_shotExportFolderDialog!.PopupCentered(new Vector2I(900,600));})));
        _shotExportFolderDialog=new FileDialog{Access=FileDialog.AccessEnum.Filesystem,FileMode=FileDialog.FileModeEnum.OpenDir,UseNativeDialog=SystemFileWindows,Title="Choose export folder"};_shotExportFolderDialog.DirSelected+=path=>_shotExportFolder.Text=path;_shotExportDialog.AddChild(_shotExportFolderDialog);
        _shotExportCamera=new OptionButton{SizeFlagsHorizontal=SizeFlags.ExpandFill,FitToLongestItem=false,ClipText=true};
        _shotExportRange=new OptionButton{SizeFlagsHorizontal=SizeFlags.ExpandFill,FitToLongestItem=false,ClipText=true};_shotExportRange.AddItem("Full shot");_shotExportRange.AddItem("Work area");
        box.AddChild(Row(_shotExportCamera,_shotExportRange));
        _shotExportFormat=new OptionButton{FitToLongestItem=false};foreach(string format in new[]{"MP4 + PNG sequences","MP4 videos","PNG sequences"})_shotExportFormat.AddItem(format);box.AddChild(_shotExportFormat);
        _shotExportResolution=new OptionButton{SizeFlagsHorizontal=SizeFlags.ExpandFill};foreach(string resolution in new[]{"Project resolution","Half resolution","Double resolution"})_shotExportResolution.AddItem(resolution);
        _shotExportFps=new OptionButton();FillFrameRates(_shotExportFps," fps");box.AddChild(Row(_shotExportResolution,_shotExportFps));
        _shotExportColor=new CheckButton{Text="Color",ButtonPressed=true};_shotExportDepth=new CheckButton{Text="Depth",ButtonPressed=true};_shotExportPose=new CheckButton{Text="Pose",ButtonPressed=true};box.AddChild(Row(_shotExportColor,_shotExportDepth,_shotExportPose));
        _shotExportNormal=new CheckButton{Text="Normal",TooltipText="Camera view-space surface normals (RGB) for ControlNet / video guidance"};
        _shotExportSegmentation=new CheckButton{Text="Mask",TooltipText="Per-object flat RGB instance segmentation mask + manifest legend"};
        _shotExportDepth16=new CheckButton{Text="16-bit depth PNG",TooltipText="Lossless 16-bit grayscale PNG depth (65,535 levels) to prevent banding"};
        box.AddChild(Row(_shotExportNormal,_shotExportSegmentation,_shotExportDepth16));
        _shotExportEmptySet=new CheckButton{Text="Without characters (empty set)",TooltipText="Leaves out people, animals and what they hold. The camera and everything else are the same, so the picture fits exactly under the one with characters."};box.AddChild(_shotExportEmptySet);
        _shotExportPoseLayout=new OptionButton{FitToLongestItem=false};_shotExportPoseLayout.AddItem("Human body · COCO-18");_shotExportPoseLayout.AddItem("All scene rigs · humans + animals");box.AddChild(_shotExportPoseLayout);
        var poseNote=Text("Animal poses use their native skeleton topology. Human facial anchors are inferred from the head rig.",11,true);poseNote.AutowrapMode=TextServer.AutowrapMode.WordSmart;box.AddChild(poseNote);
        _shotExportDepthNear=Spin(0,StudioCameraRig.FarClipMeters-1,.01,.05,true);_shotExportDepthFar=Spin(.1,StudioCameraRig.FarClipMeters,.1,30,true);
        var autoFitDepth=Button("Auto-fit",AutoFitShotExportDepth);autoFitDepth.TooltipText="Measure visible scene geometry across the export range and fit optimal depth Near/Far.";
        box.AddChild(Row(Text("Depth range (m)",11,true),_shotExportDepthNear,_shotExportDepthFar,autoFitDepth));
        var note=Text("All passes share exact frame times. A new folder is created; existing exports are kept.",11,true);note.AutowrapMode=TextServer.AutowrapMode.WordSmart;box.AddChild(note);
        _shotExportFps.ItemSelected+=_=>UpdateShotExportSummary();_shotExportCamera.ItemSelected+=_=>UpdateShotExportSummary();_shotExportRange.ItemSelected+=_=>UpdateShotExportSummary();_shotExportDialog.Confirmed+=StartShotExportFromDialog;
        _shotExportProgressDialog=new AcceptDialog{Title="Exporting shot",Exclusive=true,WrapControls=false,DialogHideOnOk=false};_shotExportProgressDialog.GetOkButton().Text="Cancel export";_shotExportProgressDialog.Confirmed+=CancelShotExport;_shotExportProgressDialog.CloseRequested+=CancelShotExport;AddChild(_shotExportProgressDialog);
        var progressBox=new VBoxContainer();_shotExportProgressText=Text("Preparing…",12);_shotExportProgressText.AutowrapMode=TextServer.AutowrapMode.WordSmart;progressBox.AddChild(_shotExportProgressText);_shotExportProgress=new ProgressBar{MinValue=0,MaxValue=100,ShowPercentage=true,CustomMinimumSize=new Vector2(440,24)};progressBox.AddChild(_shotExportProgress);_shotExportProgressDialog.AddChild(progressBox);
        _shotExportCurtain=new ColorRect{Color=new Color(0,0,0,.25f),MouseFilter=MouseFilterEnum.Stop,FocusMode=FocusModeEnum.All,Visible=false};_shotExportCurtain.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);_shotExportCurtain.GuiInput+=input=>{if(input is InputEventKey{Keycode:Key.Escape,Pressed:true})CancelShotExport();_shotExportCurtain.AcceptEvent();};AddChild(_shotExportCurtain);
    }
    (double Start,double End) SelectedShotExportRange()
    {
        if(_shotExportRange!=null&&_shotExportRange.Selected==1&&_workArea.Enabled)return(_workArea.Start,_workArea.End);
        if(SelectedExportShot() is {} item)return(item.Start,item.End);
        return(0,_duration);
    }
    bool SelectedAllShots()=>_shotExportRange!=null&&_shotExportRange.GetSelectedId()==AllShotsChoice;
    PlacedShot? SelectedExportShot(){int index=(_shotExportRange?.GetSelectedId()??0)-FirstShotChoice;var shots=PlacedShots();return index>=0&&index<shots.Count?shots[index]:null;}
    string SelectedShotExportCameraId()
    {
        if(SelectedExportShot() is {} item)return ShotCamera(item.Shot).Id;
        if(_shotExportCamera==null||_shotExportCamera.ItemCount==0)return ActiveCameraId;
        int id=_shotExportCamera.GetSelectedId();
        return id>=0&&id<_cameras.Count?_cameras[id].Id:ActiveCameraId;
    }
    bool SelectedShotExportAllCameras()=>_shotExportCamera!=null&&_shotExportCamera.ItemCount>0&&_shotExportCamera.GetSelectedId()==-1&&_shotExportRange.GetSelectedId()<AllShotsChoice;
    internal (float Near,float Far) ComputeAutoFitDepthRange(string? cameraId=null,double startSeconds=0,double? endSeconds=null,string? stateId=null,IReadOnlySet<string>? hidden=null)
    {
        double end=endSeconds??_duration;
        string targetId=string.IsNullOrEmpty(cameraId)?ActiveCameraId:cameraId;
        var camEntry=_cameras.FirstOrDefault(c=>c.Id==targetId)??_cameras.First();
        double originalTime=_time;
        float minZ=float.PositiveInfinity,maxZ=0;
        int samples=5;
        try
        {
            _sceneView=new(stateId,camEntry.Id,hidden);
            for(int s=0;s<samples;s++)
            {
                double t=samples==1?startSeconds:startSeconds+(end-startSeconds)*s/(samples-1);
                SetTime(t);
                var inverse=camEntry.Rig.ShotCamera.GlobalTransform.AffineInverse();
                foreach(var entry in _entries)
                {
                    if(entry.Data.Light!=null||!entry.Node.IsVisibleInTree())continue;
                    var bounds=PlacementWorldBounds(entry);
                    for(int c=0;c<8;c++)
                    {
                        float z=-(inverse*bounds.GetEndpoint(c)).Z;
                        if(!float.IsFinite(z)||z<=0.02f)continue;
                        if(z<minZ)minZ=z;
                        if(z>maxZ)maxZ=z;
                    }
                }
            }
        }
        finally{_sceneView=null;SetTime(originalTime);}
        if(!float.IsFinite(minZ)||maxZ<=minZ)return(0.05f,30f);
        float span=Math.Max(0.5f,maxZ-minZ);
        float near=Math.Clamp((float)Math.Round(Math.Max(0.05f,minZ-span*0.1f),2),0.05f,StudioCameraRig.FarClipMeters-1);
        float far=Math.Clamp((float)Math.Round(maxZ+span*0.15f,2),near+0.5f,StudioCameraRig.FarClipMeters);
        return(near,far);
    }
    void AutoFitShotExportDepth()
    {
        if(OperationRunning())return;
        var range=SelectedShotExportRange();
        var (near,far)=ComputeAutoFitDepthRange(SelectedShotExportCameraId(),range.Start,range.End,SelectedExportShot()?.Shot.StateId,_shotExportEmptySet.ButtonPressed?ActorIds().ToHashSet(StringComparer.Ordinal):null);
        _shotExportDepthNear.Value=near;_shotExportDepthFar.Value=far;
        Status($"Auto-fit depth range: {near:0.##}–{far:0.##} m.");
    }
    void UpdateShotExportSummary()
    {
        if(_shotExportDialog==null)return;
        double fps=SelectedFps(_shotExportFps);
        var (start,end)=SelectedShotExportRange();
        // A shot has its own camera.
        _shotExportCamera.Disabled=_shotExportRange.GetSelectedId()>=AllShotsChoice;
        if(SelectedExportShot() is {} chosen)_shotExportCamera.Select(_cameras.IndexOf(ShotCamera(chosen.Shot)));
        if(SelectedAllShots())
        {
            var shots=PlacedShots();
            _shotExportSummary.Text=$"{shots.Count} shots · {ShotSequence.Length(shots):0.##} s · {shots.Sum(s=>ShotSequence.Frames(s.Start,s.End,fps))} frames. Each shot gets its own folder and video; the cut and an edit list (EDL) come with them."+ShotExportSoundNote();
            return;
        }
        double span=Math.Max(0.001,end-start);
        int frames=(int)Math.Ceiling(span*fps-1e-8);
        string camLabel=SelectedShotExportAllCameras()?$"All {_cameras.Count} cameras":_cameras.FirstOrDefault(c=>c.Id==SelectedShotExportCameraId())?.Name??ActiveCameraName;
        _shotExportSummary.Text=$"{camLabel}{(_states.Count==0?"":" · "+StateName(SelectedExportShot()?.Shot.StateId??_workingStateId))} · {start:0.##}–{end:0.##} s ({span:0.###} s) · {frames} frames"+ShotExportSoundNote();
    }
    string ShotExportSoundNote()
    {
        int heard=_sounds.Count(s=>!s.Muted);if(heard==0)return "";
        var broken=_sounds.Where(s=>!s.Muted&&FileOf(s).Problem!=null).Select(s=>s.Name).Distinct().ToList();
        return broken.Count==0?" · with sound":" · without "+string.Join(", ",broken)+" (missing or unreadable file)";
    }
    Vector2I ShotExportDimensions(int choice)
    {
        if(choice==0)return ProjectResolution;
        double scale=choice==1?.5:2;
        static int Even(double value)=>Math.Max(2,2*(int)Math.Round(value/2));
        return new Vector2I(Even(ProjectResolution.X*scale),Even(ProjectResolution.Y*scale));
    }
    static string SafeExportSlug(string text,string fallback)
    {
        string clean=(text??"").Trim();
        foreach(char invalid in Path.GetInvalidFileNameChars())clean=clean.Replace(invalid,'_');
        clean=clean.Trim('.',' ');
        return string.IsNullOrWhiteSpace(clean)?fallback:clean;
    }
    void StartShotExportFromDialog()=>RunSafeAsync(StartShotExportFromDialogAsync,"Shot export");
    async Task StartShotExportFromDialogAsync()
    {
        if(OperationRunning())return;
        var dimensions=ShotExportDimensions(_shotExportResolution.Selected);
        string name=SafeExportSlug(_shotExportName.Text,"Shot");
        var (start,end)=SelectedShotExportRange();
        bool allCameras=SelectedShotExportAllCameras();
        var settings=new ShotExportSettings{OutputDirectory=Path.Combine(_shotExportFolder.Text,name+"-"+Guid.NewGuid().ToString("N")[..6]),Width=dimensions.X,Height=dimensions.Y,Fps=SelectedFps(_shotExportFps),StartSeconds=start,EndSeconds=end,ExportMp4=_shotExportFormat.Selected!=2,ExportPngSequence=_shotExportFormat.Selected!=1,IncludeColor=_shotExportColor.ButtonPressed,IncludeDepth=_shotExportDepth.ButtonPressed,IncludePose=_shotExportPose.ButtonPressed,IncludeNormal=_shotExportNormal.ButtonPressed,IncludeSegmentation=_shotExportSegmentation.ButtonPressed,Depth16Bit=_shotExportDepth16.ButtonPressed,IncludeNativeRigs=_shotExportPoseLayout.Selected==1,CameraId=allCameras?"":SelectedShotExportCameraId(),ExportAllCameras=allCameras,StateId=SelectedExportShot()?.Shot.StateId??_workingStateId,WithoutCharacters=_shotExportEmptySet.ButtonPressed,DepthNear=(float)_shotExportDepthNear.Value,DepthFar=(float)_shotExportDepthFar.Value};
        try
        {
            settings.Validate(_duration);RememberExportSettings();_exportCancellation=new();_shotExportCurtain!.Show();_shotExportCurtain.GrabFocus();_shotExportProgressDialog!.GetOkButton().Disabled=false;_shotExportProgress.Value=0;_shotExportProgressDialog.PopupCentered(new Vector2I(490,150));
            if(SelectedAllShots())
            {
                var cut=await ExportAllShotsAsync(settings,_exportCancellation.Token);
                _shotExportProgressDialog.Hide();
                Status($"Exported {cut.Shots.Count} shots and the cut to {cut.Directory}"+ShotExportSoundNote());
                ShowCutExported(cut);
            }
            else if(allCameras)
            {
                var results=await ExportAllCamerasAsync(settings,_exportCancellation.Token);
                _shotExportProgressDialog.Hide();
                Status($"Exported {results.Count} camera(s) to {settings.OutputDirectory}"+ShotExportSoundNote());
                if(results.Count>0)ShowShotExported(results[0]);
            }
            else
            {
                var result=await ExportShotAsync(settings,_exportCancellation.Token);_shotExportProgressDialog.Hide();Status("Exported "+result.FrameCount+" frames and selected passes to "+result.Directory+ShotExportSoundNote());
                ShowShotExported(result);
            }
        }
        catch(OperationCanceledException){_shotExportProgressDialog?.Hide();Status("Export cancelled. The manifest records any completed frames.");}
        catch(Exception ex){_shotExportProgressDialog?.Hide();Error("Shot export failed: "+ex.Message);}
        finally{_shotExportCurtain?.Hide();_exportCancellation?.Dispose();_exportCancellation=null;}
    }
    public async Task<IReadOnlyList<ShotExportResult>> ExportAllCamerasAsync(ShotExportSettings baseSettings,CancellationToken cancellation=default)
    {
        var results=new List<ShotExportResult>();
        string root=Path.GetFullPath(baseSettings.OutputDirectory);
        if(Directory.Exists(root)||File.Exists(root))throw new IOException("The export folder already exists. Choose a new folder.");
        Directory.CreateDirectory(root);
        var usedNames=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for(int i=0;i<_cameras.Count;i++)
        {
            cancellation.ThrowIfCancellationRequested();
            var cam=_cameras[i];
            string slug=SafeExportSlug(cam.Name,"Camera-"+(i+1));
            string unique=slug;int suffix=2;
            while(!usedNames.Add(unique))unique=slug+"-"+(suffix++);
            var perCam=JsonSerializer.Deserialize<ShotExportSettings>(JsonSerializer.Serialize(baseSettings))!;
            perCam.CameraId=cam.Id;
            perCam.ExportAllCameras=false;
            perCam.OutputDirectory=Path.Combine(root,unique);
            results.Add(await ExportShotAsync(perCam,cancellation));
        }
        return results;
    }
    void CancelShotExport(){_exportCancellation?.Cancel();if(_shotExportProgressDialog!=null){_shotExportProgressText.Text="Cancelling…";_shotExportProgressDialog.GetOkButton().Disabled=true;}}
    void ReportShotExport(double progress,string text)
    {
        if(_exportPart is {} part){progress=part.From+Math.Clamp(progress,0,1)*part.Length;text=part.Label+text;}
        if(_cutExportJob is {} job){job.Progress=(int)(Math.Clamp(progress,0,1)*100);job.Message=text;}
        if(_shotExportProgressDialog==null)return;
        _shotExportProgress.Value=Math.Clamp(progress,0,1)*100;_shotExportProgressText.Text=text;
    }
    async Task<Image> CaptureShotImage(SubViewport view,CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();view.RenderTargetUpdateMode=SubViewport.UpdateMode.Once;
        for(int i=0;i<2;i++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
        await DrawnFrame();cancellation.ThrowIfCancellationRequested();
        var image=view.GetTexture().GetImage();if(image==null||image.IsEmpty())throw new IOException("The renderer returned an empty frame.");image.Convert(Image.Format.Rgb8);return image;
    }
    /// <summary>Completes when the engine has drawn its viewports. While no window can draw (a minimized editor) the main
    /// loop keeps stepping but skips the draw and never emits FramePostDraw, so the next step draws the viewports here.</summary>
    async Task DrawnFrame()
    {
        var waiting=new TaskCompletionSource<bool>();
        Action drawn=()=>waiting.TrySetResult(true),stepped=()=>waiting.TrySetResult(false);
        RenderingServer.FramePostDraw+=drawn;GetTree().ProcessFrame+=stepped;
        try{if(!await waiting.Task)RenderingServer.ForceDraw(false);}
        finally{RenderingServer.FramePostDraw-=drawn;GetTree().ProcessFrame-=stepped;}
    }
    static void SaveShotPng(Image image,string path){var error=image.SavePng(path);if(error!=Godot.Error.Ok)throw new IOException("Could not save frame: "+path+" ("+error+").");}
    /// <summary>One colour per visible object for every mask GoPrevis renders. Helpers without a surface take no colour.</summary>
    (List<(Node Root,Color Color)> Objects,List<object> Legend) SegmentationColors()
    {
        var objects=new List<(Node Root,Color Color)>();var legend=new List<object>();
        foreach(var entry in _entries)
        {
            if(entry.Data.Light!=null||IsNullHelperKind(entry.Data.Kind)||entry.ModelProblem!=null)continue;
            var color=ControlPassRenderer.InstanceColor(objects.Count);objects.Add((entry.Node,color));
            legend.Add(new{id=entry.Data.Id,name=entry.Data.Name,kind=entry.Data.Kind,hex="#"+color.ToHtml(false).ToUpperInvariant(),rgb=new[]{(int)color.R8,(int)color.G8,(int)color.B8}});
        }
        return(objects,legend);
    }
    public async Task<ShotExportResult> ExportShotAsync(ShotExportSettings settings,CancellationToken cancellation=default)
    {
        if(_exportBusy)throw new InvalidOperationException("Another shot is already exporting.");
        if(_aiBusy)throw new InvalidOperationException("Wait until AI Director finishes.");
        settings=JsonSerializer.Deserialize<ShotExportSettings>(JsonSerializer.Serialize(settings))!;settings.Validate(_duration);cancellation.ThrowIfCancellationRequested();if(DisplayServer.GetName()=="headless")throw new InvalidOperationException("Shot rendering needs the graphics renderer.");
        if(settings.ExportMp4){_=ShotVideoEncoder.FindBinary("ffmpeg");_=ShotVideoEncoder.FindBinary("ffprobe");}
        string directory=Path.GetFullPath(settings.OutputDirectory);if(Directory.Exists(directory)||File.Exists(directory))throw new IOException("The export folder already exists. Choose a new folder.");
        ReleasePoseViewportDrag();ReleaseObjectGizmoDrag();EndArrangeDrag();bool wasPlaying=_playing;double originalTime=_time;
        var targetCamera=string.IsNullOrEmpty(settings.CameraId)?_cameras.First(c=>c.Id==ActiveCameraId):_cameras.FirstOrDefault(c=>c.Id==settings.CameraId)??throw new ArgumentException("Unknown export camera ID: "+settings.CameraId);
        string cameraId=targetCamera.Id,cameraName=targetCamera.Name,inspectorSection=_inspectorSection;string? selectedObject=_selected?.Data.Id,selectedCamera=_selectedCamera?.Id;
        Directory.CreateDirectory(directory);string manifestPath=Path.Combine(directory,"manifest.json");
        var passes=new List<string>();
        if(settings.IncludeColor)passes.Add("color");
        if(settings.IncludeDepth)passes.Add("depth");
        if(settings.IncludePose)passes.Add("pose");
        if(settings.IncludeNormal)passes.Add("normal");
        if(settings.IncludeSegmentation)passes.Add("segmentation");
        var (segObjects,segLegend)=SegmentationColors();
        var frames=new List<object>();var videos=new Dictionary<string,VideoProbeInfo>();string status="rendering";string? failure=null;FrameRenderer? renderer=null;string? mix=null;var soundProblems=new List<string>();
        // The shot's content for the manifest (GoPrevisShotContent.cs): the document as exported, and when the camera sees each object.
        settings.StateId??=_workingStateId;if(settings.StateId!=""&&_states.All(s=>s.Id!=settings.StateId))throw new ArgumentException("Unknown state: "+settings.StateId);var hidden=settings.WithoutCharacters?ActorIds().ToHashSet(StringComparer.Ordinal):null;
        var shotDocument=Snapshot();shotDocument.WorkingStateId=settings.StateId;var visibility=new ShotFrameTracker();var stillBounds=new Dictionary<string,Aabb>(StringComparer.Ordinal);
        void WriteManifest()=>File.WriteAllText(manifestPath,JsonSerializer.Serialize(new{application="GoPrevis",version=AppVersion,status,failure,soundProblems,createdUtc=DateTime.UtcNow,camera=new{id=cameraId,name=cameraName},settings,frameCount=settings.FrameCount,completedFrames=frames.Count,mediaDurationSeconds=settings.MediaDuration,timeSampling="start + frameIndex / fps; end exclusive",depthBitDepth=settings.Depth16Bit&&settings.ExportPngSequence?16:8,depthEncoding=settings.Depth16Bit&&settings.ExportPngSequence?"linear camera-Z: 16-bit grayscale PNG (65535=near, 0=far/background); 8-bit MP4":"linear camera-Z: white near, black far/background; RGB8",normalEncoding=settings.IncludeNormal?"camera view-space unit normals; rgb=normalize(normal)*0.5+0.5; black=background":null,segmentationLegend=settings.IncludeSegmentation?segLegend:null,poseFormat=settings.IncludeNativeRigs?"human COCO-18 + native animal rigs":"human COCO-18 body",editorHelpersExcluded=true,shot=ShotContent(shotDocument,cameraId,visibility,settings.FrameTime(0)+frames.Count/(double)settings.Fps),frames,videos},_json));
        async Task StopRendering(){if(renderer!=null)await renderer.DisposeAsync();}
        _exportBusy=true;SetPlaying(false);RefreshHistoryControls();
        try
        {
            await FinishShotPicturesAsync();_sceneView=new(settings.StateId,cameraId,hidden);SetTime(settings.StartSeconds);WriteManifest();stillBounds=ShotStillBounds();var frameSize=new Vector2(settings.Width,settings.Height);
            mix=await WriteSoundMixAsync(new[]{(settings.StartSeconds,settings.MediaDuration)},soundProblems,cancellation);
            if(mix!=null&&!(settings.ExportMp4&&settings.IncludeColor))await WriteWavAsync(mix,Path.Combine(directory,"sound.wav"),cancellation);
            renderer=new FrameRenderer(this,new FrameRenderPlan{Directory=directory,Width=settings.Width,Height=settings.Height,Fps=settings.Fps,Passes=passes,Png=settings.ExportPngSequence,Mp4=settings.ExportMp4,Depth16=settings.Depth16Bit,DepthNear=settings.DepthNear,DepthFar=settings.DepthFar,NativeRigs=settings.IncludeNativeRigs,PoseTolerance=settings.PoseOcclusionTolerance,StateId=settings.StateId,Hidden=hidden,MaskObjects=segObjects,Sound=mix==null?null:SoundInput(mix)});
            for(int frame=0;frame<settings.FrameCount;frame++)
            {
                double sampleTime=settings.FrameTime(frame);
                await renderer.RenderAsync(sampleTime,frame,targetCamera,cancellation,()=>TrackShotVisibility(visibility,renderer.Camera,frameSize,sampleTime,stillBounds));
                var camera=renderer.Camera;
                frames.Add(new{index=frame,timeSeconds=sampleTime,cameraPosition=Array3(camera.GlobalPosition),cameraRotationDegrees=Array3(camera.GlobalRotationDegrees),horizontalFovDegrees=camera.Fov,focalLengthMm=targetCamera.Rig.FocalLengthMm,sensorWidthMm=targetCamera.Rig.SensorWidthMm,shiftX=targetCamera.Rig.Shift.X,shiftY=targetCamera.Rig.Shift.Y,focus=targetCamera.Rig.DepthOfField?new{aperture=targetCamera.Rig.Aperture,distance=targetCamera.Rig.FocusDistance}:null,near=camera.Near,far=camera.Far});
                ReportShotExport((frame+1)/(double)settings.FrameCount*.98,"Rendering frame "+(frame+1)+" / "+settings.FrameCount);
            }
            ReportShotExport(.99,"Finishing files…");status="encoding";
            videos=await renderer.FinishAsync(cancellation);
            status="complete";WriteManifest();ReportShotExport(1,"Export complete");return new ShotExportResult(directory,settings.FrameCount,videos,manifestPath);
        }
        catch(OperationCanceledException){status="cancelled";await StopRendering();WriteManifest();throw;}
        catch(Exception ex){status="failed";failure=ex.Message;await StopRendering();WriteManifest();throw;}
        finally
        {
            try
            {
                await StopRendering();
                if (mix != null) TemporaryFiles.Remove(mix);
                if(IsInsideTree())
                {
                    _sceneView=null;SetTime(originalTime);RestoreInteractionSelection(selectedObject,selectedCamera);ShowInspectorSection(inspectorSection);SetPlaying(wasPlaying);
                    for(int i=0;i<2&&IsInsideTree();i++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                }
            }
            finally{_exportBusy=false;RefreshHistoryControls();}
        }
    }
}
