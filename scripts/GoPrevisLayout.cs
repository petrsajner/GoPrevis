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
    PanelContainer _layoutTreeDock=null!,_layoutLibraryDock=null!,_layoutInspectorDock=null!;
    VSplitContainer _layoutWorkSplit=null!;
    Control _layoutLibrarySection=null!,_layoutOutlinerSection=null!;
    HSplitContainer _layoutTreeSplit=null!,_layoutLibrarySplit=null!,_layoutInspectorSplit=null!;
    ScrollContainer _layoutInspectorScroll=null!;
    SubViewportContainer _layoutCameraPreview=null!;
    Button _finishPathButton=null!;
    Control _layoutHeader=null!,_layoutTimelinePane=null!;
    HBoxContainer? _transportRow;
    PythonEnvironmentDialog? _pythonEnvironmentDialog;
    int _layoutBreakpoint=-1;

    void BuildResponsiveUi()
    {
        _layoutRoot=new VBoxContainer();_layoutRoot.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _layoutRoot.AddThemeConstantOverride("separation",1);AddChild(_layoutRoot);

        var fileMenu=new MenuButton{Text="File",FocusMode=FocusModeEnum.None};
        var filePopup=fileMenu.GetPopup();
        foreach(var (id,title) in new[]{(0,"New scene"),(1,"Open project…"),(2,"Save project"),(8,"Save project as…"),(13,"Missing files…"),(3,"Import motion…"),(15,"Import object motion…"),(4,"Import 3D model…"),(14,"Import sound…"),(5,"Export shot…"),(6,"Export frame…"),(7,"Open car chase demo")}){filePopup.AddItem(title,id);if(id==1)AddRecentProjectsMenu(filePopup);}
        filePopup.IdPressed+=id=>{if(id==2){SaveProject();return;}if(OperationRunning())return;switch(id){case 15:ImportObjectMotion();break;case 0:NewScene();break;case 1:OpenProject();break;case 2:SaveProject();break;case 3:ImportMotion();break;case 4:ImportModel();break;case 14:ImportSound();break;case 5:OpenShotExport();break;case 6:ExportFrame();break;case 7:OpenCarChaseDemo();break;case 8:SaveProjectAs();break;case 13:ShowMissingFiles();break;}};
        var editMenu=new MenuButton{Text="Edit",FocusMode=FocusModeEnum.None};
        foreach(var item in new[]{"Undo","Redo","Duplicate selected","Group under Null (Ctrl+G)","Delete selected"})editMenu.GetPopup().AddItem(item);
        editMenu.GetPopup().IdPressed+=id=>{if(OperationRunning())return;switch(id){case 0:Undo();break;case 1:Redo();break;case 2:DuplicateSelected();break;case 3:GroupSelectedUnderNull();break;case 4:DeleteSelected();break;}};
        ConfigureTimelineEditMenu(editMenu.GetPopup());

        var addMenu=new MenuButton{Text="Add",FocusMode=FocusModeEnum.None};
        var addPopup=addMenu.GetPopup();
        addPopup.AddItem("Null / Pivot (empty axis)",5);
        addPopup.AddSeparator();
        addPopup.AddItem("Point light",0);
        addPopup.AddItem("Directional light",1);
        addPopup.AddSeparator();
        addPopup.AddItem("Camera from current view",2);
        addPopup.AddItem("Duplicate active camera",3);
        addPopup.AddSeparator();
        addPopup.AddItem("Blockout box",4);
        addPopup.AddItem("Dome (editable values)",6);
        addPopup.IdPressed+=id=>{if(OperationRunning())return;switch(id){case 0:AddSceneLight("point_light");break;case 1:AddSceneLight("directional_light");break;case 2:AddCameraFromView(false);break;case 3:AddCameraFromView(true);break;case 4:AddFromLibrary("box");break;case 5:AddNullHelper();break;case 6:AddShape("dome");break;}};

        var viewMenu=new MenuButton{Text="View",FocusMode=FocusModeEnum.None};
        var viewPopup=viewMenu.GetPopup();
        viewPopup.AddItem("Perspective",0);
        viewPopup.AddItem("Top (Numpad 7)",1);
        viewPopup.AddItem("Front (Numpad 1)",2);
        viewPopup.AddItem("Right (Numpad 3)",3);
        viewPopup.AddItem("Back (Ctrl+Numpad 1)",4);
        viewPopup.AddItem("Left (Ctrl+Numpad 3)",5);
        viewPopup.AddSeparator();
        viewPopup.AddItem("Toggle Camera view (Numpad 0)",6);
        viewPopup.AddItem("Frame selected (F)",7);
        viewPopup.AddItem("Reset working view",8);
        viewPopup.AddSeparator();
        viewPopup.AddItem("Toggle Rule of thirds",9);
        viewPopup.AddItem("Toggle Safe frames",10);
        viewPopup.IdPressed+=id=>{if(OperationRunning())return;switch(id){case 0:SetEditorAxisView("Perspective");break;case 1:SetEditorAxisView("Top");break;case 2:SetEditorAxisView("Front");break;case 3:SetEditorAxisView("Right");break;case 4:SetEditorAxisView("Back");break;case 5:SetEditorAxisView("Left");break;case 6:TogglePilot();break;case 7:FrameSelected();break;case 8:if(_pilot)TogglePilot();ResetEditorView();RefreshViewportViewMenu();break;case 9:ChangeSceneSetting(s=>s.ShowRuleOfThirds=!s.ShowRuleOfThirds);break;case 10:ChangeSceneSetting(s=>s.ShowSafeFrames=!s.ShowSafeFrames);break;}};

        var toolsMenu=new MenuButton{Text="Tools",FocusMode=FocusModeEnum.None};
        var toolsPopup=toolsMenu.GetPopup();
        toolsPopup.AddItem("Command Palette… (Ctrl+K)",949);
        toolsPopup.AddItem("Scene states…",953);
        toolsPopup.AddItem("Continuity checks…",954);
        toolsPopup.AddItem("Check the set…",955);
        toolsPopup.AddItem("Preferences & navigation…",950);
        toolsPopup.AddSeparator();
        ConfigureMcpMenu(toolsPopup);
        toolsPopup.AddItem("Python environment…",952);
        toolsPopup.IdPressed+=id=>
        {
            if(OperationRunning())return;
            if(id==949){OpenCommandPalette();return;}
            if(id==950){OpenPreferencesDialog();return;}
            if(id==953){OpenStatesDialog();return;}
            if(id==954){OpenChecksDialog();return;}
            if(id==955){OpenSetCheckDialog();return;}
            if(id!=952)return;
            if(_pythonEnvironmentDialog==null)
            {
                _pythonEnvironmentDialog=new PythonEnvironmentDialog();
                AddChild(_pythonEnvironmentDialog);
            }
            _pythonEnvironmentDialog.Open();
        };

        var helpMenu=new MenuButton{Text="Help",FocusMode=FocusModeEnum.None};
        var helpPopup=helpMenu.GetPopup();
        helpPopup.AddItem("Keyboard & timeline shortcuts…",0);
        helpPopup.AddItem("Open English PDF User Guide",1);
        helpPopup.AddSeparator();
        helpPopup.AddItem("About GoPrevis",2);
        helpPopup.IdPressed+=id=>{switch(id){case 0:ShowTimelineShortcutGuide();break;case 1:OpenBundledPdfManual();break;case 2:ShowAboutDialog();break;}};

        filePopup.AddSeparator();
        filePopup.AddItem("Export scene archive…", 12);
        filePopup.IdPressed += id => { if (id == 12 && !IsBusy) ExportSceneArchive(); };
        ConfigureAnimatedExportMenu(filePopup);
        var export=Button("Export shot",OpenShotExport);export.AddThemeStyleboxOverride("normal",CompactStyle(new Color("e5e2ec"),8,4));export.AddThemeStyleboxOverride("hover",CompactStyle(new Color("f4f2f8"),8,4));export.AddThemeColorOverride("font_color",new Color("202026"));
        _projectSetupButton=Button("Project · 16:9 · 24 fps",OpenProjectSetup);_projectSetupButton.TooltipText="Shot aspect ratio, resolution and frame rate";
        _projectNameLabel=Text("Untitled",13);_projectNameLabel.SizeFlagsHorizontal=SizeFlags.ExpandFill;_projectNameLabel.ClipText=true;_projectNameLabel.TextOverrunBehavior=TextServer.OverrunBehavior.TrimEllipsis;_projectNameLabel.HorizontalAlignment=HorizontalAlignment.Center;_projectNameLabel.MouseFilter=MouseFilterEnum.Pass;RefreshProjectIdentity();
        var headerMenuStyle=CompactStyle(new Color("222228"),5,4);
        var headerMenuHover=CompactStyle(new Color("303039"),5,4);
        foreach(var mb in new[]{fileMenu,editMenu,addMenu,viewMenu,toolsMenu,helpMenu})
        {
            mb.AddThemeStyleboxOverride("normal",headerMenuStyle);
            mb.AddThemeStyleboxOverride("hover",headerMenuHover);
        }
        var aiBtn=Button("AI Director",OpenAiDirector);aiBtn.AddThemeStyleboxOverride("normal",headerMenuStyle);aiBtn.AddThemeStyleboxOverride("hover",headerMenuHover);
        _projectSetupButton.AddThemeStyleboxOverride("normal",headerMenuStyle);_projectSetupButton.AddThemeStyleboxOverride("hover",headerMenuHover);
        var saveBtn=Button("Save",SaveProject);saveBtn.AddThemeStyleboxOverride("normal",headerMenuStyle);saveBtn.AddThemeStyleboxOverride("hover",headerMenuHover);
        var cmdButton=Button("⌘",OpenCommandPalette);cmdButton.TooltipText="Command Palette (Ctrl+K) · jump to any tool, object, camera, view, or workspace";cmdButton.AddThemeFontSizeOverride("font_size",11);cmdButton.AddThemeStyleboxOverride("normal",headerMenuStyle);cmdButton.AddThemeStyleboxOverride("hover",headerMenuHover);cmdButton.CustomMinimumSize=new Vector2(24,0);
        var header=Row(Text("GOPREVIS "+AppVersion,14),fileMenu,editMenu,addMenu,viewMenu,toolsMenu,helpMenu,BuildHistoryControls(),BuildWorkspacePresetMenu(),cmdButton,_projectNameLabel,aiBtn,_projectSetupButton,saveBtn,export);
        header.AddThemeConstantOverride("separation",3);_layoutHeader=CompactPanel(header,4,2);_layoutRoot.AddChild(_layoutHeader);

        _layoutWorkSplit=new VSplitContainer{SizeFlagsVertical=SizeFlags.ExpandFill,SizeFlagsHorizontal=SizeFlags.ExpandFill,DraggerVisibility=SplitContainer.DraggerVisibilityEnum.Visible};
        _layoutWorkSplit.AddThemeConstantOverride("separation",5);_layoutRoot.AddChild(_layoutWorkSplit);
        var upper=new HBoxContainer{SizeFlagsVertical=SizeFlags.ExpandFill,SizeFlagsHorizontal=SizeFlags.ExpandFill};upper.AddThemeConstantOverride("separation",1);_layoutWorkSplit.AddChild(upper);

        var rail=new VBoxContainer{CustomMinimumSize=new Vector2(60,0)};rail.AddThemeConstantOverride("separation",3);
        foreach(var (category,iconKey,tip) in new[]{
            ("Outliner","rail_outliner","Scene tree: folders, visibility & locking. Closes the library."),
            ("Models","rail_models","People & animal rigs"),
            ("Objects","rail_objects","Props, furniture, vehicles & architecture"),
            ("Scene","rail_scene","Scene lighting, background, ground & guides"),
            ("Poses","rail_poses","Static poses for people & animals"),
            ("Motions","rail_motions","Mocap, animal motions & saved animations"),
            ("Cameras","rail_cameras","Shot cameras & camera movement presets")
        })
        {
            string captured=category;
            var button=Button(category,()=>ShowCategory(_category==captured?"Outliner":captured),true);
            button.Icon=UiIcon(iconKey,new Color("ccc8da"),14);
            button.IconAlignment=HorizontalAlignment.Center;
            button.VerticalIconAlignment=VerticalAlignment.Top;
            button.TooltipText=tip;button.ClipText=true;button.CustomMinimumSize=new Vector2(58,38);
            button.AddThemeFontSizeOverride("font_size",10);
            button.AddThemeStyleboxOverride("normal",CompactStyle(new Color("1a1a20"),2,2));
            button.AddThemeStyleboxOverride("hover",CompactStyle(new Color("303039"),2,2));
            var railPressed=CompactStyle(new Color("383045"),2,2);railPressed.BorderColor=new Color("706185");railPressed.SetBorderWidthAll(1);
            button.AddThemeStyleboxOverride("pressed",railPressed);
            rail.AddChild(button);_tabs[category]=button;
        }
        rail.AddChild(new Control{SizeFlagsVertical=SizeFlags.ExpandFill});_layoutRail=CompactPanel(rail,2,5);upper.AddChild(_layoutRail);

        _layoutLibrarySplit=new HSplitContainer{SizeFlagsHorizontal=SizeFlags.ExpandFill,SizeFlagsVertical=SizeFlags.ExpandFill,DraggerVisibility=SplitContainer.DraggerVisibilityEnum.Visible};
        _layoutLibrarySplit.AddThemeConstantOverride("separation",5);
        _layoutTreeSplit=new HSplitContainer{SizeFlagsHorizontal=SizeFlags.ExpandFill,SizeFlagsVertical=SizeFlags.ExpandFill,DraggerVisibility=SplitContainer.DraggerVisibilityEnum.Visible};
        _layoutTreeSplit.AddThemeConstantOverride("separation",5);upper.AddChild(_layoutTreeSplit);
        _layoutOutlinerSection=BuildSceneOutlinerSection();
        _layoutTreeDock=CompactPanel(_layoutOutlinerSection,6,6);_layoutTreeDock.AddChild(BuildCutCameraPanel());_layoutTreeDock.CustomMinimumSize=new Vector2(TreeMinimumWidth,0);_layoutTreeDock.SizeFlagsHorizontal=SizeFlags.Fill;_layoutTreeDock.SizeFlagsVertical=SizeFlags.ExpandFill;
        _layoutTreeSplit.AddChild(_layoutTreeDock);_layoutTreeSplit.AddChild(_layoutLibrarySplit);
        _layoutTreeSplit.DragEnded+=()=>{if(CutMode)LibraryPrefs.CutCamerasWidth=_layoutTreeDock.Size.X;else LibraryPrefs.TreeWidth=_layoutTreeDock.Size.X;SaveLibraryPreferences();};
        var librarySection=new VBoxContainer{CustomMinimumSize=new Vector2(200,120),SizeFlagsHorizontal=SizeFlags.ExpandFill,SizeFlagsVertical=SizeFlags.ExpandFill};librarySection.AddThemeConstantOverride("separation",5);
        _libraryExpanded=LibraryPrefs.Expanded;_libraryExpandButton=Button(_libraryExpanded?"Collapse":"Expand",ToggleLibrarySize);_libraryExpandButton.TooltipText="Expand the library for browsing and drag-and-drop";var closeLibrary=Button("✕",()=>ShowCategory("Outliner"));closeLibrary.TooltipText="Close the library. + Add or the buttons on the left open it again.";librarySection.AddChild(Row(Text("LIBRARY",11,true),Space(),_libraryExpandButton,closeLibrary));
        var libraryScroll=new ScrollContainer{SizeFlagsVertical=SizeFlags.ExpandFill,SizeFlagsHorizontal=SizeFlags.ExpandFill,HorizontalScrollMode=ScrollContainer.ScrollMode.Disabled};
        _library=new VBoxContainer{SizeFlagsHorizontal=SizeFlags.ExpandFill,SizeFlagsVertical=SizeFlags.ExpandFill};_library.AddThemeConstantOverride("separation",5);libraryScroll.AddChild(_library);librarySection.AddChild(libraryScroll);
        _layoutLibrarySection=librarySection;
        _layoutLibraryDock=CompactPanel(_layoutLibrarySection,6,6);_layoutLibraryDock.CustomMinimumSize=new Vector2(260,0);_layoutLibraryDock.SizeFlagsHorizontal=SizeFlags.Fill;_layoutLibraryDock.SizeFlagsVertical=SizeFlags.ExpandFill;_layoutLibrarySplit.AddChild(_layoutLibraryDock);

        _layoutInspectorSplit=new HSplitContainer{SizeFlagsHorizontal=SizeFlags.ExpandFill,SizeFlagsVertical=SizeFlags.ExpandFill,DraggerVisibility=SplitContainer.DraggerVisibilityEnum.Visible};
        _layoutInspectorSplit.AddThemeConstantOverride("separation",5);_layoutLibrarySplit.AddChild(_layoutInspectorSplit);_layoutInspectorSplit.MinimumSizeChanged+=FitLibraryDock;
        var center=new VBoxContainer{CustomMinimumSize=new Vector2(340,180),SizeFlagsHorizontal=SizeFlags.ExpandFill,SizeFlagsVertical=SizeFlags.ExpandFill};center.AddThemeConstantOverride("separation",1);_layoutInspectorSplit.AddChild(center);
        _drawPathButton=Button("Draw path",StartDrawingPath,true);_finishPathButton=Button("Finish",FinishDrawingPath);_finishPathButton.Visible=false;
        _viewportToolbarPanel=CompactPanel(BuildUnifiedViewportToolbar(),4,2);center.AddChild(_viewportToolbarPanel);center.AddChild(BuildCutTitle());
        _sceneContainer=CreateSceneViewportContainer();_sceneContainer.Stretch=true;_sceneContainer.SizeFlagsVertical=SizeFlags.ExpandFill;_sceneContainer.SizeFlagsHorizontal=SizeFlags.ExpandFill;_sceneContainer.MouseFilter=MouseFilterEnum.Stop;
        _sceneViewport=new SubViewport{Size=new Vector2I(800,500),RenderTargetUpdateMode=SubViewport.UpdateMode.Always,HandleInputLocally=true,PositionalShadowAtlasSize=2048,Msaa3D=Viewport.Msaa.Msaa4X};_sceneContainer.AddChild(_sceneViewport);_sceneContainer.GuiInput+=ViewportInput;center.AddChild(_sceneContainer);
        _framing=new CameraFrameOverlay{App=this,MouseFilter=MouseFilterEnum.Ignore};_framing.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);_sceneContainer.AddChild(_framing);BuildPoseViewportOverlay();BuildObjectGizmoOverlay();BuildViewportCompassOverlay();

        var right=new VBoxContainer{SizeFlagsHorizontal=SizeFlags.ExpandFill,SizeFlagsVertical=SizeFlags.ExpandFill};right.AddThemeConstantOverride("separation",5);
        var previewToggle=Button("Preview",()=>{_previewAspect!.Visible=!_previewAspect.Visible;RefreshPreviewRendering();});previewToggle.TooltipText="Show or hide the active camera preview";
        _cameraChoice=new OptionButton{SizeFlagsHorizontal=SizeFlags.ExpandFill,FitToLongestItem=false,ClipText=true};_cameraChoice.ItemSelected+=i=>{if(!_refreshing&&i>=0&&i<_cameras.Count)SelectCamera(_cameras[(int)i]);};right.AddChild(Row(_cameraChoice,previewToggle));right.AddChild(BuildStateRow());
        _previewAspect=new AspectRatioContainer{Ratio=ProjectAspect,StretchMode=AspectRatioContainer.StretchModeEnum.Fit,CustomMinimumSize=new Vector2(0,144),MouseFilter=MouseFilterEnum.Ignore};
        _layoutCameraPreview=new SubViewportContainer{Stretch=true,MouseFilter=MouseFilterEnum.Ignore};
        _previewAspect.Resized+=FitCompactPreview;
        _previewViewport=new SubViewport{Size=new Vector2I(480,270),RenderTargetUpdateMode=SubViewport.UpdateMode.Always,PositionalShadowAtlasSize=2048,Msaa3D=Viewport.Msaa.Msaa4X};_layoutCameraPreview.AddChild(_previewViewport);_previewGuides=new PreviewGuideOverlay{App=this,MouseFilter=MouseFilterEnum.Ignore};_previewGuides.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);_layoutCameraPreview.AddChild(_previewGuides);_previewAspect.AddChild(_layoutCameraPreview);right.AddChild(_previewAspect);
        _cameraInfo=Text("Active camera",11,true);_cameraInfo.ClipText=true;right.AddChild(_cameraInfo);
        _cameraQuickControls=new VBoxContainer();_cameraQuickControls.AddThemeConstantOverride("separation",4);right.AddChild(_cameraQuickControls);
        _pilotButton=Button("Camera view",TogglePilot,true);_pilotButton.AddThemeFontSizeOverride("font_size",11);_pilotButton.TooltipText="Enter or exit the active shot camera (Numpad 0).";
        _lens=Spin(1,300,.1,35,true);_lens.CustomMinimumSize=new Vector2(58,0);_lens.ValueChanged+=ChangeCameraLens;
        var keyCam=Button("◆",CaptureCameraKey);keyCam.TooltipText="Key active camera transform and focal length";keyCam.AddThemeFontSizeOverride("font_size",11);
        var quickRow=Row(_pilotButton,Text("Lens",11,true),_lens,Text("mm",10,true),keyCam);quickRow.AddThemeConstantOverride("separation",4);
        _cameraQuickControls.AddChild(quickRow);
        var cameraBackground=Button("Camera background…",OpenActiveCameraBackground);cameraBackground.AddThemeFontSizeOverride("font_size",11);cameraBackground.TooltipText="Image or video reference for the active camera. Editor only; excluded from exports.";right.AddChild(cameraBackground);
        right.AddChild(new HSeparator());_layoutInspectorScroll=new ScrollContainer{SizeFlagsVertical=SizeFlags.ExpandFill,SizeFlagsHorizontal=SizeFlags.ExpandFill,HorizontalScrollMode=ScrollContainer.ScrollMode.Disabled,FollowFocus=true};
        _inspector=new VBoxContainer{SizeFlagsHorizontal=SizeFlags.ExpandFill};_inspector.AddThemeConstantOverride("separation",6);_layoutInspectorScroll.AddChild(_inspector);right.AddChild(_layoutInspectorScroll);BuildInspector();
        foreach(var label in Descendants(_inspector).OfType<Label>())if(label.Text.Length>40)label.AutowrapMode=TextServer.AutowrapMode.WordSmart;
        foreach(var option in Descendants(_inspector).OfType<OptionButton>()){option.FitToLongestItem=false;option.ClipText=true;}
        _layoutInspectorBody=right;_layoutInspectorDock=CompactPanel(right,7,6);_layoutInspectorDock.AddChild(BuildCutShotPanel());_layoutInspectorDock.CustomMinimumSize=new Vector2(286,0);_layoutInspectorDock.SizeFlagsHorizontal=SizeFlags.Fill;_layoutInspectorDock.SizeFlagsVertical=SizeFlags.ExpandFill;_layoutInspectorSplit.AddChild(_layoutInspectorDock);

        var timelinePane=new VBoxContainer{CustomMinimumSize=new Vector2(0,300),SizeFlagsHorizontal=SizeFlags.ExpandFill};timelinePane.AddThemeConstantOverride("separation",1);_layoutWorkSplit.AddChild(timelinePane);_layoutTimelinePane=timelinePane;
        var tBtnStyle=CompactStyle(new Color("222228"),5,3);
        var tBtnHover=CompactStyle(new Color("303039"),5,3);
        Button TransportBtn(string text,string tip,Action onClick,bool toggle=false)
        {
            var b=Button(text,onClick,toggle);b.TooltipText=tip;b.AddThemeFontSizeOverride("font_size",11);
            b.AddThemeStyleboxOverride("normal",tBtnStyle);b.AddThemeStyleboxOverride("hover",tBtnHover);
            if(toggle){var on=CompactStyle(new Color("3a3150"),5,3);on.BorderColor=new Color("8f7cc9");on.SetBorderWidthAll(1);foreach(string state in new[]{"pressed","hover_pressed"})b.AddThemeStyleboxOverride(state,on);}
            return b;
        }
        _play=TransportBtn("▶","Play / pause (Space)",TogglePlay);_play.CustomMinimumSize=new Vector2(26,0);
        var toStart=TransportBtn("|◀","Jump to start (Home)",()=>SetTime(_workArea.Enabled?_workArea.Start:0));
        var prevFrame=TransportBtn("‹","Previous frame (,)",()=>StepFrame(-1));
        var nextFrame=TransportBtn("›","Next frame (.)",()=>StepFrame(1));
        var prevKey=_prevKeyButton=TransportBtn("«◆","Previous keyframe ([ or Alt+Left)",()=>JumpToAdjacentKey(-1));
        var nextKey=_nextKeyButton=TransportBtn("◆»","Next keyframe (] or Alt+Right)",()=>JumpToAdjacentKey(1));
        _autoKeyButton=TransportBtn("● Auto","Auto key: automatically record keyframes when editing transforms or parameters",()=>SetAutoKey(!_autoKey),true);
        StyleAutoKeyButton();
        _timeLabel=Text("00:00:00",13);_timeLabel.Visible=false;
        _timeDisplayButton=TransportBtn("00:00:00","Click to switch between Timecode (MM:SS:FF) and Frame counter",ToggleTimeDisplayFormat);
        _timeDisplayButton.CustomMinimumSize=new Vector2(62,0);
        _scrub=new HSlider{MinValue=0,MaxValue=_duration,Step=1.0/_fps,SizeFlagsHorizontal=SizeFlags.ExpandFill};_scrub.ValueChanged+=v=>{if(!_refreshing)SetTime(v);};
        _durationField=Spin(.1,600,.1,_duration,true);_durationField.CustomMinimumSize=new Vector2(52,0);_durationField.SizeFlagsHorizontal=SizeFlags.ShrinkEnd;_durationField.TooltipText="Scene duration in seconds";_durationField.ValueChanged+=v=>{if(_refreshing||IsBusy)return;PushUndo();_duration=v;_scrub.MaxValue=v;_animationTimeRange.SetDocument(_duration,_fps);SetTime(Math.Min(_time,v));};
        _fpsChoice=new OptionButton();FillFrameRates(_fpsChoice,"");SelectFps(_fpsChoice,_fps);_fpsChoice.TooltipText="Scene frame rate · more options in Project setup";_fpsChoice.ItemSelected+=i=>{if(!_refreshing)ChangeProjectFps(SelectedFps(_fpsChoice));};
        var transport=Row(toStart,prevFrame,_play,nextFrame,prevKey,nextKey,_autoKeyButton,_timeDisplayButton,_timeLabel,Text("Len",10,true),_durationField,Text("fps",10,true),_fpsChoice,BuildCutTransport(),_scrub,Space(),_cutExportMenu=BuildCutExportMenu(),_shotsToggle=TransportBtn("Shots","Show or hide the shots of the film on the time axis",ToggleShotStrip,true));_scrub.Visible=_cutExportMenu.Visible=false;foreach(string state in new[]{"normal","hover"})_cutExportMenu.AddThemeStyleboxOverride(state,state=="hover"?tBtnHover:tBtnStyle);_cutExportMenu.AddThemeFontSizeOverride("font_size",11);_transportRow=transport;transport.AddThemeConstantOverride("separation",3);timelinePane.AddChild(CompactPanel(transport,5,2));
        _timeline=new TimelineView{App=this,CustomMinimumSize=new Vector2(0,150),SizeFlagsHorizontal=SizeFlags.ExpandFill};
        var timelineScroll=new ScrollContainer{SizeFlagsVertical=SizeFlags.ExpandFill,SizeFlagsHorizontal=SizeFlags.ExpandFill,HorizontalScrollMode=ScrollContainer.ScrollMode.Disabled};timelineScroll.AddChild(_timeline);
        InstallAnimationWorkspace(timelinePane,timelineScroll);BuildAnimatedPropertyInspector();
        _status=Text("Ready",11,true);_status.ClipText=true;_status.SizeFlagsHorizontal=SizeFlags.ExpandFill;_status.TooltipText="RMB orbit · MMB pan · Alt+MMB zoom · Shift: 3D transforms · F frame selection";_layoutRoot.AddChild(CompactPanel(Row(_status,Text(AppCopyright,10,true)),6,1));

        _fileDialog=new FileDialog{Access=FileDialog.AccessEnum.Filesystem,UseNativeDialog=SystemFileWindows};void Chosen(string path){var action=_fileAction;_fileAction=null;_fileCancelled=null;_fileDialog.Hide();try{action?.Invoke(path);}catch(Exception ex){Error(ex.Message);}}_fileDialog.FileSelected+=Chosen;_fileDialog.DirSelected+=Chosen;_fileDialog.Canceled+=()=>{var cancelled=_fileCancelled;_fileCancelled=null;_fileAction=null;cancelled?.Invoke();};AddChild(_fileDialog);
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
        if(breakpoint!=_layoutBreakpoint)
        {
            _layoutBreakpoint=breakpoint;
            if(_workspacePreset=="Layout")_layoutInspectorDock.CustomMinimumSize=new Vector2(breakpoint==0?270:286,0);
        }
        if(_workspacePreset=="Animate")
        {
            _layoutInspectorDock.CustomMinimumSize=new Vector2(262,0);
            _layoutTimelinePane.CustomMinimumSize=new Vector2(0,Math.Clamp(height*.46f,280,560));
        }
        else if(_workspacePreset=="Camera")
        {
            float dualInspector=Math.Clamp(width*.34f,320,Math.Max(320,Math.Min(540,width-660)));
            _layoutInspectorDock.CustomMinimumSize=new Vector2(dualInspector,0);
            _layoutTimelinePane.CustomMinimumSize=new Vector2(0,Math.Clamp(height*.22f,220,310));
        }
        else if(CutMode)
        {
            _layoutInspectorDock.CustomMinimumSize=new Vector2(width<1450?250:width<2150?290:340,0);
            _layoutTimelinePane.CustomMinimumSize=new Vector2(0,Math.Clamp(height*.27f,220,420)+(_sounds.Count>0?_soundPanel!.CustomMinimumSize.Y:0));
        }
        else
        {
            _layoutTimelinePane.CustomMinimumSize=new Vector2(0,Math.Clamp(height*.30f,250,430));
        }
        if(!CutMode&&_shotStripPanel?.Visible==true&&_shots.Count>0)_layoutTimelinePane.CustomMinimumSize+=new Vector2(0,_shotStripPanel.CustomMinimumSize.Y);
        ShowLeftDocks();FitCompactPreview();UpdateViewportToolbarCompact(width);UpdateCompactChrome();FitLibraryDock();
    }
    const float TreeMinimumWidth=200;
    /// <summary>The scene tree stays in view and the library opens next to it. A narrow window has room for one of them.</summary>
    void ShowLeftDocks()
    {
        if(_layoutTreeDock==null||_layoutLibraryDock==null)return;
        float width=GetViewportRect().Size.X;bool library=_category!="Outliner",room=_workspacePreset!="Animate"||width>=1280;
        _layoutLibraryDock.Visible=room&&library;_layoutTreeDock.Visible=room&&(!library||width>=1450);
        if(CutMode){_layoutTreeSplit.SplitOffsets=new[]{(int)(LibraryPrefs.CutCamerasWidth>0?LibraryPrefs.CutCamerasWidth:width<1450?250:width<2150?340:430)};return;}
        float tree=LibraryPrefs.TreeWidth>0?LibraryPrefs.TreeWidth:width<1450?238:width<2150?270:330;
        _layoutTreeSplit.SplitOffsets=new[]{(int)tree};
    }
    /// <summary>Sizes the Library dock. Expanded, it takes the width the 3D view and the inspector can spare, so the row never grows wider than the window.</summary>
    void FitLibraryDock()
    {
        if(_layoutRoot==null)return;float width=GetViewportRect().Size.X,compact=width<1450?238:width<2150?260:280,wanted=compact;
        if(_libraryExpanded)
        {
            // The rest of the row is measured: the inspector and the viewport toolbar change their minimum width with the workspace and the selection.
            float others=_layoutTreeSplit.GetParent<Control>().GetCombinedMinimumSize().X-(_layoutLibraryDock.Visible?_layoutLibraryDock.GetCombinedMinimumSize().X:0);
            wanted=Math.Clamp(width*.38f,compact,Math.Max(compact,Math.Min(1000,width-others)));
        }
        if(_layoutLibraryDock.CustomMinimumSize.X!=wanted)_layoutLibraryDock.CustomMinimumSize=new Vector2(wanted,0);
    }
    void FitCompactPreview(){if(_previewAspect==null||_previewAspect.Size.X<1)return;float height=Math.Min(280,Mathf.Round(_previewAspect.Size.X/ProjectAspect));if(Math.Abs(_previewAspect.CustomMinimumSize.Y-height)>.5f)_previewAspect.CustomMinimumSize=new Vector2(0,height);_previewAspect.Ratio=ProjectAspect;}
    void UpdateCompactChrome(){if(_finishPathButton!=null)_finishPathButton.Visible=_drawingPath;}
}
