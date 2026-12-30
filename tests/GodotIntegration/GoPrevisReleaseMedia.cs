using Godot;
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    async Task RunReleaseMediaAndQuit()
    {
        try{await CaptureReleaseMedia();GetTree().Quit(0);}catch(Exception e){GD.PushError("RELEASE_MEDIA_FAILED "+e);GetTree().Quit(1);}
    }
    async Task CaptureReleaseMedia()
    {
        string project=OS.GetCmdlineUserArgs().FirstOrDefault(a=>a.StartsWith("--media-project=",StringComparison.Ordinal))?[16..]??Path.Combine(Path.GetDirectoryName(OS.GetExecutablePath())!,"examples/city-street-15s.goprevis");
        string folder=OS.GetCmdlineUserArgs().FirstOrDefault(a=>a.StartsWith("--media-output=",StringComparison.Ordinal))?[15..]??ProjectSettings.GlobalizePath("res://output/release-media/run-"+Guid.NewGuid().ToString("N")[..10]);folder=Path.GetFullPath(folder);Directory.CreateDirectory(folder);
        var window=GetWindow();window.ContentScaleFactor=1;window.Mode=Window.ModeEnum.Windowed;window.Size=new Vector2I(1280,800);_libraryPreferences=new();_libraryExpanded=false;_libraryExpandButton!.Text="Expand";_layoutBreakpoint=-1;ApplyResponsiveLayout();LoadProjectFromPath(project);SetTime(0);
        async Task Settle(){for(int i=0;i<6;i++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);}
        async Task Capture(string name){await Settle();await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);using var image=GetViewport().GetTexture().GetImage();image.SavePng(Path.Combine(folder,name));}
        var camera=_cameras.Single(c=>c.Id==ActiveCameraId);SelectCamera(camera);_movementExpanded=true;RefreshCameraMovementInspector();
        _editorCamera.GlobalPosition=new Vector3(19,15,24);_editorCamera.LookAt(new Vector3(0,1,0));_orbitTarget=new Vector3(0,1,0);await Capture("01-street-scene-ui.png");
        TogglePilot();SetTime(6);await Capture("02-camera-framing-ui.png");
        _libraryExpanded=true;_libraryExpandButton.Text="Collapse";_layoutBreakpoint=-1;ApplyResponsiveLayout();ShowCategory("Motions");_librarySearch!.Text="walk";PopulateLibraryBrowser(true);await Capture("03-motion-library-ui.png");
        _libraryExpanded=false;_libraryExpandButton.Text="Expand";_layoutBreakpoint=-1;ApplyResponsiveLayout();ShowCategory("Models");if(_pilot)TogglePilot();SetTime(14.9);var person=_entries.First(e=>e.Node is RiggedActor&&!e.Data.Path.Enabled);Select(person);FrameSelected();StartPoseEditing();SelectPoseBone("Head");await Capture("04-pose-editing-ui.png");StopPoseEditing();
        SelectCamera(camera);if(!_pilot)TogglePilot();SetTime(6);OpenAiDirector();await Settle();_aiModeChoice.Select(1);_aiPrompt.Text="Create a 15-second street shot: a four-lane road with traffic in both directions, parked cars, pedestrians walking dogs on leashes, trees and shop fronts. Start on the right pavement, pan left to the couple across the road, rise and fly across. Descend to shoulder height beside the shop wall and finish with a slow close approach to both faces. Use independent camera position and aim paths.";await Capture("05-ai-director-ui.png");_aiDialog!.Hide();
        var export=await ExportShotAsync(new(){OutputDirectory=Path.Combine(folder,"street-shot"),Width=1280,Height=720,Fps=24,EndSeconds=15,IncludeColor=true,IncludeDepth=true,IncludePose=true,IncludeNativeRigs=true,ExportMp4=true,ExportPngSequence=true});
        Require(export.FrameCount==360&&export.Videos.Count==3,"Release example exports the full actual street shot and all control passes");
        File.WriteAllText(Path.Combine(folder,"media-manifest.json"),JsonSerializer.Serialize(new{application="GoPrevis",version=AppVersion,sourceProject=project,objects=_entries.Count,cameras=_cameras.Count,uiSize=new[]{1280,800},videoSize=new[]{1280,720},fps=24,seconds=15,frames=export.FrameCount,noApiCalls=true,published=false,aiWindow="Unsubmitted example prompt; own API key is required for new requests.",files=Directory.GetFiles(folder).Select(Path.GetFileName)},_json));GD.Print("RELEASE_MEDIA_OK frames="+export.FrameCount+" output="+folder);
    }

    async Task RunRelease022MediaAndQuit()
    {
        try{await CaptureRelease022Media();GetTree().Quit(0);}catch(Exception e){GD.PushError("RELEASE_022_MEDIA_FAILED "+e);GetTree().Quit(1);}
    }

    async Task CaptureRelease022Media()
    {
        string folder=Path.GetFullPath(ProjectSettings.GlobalizePath("res://output/release-022-media"));
        Directory.CreateDirectory(folder);
        var window=GetWindow();window.ContentScaleFactor=1;window.Mode=Window.ModeEnum.Windowed;window.Size=new Vector2I(1440,860);
        ApplyWorkspacePreset("Animate");
        _libraryPreferences=new();_libraryExpanded=false;_libraryExpandButton!.Text="Expand";_layoutBreakpoint=-1;ApplyResponsiveLayout();
        async Task Settle(){for(int i=0;i<8;i++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);}
        async Task Capture(string name){await Settle();await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);using var image=GetViewport().GetTexture().GetImage();image.SavePng(Path.Combine(folder,name));}

        // 1. Value Graph + Property Hierarchy + Overview Navigator + Work Area + Rule of Thirds / Safe Frames
        string animProject=Path.GetFullPath(ProjectSettings.GlobalizePath("res://examples/Animated properties.goprevis"));
        LoadProjectFromPath(animProject);
        ChangeSceneSetting(s=>{s.ShowRuleOfThirds=true;s.ShowSafeFrames=true;});
        ApplyWorkArea(new WorkAreaData{Enabled=true,Start=0.8,End=3.2},false);
        var propBox=_entries.FirstOrDefault(e=>e.Data.Name.Contains("Property",StringComparison.OrdinalIgnoreCase))??_entries.First();
        Select(propBox);
        SetTime(2.0);
        var boxPos=propBox.Node.GlobalPosition;
        _editorCamera.GlobalPosition=new Vector3(-7.5f,7.8f,12.5f);_editorCamera.LookAt(new Vector3(boxPos.X*0.5f,3.0f,boxPos.Z*0.5f));_orbitTarget=new Vector3(boxPos.X*0.5f,3.0f,boxPos.Z*0.5f);
        _layoutTimelinePane.CustomMinimumSize=new Vector2(0,350);
        SetAnimationWorkspaceMode("Graph");
        _animationAnimatedOnly!.ButtonPressed=true;_animationSelectedOnly!.ButtonPressed=true;
        _animationExpanded.Clear();_animationSelectedChannels.Clear();
        var boxChannels=AnimationBindings(propBox.Data.Id);
        foreach(var ch in boxChannels.Where(b=>b.Path.StartsWith("Transform.Position.",StringComparison.Ordinal)||b.Path.StartsWith("Transform.Rotation.",StringComparison.Ordinal)||b.Path=="Opacity"))
        {
            ExpandAnimationChannel(ch);
            if(ch.Path is "Transform.Position.X" or "Transform.Position.Y")_animationSelectedChannels.Add(ch.Identity);
        }
        _animationStructureHash=0;RefreshAnimationWorkspace();
        await Settle();
        _animationGraph?.FitCurves();
        await Capture("01-graph-workarea-ui.png");

        // 2. Dope sheet + Bone Parenting (ATTACH / PARENT) + Safe Frames
        var walker=_entries.FirstOrDefault(e=>e.Node is RiggedActor);
        if(walker!=null)
        {
            SetTime(2.0);
            var suitcase=AddObject("box",Vector3.Zero,"Briefcase");
            suitcase.Data.Scale=new[]{0.34f,0.24f,0.12f};
            suitcase.Data.Appearance.ColorOverride=new[]{0.86f,0.52f,0.16f};
            ApplyObjectAppearance(suitcase);
            AttachObjectParent(suitcase,walker.Data.Id,"RightHand",keepWorldPose:false,pushUndo:false);
            suitcase.Data.Parent!.OffsetPosition=new[]{0.04f,-0.16f,0.06f};
            SetTime(2.0);
            Select(suitcase);
            var handPos=suitcase.Node.GlobalPosition;
            _editorCamera.GlobalPosition=handPos+new Vector3(2.2f,0.8f,2.5f);_editorCamera.LookAt(handPos+new Vector3(0,0.08f,0));_orbitTarget=handPos;
            SetAnimationWorkspaceMode("Dope sheet");
            _animationSelectedOnly!.ButtonPressed=false;_animationAnimatedOnly!.ButtonPressed=true;
            _animationExpanded.Clear();
            foreach(var ch in AnimationBindings(propBox.Data.Id).Where(AnimationHasKeys))ExpandAnimationChannel(ch);
            _animationStructureHash=0;RefreshAnimationWorkspace();
            await Settle();
            _layoutInspectorScroll.ScrollVertical=9999;
            await Capture("02-parenting-dopesheet-ui.png");
        }

        // 3. Street scene + 5-pass real render (Color, 16-bit Depth Auto-fit, Normal, Mask, Pose) + Export dialog
        string streetProject=Path.GetFullPath(ProjectSettings.GlobalizePath("res://examples/city-street-15s.goprevis"));
        LoadProjectFromPath(streetProject);
        ChangeSceneSetting(s=>{s.ShowRuleOfThirds=true;s.ShowSafeFrames=true;});
        ApplyWorkArea(new WorkAreaData{Enabled=true,Start=3.0,End=11.0},false);
        _layoutTimelinePane.CustomMinimumSize=new Vector2(0,290);
        SetAnimationWorkspaceMode("Clips");
        SetTime(9.0);
        if(!_pilot)TogglePilot();
        await Settle();
        await OpenShotExportAsync();
        _shotExportFolder.Text="C:/GoPrevis Exports";
        _shotExportNormal.ButtonPressed=true;
        _shotExportSegmentation.ButtonPressed=true;
        _shotExportDepth16.ButtonPressed=true;
        var (autoNear,autoFar)=ComputeAutoFitDepthRange(ActiveCameraId,9.0,9.05);
        _shotExportDepthNear.Value=autoNear;_shotExportDepthFar.Value=autoFar;
        UpdateShotExportSummary();
        _shotExportDialog!.Size=new Vector2I(560,510);_shotExportDialog.MoveToCenter();
        await Capture("03-export-dialog-ui.png");
        _shotExportDialog!.Hide();

        // Render actual wide street frame at t=3.5s (cars + pedestrians + dogs + trees + shops) with ALL 5 synchronized passes!
        var (passNear,passFar)=ComputeAutoFitDepthRange(ActiveCameraId,3.5,3.55);
        string passDir=Path.Combine(folder,"street-passes");
        if(Directory.Exists(passDir))Directory.Delete(passDir,true);
        var export=await ExportShotAsync(new ShotExportSettings
        {
            OutputDirectory=passDir,
            CameraId=ActiveCameraId,
            Width=1280,Height=720,Fps=24,
            StartSeconds=3.5,EndSeconds=3.52,
            IncludeColor=true,IncludeDepth=true,Depth16Bit=true,
            IncludeNormal=true,IncludeSegmentation=true,
            IncludePose=true,IncludeNativeRigs=true,
            DepthNear=Math.Max(1.0f,passNear),DepthFar=Math.Min(34f,Math.Max(14f,passFar)),
            ExportMp4=false,ExportPngSequence=true
        });
        Require(export.FrameCount>=1,"0.22 media exported synchronized 5-pass frame");
        GD.Print($"RELEASE_022_MEDIA_OK frames={export.FrameCount} near={autoNear:0.##} far={autoFar:0.##} output={folder}");
    }
}
