using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace GoPrevis;

/// <summary>
/// Desktop chrome uses real layout pixels. The project must disable whole-canvas
/// stretching; only the 3D viewport grows as the desktop window gets larger.
/// </summary>
public partial class GoPrevisApp
{
    VBoxContainer _layoutRoot=null!,_cameraQuickControls=null!;
    PanelContainer _layoutLibraryDock=null!,_layoutInspectorDock=null!;
    VSplitContainer _layoutWorkSplit=null!,_layoutLibraryObjectsSplit=null!;
    HSplitContainer _layoutLibrarySplit=null!,_layoutInspectorSplit=null!;
    ScrollContainer _layoutInspectorScroll=null!;
    SubViewportContainer _layoutCameraPreview=null!;
    Button _finishPathButton=null!;
    Control _layoutHeader=null!,_layoutTimelinePane=null!;
    int _layoutBreakpoint=-1;

    void BuildResponsiveUi()
    {
        _layoutRoot=new VBoxContainer();_layoutRoot.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _layoutRoot.AddThemeConstantOverride("separation",1);AddChild(_layoutRoot);

        var fileMenu=new MenuButton{Text="File",FocusMode=FocusModeEnum.None};
        var filePopup=fileMenu.GetPopup();
        foreach(var (id,title) in new[]{(0,"New scene"),(1,"Open project…"),(2,"Save project"),(8,"Save project as…"),(3,"Import motion…"),(4,"Import 3D model…"),(5,"Export shot…"),(6,"Export frame…"),(7,"Open car chase demo")})filePopup.AddItem(title,id);
        filePopup.IdPressed+=id=>{switch(id){case 0:NewScene();break;case 1:OpenProject();break;case 2:SaveProject();break;case 3:ImportMotion();break;case 4:ImportModel();break;case 5:OpenShotExport();break;case 6:ExportFrame();break;case 7:OpenCarChaseDemo();break;case 8:SaveProjectAs();break;}};
        var editMenu=new MenuButton{Text="Edit",FocusMode=FocusModeEnum.None};
        foreach(var item in new[]{"Undo","Redo","Duplicate selected","Delete selected"})editMenu.GetPopup().AddItem(item);
        editMenu.GetPopup().IdPressed+=id=>{switch(id){case 0:Undo();break;case 1:Redo();break;case 2:DuplicateSelected();break;case 3:DeleteSelected();break;}};
        ConfigureTimelineEditMenu(editMenu.GetPopup());
        var export=Button("Export shot",OpenShotExport);export.AddThemeStyleboxOverride("normal",Style(new Color("e5e2ec"),4));export.AddThemeColorOverride("font_color",new Color("202026"));
        _projectSetupButton=Button("Project · 16:9 · 24 fps",OpenProjectSetup);_projectSetupButton.TooltipText="Shot aspect ratio, resolution and frame rate";
        _projectNameLabel=Text("Untitled",13);_projectNameLabel.SizeFlagsHorizontal=SizeFlags.ExpandFill;_projectNameLabel.ClipText=true;_projectNameLabel.TextOverrunBehavior=TextServer.OverrunBehavior.TrimEllipsis;_projectNameLabel.HorizontalAlignment=HorizontalAlignment.Center;_projectNameLabel.MouseFilter=MouseFilterEnum.Pass;RefreshProjectIdentity();
        var header=Row(Text("GOPREVIS "+AppVersion,14),fileMenu,editMenu,BuildHistoryControls(),_projectNameLabel,Button("AI Director",OpenAiDirector),_projectSetupButton,Button("Save",SaveProject),export);
        header.AddThemeConstantOverride("separation",6);_layoutHeader=CompactPanel(header,4,2);_layoutRoot.AddChild(_layoutHeader);

        _layoutWorkSplit=new VSplitContainer{SizeFlagsVertical=SizeFlags.ExpandFill,SizeFlagsHorizontal=SizeFlags.ExpandFill,DraggerVisibility=SplitContainer.DraggerVisibilityEnum.Visible};
        _layoutWorkSplit.AddThemeConstantOverride("separation",5);_layoutRoot.AddChild(_layoutWorkSplit);
        var upper=new HBoxContainer{SizeFlagsVertical=SizeFlags.ExpandFill,SizeFlagsHorizontal=SizeFlags.ExpandFill};upper.AddThemeConstantOverride("separation",1);_layoutWorkSplit.AddChild(upper);

        var rail=new VBoxContainer{CustomMinimumSize=new Vector2(54,0)};rail.AddThemeConstantOverride("separation",3);
        foreach(var category in new[]{"Models","Objects","Poses","Motions","Cameras"})
        {
            string captured=category;string label=category;
            var button=Button(label,()=>ShowCategory(captured),true);button.TooltipText=category;button.ClipText=true;button.CustomMinimumSize=new Vector2(52,34);
            button.AddThemeFontSizeOverride("font_size",11);button.AddThemeStyleboxOverride("normal",CompactStyle(new Color("1a1a20"),4,2));
            button.AddThemeStyleboxOverride("hover",CompactStyle(new Color("303039"),4,2));button.AddThemeStyleboxOverride("pressed",CompactStyle(new Color("383045"),4,2));
            rail.AddChild(button);_tabs[category]=button;
        }
        rail.AddChild(new Control{SizeFlagsVertical=SizeFlags.ExpandFill});upper.AddChild(CompactPanel(rail,2,5));

        _layoutLibrarySplit=new HSplitContainer{SizeFlagsHorizontal=SizeFlags.ExpandFill,SizeFlagsVertical=SizeFlags.ExpandFill,DraggerVisibility=SplitContainer.DraggerVisibilityEnum.Visible};
        _layoutLibrarySplit.AddThemeConstantOverride("separation",5);upper.AddChild(_layoutLibrarySplit);
        _layoutLibraryObjectsSplit=new VSplitContainer{SizeFlagsHorizontal=SizeFlags.ExpandFill,SizeFlagsVertical=SizeFlags.ExpandFill,DraggerVisibility=SplitContainer.DraggerVisibilityEnum.Visible};
        _layoutLibraryObjectsSplit.AddThemeConstantOverride("separation",5);
        var librarySection=new VBoxContainer{CustomMinimumSize=new Vector2(180,120),SizeFlagsVertical=SizeFlags.ExpandFill};librarySection.AddThemeConstantOverride("separation",5);
        _libraryExpanded=LibraryPrefs.Expanded;_libraryExpandButton=Button(_libraryExpanded?"Collapse":"Expand",ToggleLibrarySize);_libraryExpandButton.TooltipText="Expand the library for browsing and drag-and-drop";librarySection.AddChild(Row(Text("LIBRARY",11,true),Space(),_libraryExpandButton));
        var libraryScroll=new ScrollContainer{SizeFlagsVertical=SizeFlags.ExpandFill,SizeFlagsHorizontal=SizeFlags.ExpandFill,HorizontalScrollMode=ScrollContainer.ScrollMode.Disabled};
        _library=new VBoxContainer{SizeFlagsHorizontal=SizeFlags.ExpandFill,SizeFlagsVertical=SizeFlags.ExpandFill};_library.AddThemeConstantOverride("separation",5);libraryScroll.AddChild(_library);librarySection.AddChild(libraryScroll);_layoutLibraryObjectsSplit.AddChild(librarySection);
        var sceneSection=new VBoxContainer{CustomMinimumSize=new Vector2(180,148),SizeFlagsHorizontal=SizeFlags.ExpandFill,SizeFlagsVertical=SizeFlags.Fill};sceneSection.AddThemeConstantOverride("separation",5);sceneSection.AddChild(Text("SCENE",11,true));
        _objectList=new ItemList{CustomMinimumSize=new Vector2(0,125),SizeFlagsHorizontal=SizeFlags.ExpandFill,SizeFlagsVertical=SizeFlags.ExpandFill};
        _objectList.ItemSelected+=HandleObjectListSelection;sceneSection.AddChild(_objectList);_layoutLibraryObjectsSplit.AddChild(sceneSection);
        _layoutLibraryDock=CompactPanel(_layoutLibraryObjectsSplit,6,6);_layoutLibraryDock.CustomMinimumSize=new Vector2(216,0);_layoutLibraryDock.SizeFlagsHorizontal=SizeFlags.Fill;_layoutLibraryDock.SizeFlagsVertical=SizeFlags.ExpandFill;_layoutLibrarySplit.AddChild(_layoutLibraryDock);

        _layoutInspectorSplit=new HSplitContainer{SizeFlagsHorizontal=SizeFlags.ExpandFill,SizeFlagsVertical=SizeFlags.ExpandFill,DraggerVisibility=SplitContainer.DraggerVisibilityEnum.Visible};
        _layoutInspectorSplit.AddThemeConstantOverride("separation",5);_layoutLibrarySplit.AddChild(_layoutInspectorSplit);
        var center=new VBoxContainer{CustomMinimumSize=new Vector2(340,180),SizeFlagsHorizontal=SizeFlags.ExpandFill,SizeFlagsVertical=SizeFlags.ExpandFill};center.AddThemeConstantOverride("separation",1);_layoutInspectorSplit.AddChild(center);
        _drawPathButton=Button("Draw path",StartDrawingPath,true);_finishPathButton=Button("Finish",FinishDrawingPath);_finishPathButton.Visible=false;
        center.AddChild(CompactPanel(BuildUnifiedViewportToolbar(),4,2));
        _sceneContainer=CreateSceneViewportContainer();_sceneContainer.Stretch=true;_sceneContainer.SizeFlagsVertical=SizeFlags.ExpandFill;_sceneContainer.SizeFlagsHorizontal=SizeFlags.ExpandFill;_sceneContainer.MouseFilter=MouseFilterEnum.Stop;
        _sceneViewport=new SubViewport{Size=new Vector2I(800,500),RenderTargetUpdateMode=SubViewport.UpdateMode.Always,HandleInputLocally=true,PositionalShadowAtlasSize=2048,Msaa3D=Viewport.Msaa.Msaa4X};_sceneContainer.AddChild(_sceneViewport);_sceneContainer.GuiInput+=ViewportInput;center.AddChild(_sceneContainer);
        _framing=new CameraFrameOverlay{App=this,MouseFilter=MouseFilterEnum.Ignore};_framing.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);_sceneContainer.AddChild(_framing);BuildPoseViewportOverlay();BuildObjectGizmoOverlay();

        var right=new VBoxContainer{SizeFlagsHorizontal=SizeFlags.ExpandFill,SizeFlagsVertical=SizeFlags.ExpandFill};right.AddThemeConstantOverride("separation",6);
        var previewToggle=Button("Preview",()=>{_previewAspect!.Visible=!_previewAspect.Visible;_previewViewport.RenderTargetUpdateMode=_previewAspect.Visible?SubViewport.UpdateMode.Always:SubViewport.UpdateMode.Disabled;});previewToggle.TooltipText="Show or hide the active camera preview";
        _cameraChoice=new OptionButton{SizeFlagsHorizontal=SizeFlags.ExpandFill,FitToLongestItem=false,ClipText=true};_cameraChoice.ItemSelected+=i=>{if(!_refreshing&&i>=0&&i<_cameras.Count)SelectCamera(_cameras[(int)i]);};right.AddChild(Row(_cameraChoice,previewToggle));
        _previewAspect=new AspectRatioContainer{Ratio=ProjectAspect,StretchMode=AspectRatioContainer.StretchModeEnum.Fit,CustomMinimumSize=new Vector2(0,144),MouseFilter=MouseFilterEnum.Ignore};
        _layoutCameraPreview=new SubViewportContainer{Stretch=true,MouseFilter=MouseFilterEnum.Ignore};
        _previewAspect.Resized+=FitCompactPreview;
        _previewViewport=new SubViewport{Size=new Vector2I(480,270),RenderTargetUpdateMode=SubViewport.UpdateMode.Always,PositionalShadowAtlasSize=2048,Msaa3D=Viewport.Msaa.Msaa4X};_layoutCameraPreview.AddChild(_previewViewport);_previewAspect.AddChild(_layoutCameraPreview);right.AddChild(_previewAspect);
        _cameraInfo=Text("Active camera",11,true);_cameraInfo.ClipText=true;right.AddChild(_cameraInfo);
        var cameraBackground=Button("Camera background…",OpenActiveCameraBackground);cameraBackground.TooltipText="Image or video reference for the active camera. Editor only; excluded from exports.";right.AddChild(cameraBackground);
        _cameraQuickControls=new VBoxContainer();_cameraQuickControls.AddThemeConstantOverride("separation",4);right.AddChild(_cameraQuickControls);
        _pilotButton=Button("Camera view",TogglePilot,true);_cameraQuickControls.AddChild(_pilotButton);
        _lens=Spin(8,300,.1,35);_lens.CustomMinimumSize=new Vector2(64,0);_lens.ValueChanged+=ChangeCameraLens;
        _cameraQuickControls.AddChild(Row(Text("Lens",11,true),_lens,Text("mm",11,true),Button("◆ Key",CaptureCameraKey)));
        right.AddChild(new HSeparator());_layoutInspectorScroll=new ScrollContainer{SizeFlagsVertical=SizeFlags.ExpandFill,SizeFlagsHorizontal=SizeFlags.ExpandFill,HorizontalScrollMode=ScrollContainer.ScrollMode.Disabled,FollowFocus=true};
        _inspector=new VBoxContainer{SizeFlagsHorizontal=SizeFlags.ExpandFill};_inspector.AddThemeConstantOverride("separation",6);_layoutInspectorScroll.AddChild(_inspector);right.AddChild(_layoutInspectorScroll);BuildInspector();
        foreach(var label in Descendants(_inspector).OfType<Label>())if(label.Text.Length>40)label.AutowrapMode=TextServer.AutowrapMode.WordSmart;
        foreach(var option in Descendants(_inspector).OfType<OptionButton>()){option.FitToLongestItem=false;option.ClipText=true;}
        _layoutInspectorDock=CompactPanel(right,7,6);_layoutInspectorDock.CustomMinimumSize=new Vector2(286,0);_layoutInspectorDock.SizeFlagsHorizontal=SizeFlags.Fill;_layoutInspectorDock.SizeFlagsVertical=SizeFlags.ExpandFill;_layoutInspectorSplit.AddChild(_layoutInspectorDock);

        var timelinePane=new VBoxContainer{CustomMinimumSize=new Vector2(0,300),SizeFlagsHorizontal=SizeFlags.ExpandFill};timelinePane.AddThemeConstantOverride("separation",1);_layoutWorkSplit.AddChild(timelinePane);_layoutTimelinePane=timelinePane;
        _play=Button("▶",()=>{_playing=!_playing;_play.Text=_playing?"Ⅱ":"▶";});_play.TooltipText="Play / pause (Space)";_play.CustomMinimumSize=new Vector2(28,0);
        _timeLabel=Text("00:00:00",13);_scrub=new HSlider{MinValue=0,MaxValue=_duration,Step=1.0/_fps,SizeFlagsHorizontal=SizeFlags.ExpandFill};_scrub.ValueChanged+=v=>{if(!_refreshing)SetTime(v);};
        _durationField=Spin(1,MaxSceneDuration,.1,_duration);_durationField.CustomMinimumSize=new Vector2(64,0);_durationField.SizeFlagsHorizontal=SizeFlags.ShrinkEnd;_durationField.TooltipText="Scene duration in seconds";_durationField.ValueChanged+=v=>{if(_refreshing)return;_duration=v;_scrub.MaxValue=v;SetTime(Math.Min(_time,v));};
        _fpsChoice=new OptionButton();foreach(int f in ProjectFrameRates)_fpsChoice.AddItem(f.ToString(),f);_fpsChoice.Select(Array.IndexOf(ProjectFrameRates,_fps));_fpsChoice.TooltipText="Scene frame rate · more options in Project setup";_fpsChoice.ItemSelected+=i=>{if(!_refreshing)ChangeProjectFps(_fpsChoice.GetItemId((int)i));};
        var transport=Row(_play,Button("|◀",()=>SetTime(0)),_timeLabel,_scrub,Text("Length",11,true),_durationField,Text("fps",11,true),_fpsChoice);transport.AddThemeConstantOverride("separation",5);timelinePane.AddChild(CompactPanel(transport,6,2));
        _timeline=new TimelineView{App=this,CustomMinimumSize=new Vector2(0,150),SizeFlagsHorizontal=SizeFlags.ExpandFill};
        var timelineScroll=new ScrollContainer{SizeFlagsVertical=SizeFlags.ExpandFill,SizeFlagsHorizontal=SizeFlags.ExpandFill,HorizontalScrollMode=ScrollContainer.ScrollMode.Disabled};timelineScroll.AddChild(_timeline);var tracksPanel=CompactPanel(timelineScroll,2,2);tracksPanel.SizeFlagsVertical=SizeFlags.ExpandFill;timelinePane.AddChild(tracksPanel);
        InstallAnimationWorkspace(timelinePane,tracksPanel);BuildAnimatedPropertyInspector();
        _status=Text("Ready",11,true);_status.ClipText=true;_status.SizeFlagsHorizontal=SizeFlags.ExpandFill;_status.TooltipText="RMB orbit · MMB pan · Alt+MMB zoom · Shift: 3D transforms · F frame selection";_layoutRoot.AddChild(CompactPanel(Row(_status,Text(AppCopyright,10,true)),6,1));

        _fileDialog=new FileDialog{Access=FileDialog.AccessEnum.Filesystem,UseNativeDialog=false};_fileDialog.FileSelected+=path=>{var action=_fileAction;_fileAction=null;_fileCancelled=null;_fileDialog.Hide();try{action?.Invoke(path);}catch(Exception ex){Error(ex.Message);}};_fileDialog.Canceled+=()=>{var cancelled=_fileCancelled;_fileCancelled=null;_fileAction=null;cancelled?.Invoke();};AddChild(_fileDialog);
        _message=new AcceptDialog{Title="GoPrevis"};AddChild(_message);
        Resized+=ApplyResponsiveLayout;ApplyResponsiveLayout();Callable.From(ApplyResponsiveLayout).CallDeferred();
    }

    StyleBoxFlat CompactStyle(Color color,int horizontal,int vertical)
    {
        var style=Style(color,4);style.ContentMarginLeft=horizontal;style.ContentMarginRight=horizontal;style.ContentMarginTop=vertical;style.ContentMarginBottom=vertical;return style;
    }
    PanelContainer CompactPanel(Control child,int horizontal=6,int vertical=4)
    {
        var panel=new PanelContainer();var style=CompactStyle(_panel,horizontal,vertical);style.SetBorderWidthAll(1);style.BorderColor=_line;panel.AddThemeStyleboxOverride("panel",style);panel.AddChild(child);return panel;
    }
    void ApplyResponsiveLayout()
    {
        if(_layoutRoot==null)return;float width=GetViewportRect().Size.X,height=GetViewportRect().Size.Y;int breakpoint=width<1450?0:width<2150?1:2;
        if(breakpoint!=_layoutBreakpoint||_libraryExpanded)
        {
            _layoutBreakpoint=breakpoint;_layoutLibraryDock.CustomMinimumSize=new Vector2(_libraryExpanded?Math.Clamp(width*.38f,320,Math.Max(320,Math.Min(1000,width-740))):breakpoint==0?198:breakpoint==1?216:232,0);_layoutInspectorDock.CustomMinimumSize=new Vector2(breakpoint==0?270:286,0);
        }
        FitCompactPreview();_layoutTimelinePane.CustomMinimumSize=new Vector2(0,Math.Clamp(height*.30f,250,430));UpdateCompactChrome();
    }
    void FitCompactPreview(){if(_previewAspect==null||_previewAspect.Size.X<1)return;float height=Math.Min(280,Mathf.Round(_previewAspect.Size.X/ProjectAspect));if(Math.Abs(_previewAspect.CustomMinimumSize.Y-height)>.5f)_previewAspect.CustomMinimumSize=new Vector2(0,height);_previewAspect.Ratio=ProjectAspect;}
    void UpdateCompactChrome(){if(_finishPathButton!=null)_finishPathButton.Visible=_drawingPath;}

    /// <summary>Geometry-level checks for automated desktop layout validation.</summary>
    public async Task<int> RunResponsiveLayoutChecks()
    {
        var window=GetWindow();var originalSize=window.Size;var originalMode=window.Mode;bool originalLibraryExpanded=_libraryExpanded;int checks=0;
        try
        {
            _libraryExpanded=false;_layoutBreakpoint=-1;window.Mode=Window.ModeEnum.Windowed;
            foreach(var size in new[]{new Vector2I(1280,800),new Vector2I(1920,1080),new Vector2I(2560,1440)})
            {
                window.Size=new Vector2I((int)Math.Round(size.X*window.ContentScaleFactor),(int)Math.Round(size.Y*window.ContentScaleFactor));ApplyResponsiveLayout();for(int i=0;i<4;i++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);ApplyResponsiveLayout();
                void Check(bool condition,string label){if(!condition)throw new InvalidOperationException($"Layout {size}: {label}");checks++;}
                var actual=GetViewportRect().Size;var scene=_sceneContainer.GetGlobalRect();
                Check(Math.Abs(actual.X-size.X)<2&&Math.Abs(actual.Y-size.Y)<2,"viewport tracks window pixels rather than a stretched fixed canvas");
                Check(_layoutHeader.Size.Y<=46,"header stays compact instead of scaling with resolution");
                Check(_play.Size.Y<=36,"play button stays desktop sized");
                Check(scene.Size.X>=actual.X*(actual.X<1500?.43f:.60f),"3D view receives available horizontal space");
                Check(scene.Size.Y>=actual.Y*.46f,"3D view retains useful height");
                Check(_layoutInspectorDock.GetGlobalRect().End.X<=actual.X+2,"inspector remains in bounds");
                Check(_layoutLibraryDock.Size.X<actual.X*.25f,"library is a compact side dock");
                Check(scene.Position.X>=0&&scene.End.X<=actual.X+2,"viewport remains inside window");
                GD.Print($"LAYOUT_METRICS window={size.X}x{size.Y} header={_layoutHeader.Size.Y:0} button={_play.Size.Y:0} scene={scene.Size.X:0}x{scene.Size.Y:0} library={_layoutLibraryDock.Size.X:0} inspector={_layoutInspectorDock.Size.X:0}");
            }
            GD.Print("RESPONSIVE_LAYOUT_OK checks="+checks);return checks;
        }
        finally{_libraryExpanded=originalLibraryExpanded;_layoutBreakpoint=-1;window.Size=originalSize;window.Mode=originalMode;ApplyResponsiveLayout();}
    }
}
