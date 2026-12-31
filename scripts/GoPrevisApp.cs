using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp : Control
{
    sealed class Entry
    {
        public ObjectData Data = new();
        public Node3D Node = null!;
        public AnimationPlayer? Player;
        public string Animation = "";
        public NativeMotionTrack? NativeTrack;
        /// <summary>Why the model could not be loaded; a stand-in shows in its place.</summary>
        public string? ModelProblem;
        /// <summary>The imported model under Node, and how far it was lowered onto the ground.</summary>
        public Node? Model;
        public float ModelOffsetY;
        /// <summary>What a travel path adds to the position at the playhead.</summary>
        public Vector3 Traveled;
        /// <summary>Other models this object has in some state, taken out of the scene while they are not shown.</summary>
        public ModelVariants? Variants;
        /// <summary>The animation of the object's own model, also while a state shows another one.</summary>
        public string OwnAnimation => Variants?.OwnAnimation ?? Animation;
        /// <summary>Whether the object is shown at the evaluated time, with keys, parents and the state in force.</summary>
        public bool Shown = true;
        /// <summary>Motion files of this object that exist but cannot be played, with the reason.</summary>
        public readonly Dictionary<string, string> MotionProblems = new(AssetLocator.Paths);
    }
    readonly List<Entry> _entries = new();
    readonly ProjectDocumentStore _documentStore = new();
    readonly AnimationBindingCache _bindingCache = new();
    readonly EditorSelectionState _selectionState = new();
    Stack<(ProjectData Document, string Path)> _undo => _documentStore.UndoStack;
    Stack<(ProjectData Document, string Path)> _redo => _documentStore.RedoStack;
    readonly Dictionary<string, Button> _tabs = new();
    readonly Dictionary<string, SpinBox> _fields = new();
    readonly JsonSerializerOptions _json = new() { WriteIndented = true };
    readonly Color _bg = new("101013"), _panel = new("17171b"), _line = new("2b2b32"), _text = new("e9e8ed"), _muted = new("a5a3b0"), _accent = new("b3a1ef");
    SubViewport _sceneViewport = null!, _previewViewport = null!;
    SubViewportContainer _sceneContainer = null!;
    Node3D _world = null!;
    Camera3D _editorCamera = null!, _previewCamera = null!;
    StudioCameraRig _shot = null!;
    MeshInstance3D _selectionBox = null!;
    ImmediateMesh? _selectionBoxMesh;
    StandardMaterial3D? _selectionBoxMaterial;
    const int MaxUndoSteps = ProjectDocumentStore.DefaultMaxUndoSteps;
    Entry? _selected;
    readonly HashSet<string> _multiSelectedIds = new(StringComparer.Ordinal);
    VBoxContainer _library = null!, _inspector = null!;
    Label _status = null!, _clipInfo = null!, _timeLabel = null!;
    LineEdit _name = null!;
    HSlider _scrub = null!;
    Button _play = null!;
    CheckButton _loop = null!, _inPlace = null!;
    SpinBox _speed = null!, _sourceScale = null!, _lens = null!;
    SpinBox _durationField = null!;
    CameraFrameOverlay _framing = null!;
    OptionButton _animationChoice = null!;
    TimelineView _timeline = null!;
    FileDialog _fileDialog = null!;
    AcceptDialog _message = null!;
    Action<string>? _fileAction;
    Action? _fileCancelled;
    bool _refreshing, _playing, _pilot, _rightDown, _middleDown, _navOrbitDown, _navPanDown, _navZoomDown;
    bool IsBusy => _exportBusy || _aiBusy || _mcpPreviewBusy;
    void SetPlaying(bool playing)
    {
        _playing = playing; if (!playing) EndCutPlayback();
        if (_play != null) _play.Text = _playing ? "Ⅱ" : "▶";
        if (_playing && _workArea.Enabled && (_time < _workArea.Start - 1e-6 || _time >= _workArea.End - 1e-6))
            SetTime(_workArea.Start);
        else if (_playing && !_workArea.Enabled && _time >= _duration - 1e-6) SetTime(0);
    }
    void RunSafeAsync(Func<Task> action, string context) => _ = RunSafeCoreAsync(action, context);
    async Task RunSafeCoreAsync(Func<Task> action, string context)
    {
        try { await action(); }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (IsInsideTree() && !_aiShuttingDown) Error(context + ": " + ex.Message);
            else GD.PushError(context + ": " + ex);
        }
    }
    public override void _Notification(int what)
    {
        if (what == NotificationWMWindowFocusIn) _mcpHost?.MarkActive();
        if (what == NotificationWMWindowFocusOut)
        {
            _animationSpaceHeld = _animationSpacePanned = false;
            AnimationHandCursor(false);
            _rightDown = _middleDown = _middleZoom = _navOrbitDown = _navPanDown = _navZoomDown = false;
        }
    }
    double _time, _duration = 8;
    double _fps = 24;
    int _loadingVersion=ProjectData.CurrentVersion;
    Vector3 _orbitTarget = new(0, .9f, 0);
    float _yaw = .65f, _pitch = .42f, _distance = 12;
    string _category = "Models";
    string _currentProjectPath = "";
    string _projectPath { get=>_currentProjectPath; set { _currentProjectPath=value; RefreshProjectIdentity(); } }

    public override void _Ready()
    {
        TranslationServer.SetLocale("en");
        MigrateLegacyUserData();
        var window=GetWindow();float dpiScale=Math.Clamp(Math.Max(DisplayServer.ScreenGetScale(),DisplayServer.ScreenGetDpi()/96f),1,2.5f);window.ContentScaleMode=Window.ContentScaleModeEnum.CanvasItems;window.ContentScaleSize=Vector2I.Zero;window.ContentScaleFactor=dpiScale;
        window.Title="GoPrevis "+AppVersion+" — 3D control clips for AI video";
        _documentStore.HistoryChanged+=RefreshHistoryControls;
        _documentStore.DirtyChanged+=_=>RefreshProjectIdentity();
        try{SoundLibrary.UseCache(ProjectSettings.GlobalizePath("user://cache/audio"));}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){SoundLibrary.UseCache(Path.Combine(Path.GetTempPath(),"goprevis-audio"));}
        BuildTheme(); BuildUi(); BuildWorld(); StarterScene();InitializeProjectProtection();InitializeRecovery();RefreshNavigationStatusTooltip();
        if (!TryRunTestArguments())
        {
            ApplyStartupProjectArguments();
            OfferCrashRecoveryIfPresent();
            InitializeMcpAccess();
        }
    }

#if !GOPREVIS_TESTS
    bool TryRunTestArguments() => false;
#endif

    public override void _ExitTree(){FreeHiddenModels();_soundPlayback?.Dispose();_soundPlayback=null;_previewFocus?.Dispose();_pilotFocus?.Dispose();CloseMcpWithEditor();if(!_projectDirty)ClearRecoverySnapshot();ReleaseRecovery();_aiShuttingDown=true;_aiCancellation?.Cancel();_aiService?.Dispose();DisposeCameraReference();AssetRuntimeCache.ClearAll();}

    void BuildTheme()
    {
        var theme = new Theme { DefaultFontSize = 13 };
        theme.SetColor("font_color", "Label", _text);
        theme.SetColor("font_color", "Button", _text);
        theme.SetColor("font_hover_color", "Button", Colors.White);
        theme.SetColor("font_pressed_color", "Button", Colors.White);
        theme.SetStylebox("normal", "Button", Style(new Color("222228"), 6));
        theme.SetStylebox("hover", "Button", Style(new Color("303039"), 6));
        theme.SetStylebox("pressed", "Button", Style(new Color("383045"), 6, new Color("706185")));
        theme.SetStylebox("focus", "Button", Style(Colors.Transparent, 6, _accent));
        theme.SetStylebox("normal", "LineEdit", Style(new Color("25252b"), 5));
        theme.SetColor("font_color", "LineEdit", _text);
        theme.SetStylebox("panel", "PopupMenu", Style(_panel, 6, _line));
        theme.SetStylebox("panel", "AcceptDialog", Style(_panel, 8, _line));
        theme.SetStylebox("panel", "ItemList", Style(_panel, 4));
        theme.SetStylebox("selected", "ItemList", Style(new Color("3d334e"), 4));
        theme.SetConstant("separation", "VBoxContainer", 8);
        theme.SetConstant("separation", "HBoxContainer", 8);
        Theme = theme;
        var background = new ColorRect { Color = _bg, MouseFilter = MouseFilterEnum.Ignore };
        background.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect); AddChild(background);
    }

    StyleBoxFlat Style(Color fill, int radius = 0, Color? border = null)
    {
        var s = new StyleBoxFlat { BgColor = fill, CornerRadiusTopLeft = radius, CornerRadiusTopRight = radius, CornerRadiusBottomLeft = radius, CornerRadiusBottomRight = radius,
            ContentMarginLeft = 9, ContentMarginRight = 9, ContentMarginTop = 6, ContentMarginBottom = 6 };
        if (border.HasValue) { s.BorderColor = border.Value; s.SetBorderWidthAll(1); }
        return s;
    }
    Label Text(string value, int size = 13, bool muted = false)
    {
        var l = new Label { Text = value }; l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_color", muted ? _muted : _text); return l;
    }
    Button Button(string text, Action action, bool toggle = false)
    {
        var b = new Button { Text = text, ToggleMode = toggle, FocusMode = FocusModeEnum.None };
        b.Pressed += action; return b;
    }
    PanelContainer Panel(Control child, Color? color = null)
    {
        var p = new PanelContainer(); p.AddThemeStyleboxOverride("panel", Style(color ?? _panel, 0, _line)); p.AddChild(child); return p;
    }
    HBoxContainer Row(params Control[] items)
    { var row = new HBoxContainer(); foreach (var c in items) row.AddChild(c); return row; }
    Control Space() => new() { SizeFlagsHorizontal = SizeFlags.ExpandFill };

    void BuildUi() => BuildResponsiveUi();

    /// <param name="open">The end of the range only guides dragging; higher values can be entered.</param>
    SpinBox Spin(double min, double max, double step, double value, bool open = false)
        {
        var field=new PrecisionSpinBox{MinValue=min,MaxValue=max,AllowGreater=open,Step=step,Value=value,DragUnitsPerPixel=step<=.01?step:Math.Min(step*.5,.05),CustomMinimumSize=new Vector2(70,0),SizeFlagsHorizontal=SizeFlags.ExpandFill};
        field.GestureStarted+=BeginNumericGesture;field.GestureEnded+=EndNumericGesture;return field;
    }

    void BuildInspector()
    {
        _inspectorBack=Button("‹ Properties",()=>{StopPoseEditing();ShowInspectorSection("Object");});_inspectorContext=Text("PROPERTIES",11,true);_inspectorTabs=Row(_inspectorBack,Space(),_inspectorContext);_inspector.AddChild(_inspectorTabs);
        _name = new LineEdit { PlaceholderText = "Select an object" }; _name.TextSubmitted += value => { if(string.IsNullOrWhiteSpace(value))return;PushUndo();if(_selectedCamera!=null){_selectedCamera.Name=value.Trim();foreach(var label in _selectedCamera.Rig.GetChildren().OfType<Label3D>())label.Text=_selectedCamera.Name;RefreshCameraChoices();}else if(_selected!=null)_selected.Data.Name=value.Trim();RefreshObjects();RefreshAllObjectLabels(); }; _inspector.AddChild(_name);
        BuildCameraBackgroundInspector();
        BuildCameraOpticsInspector();
        BuildCameraTrackingInspector();
        BuildCameraMovementInspector();
        var tinyBtn=CompactStyle(new Color("222228"),3,2);
        var tinyHover=CompactStyle(new Color("303039"),3,2);
        foreach (string group in new[] { "Position", "Rotation", "Scale" })
        {
            string captureGroup=group;
            var reset=Button("↺",()=>ResetSelectedTransformGroup(captureGroup));
            reset.CustomMinimumSize=new Vector2(20,0);reset.AddThemeFontSizeOverride("font_size",11);reset.AddThemeStyleboxOverride("normal",tinyBtn);reset.AddThemeStyleboxOverride("hover",tinyHover);
            reset.TooltipText="Reset "+group+" to default";
            var key=Button("◇",()=>ToggleSelectedTransformKey(captureGroup));key.CustomMinimumSize=new Vector2(20,0);key.AddThemeStyleboxOverride("normal",tinyBtn);key.AddThemeStyleboxOverride("hover",tinyHover);key.TooltipText="Toggle key on all XYZ axes of "+group+" (click gold ◆ to remove)";_parameterKeyButtons[group]=key;
            var parameterLabel=Text(group + (group == "Position" ? " (m)" : group == "Rotation" ? " (°)" : ""), 12, true);_parameterLabels[group]=parameterLabel;_inspector.AddChild(Row(parameterLabel,Space(),reset,key));
            var row = new HBoxContainer(); row.AddThemeConstantOverride("separation", 2);
            for (int i = 0; i < 3; i++)
            {
                int axis = i;
                var axisTag=new Label{Text="XYZ"[i].ToString(),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,CustomMinimumSize=new Vector2(10,0)};
                axisTag.AddThemeFontSizeOverride("font_size",10);
                axisTag.AddThemeColorOverride("font_color",ObjectGizmoColors[i]);
                var field = Spin(group == "Scale" ? .05 : -1000, 1000, group == "Rotation" ? .1 : .001, group == "Scale" ? 1 : 0);
                field.TooltipText = $"{group} {"XYZ"[i]}"; field.CustomMinimumSize = new Vector2(40, 0); _fields[group + i] = field; if (field is PrecisionSpinBox number) number.ArrowStep = group == "Rotation" ? 1 : .1;
                field.ValueChanged += value => ChangeTransform(group, axis, (float)value);
                var axisKey=Button("◇",()=>KeySelectedTransformAxis(group,axis));axisKey.CustomMinimumSize=new Vector2(15,0);axisKey.AddThemeFontSizeOverride("font_size",10);axisKey.AddThemeStyleboxOverride("normal",tinyBtn);axisKey.AddThemeStyleboxOverride("hover",tinyHover);axisKey.TooltipText="Key "+group+" "+"XYZ"[axis];
                _axisKeyButtons[group + i] = axisKey;
                var cell=new HBoxContainer{SizeFlagsHorizontal=SizeFlags.ExpandFill};cell.AddThemeConstantOverride("separation",1);
                cell.AddChild(axisTag);cell.AddChild(field);cell.AddChild(axisKey);
                row.AddChild(cell);
            }
            _inspector.AddChild(row);
        }
        _inspector.AddChild(Button("◆ Key transform",()=>CaptureSelectedTransformKey("All")));
        _editPoseShortcut=Button("Edit body pose",StartPoseEditing);_editPoseShortcut.TooltipText="Edit keyed corrections above the current motion.";_inspector.AddChild(_editPoseShortcut);
        BuildShapeInspector();BuildBuiltInspector();BuildLightInspector();BuildObjectAppearanceInspector();BuildPlacementInspector();BuildParentingInspector();BuildFollowInspector();
        BuildSequenceInspector();BuildPoseInspector();
    }

    void BuildWorld()
    {
        _world = new Node3D { Name = "World" }; _sceneViewport.AddChild(_world);
        _lighting=new StudioLighting();_world.AddChild(_lighting);var environment=new WorldEnvironment{Environment=_lighting.Environment};_world.AddChild(environment);
        var floor = new MeshInstance3D { Mesh = new PlaneMesh { Size = new Vector2(100, 100) }, MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color("4a4a50"), Roughness = 1 } }; _world.AddChild(floor);
        var grid = new ImmediateMesh(); grid.SurfaceBegin(Mesh.PrimitiveType.Lines);
        for (int i = -30; i <= 30; i++) { grid.SurfaceAddVertex(new Vector3(i, .012f, -30)); grid.SurfaceAddVertex(new Vector3(i, .012f, 30)); grid.SurfaceAddVertex(new Vector3(-30, .012f, i)); grid.SurfaceAddVertex(new Vector3(30, .012f, i)); } grid.SurfaceEnd();
        var gridNode=new MeshInstance3D {Mesh=grid,Layers=2,MaterialOverride=new StandardMaterial3D{AlbedoColor=new Color("414147"),ShadingMode=BaseMaterial3D.ShadingModeEnum.Unshaded}};_world.AddChild(gridNode);InitializeSceneDisplay(environment,floor,gridNode);
        _editorCamera = new Camera3D { CullMask = 3, Far = StudioCameraRig.FarClipMeters, Near = .05f, Current = true, Fov = 50 }; _world.AddChild(_editorCamera); ResetEditorView();
        CreateCamera("Camera A",null,true); _editorCamera.MakeCurrent();
        _previewViewport.World3D = _sceneViewport.World3D;
        _previewCamera = new Camera3D { CullMask = 1, Near = .05f, Far = StudioCameraRig.FarClipMeters, Current = true, KeepAspect = Camera3D.KeepAspectEnum.Width }; _previewViewport.AddChild(_previewCamera);
        _selectionBox = new MeshInstance3D { Layers = 2 }; _world.AddChild(_selectionBox);
    }

    void StarterScene()
    {
        AddObject("actor", new Vector3(-1.5f, 0, .5f), "Alex");
        string sample = SamplePath("samples/synthetic-walk-gesture.bvh");
        if (File.Exists(sample)) { try { LoadMotion(_entries[0], sample, .01f); } catch (Exception ex) { Status("Sample motion could not load: " + ex.Message); } }
        AddObject("table", new Vector3(1, 0, -1.8f)); AddObject("chair", new Vector3(1, 0, -.5f));
        AddObject("chair", new Vector3(1, 0, -3)); _entries[^1].Node.RotationDegrees = new Vector3(0, 180, 0);_entries[^1].Data.Rotation=new float[]{0,180,0};
        AddObject("car", new Vector3(4, 0, -4)); AddObject("wall", new Vector3(-2, 0, -4)); AddObject("tree", new Vector3(-4, 0, -2));
        AddFox(new Vector3(2.7f,0,1.3f),true);
        _shot.SetPreset("Dolly in", _duration);var a=ActiveCameraId;
        var b=CreateCamera("Camera B",null,false);b.Rig.SetPose(new Vector3(-1.5f,1.65f,4),new Vector3(-1.5f,1,0));b.Rig.CaptureKey(0);
        var c=CreateCamera("Camera C",null,false);c.Rig.SetPose(new Vector3(-6,3.5f,-5),new Vector3(0,1,0));c.Rig.CaptureKey(0);SetActiveCamera(a);
        Select(_entries[0]); ShowCategory("Outliner"); SetTime(0); _undo.Clear(); _redo.Clear();
        Status("Neutral studio ready · choose a camera, append motion clips, or draw a character path.");
    }

    Entry AddObject(string kind, Vector3 position, string? name = null,bool prepareAppearance=true,bool trueSides=true)
    {
        Node3D node = kind == "actor" ? new RiggedActor { TrueSides = trueSides } : IsSceneLightKind(kind) ? CreateSceneLight(kind) : IsNullHelperKind(kind) ? CreateNullHelper() : PropFactory.Create(kind);
        var data = new ObjectData { Kind = kind, Name = name ?? (kind == "actor" ? "Actor" : IsSceneLightKind(kind) ? SceneLightName(kind) : IsNullHelperKind(kind) ? "Null" : PropFactory.DisplayName(kind)), Position = Array3(position), ActorFamily = kind == "actor" ? "human" : "", TrueSides = kind == "actor" && trueSides, Light = IsSceneLightKind(kind) ? new() : null };
        var entry = new Entry { Node = node, Data = data }; node.Name = "Object_" + data.Id; node.SetMeta("entry_id", data.Id);
        _world.AddChild(node); node.Position = position; _entries.Add(entry);ApplySceneLight(entry);if(prepareAppearance)ApplyObjectAppearance(entry);RefreshObjects();return entry;
    }
    void AddFromLibrary(string kind) { PushUndo(); var item = AddObject(kind, new Vector3(0, 0, 0)); Select(item); Status("Added " + item.Data.Name + ". Drag it with the Move tool or edit Position."); }

    void ShowCategory(string category)
    {
        category=UnifiedLibraryCategory(category);_category=category;foreach(var tab in _tabs)tab.Value.ButtonPressed=tab.Key==category;
        ShowLeftDocks();if(category=="Outliner")return;
        foreach(Node child in _library.GetChildren()){_library.RemoveChild(child);child.QueueFree();}
        
        if(category=="Poses")BuildPoseLibrary();else if(category=="Motions")BuildMotionLibrary();else BuildUnifiedLibrary(category);
    }

    void Select(Entry? entry, bool keepMultiSelection = false)
    {
        if(_placeOnObject&&entry?.Data.Id!=_placementSourceId)CancelPlacement();_selectedCamera=null;_selected = entry;
        if(!keepMultiSelection){_multiSelectedIds.Clear();if(entry!=null)_multiSelectedIds.Add(entry.Data.Id);}
        else if(entry!=null)_multiSelectedIds.Add(entry.Data.Id);
        _selectionState.SelectObject(entry?.Data.Id); _refreshing = true;
        _name.Text = entry?.Data.Name ?? "";
        foreach (var p in _fields) { string group = p.Key[..^1]; int axis = p.Key[^1] - '0'; Vector3? value = entry==null?null:group == "Position" ? Vector(entry.Data.Position) : group == "Rotation" ? Vector(entry.Data.Rotation) : entry.Node.Scale; p.Value.Value = value.HasValue ? value.Value[axis] : group == "Scale" ? 1 : 0; p.Value.Editable = entry != null; }
        _loop.ButtonPressed = entry?.Data.Loop ?? true; _inPlace.ButtonPressed = entry?.Data.InPlace ?? false; _speed.Value = entry?.Data.Speed ?? 1; _sourceScale.Value = entry?.Data.SourceScale ?? .01f;
        _animationChoice.Clear(); _animationChoice.Visible = entry?.Player != null;
        if (entry?.Player is { } player) { foreach (string animation in player.GetAnimationList()) if (animation != "RESET") _animationChoice.AddItem(animation); for(int i=0;i<_animationChoice.ItemCount;i++)if(_animationChoice.GetItemText(i)==entry.Animation)_animationChoice.Select(i); }
        _clipInfo.Text = entry?.Node is RiggedActor actor ? (actor.DurationSeconds <= 0 ? "Prepared human rig · no motion loaded." : $"{entry.Data.MotionName ?? actor.MotionName}\n{actor.DurationSeconds:0.00} s · {actor.SourceFps:0.##} fps · {actor.JointCount} joints\n{actor.ImportSummary}") : entry?.Player != null ? "Imported model · native animation clips" : "Static blockout prop";
        SyncOutlinerSelection();
        _refreshing = false; SyncPoseEditorSelection();ShowInspectorSection("Object");RefreshSequenceInspector();UpdateTransformFields();UpdateSelection();DrawPaths();RefreshAllObjectLabels();UpdateObjectAppearanceInspector();UpdatePlacementInspector();UpdateParentingInspector();UpdateFollowInspector();RefreshAnimatedProperties();
    }
    void ChangeTransform(string group, int axis, float value)
    {
        EditSelectedTransform(group,axis,value);
    }
    void DuplicateSelected()
    {
        if(OperationRunning())return;
        if(_selectedCamera!=null){AddCameraFromView(true);return;}
        var targets=SelectedEntries();
        if(targets.Count==0)return;
        PushUndo();
        var created=new List<Entry>();
        // A group brings what is in it, once, also when that is selected as well.
        var all=_entries.Select(SnapshotObject).ToList();
        var contained=targets.Where(t=>IsNullHelperKind(t.Data.Kind)).SelectMany(t=>GroupContents(all,t.Data.Id)).ToHashSet();
        foreach(var src in targets)
        {
            if(contained.Contains(src.Data.Id))continue;
            var copies=CopyWithContents(all,all.First(o=>o.Id==src.Data.Id),(_,_)=>Guid.NewGuid().ToString("N"));
            var d=copies[0]; d.Name += " copy"; d.Locked = false; d.Position[0] += .75f;if(d.Parent!=null)d.Parent.OffsetPosition[0]+=.75f;if(FollowOn(d,0) is {} followed)followed.Offset+=.75;foreach(var p in d.Path.Points)p[0]+=.75f;
            created.Add(RestoreObject(d, "", standIn: true));foreach(var inside in copies.Skip(1))RestoreObject(inside,"",standIn:true);
        }
        _multiSelectedIds.Clear();
        foreach(var e in created)_multiSelectedIds.Add(e.Data.Id);
        Select(created[^1], keepMultiSelection: created.Count > 1);
        SetTime(_time);
        if(created.Count>1)Status($"Duplicated {created.Count} objects.");
    }
    void DeleteSelected() => DeleteSelected(false);
    void DeleteSelected(bool confirmed)
    {
        if(OperationRunning())return;
        if(_selectedCamera!=null){if(CameraLocked(_selectedCamera)){Status(_selectedCamera.Name+" is locked. Unlock it in SCENE to delete.");return;}RemoveActiveCamera();return;}
        var targets=SelectedEntries();
        if(targets.Count==0)return;
        var deletable=targets.Where(e=>!e.Data.Locked&&!InLockedFolder(e)).ToList();
        if(deletable.Count==0){Status("Selected item is locked. Unlock it in SCENE to delete.");return;}
        var gone=deletable.Select(e=>e.Data.Id).ToHashSet(StringComparer.Ordinal);
        if(!confirmed&&FollowersOf(gone).Count>0){AskAboutFollowing(deletable.Count==1?"Delete "+deletable[0].Data.Name:$"Delete {deletable.Count} objects",DescribeFollowers(gone)+"\n\nDeleting disconnects that. What followed stays where it is now.","Delete and disconnect",()=>DeleteSelected(true));return;}
        if(_drawingPath)CancelDrawingPath();
        PushUndo();
        foreach(var follower in FollowersOf(gone))KeepWithoutFollowing(follower,f=>gone.Contains(f.SourceId));
        foreach(var e in deletable)
        {
            _multiSelectedIds.Remove(e.Data.Id);
            DetachChildrenOf(e.Data.Id);
            _entries.Remove(e);
            _world.RemoveChild(e.Node);
            FreeEntryNode(e);
        }
        _selected = null;PruneStates();SetTime(_time);
        RefreshObjects(); Select(null); RefreshTimelineSize();
        Status(deletable.Count==1?"Object deleted.":$"Deleted {deletable.Count} objects.");
    }

    void ImportMotion() { if(OperationRunning())return; ChooseFile("Import BVH motion capture", FileDialog.FileModeEnum.OpenFile, new[] { "*.bvh ; BVH motion capture" }, path =>
    {
        Entry target = ImportMotionClip(path, (float)_sourceScale.Value); Select(target);ShowInspectorSection("Motion"); SetTime(SelectedClip?.Start??0); Status("Appended " + Path.GetFileName(path) + " · overlap clips to blend.");
    },purpose:"motion"); }
    void ApplySample(string path)
    {
        path = path.StartsWith("res://") ? SamplePath(path[6..]) : path;
        float scale = Path.GetFileName(path).StartsWith("CMU_", StringComparison.OrdinalIgnoreCase) ? .055f : .01f;
        try { Entry target = ImportMotionClip(path, scale); Select(target);ShowInspectorSection("Motion"); SetTime(SelectedClip?.Start??0); Status("Appended " + Path.GetFileName(path)); } catch (Exception ex) { Error(ex.Message); }
    }
    // A file that cannot be used leaves the scene and its history as they were.
    Entry ImportMotionClip(string path, float scale)
    {
        BvhMotion.FromFile(path);
        var before = Snapshot(); var selected = _selected;
        Entry target = _selected?.Node is RiggedActor ? _selected : AddObject("actor", Vector3.Zero);
        try { AppendMotion(target, path, scale); }
        catch
        {
            if (target != selected)
            {
                if (_objectAppearanceStates.Remove(target.Data.Id, out var appearance)) ReleaseObjectAppearanceState(appearance);
                _entries.Remove(target); _world.RemoveChild(target.Node); FreeEntryNode(target); RefreshObjects(); Select(selected);
            }
            throw;
        }
        CapturePropertyEditBaseline(); PushUndoSnapshot(before);
        return target;
    }
    static string SamplePath(string relative)
    {
        string resource = "res://" + relative;
        string path = ProjectSettings.GlobalizePath(resource);
        if (File.Exists(path)) return path;
        string cached = ProjectSettings.GlobalizePath("user://" + relative); Directory.CreateDirectory(Path.GetDirectoryName(cached)!);
        if (Godot.FileAccess.FileExists(resource)) File.WriteAllBytes(cached, Godot.FileAccess.GetFileAsBytes(resource));
        return cached;
    }
    void LoadMotion(Entry target, string path, float scale)
    {
        var source=BvhMotion.FromFile(path);var clip=new MotionClipData{MotionPath=Path.GetFullPath(path),Name=Path.GetFileNameWithoutExtension(path),Duration=source.DurationSeconds,SourceScale=scale,BlendIn=0};((RiggedActor)target.Node).SetMotionClips(new[]{clip});target.Data.MotionClips=new(){clip};_selectedClipId=clip.Id;target.Data.MotionPath=clip.MotionPath;target.Data.MotionName=clip.Name;target.Data.SourceScale=scale;
    }
    void ReloadMotionScale(float scale)
    {
        if (_refreshing || _selected?.Node is not RiggedActor || string.IsNullOrEmpty(_selected.Data.MotionPath)) return;
        try { LoadMotion(_selected, _selected.Data.MotionPath, scale); SetTime(_time); } catch (Exception ex) { Error(ex.Message); }
    }

    void ImportModel() { if(OperationRunning())return; ChooseFile("Import prepared 3D model", FileDialog.FileModeEnum.OpenFile, new[] { "*.glb,*.gltf,*.fbx ; Animated 3D models" }, path =>
    { var before = Snapshot(); var data = new ObjectData { Kind = "imported", Name = Path.GetFileNameWithoutExtension(path), ModelPath = StoreModel(path), ModelSource = ModelSourceOf(path) }; var entry = RestoreObject(data, "");CapturePropertyEditBaseline();PushUndoSnapshot(before);InitializeNativeClip(entry);Select(entry);SetTime(_time); Status("Imported model."); },purpose:"model"); }
    Godot.Collections.Dictionary IntersectSceneRay(PhysicsRayQueryParameters3D query)
    {
        return AssetRuntimeCache.IntersectRay(_world.GetWorld3D(), query);
    }
    Entry ImportModelData(ObjectData data)
    {
        string path = data.ModelPath ?? throw new InvalidDataException("The model path is missing.");
        var root = new Node3D(); root.SetMeta("entry_id", data.Id); _world.AddChild(root);
        try { return ImportModelInto(root, data, path); }
        catch { _world.RemoveChild(root); root.QueueFree(); throw; }
    }
    Entry ImportModelInto(Node3D root, ObjectData data, string path)
    {
        var entry = new Entry { Data = data, Node = root }; LoadModelInto(entry, path); _entries.Add(entry); return entry;
    }
    /// <summary>Loads a model file under the object's node, with the object's units and height.</summary>
    void LoadModelInto(Entry entry, string path)
    {
        var root = entry.Node; var data = entry.Data;
        var model = AssetRuntimeCache.InstantiateModel(path, root, _restoringEntries);
        root.AddChild(model);
        if(model is Node3D model3d)
        {
            float units=data.LibraryModelId==null&&data.ModelSource==null&&data.ActorFamily=="fox"?MotionCatalog.FoxModelScale:data.ModelUnitScale;
            if(!float.IsFinite(units)||units<=0)throw new InvalidDataException("The model unit scale is invalid.");
            model3d.Scale*=units;
            if(data.ModelGrounded&&!data.ActorFamily.StartsWith("animal-common-",StringComparison.Ordinal)){entry.ModelOffsetY=data.ModelOffsetY??PropFactory.CalculateBounds(model3d,model3d.Transform).Position.Y;model3d.Position-=Vector3.Up*entry.ModelOffsetY;}
        }
        var player = Descendants(model).OfType<AnimationPlayer>().FirstOrDefault(); string animation = data.ModelAnimation==""?"":data.ModelAnimation != null && player?.HasAnimation(data.ModelAnimation)==true ? data.ModelAnimation : player?.GetAnimationList().FirstOrDefault(a => a != "RESET") ?? "";
        if (player != null && animation != "") { player.Set("callback_mode_process", 2); player.Play(animation); }
        entry.Model = model; entry.Player = player; entry.Animation = animation; entry.NativeTrack=player!=null&&Descendants(model).OfType<Skeleton3D>().Any(s=>s.GetBoneCount()>0)?new NativeMotionTrack(model,player):null; if(data.ModelGrounded&&entry.NativeTrack!=null&&data.ActorFamily.StartsWith("animal-common-",StringComparison.Ordinal)&&model is Node3D groundedModel){entry.ModelOffsetY=data.ModelOffsetY??entry.NativeTrack.SkinnedBounds(root).Position.Y;groundedModel.Position-=Vector3.Up*entry.ModelOffsetY;}
    }
    static IEnumerable<Node> Descendants(Node root) { yield return root; foreach (Node child in root.GetChildren()) foreach (Node nested in Descendants(child)) yield return nested; }

    void CaptureCameraKey() { var camera=_cameras.First(c=>c.Rig==_shot);_selected=null;_selectedCamera=camera;CaptureSelectedTransformKey("All");SelectCamera(camera); }
    void UseCurrentView() { PushUndo();var camera=_cameras.First(c=>c.Rig==_shot);StoreCameraView(camera,_editorCamera.GlobalPosition,_editorCamera.GlobalRotationDegrees,true);SelectCamera(camera); }

    void TogglePilot() { if (!_pilot) _pilotRestoreView = KeepEditorView(); _pilot = !_pilot; _editorCamera.CullMask=_pilot?1u|LensFocusEffect.PilotLayer:3u; if (_pilot) { _editorCamera.Projection=Camera3D.ProjectionType.Perspective; _editorCamera.GlobalTransform = _shot.GlobalTransform; } else { _editorCamera.Projection=Camera3D.ProjectionType.Perspective; _editorCamera.KeepAspect=Camera3D.KeepAspectEnum.Height; _editorCamera.Fov=50; ResetEditorView(); _pilotRestoreView?.Invoke(); _pilotRestoreView=null; } ArrangeCameraMonitor(); UpdatePreview(); RefreshViewportViewMenu(); Status(_pilot ? "Camera view: RMB look + WASD/QE move. Add key at the desired frame." : "Working view."); }
    void ApplyShot(string shot)=>ApplyCameraFraming(shot);
    void ResetEditorView() { _editorViewPreset="Perspective"; if(_editorCamera!=null)_editorCamera.Projection=Camera3D.ProjectionType.Perspective; _orbitTarget = new Vector3(0, .9f, 0); _yaw = .65f; _pitch = .42f; _distance = 12; UpdateOrbit(); }
    void UpdateOrbit() { if (_editorCamera == null) return; if(_editorCamera.Projection==Camera3D.ProjectionType.Orthogonal)_editorCamera.Size=Math.Clamp(_distance*.95f,1.5f,140f); _editorCamera.Position = _orbitTarget + new Vector3(Mathf.Sin(_yaw) * Mathf.Cos(_pitch), Mathf.Sin(_pitch), Mathf.Cos(_yaw) * Mathf.Cos(_pitch)) * _distance; _editorCamera.LookAt(_orbitTarget); }
    void FrameSelected()
    {
        if(_selectedCamera!=null){if(_pilot)TogglePilot();_orbitTarget=_selectedCamera.Rig.GlobalPosition;_distance=4;UpdateOrbit();return;}
        var entries=SelectedEntries();
        if(entries.Count==0)return;
        if(_pilot)TogglePilot();
        Vector3 min=new(float.PositiveInfinity,float.PositiveInfinity,float.PositiveInfinity);
        Vector3 max=new(float.NegativeInfinity,float.NegativeInfinity,float.NegativeInfinity);
        foreach(var entry in entries)
        {
            var b=PreparedEntryBounds(entry);
            var xf=entry.Node.GlobalTransform;
            for(int i=0;i<8;i++)
            {
                var corner=xf*(b.Position+new Vector3((i&1)!=0?b.Size.X:0,(i&2)!=0?b.Size.Y:0,(i&4)!=0?b.Size.Z:0));
                min=min.Min(corner);
                max=max.Max(corner);
            }
        }
        if(!min.IsFinite()||!max.IsFinite())return;
        var combinedCenter=(min+max)*.5f;
        var combinedSize=max-min;
        _orbitTarget=combinedCenter;
        float radius=Math.Max(.5f,combinedSize.Length()*.5f);
        float halfFov=Mathf.DegToRad(Math.Clamp(_editorCamera.Fov,15f,110f)*.5f);
        float fovDist=radius/MathF.Max(.15f,MathF.Sin(halfFov))*1.18f;
        _distance=Math.Clamp(Math.Max(2.5f,Math.Max(combinedSize.Length()*1.5f,fovDist)),2.5f,100f);
        UpdateOrbit();
        if(entries.Count>1)Status($"Framed {entries.Count} selected objects.");
    }
    void UpdatePreview()
    {
        if(!_propertyEvaluating&&_cameras.Any(c=>c.PropertyAnimation.Channels.Keys.Any(k=>k.StartsWith("Reference.")||k.StartsWith("Tracking."))))
        {using var evaluation=EvaluatePropertyState(_time,false);UpdatePreviewCore();}
        else UpdatePreviewCore();
    }
    void UpdatePreviewCore()
    {
        if(_previewCamera==null||_shot==null)return;
        PlacePictureCamera(PictureRig);
        foreach(var camera in _cameras)
        {
            camera.Rig.Visible=camera.Rig.GlobalPosition.DistanceTo(_editorCamera.GlobalPosition)>.55f;
            if(camera.Rig.GetNodeOrNull<Node3D>("CameraFrustum") is {} frustum)frustum.Visible=_showCameraFrustums;
        }
        UpdateProjectCameraView();_framing?.QueueRedraw();
    }

    public override void _Process(double delta)
    {
        FinishPictureScene();if(CommitPendingPropertyEdits())SetTime(_time);UpdateCompactChrome();RefreshHistoryControls();
        UpdateMcpAccess(delta);
        if (_playingCut && !_playing) EndCutPlayback();
        if (!_shotPicturesRunning) { double before = _time; _mcpHost?.Pump(); if (_time != before) _cutFollowedTime = _time; }
        if (_playingCut) AdvanceCut(delta);
        else if (_playing)
        {
            double next = _time + delta;
            if (_workArea.Enabled)
            {
                if (next >= _workArea.End || next < _workArea.Start) next = _workArea.Start + Math.Max(0, next - _workArea.End) % Math.Max(1e-6, _workArea.End - _workArea.Start);
            }
            else if (next >= _duration)
            {
                next = _duration; SetPlaying(false);
            }
            SetTime(next);
        }
        UpdateSoundPlayback(delta);
        if (_rightDown)
        {
            Vector3 direction = Vector3.Zero;
            if (Input.IsPhysicalKeyPressed(Key.W)) direction -= _editorCamera.GlobalBasis.Z;
            if (Input.IsPhysicalKeyPressed(Key.S)) direction += _editorCamera.GlobalBasis.Z;
            if (Input.IsPhysicalKeyPressed(Key.A)) direction -= _editorCamera.GlobalBasis.X;
            if (Input.IsPhysicalKeyPressed(Key.D)) direction += _editorCamera.GlobalBasis.X;
            if (Input.IsPhysicalKeyPressed(Key.Q)) direction -= Vector3.Up; if (Input.IsPhysicalKeyPressed(Key.E)) direction += Vector3.Up;
            if (direction.LengthSquared() > 0) { Vector3 move = direction.Normalized() * (float)delta * (Input.IsPhysicalKeyPressed(Key.Shift) ? 10 : 3); _editorCamera.Position += move; _orbitTarget += move; if (_pilot) {_shot.GlobalTransform = _editorCamera.GlobalTransform;StorePilotedCameraPose();} }
        }
        if(_saveWhenIdle&&!IsBusy){_saveWhenIdle=false;SaveProject();}
        UpdatePreview();UpdateCutWorkspace();PollProjectDirtyState(delta);if(!_shotPicturesRunning)PollAutoSave(delta);PollShotPictures(delta);UpdateCameraMonitor(delta);
    }
    void SetTime(double seconds)
    {
        CommitPendingPropertyEdits();double previousTime=_time;
        _time = Math.Clamp(seconds, 0, _duration);
        using var animatedState=EvaluatePropertyState(_time,true);
        foreach (var e in _entries)
        {
            if(e.Node is RiggedActor actor)
            {
                actor.EvaluateTimeline(_time,e.Data.Path.Enabled&&e.Data.Path.Points.Count>=2);
                var source=actor.CaptureEvaluatedPose();_poseBaseSnapshots[e.Data.Id]=source;actor.ApplyPoseCorrections(EvaluatedPropertyPose(e,_time),_time,source);
            }
            else if(e.NativeTrack!=null)e.NativeTrack.Evaluate(_time,e.Data.Path.Enabled&&e.Data.Path.Points.Count>=2,EvaluatedPropertyPose(e,_time),e.Data.StaticPose);
            else if (e.Player != null && e.Animation != "") { var anim = e.Player.GetAnimation(e.Animation); double t = _time * e.Data.Speed; if (anim.Length > 0) t = e.Data.Loop ? t % anim.Length : Math.Min(t, anim.Length); e.Player.Seek(t, true); e.Player.Advance(0); }
            ApplyEntryPath(e);
        }
        UpdateObjectParents();UpdateObjectLinks();foreach(var camera in _cameras)EvaluateCamera(camera,_time); if(_pilot)_editorCamera.GlobalTransform = _shot.GlobalTransform;
        if(_renderingFrames)return;
        bool previous = _refreshing; _refreshing = true; _scrub.Value = _time; _lens.Value = _shot.FocalLengthMm; _refreshing = previous;
        foreach(var lane in new Control?[]{_timeStrip,_timeRuler,_shotStrip,_soundLane,_animationNavigator})if(lane?.IsVisibleInTree()==true)lane.QueueRedraw();
        int frame = (int)Math.Floor(_time * _fps + .00001);
        int totalFrames = Math.Max(1, (int)Math.Round(_duration * _fps));
        int timebase = FrameRates.Timebase(_fps);
        _timeLabel.Text=$"{frame / timebase / 60:00}:{frame / timebase % 60:00}:{frame % timebase:00}";
        if(_timeDisplayButton!=null)_timeDisplayButton.Text=_showFrameCounter?$"F {frame:000}/{totalFrames}":_timeLabel.Text;
        _timeline.QueueRedraw();UpdateTransformFields();UpdateSelection();UpdatePreview();DrawPaths();RefreshParentingAtTime();UpdatePoseInspector();RefreshAllObjectLabels();RefreshLightInspector();UpdateObjectAppearanceInspector();RefreshCameraTrackingInspector();RefreshCameraMovementInspector();RefreshCameraBackgroundControls();animatedState.Dispose();RefreshAnimatedProperties(_time!=previousTime);
    }
    void ViewportInput(InputEvent input)
    {
        if(_exportBusy||_aiBusy)return;
        if(input is InputEventMouseButton {Pressed:true,ButtonIndex:MouseButton.Left or MouseButton.Right or MouseButton.Middle}){_timeline.ClearKeySelection();GetViewport().GuiReleaseFocus();}
        UpdateViewportModifiers(input);
        if(HandleViewportCompassInput(input))return;
        if(input is InputEventMouseButton {ButtonIndex:MouseButton.Left,Pressed:true} mayaNav&&NavigationPreset=="Maya"&&mayaNav.AltPressed)
        {
            CancelViewportMarquee();ReleasePoseViewportDrag();ReleaseObjectGizmoDrag();EndArrangeDrag();_navOrbitDown=true;if(_pilot){PushUndo();SetPlaying(false);}return;
        }
        if(input is InputEventMouseButton {ButtonIndex:MouseButton.Middle,Pressed:true} mayaPan&&NavigationPreset=="Maya"&&mayaPan.AltPressed)
        {
            CancelViewportMarquee();ReleasePoseViewportDrag();ReleaseObjectGizmoDrag();EndArrangeDrag();_navPanDown=true;if(_pilot){PushUndo();SetPlaying(false);}return;
        }
        if(input is InputEventMouseButton {ButtonIndex:MouseButton.Right,Pressed:true} mayaZoom&&NavigationPreset=="Maya"&&mayaZoom.AltPressed)
        {
            CancelViewportMarquee();ReleasePoseViewportDrag();ReleaseObjectGizmoDrag();EndArrangeDrag();_navZoomDown=true;_rmbPendingMenu=false;if(_pilot){PushUndo();SetPlaying(false);}return;
        }
        if(input is InputEventMouseButton {ButtonIndex:MouseButton.Middle,Pressed:true} blenderNav&&NavigationPreset=="Blender")
        {
            CancelViewportMarquee();ReleasePoseViewportDrag();ReleaseObjectGizmoDrag();EndArrangeDrag();
            if(blenderNav.CtrlPressed)_navZoomDown=true;
            else if(blenderNav.ShiftPressed)_navPanDown=true;
            else _navOrbitDown=true;
            if(_pilot){PushUndo();SetPlaying(false);}
            return;
        }
        if(HandleViewportZoom(input))return;
        if(HandlePlacementInput(input)||HandleReachInput(input))return;
        // The picture of the film is for watching; objects are arranged in the other workspaces or in the working view.
        if(CutMode&&_pilot&&!_drawingPath&&input is InputEventMouseButton{ButtonIndex:MouseButton.Left})return;
        if(HandleObjectGizmoInput(input))return;
        if(HandlePathWaypointInput(input))return;
        if(HandleArrangeDrag(input))return;
        if(HandleViewportMarqueeInput(input))return;
        if(input is InputEventMouseButton {ButtonIndex:MouseButton.Left,Pressed:true} cameraClick&&!_drawingPath)
        {
            var camera=PickViewportCamera(cameraClick.Position);
            if(camera!=null){if(_pilot)TogglePilot();StopPoseEditing();SelectCamera(camera);if(!cameraClick.ShiftPressed)BeginArrangeDrag(cameraClick.Position);return;}
        }
        if(HandlePoseViewportInput(input))return;
        if(HandlePathInput(input))return;
        if (input is InputEventMouseButton b)
        {
            if (b.ButtonIndex == MouseButton.Right)
            {
                if(b.Pressed){_rightDown=true;_rmbPressPosition=b.Position;_rmbMoved=false;_rmbPendingMenu=!b.AltPressed&&!_pilot;if(_pilot){PushUndo();SetPlaying(false);}}
                else
                {
                    bool clickMenu=_rmbPendingMenu&&!_rmbMoved&&!b.AltPressed&&!_pilot;
                    _rightDown=false;_navZoomDown=false;_rmbPendingMenu=false;
                    if(clickMenu)HandleViewportRightClickMenu(b.Position);
                }
            }
            if (b.ButtonIndex == MouseButton.Middle) { _middleDown = b.Pressed; if(!b.Pressed){_navOrbitDown=false;_navPanDown=false;_navZoomDown=false;} }
            if (b.ButtonIndex == MouseButton.WheelUp && b.Pressed) { _distance = Math.Max(.7f, _distance * .88f); if (_pilot) {PushPilotWheelUndo(); _editorCamera.Position -= _editorCamera.Basis.Z * .35f; _shot.GlobalTransform = _editorCamera.GlobalTransform;StorePilotedCameraPose(); } else UpdateOrbit(); }
            if (b.ButtonIndex == MouseButton.WheelDown && b.Pressed) { _distance = Math.Min(100, _distance / .88f); if (_pilot) {PushPilotWheelUndo(); _editorCamera.Position += _editorCamera.Basis.Z * .35f; _shot.GlobalTransform = _editorCamera.GlobalTransform;StorePilotedCameraPose(); } else UpdateOrbit(); }
            if (b.ButtonIndex == MouseButton.Left)
            {
                if(b.Pressed)
                {
                    var picked=PickArrangeObject(b.Position);
                    if(picked==null)
                    {
                        if(!_poseEditing&&!_drawingPath&&!_placeOnObject)
                            BeginViewportMarquee(b.Position,b.ShiftPressed,b.CtrlPressed);
                        else
                            Select(null);
                    }
                    else if(b.ShiftPressed&&_selected!=null)
                    {
                        if(_multiSelectedIds.Contains(picked.Data.Id)&&_multiSelectedIds.Count>1)
                        {
                            _multiSelectedIds.Remove(picked.Data.Id);
                            var next=_entries.FirstOrDefault(e=>_multiSelectedIds.Contains(e.Data.Id));
                            Select(next, keepMultiSelection: true);
                        }
                        else
                        {
                            _multiSelectedIds.Add(picked.Data.Id);
                            Select(picked, keepMultiSelection: true);
                        }
                        Status($"{_multiSelectedIds.Count} objects selected.");
                    }
                    else
                    {
                        bool clickedInMulti=_multiSelectedIds.Contains(picked.Data.Id)&&_multiSelectedIds.Count>1;
                        if(!clickedInMulti)
                        {
                            _pendingMultiNarrowTarget=null;
                            Select(picked);
                        }
                        else
                        {
                            Select(picked, keepMultiSelection: true);
                            _pendingMultiNarrowTarget=picked;
                            _pendingMultiNarrowPos=b.Position;
                        }
                        if(!b.ShiftPressed)BeginArrangeDrag(b.Position);
                    }
                }
                else
                {
                    _navOrbitDown=false;
                    EndArrangeDrag();
                }
            }
        }
        if (input is InputEventMouseMotion m)
        {
            if((_rightDown||_rmbPendingMenu)&&m.Position.DistanceTo(_rmbPressPosition)>=4f){_rmbMoved=true;_rmbPendingMenu=false;}
            bool orbitActive = _navOrbitDown || (_rightDown && NavigationPreset == "GoPrevis") || (_rightDown && _pilot);
            bool panActive = _navPanDown || (_middleDown && NavigationPreset != "Blender");
            if (orbitActive) { if (_pilot) { _editorCamera.RotateY(-m.Relative.X * .004f); _editorCamera.RotateObjectLocal(Vector3.Right, -m.Relative.Y * .004f); _shot.GlobalTransform = _editorCamera.GlobalTransform;StorePilotedCameraPose(); } else { if(_editorCamera.Projection==Camera3D.ProjectionType.Orthogonal){_editorCamera.Projection=Camera3D.ProjectionType.Perspective;_editorViewPreset="Perspective";RefreshViewportViewMenu();} _yaw -= m.Relative.X * .006f; _pitch = Math.Clamp(_pitch + m.Relative.Y * .006f, -.15f, 1.45f); UpdateOrbit(); } }
            if (panActive) { Vector3 shift=(-_editorCamera.Basis.X * m.Relative.X + _editorCamera.Basis.Y * m.Relative.Y) * _distance * .0015f; if(_pilot){_editorCamera.Position+=shift;_shot.GlobalTransform=_editorCamera.GlobalTransform;StorePilotedCameraPose();}else{_orbitTarget+=shift;UpdateOrbit();} }
            if (_navZoomDown) { float previous=_distance;_distance=Math.Clamp(_distance*Mathf.Exp(m.Relative.Y*.008f),.7f,100);if(_pilot){_editorCamera.Position+=_editorCamera.Basis.Z*(_distance-previous);_shot.GlobalTransform=_editorCamera.GlobalTransform;StorePilotedCameraPose();}else UpdateOrbit(); }
        }
    }
    Entry? Pick(Vector2 point)
    {
        var origin = _editorCamera.PickRayOrigin(point); var ray = _editorCamera.PickRayNormal(point);
        var hit = IntersectSceneRay(ScenePickQuery(origin, origin + ray * _editorCamera.Far));
        if (hit.Count == 0) return null; Node? n = hit["collider"].AsGodotObject() as Node;
        while (n != null) { if (n.HasMeta("scene_root") && n.GetMeta("scene_root").AsGodotObject() is Node3D r) return _entries.FirstOrDefault(e => e.Node == r); var e = _entries.FirstOrDefault(e => e.Node == n); if (e != null) return e; n = n.GetParent(); } return null;
    }
    public override void _UnhandledInput(InputEvent input)
    {
        if(_exportBusy||_aiBusy)
        {
            if(input is InputEventKey{Pressed:true,Echo:false,CtrlPressed:true,Keycode:Key.S} save){if(save.ShiftPressed)OperationRunning();else SaveProject();}
            return;
        }
        if (input is not InputEventKey key || !key.Pressed || key.Echo) return;
        if(PathWaypointDragging&&key.Keycode==Key.Escape){CancelPathWaypointDrag();GetViewport().SetInputAsHandled();return;}
        if(HasActiveTransformDrag&&key.Keycode==Key.Escape){CancelActiveTransformDrag();GetViewport().SetInputAsHandled();return;}
        if(_viewportMarqueePending&&key.Keycode==Key.Escape){CancelViewportMarquee();return;}
        if(_reachPicking&&key.Keycode==Key.Escape){CancelReach();Status("Reach cancelled.");return;}
        if(_placeOnObject&&key.Keycode==Key.Escape){CancelPlacement();Status("Placement cancelled.");return;}
        if(_drawingPath&&key.Keycode==Key.Escape){CancelDrawingPath();return;}if(_drawingPath&&key.Keycode==Key.Enter){FinishDrawingPath();return;}
        if (Typing) return;
        if(CutMode&&!key.CtrlPressed&&!key.AltPressed&&!key.MetaPressed&&!key.ShiftPressed&&key.Keycode==Key.C){CutHere();return;}
        if(_poseEditing&&key.Keycode==Key.Escape){StopPoseEditing();ShowInspectorSection("Object");return;}
        if(_poseEditing&&!_rightDown&&!_middleDown&&!_middleZoom&&(key.Keycode==Key.W||key.Keycode==Key.E)){SetPoseTool(key.Keycode==Key.W?"Move":"Rotate");return;}
        if(!_poseEditing&&!_drawingPath&&!_rightDown&&!_middleDown&&!_middleZoom&&!key.CtrlPressed&&!key.AltPressed&&!key.MetaPressed&&!key.ShiftPressed)
        {
            if(key.Keycode==Key.Q){SetTransformTool(TransformToolMode.Arrange);return;}
            if(key.Keycode==Key.W){SetTransformTool(TransformToolMode.Move);return;}
            if(key.Keycode==Key.E){SetTransformTool(TransformToolMode.Rotate);return;}
            if(key.Keycode==Key.R){SetTransformTool(TransformToolMode.Scale);return;}
        }
        if(HandleMotionClipboardShortcut(key))return;
        if(HandleAnimationWorkspaceShortcut(key))return;
        if(HandleQuickViewShortcut(key))return;
        if(key.Keycode==Key.H&&!key.CtrlPressed&&!key.MetaPressed&&!_poseEditing)
        {
            if(key.ShiftPressed&&!key.AltPressed){ToggleIsolateSelected();return;}
            if(key.AltPressed&&!key.ShiftPressed){ShowAllHiddenObjects();return;}
            if(!key.ShiftPressed&&!key.AltPressed&&_selected!=null){ToggleObjectVisibility(_selected);return;}
        }
        if(key.CtrlPressed&&!key.ShiftPressed&&!key.AltPressed&&!key.MetaPressed&&key.Keycode==Key.A&&!_poseEditing&&!TimelineKeyboardContext())
        {
            var allVisible=_entries.Where(e=>e.Shown&&!IsEffectivelyLocked(e)).ToList();
            SelectEntries(allVisible,allVisible.Count==0?"No selectable scene objects.":$"Selected all {allVisible.Count} visible objects.");
            GetViewport().SetInputAsHandled();
            return;
        }
        if(key.Keycode==Key.M&&!key.CtrlPressed&&!key.ShiftPressed&&!key.AltPressed&&!key.MetaPressed){ToggleCameraMonitor();return;}
        if(key.Keycode==Key.F2){OpenRenameSelectedDialog();return;}
        if(!key.CtrlPressed&&!key.AltPressed&&!key.MetaPressed&&key.Keycode==Key.K){if(_poseEditing)CapturePoseCorrectionKey("All");else CaptureSelectedTransformKey("All");return;}
        if(key.Keycode==Key.Delete&&DeleteSelectedSound()){GetViewport().SetInputAsHandled();return;}
        if(CutMode&&key.Keycode==Key.Delete&&_selected==null&&CurrentShot is {} removed){RemoveShot(removed);GetViewport().SetInputAsHandled();return;}
        if(key.Keycode==Key.Delete&&(_timeline.DeleteSelectedItems()||_timeline.HasFocus())){GetViewport().SetInputAsHandled();return;}
        if (key.CtrlPressed && key.Keycode == Key.S) { if(key.ShiftPressed)SaveProjectAs();else SaveProject(); } else if (key.CtrlPressed && key.Keycode == Key.O) OpenProject(); else if (key.CtrlPressed && key.Keycode == Key.Z) {if(key.ShiftPressed)Redo();else Undo();} else if (key.CtrlPressed && key.Keycode == Key.Y) Redo(); else if (key.CtrlPressed && key.Keycode == Key.D) DuplicateSelected(); else if (key.CtrlPressed && !key.ShiftPressed && !key.AltPressed && key.Keycode == Key.G && _selected != null) GroupSelectedUnderNull(); else if (key.Keycode == Key.Delete) DeleteSelected(); else if (key.Keycode == Key.F) FrameSelected(); else if (key.Keycode == Key.Space) TogglePlay();
    }
    public override void _Input(InputEvent input)
    {
        if(_shotPicturesRunning&&input is InputEventMouseButton{Pressed:true} or InputEventKey{Pressed:true})StopShotPictures();
        if(input is InputEventKey{Pressed:true,Echo:false,Keycode:Key.Escape}&&PathWaypointDragging)
        {CancelPathWaypointDrag();GetViewport().SetInputAsHandled();return;}
        if(input is InputEventKey{Pressed:true,Echo:false,Keycode:Key.Escape}&&HasActiveTransformDrag)
        {CancelActiveTransformDrag();GetViewport().SetInputAsHandled();return;}
        if(input is InputEventKey{Pressed:true,Echo:false,CtrlPressed:true,AltPressed:false,MetaPressed:false,Keycode:Key.K}&&!IsBusy&&!Descendants(this).OfType<Window>().Any(w=>w.Visible))
        {OpenCommandPalette();GetViewport().SetInputAsHandled();return;}
        if(input is InputEventKey{Pressed:true,Echo:false,CtrlPressed:true,ShiftPressed:false,AltPressed:false,MetaPressed:false,Keycode:Key.Comma}&&!Descendants(this).OfType<Window>().Any(w=>w.Visible))
        {OpenSettings();GetViewport().SetInputAsHandled();return;}
        if(GiveKeyToPlace(input)||HandleWorkspaceShortcut(input)||HandleTimelineNavigationInput(input)||HandleTimelinePropertyShortcut(input)){GetViewport().SetInputAsHandled();return;}
        UpdateViewportModifiers(input);
        if(input is InputEventMouseButton { Pressed: false } button) { if(button.ButtonIndex==MouseButton.Right){_rightDown=false;_navZoomDown=false;} if(button.ButtonIndex==MouseButton.Middle){_middleDown=false;_middleZoom=false;_zoomUndo=false;_navOrbitDown=false;_navPanDown=false;_navZoomDown=false;} if(button.ButtonIndex==MouseButton.Left){_navOrbitDown=false;ReleasePoseViewportDrag();ReleaseObjectGizmoDrag();ReleasePathWaypointDrag();EndArrangeDrag();} }
    }
    void UpdateSelection()
    {
        if (_selectionBox == null) return;
        var entries = _poseEditing ? new List<Entry>() : SelectedEntries();
        _selectionBox.Visible = entries.Count > 0;
        if (entries.Count == 0) return;
        if (_selectionBoxMesh == null)
        {
            _selectionBoxMesh = new ImmediateMesh();
            _selectionBoxMaterial = new StandardMaterial3D { AlbedoColor = _accent, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
            _selectionBox.Mesh = _selectionBoxMesh;
            _selectionBox.MaterialOverride = _selectionBoxMaterial;
        }
        _selectionBoxMesh.ClearSurfaces(); _selectionBoxMesh.SurfaceBegin(Mesh.PrimitiveType.Lines);
        Span<Vector3> corners = stackalloc Vector3[8];
        foreach (var entry in entries)
        {
            var bounds = PreparedEntryBounds(entry);
            var xf = entry.Node.GlobalTransform;
            for (int i = 0; i < 8; i++)
                corners[i] = xf * (bounds.Position + new Vector3((i & 1) != 0 ? bounds.Size.X : 0, (i & 2) != 0 ? bounds.Size.Y : 0, (i & 4) != 0 ? bounds.Size.Z : 0));
            for (int i = 0; i < 8; i++)
            {
                if ((i & 1) == 0) { _selectionBoxMesh.SurfaceAddVertex(corners[i]); _selectionBoxMesh.SurfaceAddVertex(corners[i | 1]); }
                if ((i & 2) == 0) { _selectionBoxMesh.SurfaceAddVertex(corners[i]); _selectionBoxMesh.SurfaceAddVertex(corners[i | 2]); }
                if ((i & 4) == 0) { _selectionBoxMesh.SurfaceAddVertex(corners[i]); _selectionBoxMesh.SurfaceAddVertex(corners[i | 4]); }
            }
        }
        _selectionBoxMesh.SurfaceEnd(); _selectionBox.GlobalTransform = Transform3D.Identity;
    }

    void Status(string text) { if (_status != null) _status.Text = text; }
    void Error(string message) { Status(message); _message.Title = "GoPrevis — action could not be completed"; _message.DialogText = message; _message.PopupCentered(new Vector2I(640, 230)); GD.PushWarning(message); }
    void NewScene()=>RequestProjectTransition(NewSceneCore,"creating a new scene");
    void NewSceneCore() { CancelViewportMarquee();if(_drawingPath)CancelDrawingPath();if(_outlinerSearch!=null)_outlinerSearch.Text="";PushUndo();_sceneAnimation=new(); ClearObjects(); ClearCameras();CreateCamera("Camera A",null,true);_shot.ClearKeys();_lighting.DirectionalEnabled=false;ApplySceneSettings(new());ApplyProjectSetup(new());ApplyWorkArea(new WorkAreaData{Enabled=false,Start=0,End=_duration});ApplyStates(null,"");ApplyShots(null);ApplySounds(null,"");ApplyFolders(null);RefreshObjects(); _projectPath = ""; SetTime(0);MarkProjectClean(); Status("New neutral scene. Add an actor or prop from the library."); }
    bool _restoringEntries;

    void ClearObjects(HashSet<Entry>? retained = null)
    {
        CancelViewportMarquee(); ReleasePathWaypointDrag(); _isolatedIds.Clear();
        _bindingCache.Invalidate(); _propertyInspectorIdentity = ""; _poseMigrationCache.Clear();
        _propertyPoseBaselines.Clear(); _timeline?.ClearKeySelection(); CancelPlacement(); _poseBaseSnapshots.Clear();
        foreach (var entry in _entries)
        {
            if (retained?.Contains(entry) == true) continue;
            if (_objectAppearanceStates.Remove(entry.Data.Id, out var appearance))
                ReleaseObjectAppearanceState(appearance);
            _world.RemoveChild(entry.Node);
            FreeEntryNode(entry);
        }
        // The selected camera's rig leaves the tree in ClearCameras; release it here, as Select(null) does outside a restore.
        _entries.Clear(); _selected = null; _selectedCamera = null; _multiSelectedIds.Clear(); _selectionState.SelectObject(null);
        if (!_restoringEntries) { RefreshObjects(); Select(null); }
    }

    // Track edits, material overrides and placement can all be restored on the existing model.
    // Only its construction inputs require a new imported tree and new collision geometry.
    static bool CanReuseImportedModel(Entry entry, ObjectData data)
    {
        var old = entry.Data;
        return entry.ModelProblem == null && old.Kind == "imported" && data.Kind == old.Kind && data.ModelPath == old.ModelPath
            && data.ModelUnitScale == old.ModelUnitScale && data.ModelGrounded == old.ModelGrounded
            && data.LibraryModelId == old.LibraryModelId && data.ActorFamily == old.ActorFamily
            && data.ModelOffsetY == old.ModelOffsetY && data.ModelAnimation == entry.OwnAnimation;
    }

    ulong _pilotWheelUndoTick;
    string _pilotWheelCameraId = "";
    bool _inPilotWheelUndo;

    void PushPilotWheelUndo()
    {
        ulong now = Time.GetTicksMsec();
        if (_pilotWheelCameraId != ActiveCameraId || now - _pilotWheelUndoTick > 650)
        {
            _inPilotWheelUndo = true;
            try { PushUndo(); }
            finally { _inPilotWheelUndo = false; }
        }
        _pilotWheelUndoTick = now;
        _pilotWheelCameraId = ActiveCameraId;
    }

    void PushUndo() { CapturePropertyEditBaseline();if (_world == null) return;if(!_inPilotWheelUndo){_pilotWheelCameraId="";}if(_numericGesture){if(_numericUndoPushed)return;_numericUndoPushed=true;} _documentStore.PushUndo(Snapshot(),_projectPath); }
    void Undo() => KeepTimelineRows(UndoStep);
    void Redo() => KeepTimelineRows(RedoStep);
    void UndoStep() { if (!_documentStore.CanUndo||IsBusy) return;StopHistoryPlayback();string? poseId=_poseEditing?_selected?.Data.Id:null;string? objectId=_selected?.Data.Id,cameraId=_selectedCamera?.Id;var multiIds=_multiSelectedIds.ToList();CancelViewportMarquee();ReleasePoseViewportDrag();ReleaseObjectGizmoDrag();ReleasePathWaypointDrag();EndArrangeDrag(); if(!_documentStore.TryPopUndo(Snapshot(),_projectPath,out var previous))return; Restore(previous.Document, "", previous.Path == _projectPath);_projectPath=previous.Path;RestoreInteractionSelection(objectId,cameraId,multiIds);RestorePoseEditorSelection(poseId); RefreshHistoryControls();RefreshProjectDirtyState();Status("Undo."); }
    void RedoStep() { if (!_documentStore.CanRedo||IsBusy) return;StopHistoryPlayback();string? poseId=_poseEditing?_selected?.Data.Id:null;string? objectId=_selected?.Data.Id,cameraId=_selectedCamera?.Id;var multiIds=_multiSelectedIds.ToList();CancelViewportMarquee();ReleasePoseViewportDrag();ReleaseObjectGizmoDrag();ReleasePathWaypointDrag();EndArrangeDrag(); if(!_documentStore.TryPopRedo(Snapshot(),_projectPath,out var next))return; Restore(next.Document, "", next.Path == _projectPath);_projectPath=next.Path;RestoreInteractionSelection(objectId,cameraId,multiIds);RestorePoseEditorSelection(poseId); RefreshHistoryControls();RefreshProjectDirtyState();Status("Redo."); }
    static float[] Array3(Vector3 v) => new[] { v.X, v.Y, v.Z };
    static Vector3 Vector(float[] v, Vector3 fallback = default) => v.Length == 3 && v.All(float.IsFinite) ? new Vector3(v[0], v[1], v[2]) : fallback;
    ObjectData SnapshotObject(Entry e) {var d=JsonSerializer.Deserialize<ObjectData>(JsonSerializer.Serialize(e.Data))!;if(e.ModelProblem==null)d.ModelAnimation=e.OwnAnimation;return d;}
    ProjectData Snapshot() => SettleFollows(StoredScene());
    ProjectData StoredScene() => new() { Folders=SnapshotFolders(), Sounds=_sounds.Select(s=>s.Copy()).ToList(), Fps = _fps, Duration = _duration, Objects = _entries.Select(SnapshotObject).ToList(), CameraKeys = _shot.Keys.Select(k => new CameraData { Time = k.TimeSeconds, Position = Array3(k.Position), Quaternion = new[] { k.Rotation.X, k.Rotation.Y, k.Rotation.Z, k.Rotation.W }, FocalLength = k.FocalLengthMm }).ToList(), ShotPosition = Array3(_shot.GlobalPosition), ShotRotation = Array3(_shot.GlobalRotationDegrees), FocalLength = _shot.FocalLengthMm,Cameras=_cameras.Select(SnapshotCamera).ToList(),ActiveCameraId=ActiveCameraId,DirectionalLightEnabled=StudioKeyBase,SceneSettings=SnapshotSceneSettings(),Setup=SnapshotProjectSetup(),WorkArea=SnapshotWorkArea(),Shots=_shots.Select(s=>s.Copy()).ToList(),States=_states.Select(s=>s.Copy()).ToList(),StateChanges=_stateChanges.Select(c=>c.Copy()).ToList(),WorkingStateId=_workingStateId,Checks=_checks.Select(c=>c.Copy()).ToList(),PropertyAnimation=CloneAnimationState(_sceneAnimation),Provenance=_projectProvenance==null?null:JsonSerializer.Deserialize<ProjectProvenanceData>(JsonSerializer.Serialize(_projectProvenance)) };
    // standIn keeps an object whose files cannot be loaded; a fresh import reports the error instead.
    Entry RestoreObject(ObjectData data, string baseDirectory, Entry? retained = null, bool standIn = false)
    {
        var copy = JsonSerializer.Deserialize<ObjectData>(JsonSerializer.Serialize(data))!;
        if (!string.IsNullOrEmpty(copy.MotionPath) && !Path.IsPathRooted(copy.MotionPath)) copy.MotionPath = Path.GetFullPath(Path.Combine(baseDirectory, copy.MotionPath));
        if (!string.IsNullOrEmpty(copy.ModelPath) && !Path.IsPathRooted(copy.ModelPath)) copy.ModelPath = Path.GetFullPath(Path.Combine(baseDirectory, copy.ModelPath));
        foreach(var clip in copy.MotionClips)if(!string.IsNullOrWhiteSpace(clip.MotionPath)&&!Path.IsPathRooted(clip.MotionPath))clip.MotionPath=Path.GetFullPath(Path.Combine(baseDirectory,clip.MotionPath));
        if (copy.Appearance?.PartOverrides != null && !string.IsNullOrEmpty(baseDirectory))
        {
            foreach (var ov in copy.Appearance.PartOverrides)
                if (!string.IsNullOrWhiteSpace(ov.AlbedoTexturePath) && !Path.IsPathRooted(ov.AlbedoTexturePath))
                    ov.AlbedoTexturePath = Path.GetFullPath(Path.Combine(baseDirectory, ov.AlbedoTexturePath));
        }
        Entry e = retained ?? (copy.Kind == "imported" ? standIn ? ImportModelOrStandIn(copy) : ImportModelData(copy) : AddObject(copy.Kind, Vector(copy.Position), copy.Name,false,copy.TrueSides));
        if (retained != null) _entries.Add(e);
        e.Data = copy;if(e.Node is RiggedActor&&copy.ActorFamily=="")copy.ActorFamily="human"; e.Node.SetMeta("entry_id", copy.Id); e.Node.Position = Vector(copy.Position); e.Node.RotationDegrees = Vector(copy.Rotation); e.Node.Scale = Vector(copy.Scale, Vector3.One);
        if(e.Node is RiggedActor human){ApplyHumanAppearance(human,copy.LibraryModelId);human.SetStaticPose(copy.StaticPose);if(copy.MotionClips.Count>0){if(standIn)RebuildTrackOrStandStill(e);else RebuildTrack(e);}else if(!string.IsNullOrEmpty(copy.MotionPath)&&(!standIn||LegacyMotionLoads(e))){string? label=copy.MotionName;LoadMotion(e,copy.MotionPath,copy.SourceScale);var clip=copy.MotionClips[0];clip.Speed=copy.Speed;clip.Loop=copy.Loop;clip.InPlace=copy.InPlace;clip.Duration/=Math.Max(.1,copy.Speed);if(!string.IsNullOrEmpty(label))clip.Name=copy.MotionName=label;RebuildTrack(e);}}else if(e.NativeTrack!=null){if(copy.MotionClips.Count>0)RebuildTrack(e);else if(_loadingVersion<3)InitializeNativeClip(e);else e.NativeTrack.SetClips(Array.Empty<MotionClipData>());}if(_loadingVersion<10&&e.NativeTrack!=null&&copy.MotionClips.Count==1){var initial=copy.MotionClips[0];if(initial.Start==0&&initial.Name==initial.SourceAnimation&&initial.Loop&&Math.Abs(initial.Duration-_duration)<1.0/_fps)initial.IsPlaceholder=true;}if(e.ModelProblem!=null&&copy.MotionClips.Count>0)RebuildTrack(e);ApplySceneLight(e);ApplyObjectAppearance(e);RefreshObjects();RefreshTimelineSize();return e;
    }
    void Restore(ProjectData data, string baseDirectory, bool reuseModels = false)
    {
        _propertyEditBefore=null;
        if (data.Version <1||data.Version>ProjectData.CurrentVersion) throw new InvalidDataException("Unsupported project version.");
        if(data.Cameras.Any(camera=>string.IsNullOrWhiteSpace(camera.Id))||data.Cameras.Select(camera=>camera.Id).Distinct(StringComparer.Ordinal).Count()!=data.Cameras.Count)throw new InvalidDataException("Each camera must have a unique, non-empty ID.");
        foreach(var light in data.Objects.Where(item=>IsSceneLightKind(item.Kind)))(light.Light??new()).ValidatedCopy();
        foreach(var camera in data.Cameras)(camera.Movement??new()).ValidatedCopy();
        var retained = new Dictionary<string, Entry>(StringComparer.Ordinal);
        if (reuseModels)
        {
            var targets = data.Objects.ToDictionary(o => o.Id, StringComparer.Ordinal);
            foreach (var entry in _entries)
                if (targets.TryGetValue(entry.Data.Id, out var target) && CanReuseImportedModel(entry, target))
                    retained.Add(entry.Data.Id, entry);
        }
        _restoringEntries = true;
        try
        {
            _loadingVersion=data.Version;ClearObjects(retained.Values.ToHashSet()); _fps = data.Fps > 0 ? FrameRates.Exact(data.Fps) : 24; _duration = Math.Max(data.Duration, 1 / _fps); _scrub.MaxValue = _duration; _scrub.Step = 1.0 / _fps; _refreshing=true;_durationField.Value=_duration;_refreshing=false;
            foreach (var obj in data.Objects)
            {
                retained.TryGetValue(obj.Id, out var existing);
                RestoreObject(obj, baseDirectory, existing, true);
                retained.Remove(obj.Id);
            }
            ClearCameras();if(data.Cameras.Count>0){foreach(var camera in data.Cameras)CreateCamera(camera.Name,camera,false);SetActiveCamera(data.Cameras.Any(c=>c.Id==data.ActiveCameraId)?data.ActiveCameraId:data.Cameras[0].Id);}else{var legacy=new CameraTrackData{Name="Camera A",Position=data.ShotPosition.Length==3?data.ShotPosition:new float[]{6,3,7},Rotation=data.ShotRotation,FocalLength=data.FocalLength,Keys=data.CameraKeys};CreateCamera("Camera A",legacy,true);}
            _sceneAnimation=data.PropertyAnimation??new();_projectProvenance=data.Provenance==null?null:JsonSerializer.Deserialize<ProjectProvenanceData>(JsonSerializer.Serialize(data.Provenance));_studioKeyBase=data.DirectionalLightEnabled;_lighting.DirectionalEnabled=data.DirectionalLightEnabled;ApplySceneSettings(data.SceneSettings??new());
            var setup=JsonSerializer.Deserialize<ProjectSetupData>(JsonSerializer.Serialize(data.Setup??new()))!;
            RestoreCameraReferences(data,baseDirectory);
            ApplyProjectSetup(setup);ApplyWorkArea(data.WorkArea);ApplyStates(data,baseDirectory);ApplyShots(data.Shots);ApplySounds(data.Sounds,baseDirectory);ApplyFolders(data.Folders);
        }
        finally
        {
            _restoringEntries = false;
            _loadingVersion = ProjectData.CurrentVersion;
            foreach (var entry in retained.Values)
            {
                if (_entries.Contains(entry)) continue;
                if (_objectAppearanceStates.Remove(entry.Data.Id, out var appearance)) ReleaseObjectAppearanceState(appearance);
                _world.RemoveChild(entry.Node); FreeEntryNode(entry);
            }
        }
        RefreshObjects();RefreshCameraChoices();RefreshTimelineSize();
        _loadingVersion=ProjectData.CurrentVersion;SetTime(_time); Select(_entries.FirstOrDefault());
    }
    void SaveProject()
    {
        if (IsBusy) { _saveWhenIdle = true; Status("The project will be saved when the running operation finishes."); return; }
        if (_projectPath == "") SaveProjectAs();
        else { try { SaveTo(_projectPath); } catch (Exception ex) { Error(ex.Message); } }
    }
    void SaveTo(string path)
    {
        if (SceneArchive.IsArchive(path)) { SaveSceneArchive(path, true); return; }
        path=ProjectSavePath(path);
        string text=WritePlainProjectDocument(Snapshot(),path,out var bundle);bundle.Remember(path);
        RebindSavedProjectHistory(_projectPath,path);_projectPath = path;MarkProjectClean(text); Status("Saved cameras, motion clips, paths and assets: " + Path.GetFileName(path)+MissingFilesNote(bundle.Missing));
    }
    string WritePlainProjectDocument(ProjectData document, string path, out AssetBundle bundle)
    {
        var assets=bundle=new AssetBundle(path,PackGltf);
        foreach(var camera in document.Cameras)
        {
            if(string.IsNullOrEmpty(camera.Reference.Path))continue;
            string safeId=ProjectDocumentStore.ComputeSha256Hex(camera.Id)[..16].ToLowerInvariant();
            camera.Reference.Path=assets.Add(camera.Reference.Path,"camera-"+safeId+"-reference"+Path.GetExtension(camera.Reference.Path));
        }
        foreach(var sound in document.Sounds)
        {
            string soundName=ProjectDocumentStore.ComputeSha256Hex(sound.Id)[..16].ToLowerInvariant();
            sound.Path=assets.Add(sound.Path,"sound-"+soundName+Path.GetExtension(sound.Path));
        }
        foreach (var item in document.Objects)
        {
            if(!string.IsNullOrEmpty(item.ModelPath))item.ModelPath=assets.Add(item.ModelPath,item.Id+"_model"+Path.GetExtension(item.ModelPath));
            foreach(var clip in item.MotionClips)
                if(!string.IsNullOrWhiteSpace(clip.MotionPath))clip.MotionPath=assets.Add(clip.MotionPath,item.Id+"_"+clip.Id+Path.GetExtension(clip.MotionPath));
            if(item.MotionClips.Count>0)item.MotionPath=null;
            else if(!string.IsNullOrEmpty(item.MotionPath))item.MotionPath=assets.Add(item.MotionPath,item.Id+"_motion"+Path.GetExtension(item.MotionPath));
            foreach(var ov in item.Appearance?.PartOverrides??new())
            {
                if(string.IsNullOrWhiteSpace(ov.AlbedoTexturePath))continue;
                string keyHash=ProjectDocumentStore.ComputeSha256Hex(item.Id+"|"+ov.PartPath+"|"+(ov.SurfaceIndex?.ToString()??"all")+"|"+ov.AlbedoTexturePath)[..16];
                ov.AlbedoTexturePath=assets.Add(ov.AlbedoTexturePath,item.Id+"_part_"+keyHash+Path.GetExtension(ov.AlbedoTexturePath));
            }
        }
        foreach(var change in document.StateChanges)
            if(!string.IsNullOrEmpty(change.ModelPath))change.ModelPath=assets.Add(change.ModelPath,"state-"+ProjectDocumentStore.ComputeSha256Hex(change.Id)[..16].ToLowerInvariant()+"_model"+Path.GetExtension(change.ModelPath));
        string temporary = path + ".tmp";string text=JsonSerializer.Serialize(document,_json);
        try
        {
            File.WriteAllText(temporary,text);if(File.Exists(path))File.Copy(path,path+".bak",true); File.Move(temporary, path, true);
        }
        finally{TemporaryFiles.Remove(temporary);}
        return text;
    }
    static void PackGltf(string source,string target)
    {
        using var gltf=new GltfDocument();using var state=new GltfState();
        var appendError=gltf.AppendFromFile(source,state);
        if(appendError!=Godot.Error.Ok)throw new InvalidOperationException("Could not pack glTF model into self-contained GLB ("+appendError+"). Re-export it as GLB or FBX.");
        var writeError=gltf.WriteToFilesystem(state,target);
        if(writeError!=Godot.Error.Ok)throw new InvalidOperationException("Could not write packed GLB asset ("+writeError+").");
    }
    void OpenProject() { if(OperationRunning())return; ChooseFile("Open GoPrevis project", FileDialog.FileModeEnum.OpenFile, new[] { "*.goprevis,*.goprevispack,*.genprevis,*.previs ; GoPrevis projects and scene archives" },path=>RequestProjectTransition(()=>LoadProjectFromPath(path),"opening another project"),purpose:"project"); }
    void LoadProjectFromPath(string path)
    {
        if (SceneArchive.IsArchive(path)) { OpenSceneArchive(path); return; }
        string text=File.ReadAllText(path);var document = JsonSerializer.Deserialize<ProjectData>(text) ?? throw new InvalidDataException("The project is empty."); var before = Snapshot();
        try { Restore(document, Path.GetDirectoryName(path)!); PushUndoSnapshot(before); _projectPath = path;MarkProjectClean(text); ShowCategory("Outliner"); ShowTreeFromTop(); Status("Opened " + Path.GetFileName(path)); } catch { Restore(before, ""); throw; }
        ReportMissingFiles();
    }
    void PushUndoSnapshot(ProjectData document) => _documentStore.PushUndo(document, _projectPath);
    void ExportFrame() { if(OperationRunning())return; ChooseFile("Export "+ActiveCameraName+" frame ("+ProjectResolution.X+" × "+ProjectResolution.Y+")", FileDialog.FileModeEnum.SaveFile, new[] { "*.png ; PNG image" }, path => { _ = ExportFrameSafe(path); },file:ProjectDisplayName+" "+ActiveCameraName+".png",purpose:"export"); }
    async Task ExportFrameSafe(string path) { try { await RenderFrame(path); Status("Exported clean "+ProjectResolution.X+" × "+ProjectResolution.Y+" camera frame and shot metadata."); } catch(Exception ex) { Error(ex.Message); } }
    async Task RenderFrame(string path)
    {
        if (!path.EndsWith(".png",StringComparison.OrdinalIgnoreCase))path+=".png";
        var view = new SubViewport { Size = ProjectResolution, World3D = _sceneViewport.World3D, RenderTargetUpdateMode = SubViewport.UpdateMode.Once, PositionalShadowAtlasSize = 2048, Msaa3D = Viewport.Msaa.Msaa4X };
        AddChild(view); var camera = new Camera3D { Current=true,CullMask=1 };_shot.CopyLensTo(camera);view.AddChild(camera);camera.GlobalTransform=_shot.ShotCamera.GlobalTransform;
        using var focus=CaptureFocus(view,camera,_shot);
        try { for(int i=0;i<2;i++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);await DrawnFrame();var image=view.GetTexture().GetImage();var error=image.SavePng(path);if(error!=Godot.Error.Ok)throw new IOException("The frame could not be saved: "+error); File.WriteAllText(FrameDataPath(path),JsonSerializer.Serialize(new {application="GoPrevis",version=AppVersion,frame=(int)Math.Round(_time*_fps),timeSeconds=_time,fps=_fps,width=ProjectResolution.X,height=ProjectResolution.Y,activeCameraId=ActiveCameraId,camera=Snapshot()},_json)); }
        finally { view.QueueFree(); }
    }

    // Never replaces a file of the user's that only shares the name of the frame.
    static string FrameDataPath(string image)
    {
        string path=Path.ChangeExtension(image,".json");
        return !File.Exists(path)||File.ReadAllText(path).Contains("\"application\": \"GoPrevis\"",StringComparison.Ordinal)?path:Path.ChangeExtension(image,".goprevis.json");
    }

    partial class CameraFrameOverlay : Control
    {
        public GoPrevisApp App = null!;
        public override void _Draw()=>DrawProjectFrame();
    }

}
