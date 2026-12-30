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
    VBoxContainer _layoutRoot=null!;
    PanelContainer _layoutTreeDock=null!,_layoutLibraryDock=null!,_layoutInspectorDock=null!;
    VSplitContainer _layoutWorkSplit=null!;
    Control _layoutLibrarySection=null!,_layoutOutlinerSection=null!;
    HSplitContainer _layoutTreeSplit=null!,_layoutLibrarySplit=null!,_layoutInspectorSplit=null!;
    ScrollContainer _layoutInspectorScroll=null!;
    SubViewportContainer _layoutCameraPreview=null!;
    Button _finishPathButton=null!;
    Control _layoutHeader=null!,_layoutTimelinePane=null!;
    HBoxContainer? _transportRow;
    GridContainer _libraryTabs=null!;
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

        var addMenu=new MenuButton{Text="Add",FocusMode=FocusModeEnum.None};FillAddMenu(addMenu.GetPopup());
        var viewMenu=new MenuButton{Text="View",FocusMode=FocusModeEnum.None};FillViewMenu(viewMenu.GetPopup());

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
        var export=BuildExportMenu();
        _projectSetupButton=Button("16:9 · 24 fps",OpenProjectSetup);_projectSetupButton.TooltipText="Project setup: aspect ratio, resolution and frame rate";
        _projectNameLabel=Text("Untitled",13);_projectNameLabel.SizeFlagsHorizontal=SizeFlags.ExpandFill;_projectNameLabel.ClipText=true;_projectNameLabel.TextOverrunBehavior=TextServer.OverrunBehavior.TrimEllipsis;_projectNameLabel.HorizontalAlignment=HorizontalAlignment.Right;_projectNameLabel.MouseFilter=MouseFilterEnum.Pass;RefreshProjectIdentity();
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
        // Both sides take the same room, so the workspaces stay in the middle.
        var headerLeft=Row(Text("GOPREVIS "+AppVersion,14),fileMenu,editMenu,addMenu,viewMenu,toolsMenu,helpMenu);
        var headerRight=Row(_projectNameLabel,_projectSetupButton,BuildHistoryControls(),aiBtn,saveBtn,export);
        foreach(var side in new[]{headerLeft,headerRight}){side.SizeFlagsHorizontal=SizeFlags.ExpandFill;side.AddThemeConstantOverride("separation",3);}
        var header=Row(headerLeft,BuildWorkspaceTabs(),headerRight);
        header.AddThemeConstantOverride("separation",3);_layoutHeader=CompactPanel(header,4,2);_layoutRoot.AddChild(_layoutHeader);

        _layoutWorkSplit=new VSplitContainer{SizeFlagsVertical=SizeFlags.ExpandFill,SizeFlagsHorizontal=SizeFlags.ExpandFill,DraggerVisibility=SplitContainer.DraggerVisibilityEnum.Visible};
        _layoutWorkSplit.AddThemeConstantOverride("separation",5);_layoutRoot.AddChild(_layoutWorkSplit);
        var upper=new HBoxContainer{SizeFlagsVertical=SizeFlags.ExpandFill,SizeFlagsHorizontal=SizeFlags.ExpandFill};upper.AddThemeConstantOverride("separation",1);_layoutWorkSplit.AddChild(upper);

        // The kinds of the library stand above its items.
        _libraryTabs=new GridContainer{Columns=3,SizeFlagsHorizontal=SizeFlags.ExpandFill};_libraryTabs.AddThemeConstantOverride("h_separation",3);_libraryTabs.AddThemeConstantOverride("v_separation",3);
        foreach(var (category,iconKey,tip) in new[]{
            ("Models","rail_models","People & animal rigs"),
            ("Objects","rail_objects","Props, furniture, vehicles & architecture"),
            ("Motions","rail_motions","Mocap, animal motions & saved animations"),
            ("Poses","rail_poses","Static poses for people & animals"),
            ("Cameras","rail_cameras","Shot cameras & camera movement presets"),
            ("Scene","rail_scene","Scene lighting, background, ground & guides")
        })
        {
            string captured=category;
            var button=Button(category,()=>ShowCategory(captured),true);
            button.Icon=UiIcon(iconKey,new Color("ccc8da"),13);button.TooltipText=tip;button.ClipText=true;button.SizeFlagsHorizontal=SizeFlags.ExpandFill;button.CustomMinimumSize=new Vector2(0,24);
            button.AddThemeFontSizeOverride("font_size",11);
            button.AddThemeStyleboxOverride("normal",CompactStyle(new Color("222228"),5,3));
            button.AddThemeStyleboxOverride("hover",CompactStyle(new Color("303039"),5,3));
            foreach(string state in new[]{"pressed","hover_pressed"})button.AddThemeStyleboxOverride(state,CompactStyle(new Color("4a3d70"),5,3));
            _libraryTabs.AddChild(button);_tabs[category]=button;
        }

        _layoutLibrarySplit=new HSplitContainer{SizeFlagsHorizontal=SizeFlags.ExpandFill,SizeFlagsVertical=SizeFlags.ExpandFill,DraggerVisibility=SplitContainer.DraggerVisibilityEnum.Visible};
        _layoutLibrarySplit.AddThemeConstantOverride("separation",5);
        _layoutTreeSplit=new HSplitContainer{SizeFlagsHorizontal=SizeFlags.ExpandFill,SizeFlagsVertical=SizeFlags.ExpandFill,DraggerVisibility=SplitContainer.DraggerVisibilityEnum.Visible};
        _layoutTreeSplit.AddThemeConstantOverride("separation",5);upper.AddChild(_layoutTreeSplit);
        _layoutOutlinerSection=BuildSceneOutlinerSection();
        _layoutTreeDock=CompactPanel(_layoutOutlinerSection,6,6);_layoutTreeDock.AddChild(BuildCutCameraPanel());_layoutTreeDock.CustomMinimumSize=new Vector2(TreeMinimumWidth,0);_layoutTreeDock.SizeFlagsHorizontal=SizeFlags.Fill;_layoutTreeDock.SizeFlagsVertical=SizeFlags.ExpandFill;
        _layoutTreeSplit.AddChild(_layoutTreeDock);_layoutTreeSplit.AddChild(_layoutLibrarySplit);
        _layoutTreeSplit.DragEnded+=()=>{if(CutMode)LibraryPrefs.CutCamerasWidth=_layoutTreeDock.Size.X;else LibraryPrefs.TreeWidth=_layoutTreeDock.Size.X;SaveLibraryPreferences();};
        var librarySection=new VBoxContainer{CustomMinimumSize=new Vector2(200,120),SizeFlagsHorizontal=SizeFlags.ExpandFill,SizeFlagsVertical=SizeFlags.ExpandFill};librarySection.AddThemeConstantOverride("separation",5);
        _libraryExpanded=LibraryPrefs.Expanded;_libraryExpandButton=Button(_libraryExpanded?"Collapse":"Expand",ToggleLibrarySize);_libraryExpandButton.TooltipText="Expand the library for browsing and drag-and-drop";var closeLibrary=Button("✕",()=>ShowCategory("Outliner"));closeLibrary.TooltipText="Close the library. + Add opens it again.";librarySection.AddChild(Row(Text("LIBRARY",11,true),Space(),_libraryExpandButton,closeLibrary));librarySection.AddChild(_libraryTabs);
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
        _sceneViewport=new SubViewport{Size=new Vector2I(800,500),RenderTargetUpdateMode=SubViewport.UpdateMode.Always,HandleInputLocally=true,PositionalShadowAtlasSize=2048,Msaa3D=Viewport.Msaa.Msaa4X};_sceneContainer.AddChild(_sceneViewport);_sceneContainer.GuiInput+=ViewportInput;_viewRow=new HBoxContainer{SizeFlagsHorizontal=SizeFlags.ExpandFill,SizeFlagsVertical=SizeFlags.ExpandFill};_viewRow.AddThemeConstantOverride("separation",3);_viewRow.AddChild(_sceneContainer);center.AddChild(_viewRow);
        _framing=new CameraFrameOverlay{App=this,MouseFilter=MouseFilterEnum.Ignore};_framing.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);_sceneContainer.AddChild(_framing);BuildPoseViewportOverlay();BuildObjectGizmoOverlay();BuildViewportCompassOverlay();
        _sceneContainer.AddChild(BuildCameraMonitor());_sceneContainer.Resized+=FitCameraMonitor;

        var right=new VBoxContainer{SizeFlagsHorizontal=SizeFlags.ExpandFill,SizeFlagsVertical=SizeFlags.ExpandFill};right.AddThemeConstantOverride("separation",5);
        right.AddChild(BuildStateRow());
        _layoutInspectorScroll=new ScrollContainer{SizeFlagsVertical=SizeFlags.ExpandFill,SizeFlagsHorizontal=SizeFlags.ExpandFill,HorizontalScrollMode=ScrollContainer.ScrollMode.Disabled,VerticalScrollMode=ScrollContainer.ScrollMode.Reserve,FollowFocus=true};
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
        _timeStrip=new TimeStripView{App=this,CustomMinimumSize=new Vector2(120,20),SizeFlagsHorizontal=SizeFlags.ExpandFill,SizeFlagsVertical=SizeFlags.ShrinkCenter,ClipContents=true,TooltipText="Time of the scene. Animate shows its keys, Cut its shots."};
        var transport=Row(toStart,prevFrame,_play,nextFrame,prevKey,nextKey,_autoKeyButton,_timeDisplayButton,_timeLabel,Text("Len",10,true),_durationField,BuildCutTransport(),_timeStrip,_scrub,_transportSpace=Space());_scrub.Visible=false;_transportRow=transport;transport.AddThemeConstantOverride("separation",3);timelinePane.AddChild(CompactPanel(transport,5,2));
        _timeline=new TimelineView{App=this,CustomMinimumSize=new Vector2(0,150),SizeFlagsHorizontal=SizeFlags.ExpandFill};
        var timelineScroll=new ScrollContainer{SizeFlagsVertical=SizeFlags.ExpandFill,SizeFlagsHorizontal=SizeFlags.ExpandFill,HorizontalScrollMode=ScrollContainer.ScrollMode.Disabled};timelineScroll.AddChild(_timeline);
        InstallAnimationWorkspace(timelinePane,timelineScroll);BuildAnimatedPropertyInspector();
        _status=Text("Ready",11,true);_status.ClipText=true;_status.SizeFlagsHorizontal=SizeFlags.ExpandFill;_status.TooltipText="RMB orbit · MMB pan · Alt+MMB zoom · Shift: 3D transforms · F frame selection";_layoutRoot.AddChild(CompactPanel(Row(_status,Text(AppCopyright,10,true)),6,1));

        _fileDialog=new FileDialog{Access=FileDialog.AccessEnum.Filesystem,UseNativeDialog=SystemFileWindows};void Chosen(string path){var action=_fileAction;_fileAction=null;_fileCancelled=null;_fileDialog.Hide();try{action?.Invoke(path);}catch(Exception ex){Error(ex.Message);}}_fileDialog.FileSelected+=Chosen;_fileDialog.DirSelected+=Chosen;_fileDialog.Canceled+=()=>{var cancelled=_fileCancelled;_fileCancelled=null;_fileAction=null;cancelled?.Invoke();};AddChild(_fileDialog);
        _message=new AcceptDialog{Title="GoPrevis"};AddChild(_message);
        GetViewport().GuiFocusChanged+=RememberTimeFocus;ArrangeWorkspace();Resized+=ApplyResponsiveLayout;ApplyResponsiveLayout();Callable.From(ApplyResponsiveLayout).CallDeferred();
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
        _layoutBreakpoint=breakpoint;
        // The panels on the sides keep their places from Set to Animate; only the time axis opens.
        if(!CutMode)_layoutInspectorDock.CustomMinimumSize=new Vector2(breakpoint==0?270:286,0);
        if(SetMode)_layoutTimelinePane.CustomMinimumSize=Vector2.Zero;
        else if(CutMode)
        {
            _layoutInspectorDock.CustomMinimumSize=new Vector2(width<1450?250:width<2150?290:340,0);
            _layoutTimelinePane.CustomMinimumSize=new Vector2(0,Math.Clamp(height*.27f,220,420)+(_sounds.Count>0?_soundPanel!.CustomMinimumSize.Y:0));
        }
        else _layoutTimelinePane.CustomMinimumSize=new Vector2(0,Math.Clamp(height*.46f,280,560));
        if(AnimateMode&&_shotStripPanel?.Visible==true&&_shots.Count>0)_layoutTimelinePane.CustomMinimumSize+=new Vector2(0,_shotStripPanel.CustomMinimumSize.Y);
        ShowLeftDocks();FitCameraMonitor();UpdateViewportToolbarCompact(width);UpdateCompactChrome();FitLibraryDock();
    }
    const float TreeMinimumWidth=200;
    /// <summary>The scene tree stays in view and the library opens next to it. A narrow window has room for one of them.</summary>
    void ShowLeftDocks()
    {
        if(_layoutTreeDock==null||_layoutLibraryDock==null)return;
        float width=GetViewportRect().Size.X;bool library=_category!="Outliner";
        _layoutLibraryDock.Visible=library;_layoutTreeDock.Visible=!library||width>=1450;
        if(CutMode){_layoutTreeSplit.SplitOffsets=new[]{(int)(LibraryPrefs.CutCamerasWidth>0?LibraryPrefs.CutCamerasWidth:width<1450?250:width<2150?340:430)};return;}
        float tree=LibraryPrefs.TreeWidth>0?LibraryPrefs.TreeWidth:width<1450?238:width<2150?270:330;
        _layoutTreeSplit.SplitOffsets=new[]{(int)tree};
    }
    /// <summary>Sizes the Library dock. Expanded, it takes the width the 3D view and the inspector can spare, so the row never grows wider than the window.</summary>
    void FitLibraryDock()
    {
        if(_layoutRoot==null)return;_libraryTabs.Columns=_libraryExpanded?6:3;float width=GetViewportRect().Size.X,compact=width<1450?238:width<2150?260:280,wanted=compact;
        if(_libraryExpanded)
        {
            // The rest of the row is measured: the inspector and the viewport toolbar change their minimum width with the workspace and the selection.
            float others=_layoutTreeSplit.GetParent<Control>().GetCombinedMinimumSize().X-(_layoutLibraryDock.Visible?_layoutLibraryDock.GetCombinedMinimumSize().X:0);
            wanted=Math.Clamp(width*.38f,compact,Math.Max(compact,Math.Min(1000,width-others)));
        }
        if(_layoutLibraryDock.CustomMinimumSize.X!=wanted)_layoutLibraryDock.CustomMinimumSize=new Vector2(wanted,0);
    }
    void UpdateCompactChrome(){if(_finishPathButton!=null)_finishPathButton.Visible=_drawingPath;}
}
