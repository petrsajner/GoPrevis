using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ClipboardKey = GoPrevis.PropertyKeyClipboard.Key;

namespace GoPrevis;

public partial class GoPrevisApp
{
    Control? _animationWorkspace, _animationLegacyPanel, _animationDopePanel, _animationGraphPanel;
    AnimationTrackCanvas? _animationDope, _animationHierarchy;
    PropertyGraphEditor? _animationGraph;
    LineEdit? _animationSearch;
    CheckButton? _animationAnimatedOnly, _animationSelectedOnly, _animationPinnedOnly;
    OptionButton? _animationGraphKind, _animationPreset;
    Button? _animationFit, _animationKeyButton;
    HBoxContainer? _animationToolbarMain, _animationToolbarSecondary;
    Control? _animationToolbarSpacer, _animationKeyControls;
    Button? _animationBreakTangentsButton;
    SpinBox? _animationSelectedTime, _animationSelectedValue, _animationSelectedSpeed;
    Label? _animationSelectedKeyInfo;
    bool _refreshingAnimationKeyFields;
    int _animationToolbarArrangement=-1;
    readonly Dictionary<string,Button> _animationModes=new();
    readonly HashSet<string> _animationExpanded=new(StringComparer.Ordinal);
    readonly HashSet<string> _animationSelectedChannels=new(StringComparer.Ordinal);
    readonly HashSet<string> _animationPinnedChannels=new(StringComparer.Ordinal);
    readonly Dictionary<string,AnimationChannelBinding> _animationChannelMap=new(StringComparer.Ordinal);
    List<AnimationChannelBinding> _animationAllChannels=new();
    List<AnimationWorkspaceRow> _animationRows=new();
    string _animationWorkspaceMode="Dope sheet";
    bool _refreshingAnimationWorkspace, _animationSelectionFromGroup;
    int _animationStructureHash;

    sealed class AnimationWorkspaceRow
    {
        public string Key="",Label="",TargetId="";
        /// <summary>"Motion", "Path", "HandOver" or "CameraMove": the bar on this row.</summary>
        public string Lane="";
        public int Depth;
        /// <summary>Opens or closes the list of all properties of the object.</summary>
        public bool IsMore;
        public bool IsGroup,Expanded;
        public List<string> Channels=new();
    }
    sealed class AnimationHierarchyNode
    {
        public string Key="",Label="",TargetId="";
        public List<string> Channels=new();
        public List<AnimationHierarchyNode> Children=new();
        public AnimationChannelBinding? Binding;
    }

    internal List<AnimationChannelBinding> ActiveAnimationChannels => _animationRows
        .SelectMany(row=>row.Channels).Distinct().Where(_animationSelectedChannels.Contains)
        .Where(_animationChannelMap.ContainsKey).Select(id=>_animationChannelMap[id]).ToList();
    internal int AnimationWorkspaceVisibleRowCount => _animationRows.Count;

    void InstallAnimationWorkspace(VBoxContainer timelinePane,Control existingTracksPanel)
    {
        var workspace=new VBoxContainer{SizeFlagsHorizontal=SizeFlags.ExpandFill,SizeFlagsVertical=SizeFlags.ExpandFill};
        workspace.AddThemeConstantOverride("separation",1);_animationWorkspace=workspace;
        var toolbar=new HBoxContainer();_animationToolbarMain=toolbar;toolbar.AddThemeConstantOverride("separation",5);
        foreach(string mode in new[]{"Dope sheet","Graph","Clips"})
        {
            string captured=mode;var button=Button(mode switch{"Dope sheet"=>"Keys","Graph"=>"Curves",_=>"Separate tracks"},()=>SetAnimationWorkspaceMode(captured),true);
            button.AddThemeFontSizeOverride("font_size",11);_animationModes[mode]=button;toolbar.AddChild(button);
        }
        _animationSearch=new LineEdit{PlaceholderText="Find object or property…",ClearButtonEnabled=true,CustomMinimumSize=new Vector2(170,0),SizeFlagsHorizontal=SizeFlags.ExpandFill};
        _animationSearch.TextChanged+=_=>{if(_animationSearch.Text.Trim().Length>0)ClearTimelinePropertyReveal();RefreshAnimationWorkspace();};toolbar.AddChild(_animationSearch);
        _animationAnimatedOnly=new CheckButton{Text="Animated only"};_animationSelectedOnly=new CheckButton{Text="Selected only"};_animationPinnedOnly=new CheckButton{Text="Pinned"};
        _animationAnimatedOnly.TooltipText="Show only genuinely animated channels (2+ changing keyframes). Press U anywhere to toggle.";
        _animationSelectedOnly.TooltipText="Show the selected scene object's properties. Pinned channels remain available.";
        _animationPinnedOnly.TooltipText="Show only starred channels. Click a property's star to pin or unpin it.";
        // The Show menu speaks for them; shortcuts and saved animations set them too.
        foreach(var filter in new[]{_animationAnimatedOnly,_animationSelectedOnly,_animationPinnedOnly}){filter.Visible=false;filter.Toggled+=_=>RefreshAnimationWorkspace();toolbar.AddChild(filter);}
        toolbar.AddChild(BuildAnimationShowMenu());
        var key=Button("◇ Key",()=>KeyAnimationChannels(ActiveAnimationChannels));_animationKeyButton=key;key.TooltipText="Key selected properties at the playhead (K). Each XYZ axis is an independent channel.";toolbar.AddChild(key);
        _animationGraphKind=new OptionButton();_animationGraphKind.AddItem("Value graph");_animationGraphKind.AddItem("Speed graph");_animationGraphKind.ItemSelected+=i=>{if(_animationGraph!=null){_animationGraph.SpeedMode=i==1;_animationGraph.FitValues();}};toolbar.AddChild(_animationGraphKind);
        _animationPreset=new OptionButton{TooltipText="Apply interpolation to selected keys"};_animationPreset.AddItem("Interpolation…");
        foreach(string preset in new[]{"Linear","Bezier","Hold","Ease in/out","Ease in","Ease out","Stop","Auto","Flat"})_animationPreset.AddItem(preset);
        _animationPreset.ItemSelected+=i=>{if(i<=0)return;string preset=_animationPreset.GetItemText((int)i);ApplyActiveAnimationPreset(preset);_animationPreset.Select(0);};toolbar.AddChild(_animationPreset);
        var fitMenu=new MenuButton{Text="Fit ⌄",TooltipText="Fit shot time, selected keys, or graph vertical scale",FocusMode=FocusModeEnum.None};
        fitMenu.AddThemeFontSizeOverride("font_size",11);
        fitMenu.AddThemeStyleboxOverride("normal",CompactStyle(new Color("222228"),6,4));
        fitMenu.AddThemeStyleboxOverride("hover",CompactStyle(new Color("303039"),6,4));
        var fitPopup=fitMenu.GetPopup();
        fitPopup.AddItem("Frame selected keys, clip or curves (F)",1);
        fitPopup.AddItem("Fit whole shot (Shift+F)",0);
        fitPopup.AddItem("Fit graph values",2);
        fitPopup.AddItem("Fit whole recording of the selected clip",3);
        fitPopup.IdPressed+=id=>{switch(id){case 0:FitWholeAnimation();break;case 1:FrameAnimation();break;case 2:_animationGraph?.FitValues();break;case 3:_timeline.FitMotionSourceRange();break;}};
        _animationFit=fitMenu;toolbar.AddChild(fitMenu);
        BuildMotionSourceViewButton(toolbar);
        var toolbarRows=new VBoxContainer();toolbarRows.AddThemeConstantOverride("separation",1);toolbarRows.AddChild(toolbar);
        _animationToolbarSecondary=new HBoxContainer{Visible=false};_animationToolbarSecondary.AddThemeConstantOverride("separation",5);toolbarRows.AddChild(_animationToolbarSecondary);
        _animationToolbarSpacer=new Control{SizeFlagsHorizontal=SizeFlags.ExpandFill};_animationToolbarSecondary.AddChild(_animationToolbarSpacer);
        _animationToolbarPanel=CompactPanel(toolbarRows,5,1);workspace.AddChild(_animationToolbarPanel);
        _animationDope=new AnimationTrackCanvas{App=this,SizeFlagsHorizontal=SizeFlags.ExpandFill};
        var dopeScroll=new ScrollContainer{SizeFlagsHorizontal=SizeFlags.ExpandFill,SizeFlagsVertical=SizeFlags.ExpandFill,HorizontalScrollMode=ScrollContainer.ScrollMode.Disabled};dopeScroll.AddChild(_animationDope);
        _animationDopePanel=dopeScroll;
        var graphSplit=new HSplitContainer{SizeFlagsHorizontal=SizeFlags.ExpandFill,SizeFlagsVertical=SizeFlags.ExpandFill,SplitOffsets=new[]{250}};
        _animationHierarchy=new AnimationTrackCanvas{App=this,HierarchyOnly=true,CustomMinimumSize=new Vector2(215,0),SizeFlagsHorizontal=SizeFlags.ExpandFill};
        var hierarchyScroll=new ScrollContainer{CustomMinimumSize=new Vector2(215,0),SizeFlagsHorizontal=SizeFlags.Fill,SizeFlagsVertical=SizeFlags.ExpandFill,HorizontalScrollMode=ScrollContainer.ScrollMode.Disabled};hierarchyScroll.AddChild(_animationHierarchy);graphSplit.AddChild(hierarchyScroll);
        _animationGraph=new PropertyGraphEditor{Navigation=_animationTimeRange,SpaceHeld=()=>AnimationNavigationSpaceHeld,PanStarted=MarkAnimationNavigationPan,SizeFlagsHorizontal=SizeFlags.ExpandFill,SizeFlagsVertical=SizeFlags.ExpandFill,CustomMinimumSize=new Vector2(280,100),TimeGrid=width=>TimeMarks(width).Select(m=>m.Time)};
        _animationGraph.BeginEdit=()=>{StopHistoryPlayback();PushUndo();TrackHandOvers();};_animationGraph.EditEnded=FollowMovedKeys;_animationGraph.CancelEdit=()=>_documentStore.DiscardLastUndo();_animationGraph.Changed=AnimationWorkspaceChanged;_animationGraph.Scrub=t=>{StopHistoryPlayback();SetTime(t);};_animationGraph.StatusMessage=Status;graphSplit.AddChild(_animationGraph);
        _animationGraph.SelectionChanged+=RefreshAnimationKeyFields;
        _animationGraphPanel=graphSplit;
        workspace.AddChild(BuildTimeAxis(existingTracksPanel,dopeScroll,graphSplit));
        // Under the lanes, so that choosing a key does not move the rows.
        _animationKeyControls=BuildAnimationKeyControls();workspace.AddChild(_animationKeyControls);
        workspace.Resized+=()=>{ApplyAnimationToolbarLayout();FitShotLane();FitSoundLane();};
        timelinePane.AddChild(workspace);SetAnimationWorkspaceMode("Dope sheet");
    }

    void ApplyActiveAnimationPreset(string preset)
    {
        if(_animationWorkspaceMode=="Graph")_animationGraph?.SetPreset(preset);
        else _animationDope?.ApplySelectedPreset(preset);
        RefreshAnimationKeyFields();
    }

    Control BuildAnimationKeyControls()
    {
        _animationSelectedKeyInfo=Text("Select a key",10,true);_animationSelectedKeyInfo.CustomMinimumSize=new Vector2(118,0);_animationSelectedKeyInfo.ClipText=true;
        _animationSelectedTime=Spin(0,600,1.0/_fps,0,true);_animationSelectedTime.CustomMinimumSize=new Vector2(78,0);
        _animationSelectedValue=Spin(-1e9,1e9,.001,0);_animationSelectedValue.CustomMinimumSize=new Vector2(86,0);
        _animationSelectedSpeed=Spin(-1e9,1e9,.001,0);_animationSelectedSpeed.CustomMinimumSize=new Vector2(82,0);
        _animationSelectedTime.TooltipText="Time of the first selected key. Changing it retimes the selection while preserving spacing.";
        _animationSelectedValue.TooltipText="Value at the selected key. Changing it adjusts the selected value keys.";
        _animationSelectedSpeed.TooltipText="Signed rate at the selected key in parameter units per second. Editing it shapes the neighbouring curve tangents.";
        _animationSelectedTime.ValueChanged+=v=>{if(_refreshingAnimationKeyFields)return;if(_animationWorkspaceMode=="Graph")_animationGraph?.SetSelectedTime(v);else _animationDope?.SetSelectedTime(v);};
        _animationSelectedValue.ValueChanged+=v=>{if(_refreshingAnimationKeyFields)return;if(_animationWorkspaceMode=="Graph")_animationGraph?.SetSelectedValue(v);else _animationDope?.SetSelectedValue(v);};
        _animationSelectedSpeed.ValueChanged+=v=>{if(!_refreshingAnimationKeyFields&&_animationWorkspaceMode=="Graph")_animationGraph?.SetSelectedSpeed(v);};

        var tinyStyle=CompactStyle(new Color("262630"),5,2);
        var tinyHover=CompactStyle(new Color("363544"),5,2);
        Button PresetBtn(string label,string preset,string tip)
        {
            var b=Button(label,()=>ApplyActiveAnimationPreset(preset));
            b.TooltipText=tip;b.AddThemeFontSizeOverride("font_size",10);
            b.AddThemeStyleboxOverride("normal",tinyStyle);b.AddThemeStyleboxOverride("hover",tinyHover);
            return b;
        }
        _animationBreakTangentsButton=Button("Brk",()=>_animationGraph?.ToggleBrokenTangents());
        _animationBreakTangentsButton.TooltipText="Break or unify Bezier tangent handles on selected graph keys";
        _animationBreakTangentsButton.AddThemeFontSizeOverride("font_size",10);
        _animationBreakTangentsButton.AddThemeStyleboxOverride("normal",tinyStyle);
        _animationBreakTangentsButton.AddThemeStyleboxOverride("hover",tinyHover);

        var row=Row(
            _animationSelectedKeyInfo,
            Text("T",10,true),_animationSelectedTime,Text("s",10,true),
            Text("Val",10,true),_animationSelectedValue,
            Text("Spd",10,true),_animationSelectedSpeed,
            PresetBtn("Lin","Linear","Linear interpolation"),
            PresetBtn("Auto","Auto","Auto smooth Bezier tangent"),
            PresetBtn("Ease","Ease in/out","Easy Ease In/Out (F9)"),
            PresetBtn("In","Ease in","Ease In — slow start (Shift+F9)"),
            PresetBtn("Out","Ease out","Ease Out — slow stop (Ctrl+Shift+F9)"),
            PresetBtn("Hold","Hold","Hold / stepped keyframe"),
            _animationBreakTangentsButton,
            Space());
        row.AddThemeConstantOverride("separation",4);
        return CompactPanel(row,5,1);
    }
    void RefreshAnimationKeyFields()
    {
        if(_animationGraph==null||_animationSelectedTime==null||_animationSelectedValue==null||_animationSelectedSpeed==null||_animationSelectedKeyInfo==null)return;
        bool inGraph=_animationWorkspaceMode=="Graph";
        int count=inGraph?_animationGraph.SelectedKeyCount:(_animationDope?.SelectedKeyCount??0);
        _animationSelectedKeyInfo.Text=count==0?"Select a key":count==1?"1 selected key":count+" selected keys";
        if(_animationKeyControls!=null)
        {
            // The row keeps its place, so that the curves do not move away from the mouse when a key is clicked.
            _animationKeyControls.Visible=!CutMode&&_animationWorkspaceMode!="Clips";_animationKeyControls.Modulate=new Color(1,1,1,count>0?1:.35f);
        }
        if(_animationBreakTangentsButton!=null)_animationBreakTangentsButton.Visible=inGraph;
        _refreshingAnimationKeyFields=true;
        try
        {
            _animationSelectedTime.Step=1.0/Math.Max(1,_fps);_animationSelectedTime.MaxValue=_duration;
            _animationSelectedTime.Editable=_animationSelectedValue.Editable=count>0;
            _animationSelectedSpeed.Editable=inGraph&&count>0;
            _animationSelectedTime.Value=inGraph?(_animationGraph.SelectedTime??0):(_animationDope?.SelectedTime??0);
            _animationSelectedValue.Value=inGraph?(_animationGraph.SelectedValue??0):(_animationDope?.SelectedValue??0);
            _animationSelectedSpeed.Value=inGraph?(_animationGraph.SelectedSpeed??0):0;
        }
        finally{_refreshingAnimationKeyFields=false;}
    }
    void ApplyAnimationToolbarLayout(bool force=false)
    {
        if(_animationWorkspace==null||_animationToolbarMain==null||_animationToolbarSecondary==null||_animationToolbarSpacer==null||_animationSearch==null||_animationShowMenu==null||_animationToolbarPanel==null||_transportRow==null||_animationKeyButton==null||_animationAnimatedOnly==null||_animationSelectedOnly==null||_animationPinnedOnly==null||_animationGraphKind==null||_animationPreset==null||_animationFit==null)return;
        float width=_animationWorkspace.Size.X>1?_animationWorkspace.Size.X:GetViewportRect().Size.X;int arrangement=width<860?0:width<1450?1:2;
        if(!force&&arrangement==_animationToolbarArrangement)return;_animationToolbarArrangement=arrangement;
        Control[] modes={_animationModes["Dope sheet"],_animationModes["Graph"],_animationModes["Clips"]};
        // A wide window has room for these controls next to the transport; the rows get the height.
        Control[] filters={_animationAnimatedOnly,_animationSelectedOnly,_animationPinnedOnly};
        Control[] primary=(arrangement==0?modes.Append(_animationSearch):modes.Concat(new Control[]{_animationSearch,_animationShowMenu,_animationKeyButton,_animationGraphKind,_animationPreset,_animationFit})).Concat(filters).ToArray();
        Control[] secondary=arrangement==0?new Control[]{_animationToolbarSpacer,_animationShowMenu,_animationKeyButton,_animationGraphKind,_animationPreset,_animationFit}:new Control[]{_animationToolbarSpacer};
        void Place(HBoxContainer target,Control[] controls)
        {for(int i=0;i<controls.Length;i++){if(controls[i].GetParent()!=target)controls[i].Reparent(target,false);target.MoveChild(controls[i],i);}}
        Place(_animationToolbarMain,primary);Place(_animationToolbarSecondary,secondary);
        _animationToolbarSecondary.Visible=arrangement==0;_animationToolbarPanel.Visible=arrangement<2&&!CutMode;_animationToolbarMain.Visible=AnimateMode;
        Node home=arrangement<2?_animationToolbarSecondary.GetParent():_transportRow;
        if(_animationToolbarMain.GetParent()==home)return;
        _animationToolbarMain.Reparent(home,false);home.MoveChild(_animationToolbarMain,arrangement<2?0:-1);
    }

    internal void SetAnimationWorkspaceMode(string mode)
    {
        if(!_animationModes.ContainsKey(mode))return;_animationWorkspaceMode=mode;
        // Switching to Graph after clicking an entire object/group header in Dope sheet must never flood the graph with dozens of curves.
        if(mode=="Graph"&&_animationSelectionFromGroup&&_animationSelectedChannels.Count>1)
        {
            _animationSelectedChannels.Clear();
            _animationSelectionFromGroup=false;
        }
        foreach(var pair in _animationModes)pair.Value.ButtonPressed=pair.Key==mode;
        PlaceClipTracks(mode=="Clips");
        if(_animationDopePanel!=null)_animationDopePanel.Visible=mode=="Dope sheet"&&!CutMode;
        if(_animationGraphPanel!=null)_animationGraphPanel.Visible=mode=="Graph"&&!CutMode;
        if(_animationKeyControls!=null)_animationKeyControls.Visible=!CutMode&&mode!="Clips";
        if(_animationGraphKind!=null)_animationGraphKind.Visible=mode=="Graph";
        _animationModes["Clips"].Visible=mode=="Clips";
        foreach(var control in new Control?[]{_animationSearch,_animationKeyButton,_animationPreset})if(control!=null)control.Visible=mode!="Clips";
        if(_motionSourceViewButton!=null)_motionSourceViewButton.Visible=mode=="Clips";
        if(_animationFitValues!=null)_animationFitValues.Visible=mode=="Graph";
        ApplyAnimationToolbarLayout(true);
        RefreshAnimationWorkspace();_timeline.UpdateMinimumHeight();QueueTimeAxisLayout();
    }

    /// <summary>Clips, paths and hand-overs lie on the rows of their objects. The separate tracks list each of them on its own row.</summary>
    void PlaceClipTracks(bool separate)
    {
        _timeline.MotionOnly=!separate;Control home=separate?_clipTracksScroll!:_animationDope!;
        if(_timeline.GetParent()!=home){_timeline.Reparent(home,false);if(!separate)home.MoveChild(_timeline,0);}
        if(!separate){_timeline.CustomMinimumSize=Vector2.Zero;_timeline.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);}
        _animationLegacyPanel!.Visible=separate&&!CutMode;
    }

    static bool AnimationHasKeys(AnimationChannelBinding binding)=>binding.Curve()?.Keys.Count>0;
    static bool AnimationIsAnimated(AnimationChannelBinding binding)
    {
        var curve=binding.Curve();
        if(curve==null||curve.Keys.Count<2)return false;
        double min=double.PositiveInfinity,max=double.NegativeInfinity;
        bool hasSlope=false;
        foreach(var k in curve.Keys)
        {
            if(!double.IsFinite(k.Time)||!double.IsFinite(k.Value))continue;
            min=Math.Min(min,k.Value);
            max=Math.Max(max,k.Value);
            if(k.Interpolation=="Bezier"&&(Math.Abs(k.InSlope)>1e-6||Math.Abs(k.OutSlope)>1e-6))hasSlope=true;
        }
        return double.IsFinite(min)&&double.IsFinite(max)&&(max-min>1e-6||hasSlope);
    }
    IEnumerable<AnimationChannelBinding> AnimationRowChannels(AnimationWorkspaceRow row)=>row.Channels.Where(_animationChannelMap.ContainsKey).Select(id=>_animationChannelMap[id]);
    void ExpandAnimationChannel(AnimationChannelBinding channel)
    {
        string prefix="target:"+channel.TargetId;_animationExpanded.Add(prefix);
        foreach(string segment in channel.Group.Split(new[]{'/','.'},StringSplitOptions.RemoveEmptyEntries)){prefix+="/"+segment;_animationExpanded.Add(prefix);}
    }
    void SelectAnimationChannels(AnimationWorkspaceRow row,bool add)
    {
        // In Graph mode, clicking a group row (like an Object or Transform header) only expands/collapses it
        // rather than flooding the Graph with every child parameter curve. Users explicitly select individual
        // parameter rows (and Shift+click to compare multiple curves).
        if(_animationWorkspaceMode=="Graph"&&row.IsGroup)
        {
            ToggleAnimationRow(row.Key);
            var groupEntry=_entries.FirstOrDefault(e=>e.Data.Id==row.TargetId);var groupCamera=_cameras.FirstOrDefault(c=>c.Id==row.TargetId);
            if(groupEntry!=null&&_selected!=groupEntry)Select(groupEntry);else if(groupCamera!=null&&_selectedCamera!=groupCamera)SelectCamera(groupCamera);
            RefreshAnimationWorkspace();
            Status("Select a parameter row to edit its curve (Shift+click to compare multiple curves).");
            return;
        }
        var ids=row.Channels;bool remove=add&&ids.Count>0&&ids.All(_animationSelectedChannels.Contains);
        if(!add){_animationSelectedChannels.Clear();_animationSelectionFromGroup=row.IsGroup;}
        else if(row.IsGroup)_animationSelectionFromGroup=true;
        foreach(string id in ids){if(remove)_animationSelectedChannels.Remove(id);else _animationSelectedChannels.Add(id);}
        var entry=_entries.FirstOrDefault(e=>e.Data.Id==row.TargetId);var camera=_cameras.FirstOrDefault(c=>c.Id==row.TargetId);
        if(entry!=null&&_selected!=entry)Select(entry);else if(camera!=null&&_selectedCamera!=camera)SelectCamera(camera);
        RefreshAnimationWorkspace();
    }

    int _animationContentStamp;
    /// <summary>Changes with everything the list of animatable properties depends on, except the time.</summary>
    int AnimationContentStamp()
    {
        var hash=new HashCode();
        void Channels(PropertyAnimationData data){hash.Add(data.Channels.Count);foreach(var curve in data.Channels.Values)hash.Add(curve.Keys.Count);}
        void Layers(TransformAnimationData? data){if(data!=null)foreach(string group in TransformGroups)hash.Add(TransformLayerRuntime.Channel(data,group).Count);}
        hash.Add(NonLegacyBindingFingerprint());hash.Add(_documentStore.Revision);hash.Add(_selected?.Data.Id??_selectedCamera?.Id);hash.Add(_duration);hash.Add(_fps);Channels(_sceneAnimation);
        foreach(var entry in _entries)
        {
            var data=entry.Data;Channels(data.PropertyAnimation);Layers(data.TransformAnimation);hash.Add(data.StaticPose==null?0:System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(data.StaticPose));
            foreach(var clip in data.MotionClips)Channels(clip.PropertyAnimation);
            hash.Add(data.MotionClips.Count);hash.Add(data.Path.Points.Count);hash.Add(data.Attachments.Count);hash.Add(entry.Animation=="");
        }
        foreach(var camera in _cameras){hash.Add(CameraMovementActive(camera));Channels(camera.PropertyAnimation);Layers(camera.Animation);hash.Add(camera.LensKeys.Count);}
        return hash.ToHashCode();
    }
    static readonly string[] TransformGroups={"Position","Rotation","Scale"};
    /// <summary>Playback and scrubbing only move the playhead and the shown values. Returns false when the list itself has to be rebuilt.</summary>
    bool MoveAnimationPlayhead()
    {
        if(_animationWorkspace==null)return true;
        if(_animationContentStamp!=AnimationContentStamp())return false;
        // The playhead is drawn above the keys, so the keys themselves need no new drawing.
        if(_animationGraph!=null){_animationGraph.Time=_time;_animationGraph.RefreshView();}
        return true;
    }

    void RefreshAnimationWorkspace()
    {
        if(_animationWorkspace==null||_refreshingAnimationWorkspace)return;
        _refreshingAnimationWorkspace=true;_animationContentStamp=AnimationContentStamp();
        try
        {
            _animationTimeRange.SetDocument(_duration,_fps);
            _animationAllChannels=AnimationBindings();_animationChannelMap.Clear();foreach(var binding in _animationAllChannels)_animationChannelMap[binding.Identity]=binding;
            string selectedId=_selected?.Data.Id??_selectedCamera?.Id??"";
            FollowAnimationSelection(selectedId);UpdateAnimationShowMenu();
            string search=_animationSearch?.Text.Trim()??"";var terms=search.Split(' ',StringSplitOptions.RemoveEmptyEntries);
            bool relevant=AnimationShowsRelevant,bars=_animationWorkspaceMode!="Graph";
            bool InView(string id)=>id!=""&&(id==selectedId||id==_animationTopTarget||_multiSelectedIds.Contains(id));
            var more=new HashSet<string>(StringComparer.Ordinal);
            bool Relevant(AnimationChannelBinding channel)
            {
                if(AnimationHasKeys(channel)||_animationPinnedChannels.Contains(channel.Identity))return true;
                if(!InView(channel.TargetId))return false;more.Add(channel.TargetId);
                return _animationAllProperties.Contains(channel.TargetId)||channel.Path=="Lens"||channel.Path.StartsWith("Transform.",StringComparison.Ordinal);
            }
            var filtered=_animationAllChannels.Where(channel=>
                (_animationSelectedOnly?.ButtonPressed!=true||channel.TargetId==selectedId||_animationPinnedChannels.Contains(channel.Identity))&&TimelineShortcutAllows(channel)&&
                (_animationAnimatedOnly?.ButtonPressed!=true||AnimationIsAnimated(channel))&&
                (_animationPinnedOnly?.ButtonPressed!=true||_animationPinnedChannels.Contains(channel.Identity))&&
                terms.All(term=>(channel.TargetName+" "+channel.Group+" "+channel.Label+" "+channel.Path).Contains(term,StringComparison.OrdinalIgnoreCase))&&(!relevant||Relevant(channel))).ToList();
            // Cameras first, then characters, then the set; every object with a bar is listed even when nothing else is keyed.
            var order=new Dictionary<string,int>(StringComparer.Ordinal);var lanes=new Dictionary<string,(string Name,List<string> Kinds)>(StringComparer.Ordinal);
            void Target(string id,string name,List<string> kinds,string words)
            {
                order.TryAdd(id,order.Count);if(!bars||kinds.Count==0||_animationPinnedOnly?.ButtonPressed==true||_animationSelectedOnly?.ButtonPressed==true&&id!=selectedId)return;
                if(terms.All(term=>(name+" "+words).Contains(term,StringComparison.OrdinalIgnoreCase)))lanes[id]=(name,kinds);
            }
            foreach(var camera in _cameras)Target(camera.Id,camera.Name,AnimationLanes(camera),"Camera move "+camera.Movement.Mode);
            foreach(var entry in _entries.OrderBy(e=>e.Node is RiggedActor||e.NativeTrack!=null||e.Data.MotionClips.Count>0?0:1)){var kinds=AnimationLanes(entry);Target(entry.Data.Id,entry.Data.Name,kinds,string.Join(" ",kinds.Select(LaneLabel).Concat(entry.Data.MotionClips.Select(c=>c.Name))));}
            var hash=new HashCode();foreach(var c in filtered){hash.Add(c.Identity);hash.Add(c.TargetName);hash.Add(c.Group);hash.Add(c.Label);hash.Add(AnimationHasKeys(c));hash.Add(AnimationIsAnimated(c));}foreach(string value in _animationExpanded)hash.Add(value);hash.Add(search);hash.Add(selectedId);hash.Add(bars);hash.Add(relevant);hash.Add(_animationTopTarget);foreach(var (id,lane) in lanes){hash.Add(id);hash.Add(lane.Name);foreach(string kind in lane.Kinds)hash.Add(kind);}foreach(string id in more){hash.Add(id);hash.Add(_animationAllProperties.Contains(id));}int nextHash=hash.ToHashCode();
            if(nextHash!=_animationStructureHash)
            {
                _animationStructureHash=nextHash;var roots=new List<AnimationHierarchyNode>();var rootsByKey=new Dictionary<string,AnimationHierarchyNode>(StringComparer.Ordinal);
                foreach(var channel in filtered)
                {
                    string prefix="target:"+channel.TargetId;
                    if(!rootsByKey.TryGetValue(prefix,out var root)){root=new(){Key=prefix,Label=channel.TargetName,TargetId=channel.TargetId};roots.Add(root);rootsByKey.Add(prefix,root);}root.Channels.Add(channel.Identity);var node=root;
                    foreach(string segment in channel.Group.Split(new[]{'/','.'},StringSplitOptions.RemoveEmptyEntries))
                    {
                        prefix+="/"+segment;var group=node.Children.FirstOrDefault(n=>n.Key==prefix);
                        if(group==null){group=new(){Key=prefix,Label=segment,TargetId=channel.TargetId};node.Children.Add(group);}group.Channels.Add(channel.Identity);node=group;
                    }
                    node.Children.Add(new(){Key="channel:"+channel.Identity,Label=channel.Label,TargetId=channel.TargetId,Binding=channel,Channels=new(){channel.Identity}});
                }
                foreach(var (id,lane) in lanes)if(!rootsByKey.ContainsKey("target:"+id)){var root=new AnimationHierarchyNode{Key="target:"+id,Label=lane.Name,TargetId=id};roots.Add(root);rootsByKey.Add(root.Key,root);}
                // The order does not depend on what is selected, except for a selected object with nothing animated yet: it stands first.
                var orderedRoots = roots
                    .Select((root, idx) => (
                        root,
                        idx,
                        selectedRank: root.TargetId == _animationTopTarget ? 0 : 1,
                        pinnedRank: root.Channels.Any(_animationPinnedChannels.Contains) ? 0 : 1,
                        animatedRank: lanes.ContainsKey(root.TargetId) || root.Channels.Any(id => _animationChannelMap.TryGetValue(id, out var ch) && AnimationHasKeys(ch)) ? 0 : 1))
                    .OrderBy(x => x.selectedRank)
                    .ThenBy(x => x.pinnedRank)
                    .ThenBy(x => x.animatedRank)
                    .ThenBy(x => order.GetValueOrDefault(x.root.TargetId, int.MaxValue))
                    .ThenBy(x => x.idx)
                    .Select(x => x.root);
                _animationRows=new();
                void Visit(AnimationHierarchyNode node,int depth)
                {
                    bool group=node.Binding==null,expanded=search!=""||_animationExpanded.Contains(node.Key);
                    _animationRows.Add(new(){Key=node.Key,Label=node.Label,TargetId=node.TargetId,Depth=depth,IsGroup=group,Expanded=expanded,Channels=node.Channels});
                    if(depth==0&&lanes.TryGetValue(node.TargetId,out var lane))
                    {
                        _animationRows[^1].Lane=lane.Kinds[0];
                        if(expanded)foreach(string kind in lane.Kinds.Skip(1))_animationRows.Add(new(){Key=node.Key+"/lane:"+kind,Label=LaneLabel(kind),TargetId=node.TargetId,Depth=1,Lane=kind});
                    }
                    if(group&&expanded)foreach(var child in node.Children)Visit(child,depth+1);
                    if(depth==0&&expanded&&relevant&&more.Contains(node.TargetId))_animationRows.Add(new(){Key=node.Key+"/more",Label=_animationAllProperties.Contains(node.TargetId)?"− Fewer properties":"+ Animate property…",TargetId=node.TargetId,Depth=1,IsMore=true});
                }
                foreach(var root in orderedRoots)Visit(root,0);
            }
            _animationDope?.RefreshRows();_animationHierarchy?.RefreshRows();
            if(_animationGraph!=null)
            {
                // Graph displays strictly the channels explicitly selected by the user — never unrequested auto-dumped curves.
                var selected=ActiveAnimationChannels;
                _animationGraph.Channels=selected;_animationGraph.Duration=_duration;_animationGraph.Time=_time;_animationGraph.Fps=_fps;_animationGraph.RefreshView();
            }
            RefreshAnimationKeyFields();
        }
        finally{_refreshingAnimationWorkspace=false;}
    }

    void AnimationWorkspaceChanged(){SetTime(_time);RefreshAnimatedProperties();RefreshAnimationWorkspace();RefreshProjectDirtyState();}
    void KeyAnimationChannels(IReadOnlyList<AnimationChannelBinding> channels)
    {
        if(channels.Count==0){Status("Select a property or group to key. Expand the object to choose individual XYZ axes.");return;}
        StopHistoryPlayback();PushUndo();foreach(var binding in channels)PropertyCurveRuntime.Upsert(binding.EnsureCurve(),_time,binding.Read());AnimationWorkspaceChanged();
        Status("Keyed "+channels.Count+" independent parameter(s) at "+_time.ToString("0.###",CultureInfo.InvariantCulture)+" s.");
    }
    void ToggleKeyAnimationChannel(AnimationChannelBinding binding)
    {
        double tol=.5/Math.Max(1,_fps);
        var curve=binding.Curve();
        bool keyedNow=curve!=null&&curve.Keys.Any(k=>Math.Abs(k.Time-_time)<=tol);
        StopHistoryPlayback();PushUndo();
        if(keyedNow)
        {
            PropertyCurveRuntime.RemoveAtTime(binding.EnsureCurve(),_time,tol);
            AnimationWorkspaceChanged();
            Status($"Removed key on {binding.TargetName} · {binding.Group} / {binding.Label} at {_time:0.###} s.");
        }
        else
        {
            PropertyCurveRuntime.Upsert(binding.EnsureCurve(),_time,binding.Read());
            AnimationWorkspaceChanged();
            Status($"Keyed {binding.TargetName} · {binding.Group} / {binding.Label} at {_time:0.###} s.");
        }
    }

    internal bool HandleAnimationWorkspaceShortcut(InputEventKey key)
    {
        if(_animationWorkspaceMode=="Clips"||_animationWorkspace==null||!_animationWorkspace.IsVisibleInTree())return false;
        var focus=GetViewport().GuiGetFocusOwner();bool inside=focus!=null&&(_animationWorkspace==focus||_animationWorkspace.IsAncestorOf(focus));
        if(focus==_timeline)return false;
        if(!inside||Typing)return false;
        if(!key.CtrlPressed&&!key.AltPressed&&!key.MetaPressed&&key.Keycode==Key.K&&ActiveAnimationChannels.Count>0){KeyAnimationChannels(ActiveAnimationChannels);return true;}
        if(key.Keycode==Key.F9)
        {
            string preset=key.ShiftPressed&&key.CtrlPressed?"Ease out":key.ShiftPressed?"Ease in":"Ease in/out";
            ApplyActiveAnimationPreset(preset);
            Status($"Applied {preset} ({(preset=="Ease in/out"?"F9":preset=="Ease in"?"Shift+F9":"Ctrl+Shift+F9")}).");
            return true;
        }
        if(key.Keycode==Key.Delete)
        {
            if(_animationWorkspaceMode=="Graph")
            {
                if(_animationGraph?.SelectedKeyCount>0||focus!=_animationHierarchy)_animationGraph?.DeleteSelectedKeys();else _animationHierarchy?.DeleteSelection();
            }
            else _animationDope?.DeleteSelection();return true;
        }
        if(key.CtrlPressed&&!key.AltPressed&&!key.MetaPressed)
        {
            if(key.Keycode==Key.C)
            {
                if(_animationWorkspaceMode=="Graph"&&_animationGraph?.SelectedKeyCount>0)_animationGraph.CopySelectedKeys();
                else _animationDope?.CopySelection();
                return true;
            }
            if(key.Keycode==Key.X)
            {
                if(_animationWorkspaceMode=="Graph"&&_animationGraph?.SelectedKeyCount>0)_animationGraph.CutSelectedKeys();
                else _animationDope?.CutSelection();
                return true;
            }
            if(key.Keycode==Key.V)
            {
                if(_animationWorkspaceMode!="Graph"&&_motionClipboard!=null&&ReferenceEquals(_keysWhenMotionCopied,PropertyKeyClipboard.Items.FirstOrDefault())&&_selected!=null&&(_selected.Node is RiggedActor||_selected.NativeTrack!=null)){PasteMotionClip(_selected,_time);return true;}
                if(_animationWorkspaceMode=="Graph"&&_animationGraph!=null&&_animationGraph.Channels.Count>0)_animationGraph.PasteKeys();
                else _animationDope?.PasteSelection();
                return true;
            }
            if(key.Keycode==Key.D)
            {
                if(_animationWorkspaceMode=="Graph"&&_animationGraph?.SelectedKeyCount>0)_animationGraph.DuplicateSelectedKeys();
                else _animationDope?.DuplicateSelection();
                return true;
            }
            if(key.Keycode==Key.A)
            {
                if(_animationWorkspaceMode=="Graph")_animationGraph?.SelectAllKeys();
                else _animationDope?.SelectAllKeys();
                return true;
            }
        }
        return false;
    }

    sealed partial class AnimationTrackCanvas:Control
    {
        public GoPrevisApp App=null!;public bool HierarchyOnly;
        internal const float RowHeight=24;const float Top=0;
        float Left=>HierarchyOnly?Size.X:LaneLabelWidth(Size.X);
        float TrackWidth=>Math.Max(1,Size.X-Left-12);
        internal Rect2 TimeColumn=>new(Left,0,TrackWidth,Size.Y);
        double _viewStart=>App._animationTimeRange.Start;
        float HeaderOffset=>GetParent() is ScrollContainer scroll?scroll.ScrollVertical:0;
        readonly HashSet<(string Channel,string Key)> _keys=new();
        readonly Dictionary<string,ScalarAnimationCurve> _dragOriginal=new(StringComparer.Ordinal);
        Vector2 _dragFrom,_marqueeTo,_panLast;bool _dragging,_mutation,_marquee,_panning;
        int _scaleDrag; // -1 = left handle, +1 = right handle, 0 = normal move
        double _scaleMinT,_scaleMaxT,_scaleAnchorT,_scaleDraggedEdgeT,_scaleReadout=1;
        HashSet<(string Channel,string Key)> _marqueeBase=new();
        PopupMenu? _menu;double _menuTime;
        readonly Dictionary<string,PrecisionSpinBox> _valueEditors=new(StringComparer.Ordinal);
        readonly HashSet<string> _wantedEditors=new(StringComparer.Ordinal);
        readonly List<string> _staleEditors=new();
        bool _refreshingValueEditors,_editorsDirty=true;
        float _lastEditorScroll=float.NaN,_lastEditorViewportHeight=float.NaN;
        Vector2 _lastEditorSize=new(float.NaN,float.NaN);
        int _lastEditorStructure,_lastEditorRowCount=-1;
        readonly List<ClipboardKey> _clipboard=PropertyKeyClipboard.Items;
        double End=>App._animationTimeRange.End;
        double Time(float x)=>Math.Clamp(_viewStart+(x-Left)/TrackWidth*(End-_viewStart),0,App._duration);
        double Snap(double time)=>Math.Clamp(Math.Round(time*App._fps)/App._fps,0,App._duration);
        float X(double time)=>Left+TrackWidth*(float)((time-_viewStart)/(End-_viewStart));
        IEnumerable<AnimationChannelBinding> Channels(AnimationWorkspaceRow row)=>App.AnimationRowChannels(row);
        public override void _Ready()
        {
            FocusMode=FocusModeEnum.All;MouseFilter=MouseFilterEnum.Pass;ClipContents=true;
            TooltipText="Expand objects and properties. Edit values or scrub their arrows. Wheel over tracks zooms time; Shift+wheel pans. Space+drag or middle-drag pans the visible time window. F fits the shot; Shift+F fits keys. Home moves to the first frame.";
            Resized+=()=>{_editorsDirty=true;SyncValueEditors();};VisibilityChanged+=()=>{_editorsDirty=true;SyncValueEditors();};SyncValueEditors();
        }
        public override string _GetTooltip(Vector2 at)
        {
            int index=RowAt(at);if(index<0||index>=App._animationRows.Count)return TooltipText;
            var row=App._animationRows[index];var binding=!row.IsGroup?Channels(row).FirstOrDefault():null;
            return binding==null?row.Label+" · expand to see its animated properties. Double-click the track to capture a group key.":binding.TargetName+" · "+binding.Group+" / "+binding.Label+"\n"+binding.Read().ToString("0.###",CultureInfo.InvariantCulture)+" "+binding.Unit+"\nValue: type a number or scrub arrows · Diamond: key this property · Star: pin channel · Ctrl-click: add to selection";
        }
        public void RefreshRows(){CustomMinimumSize=new Vector2(HierarchyOnly?215:0,Top+Math.Max(3,App._animationRows.Count)*RowHeight+10);_editorsDirty=true;SyncValueEditors();QueueRedraw();}
        public override void _Process(double delta)=>SyncValueEditors();
        internal SpinBox? ValueEditor(string identity)=>_valueEditors.GetValueOrDefault(identity);
        internal SpinBox? GetInlineValueEditor(string identity)=>ValueEditor(identity);
        internal int SelectedKeyCount=>SelectedKeys().Count;
        internal double? SelectedTime=>SelectedKeys().FirstOrDefault().Key?.Time;
        internal double? SelectedValue=>SelectedKeys().FirstOrDefault().Key?.Value;
        internal void SetSelectedTime(double time)
        {
            var keys=SelectedKeys();if(keys.Count==0||!double.IsFinite(time))return;
            var all=App._animationRows.Where(r=>!r.IsGroup).SelectMany(RowKeys).Select(k=>new KeyGroupPoint(k.Channel.Identity,k.Key.Id,k.Key.Time)).ToArray();
            double delta=GroupKeyRetiming.ResolveDelta(keys.Select(k=>new KeyGroupPoint(k.Channel.Identity,k.Key.Id,k.Key.Time)),all,time-keys[0].Key.Time,App._duration,App._fps);
            if(Math.Abs(delta)<1e-9)return;
            App.StopHistoryPlayback();App.PushUndo();App.TrackHandOvers();
            foreach(var item in keys){var curve=item.Channel.EnsureCurve();var k=curve.Keys.FirstOrDefault(x=>x.Id==item.Key.Id);if(k!=null){k.Time+=delta;curve.Keys.Sort((a,b)=>a.Time.CompareTo(b.Time));}}
            App.FollowMovedKeys();App.AnimationWorkspaceChanged();QueueRedraw();
        }
        internal void SetSelectedValue(double value)
        {
            var keys=SelectedKeys();if(keys.Count==0||!double.IsFinite(value))return;
            App.StopHistoryPlayback();App.PushUndo();
            foreach(var item in keys){var curve=item.Channel.EnsureCurve();var k=curve.Keys.FirstOrDefault(x=>x.Id==item.Key.Id);if(k!=null)k.Value=ClampBindingValue(item.Channel,value);}
            App.AnimationWorkspaceChanged();QueueRedraw();
        }
        bool TrySelectedSpan(out double minT,out double maxT)
        {
            minT=double.PositiveInfinity;maxT=double.NegativeInfinity;
            var keys=SelectedKeys();
            if(keys.Count<2)return false;
            foreach(var item in keys){if(item.Key.Time<minT)minT=item.Key.Time;if(item.Key.Time>maxT)maxT=item.Key.Time;}
            return double.IsFinite(minT)&&double.IsFinite(maxT)&&maxT-minT>1e-4;
        }
        internal Rect2 GroupRowRect(string targetId,int depth=0)
        {int i=App._animationRows.FindIndex(row=>row.TargetId==targetId&&row.IsGroup&&row.Depth==depth);return i<0?new():new Rect2(0,Top+i*RowHeight,Size.X,RowHeight);}
        internal Rect2 ValueRect(string identity)
        {var row=RowRect(identity);return row.Size.Y==0?new():new Rect2(Left-116,row.Position.Y+1,76,RowHeight-2);}
        bool ValueEditorActive(PrecisionSpinBox field)=>field.ArrowDragging||field.HasFocus()||field.GetLineEdit().HasFocus();
        PrecisionSpinBox CreateValueEditor(string identity,AnimationChannelBinding initial)
        {
            var field=(PrecisionSpinBox)App.Spin(initial.Minimum,initial.Maximum,initial.Discrete?1:initial.Unit=="°"?.1:.001,initial.Read());
            field.Name="PropertyValue";field.CustomMinimumSize=new Vector2(76,RowHeight-2);field.MouseFilter=MouseFilterEnum.Stop;
            var entry=field.GetLineEdit();entry.AddThemeFontSizeOverride("font_size",10);
            var normal=new StyleBoxFlat{BgColor=new Color("2a2932"),CornerRadiusTopLeft=3,CornerRadiusTopRight=3,CornerRadiusBottomLeft=3,CornerRadiusBottomRight=3,ContentMarginLeft=4,ContentMarginRight=3,ContentMarginTop=1,ContentMarginBottom=1};
            entry.AddThemeStyleboxOverride("normal",normal);
            var focus=(StyleBoxFlat)normal.Duplicate();focus.BorderColor=App._accent;focus.SetBorderWidthAll(1);entry.AddThemeStyleboxOverride("focus",focus);
            double textStart=field.Value;
            field.ValueChanged+=value=>
            {
                if(_refreshingValueEditors||App._refreshing||App._propertyEvaluating)return;
                if(App._animationChannelMap.TryGetValue(identity,out var current))current.Write?.Invoke(value);
            };
            entry.FocusEntered+=()=>{textStart=field.Value;App.StopHistoryPlayback();App.BeginNumericGesture();};
            entry.FocusExited+=()=>App.EndNumericGesture();
            entry.TextSubmitted+=_=>{field.Apply();entry.ReleaseFocus();};
            entry.GuiInput+=input=>
            {
                if(input is not InputEventKey{Pressed:true,Echo:false,Keycode:Key.Escape})return;
                _refreshingValueEditors=true;
                try{field.Value=textStart;entry.Text=textStart.ToString("0.###############",CultureInfo.InvariantCulture);}
                finally{_refreshingValueEditors=false;}
                entry.ReleaseFocus();entry.AcceptEvent();
            };
            AddChild(field);return field;
        }
        void SyncValueEditors()
        {
            if(App==null||!IsInsideTree())return;
            bool visible=IsVisibleInTree();
            if(!visible)
            {
                if(_valueEditors.Count==0)return;
                _staleEditors.Clear();
                foreach(var pair in _valueEditors)_staleEditors.Add(pair.Key);
                foreach(string key in _staleEditors)
                {
                    var editor=_valueEditors[key];
                    RemoveChild(editor);editor.QueueFree();_valueEditors.Remove(key);
                }
                _editorsDirty=true;
                return;
            }
            float headerOffset=HeaderOffset;
            float viewportHeight=GetParent() is ScrollContainer sc?sc.Size.Y:Size.Y;
            int rowCount=App._animationRows.Count;
            int first=Math.Max(0,(int)Math.Floor((headerOffset-Top)/RowHeight)),last=Math.Min(rowCount,(int)Math.Ceiling((headerOffset+viewportHeight)/RowHeight));
            bool layoutChanged=_editorsDirty||headerOffset!=_lastEditorScroll||viewportHeight!=_lastEditorViewportHeight||Size!=_lastEditorSize||App._animationStructureHash!=_lastEditorStructure||rowCount!=_lastEditorRowCount;
            if(!layoutChanged)
            {
                for(int i=first;i<last;i++)
                {
                    var row=App._animationRows[i];if(row.IsGroup||row.Channels.Count==0)continue;
                    string id=row.Channels[0];
                    if(!App._animationChannelMap.TryGetValue(id,out var binding)||!_valueEditors.TryGetValue(id,out var field)||ValueEditorActive(field))continue;
                    double current=binding.Read();
                    if(double.IsFinite(current)&&Math.Abs(field.Value-current)>1e-9)
                    {
                        _refreshingValueEditors=true;
                        try{field.Value=current;}
                        finally{_refreshingValueEditors=false;}
                    }
                }
                return;
            }
            _editorsDirty=false;_lastEditorScroll=headerOffset;_lastEditorViewportHeight=viewportHeight;_lastEditorSize=Size;_lastEditorStructure=App._animationStructureHash;_lastEditorRowCount=rowCount;
            _wantedEditors.Clear();
            float valueX=Left-116;
            for(int i=first;i<last;i++)
            {
                var row=App._animationRows[i];if(row.IsGroup||row.Channels.Count==0)continue;
                if(!App._animationChannelMap.TryGetValue(row.Channels[0],out var binding))continue;
                _wantedEditors.Add(binding.Identity);
                bool created=false;
                if(!_valueEditors.TryGetValue(binding.Identity,out var field))
                {
                    _valueEditors[binding.Identity]=field=CreateValueEditor(binding.Identity,binding);
                    created=true;
                }
                float y=Top+i*RowHeight+1;
                field.Position=new Vector2(valueX,y);field.Size=new Vector2(76,RowHeight-2);
                field.Visible=y>=headerOffset+Top-1;
                if(created||string.IsNullOrEmpty(field.TooltipText))
                    field.TooltipText=binding.TargetName+" · "+binding.Group+" / "+binding.Label+(binding.Unit==""?"":" ("+binding.Unit+")")+"\nType a value and press Enter. Escape cancels typing. Drag the arrow strip for a precise adjustment.";
                if(ValueEditorActive(field))continue;
                double step=binding.Discrete?1:binding.Unit=="°"?.1:.001;
                double current=binding.Read();
                _refreshingValueEditors=true;
                try
                {
                    if(field.MinValue!=binding.Minimum)field.MinValue=binding.Minimum;
                    if(field.MaxValue!=binding.Maximum)field.MaxValue=binding.Maximum;
                    if(field.Step!=step)field.Step=step;
                    if(Math.Abs(field.Value-current)>1e-9||created)field.Value=current;
                }
                finally{_refreshingValueEditors=false;}
            }
            _staleEditors.Clear();
            foreach(var pair in _valueEditors)
            {
                if(_wantedEditors.Contains(pair.Key))continue;
                if(ValueEditorActive(pair.Value))continue;
                _staleEditors.Add(pair.Key);
            }
            foreach(string key in _staleEditors)
            {
                var editor=_valueEditors[key];
                RemoveChild(editor);editor.QueueFree();_valueEditors.Remove(key);
            }
        }
        public void FitTime(){App.FitAnimationShot();QueueRedraw();}
        internal double[] SelectedKeyTimes()=>SelectedKeys().Select(k=>k.Key.Time).ToArray();
        internal Rect2 RowRect(string identity)
        {int i=App._animationRows.FindIndex(row=>row.Channels.Contains(identity)&&!row.IsGroup);return i<0?new():new Rect2(0,Top+i*RowHeight,Size.X,RowHeight);}
        internal Rect2 KeyRect(string identity,string keyId)
        {var row=RowRect(identity);var key=App._animationChannelMap.GetValueOrDefault(identity)?.Curve()?.Keys.FirstOrDefault(k=>k.Id==keyId);return row.Size.Y==0||key==null?new():new Rect2(X(key.Time)-6,row.Position.Y+5,12,12);}
        bool Selected(AnimationWorkspaceRow row)=>row.Channels.Any(App._animationSelectedChannels.Contains)||row.Depth==0&&row.TargetId!=""&&row.TargetId==(App._selected?.Data.Id??App._selectedCamera?.Id);
        static string Fit(string value,float width)=>value.Length*6.2f<=width?value:width<20?"":value[..Math.Min(value.Length,Math.Max(1,(int)(width/6.2f)-1))]+"…";
        static bool At(double a,double b)=>Math.Abs(a-b)<.000001;
        /// <summary>An open object shows its keys on the rows below, so its own row belongs to the bar.</summary>
        IEnumerable<(AnimationChannelBinding Channel,ScalarKeyData Key)> RowKeys(AnimationWorkspaceRow row)=>row.Lane!=""&&row.Expanded?Enumerable.Empty<(AnimationChannelBinding,ScalarKeyData)>():Channels(row).SelectMany(c=>PropertyCurveRuntime.OrderedKeys(c.Curve()).Select(k=>(c,k)));
        void Diamond(float x,float y,Color color,float radius=4.5f)=>DrawColoredPolygon(new[]{new Vector2(x,y-radius),new Vector2(x+radius,y),new Vector2(x,y+radius),new Vector2(x-radius,y)},color);
        static float KeyHeight(AnimationWorkspaceRow row)=>row.Lane!=""?18:12;
        internal (int First,int Last) VisibleRows()
        {
            float height=GetParent() is ScrollContainer sc?sc.Size.Y:Size.Y;
            return(Math.Max(0,(int)Math.Floor(HeaderOffset/RowHeight)),Math.Min(App._animationRows.Count,(int)Math.Ceiling((HeaderOffset+height)/RowHeight)));
        }
        /// <summary>On a row with a bar the keys sit along its lower edge, above the bar in the order of drawing and clicking.</summary>
        internal bool KeyUnder(Vector2 point)
        {
            int index=RowAt(point);if(index<0||index>=App._animationRows.Count)return false;var row=App._animationRows[index];
            return row.Lane!=""&&point.Y-index*RowHeight>=13&&RowKeys(row).Any(k=>Math.Abs(X(k.Key.Time)-point.X)<6);
        }
        internal void DrawSummaryKeys(CanvasItem on,int index)
        {
            var row=App._animationRows[index];float y=index*RowHeight+KeyHeight(row);
            foreach(var group in RowKeys(row).Where(k=>k.Key.Time>=_viewStart&&k.Key.Time<=End).GroupBy(k=>k.Key.Time))
            {
                float x=X(group.Key);bool chosen=group.Any(k=>_keys.Contains((k.Channel.Identity,k.Key.Id)));
                foreach(var (radius,color) in new[]{(5.2f,new Color("1b1b20")),(3.8f,new Color(chosen?"f3d492":"d9c8ff"))})
                    on.DrawColoredPolygon(new[]{new Vector2(x,y-radius),new Vector2(x+radius,y),new Vector2(x,y+radius),new Vector2(x-radius,y)},color);
            }
        }
        public override void _Draw()
        {
            if(App==null)return;var font=ThemeDB.FallbackFont;float height=Top+App._animationRows.Count*RowHeight;
            DrawRect(new Rect2(0,0,Size.X,Size.Y),new Color("19191f"));
            if(App._animationRows.Count==0){DrawString(font,new(HierarchyOnly?12:Left+8,20),App.AnimationShowsRelevant?"Nothing is animated yet. Select an object to key its properties, or give a character a motion.":"Nothing matches. Choose another Show, or clear the search.",fontSize:11,modulate:App._muted);return;}
            var (first,last)=VisibleRows();
            if(!HierarchyOnly)foreach(var (time,_) in App.TimeMarks(TrackWidth))DrawLine(new(X(time),0),new(X(time),Math.Max(height,Size.Y)),new Color("2b2a32"));
            for(int i=first;i<last;i++)
            {
                var row=App._animationRows[i];float y=Top+i*RowHeight;bool selected=Selected(row);
                DrawRect(new(0,y,Left-2,RowHeight-1),selected?new Color("353044"):row.Depth==0?new Color("272530"):new Color("202027"));
                float indent=8+row.Depth*14,label=indent+(row.IsGroup?14:3);var leaf=!row.IsGroup?Channels(row).FirstOrDefault():null;
                if(row.IsGroup)
                {
                    var points=row.Expanded?new[]{new Vector2(indent,y+9),new Vector2(indent+8,y+9),new Vector2(indent+4,y+14)}:new[]{new Vector2(indent+2,y+6),new Vector2(indent+2,y+15),new Vector2(indent+8,y+10.5f)};DrawColoredPolygon(points,App._muted);
                }
                if(row.IsMore||row.Lane!=""&&!row.IsGroup)
                {
                    DrawString(font,new(label,y+16),Fit(row.Label,Left-label-10),fontSize:11,modulate:row.IsMore?App._accent:new Color("9ed8df"));
                    if(!HierarchyOnly&&!row.IsMore)DrawRect(new(Left,y+1,TrackWidth,RowHeight-2),new Color(1,1,1,.02f));continue;
                }
                var color=leaf?.Color??(row.Depth==0?App._text:App._muted);float reserve=leaf==null?10:120;
                DrawString(font,new(label,y+16),Fit(row.Label,Left-label-reserve),fontSize:11,modulate:color);
                if(leaf!=null)
                {
                    Diamond(Left-31,y+12,AnimationHasKeys(leaf)?App._accent:App._muted,3.2f);
                    DrawString(font,new(Left-17,y+16),App._animationPinnedChannels.Contains(leaf.Identity)?"★":"☆",fontSize:12,modulate:App._animationPinnedChannels.Contains(leaf.Identity)?new Color("e4c47f"):App._muted);
                }
                if(HierarchyOnly)continue;
                DrawRect(new(Left,y+1,TrackWidth,RowHeight-2),selected&&row.Depth==0?new Color(.69f,.62f,.92f,.10f):new Color(1,1,1,row.Depth==0?.035f:.012f));
                if(row.Lane!="")continue;
                foreach(var group in RowKeys(row).Where(k=>double.IsFinite(k.Key.Time)&&k.Key.Time>=_viewStart&&k.Key.Time<=End).GroupBy(k=>k.Key.Time))
                {
                    bool keySelected=group.Any(k=>_keys.Contains((k.Channel.Identity,k.Key.Id)));
                    Diamond(X(group.Key),y+12,keySelected?new Color("f3d492"):row.IsGroup?new Color("bca4e8"):leaf?.Color??App._accent,keySelected?5:4);
                }
            }
            if(_marquee&&_dragFrom.DistanceTo(_marqueeTo)>3){var r=new Rect2(_dragFrom.Min(_marqueeTo),(_marqueeTo-_dragFrom).Abs());DrawRect(r,new Color(.7f,.6f,.94f,.13f));DrawRect(r,App._accent,false);}
        }

        internal void DrawRetimeHandles(Control ruler,Rect2 column)
        {
            if(!TrySelectedSpan(out double spanMin,out double spanMax))return;
            float x0=Math.Clamp(App.TimeX(column,spanMin),column.Position.X,column.End.X),x1=Math.Clamp(App.TimeX(column,spanMax),column.Position.X,column.End.X),y=ruler.Size.Y;
            var gold=_scaleDrag!=0?new Color("ffdc62"):new Color(0.94f,0.78f,0.49f,0.85f);
            ruler.DrawRect(new Rect2(x0,y-5,Math.Max(2,x1-x0),4),new Color(gold.R,gold.G,gold.B,0.32f),true);
            ruler.DrawLine(new(x0,y-3),new(x1,y-3),gold,1.8f);
            foreach(var (x,side) in new[]{(x0,-1),(x1,1)}){var box=new Rect2(x-4,y-8,8,8);ruler.DrawRect(box,_scaleDrag==side?new Color("ffdc62"):new Color("1e1d26"),true);ruler.DrawRect(box,gold,false,1.3f);}
            if(_scaleDrag==0)return;
            var bp=new Vector2(Math.Clamp((x0+x1)*.5f-42,column.Position.X+4,Math.Max(column.Position.X+4,column.End.X-88)),1);
            ruler.DrawRect(new Rect2(bp,new Vector2(84,14)),new Color(0.10f,0.11f,0.15f,0.94f),true);
            ruler.DrawString(ThemeDB.FallbackFont,bp+new Vector2(6,11),$"Retime ×{_scaleReadout:0.##}",fontSize:10,modulate:new Color("ffdc62"));
        }
        /// <summary>A press on one of the gold handles in the ruler starts retiming the selected keys. x is measured from the time column, y from the bottom of the ruler.</summary>
        internal bool BeginRetime(float x,float y)
        {
            if(y<-11||!TrySelectedSpan(out double from,out double to))return false;var at=new Vector2(Left+x,0);
            if(Math.Abs(at.X-X(from))<=9f)BeginSelectedDrag(at,-1,to,from,from,to);else if(Math.Abs(at.X-X(to))<=9f)BeginSelectedDrag(at,1,from,to,from,to);else return false;
            QueueRedraw();return true;
        }
        int RowAt(Vector2 at)=>(int)Math.Floor((at.Y-Top)/RowHeight);
        List<(AnimationChannelBinding Channel,ScalarKeyData Key)> HitKeys(AnimationWorkspaceRow row,float x)
        {
            var keys=RowKeys(row).Where(k=>Math.Abs(X(k.Key.Time)-x)<8).OrderBy(k=>Math.Abs(X(k.Key.Time)-x)).ToArray();
            return keys.Length==0?new():keys.Where(k=>At(k.Key.Time,keys[0].Key.Time)).ToList();
        }
        void BeginSelectedDrag(Vector2 at,int scaleHandle=0,double anchorT=0,double draggedEdgeT=0,double minT=0,double maxT=0)
        {
            _dragging=true;_mutation=false;_dragFrom=at;_scaleDrag=scaleHandle;_scaleAnchorT=anchorT;_scaleDraggedEdgeT=draggedEdgeT;_scaleMinT=minT;_scaleMaxT=maxT;_scaleReadout=1;_dragOriginal.Clear();
            foreach(string id in _keys.Select(k=>k.Channel).Distinct())if(App._animationChannelMap.TryGetValue(id,out var c)&&c.Curve() is {} curve)_dragOriginal[id]=PropertyCurveRuntime.Copy(curve);App.TrackHandOvers();
        }
        public override void _GuiInput(InputEvent input)
        {
            bool pressed=App._pressInTimeline;App._pressInTimeline=!HierarchyOnly;
            try{HandleInput(input);App._animationLastSelected=App._selected?.Data.Id??App._selectedCamera?.Id??"";}finally{App._pressInTimeline=pressed;}
        }
        void HandleInput(InputEvent input)
        {
            if(App._exportBusy||App._aiBusy)return;
            if(input is InputEventKey{Pressed:true,Echo:false} key&&App.HandleAnimationWorkspaceShortcut(key)){AcceptEvent();return;}
            if(input is not InputEventMouseButton b||!b.Pressed)return;
            if(b.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown)
            {
                if(HierarchyOnly||b.Position.X<Left&&!b.CtrlPressed&&!b.AltPressed)return;
                if(b.ShiftPressed)App._animationTimeRange.Pan((End-_viewStart)*(b.ButtonIndex==MouseButton.WheelUp?-.12:.12));
                else App._animationTimeRange.Zoom(b.ButtonIndex==MouseButton.WheelUp?.8:1.25,_viewStart+(b.Position.X-Left)/TrackWidth*(End-_viewStart));AcceptEvent();return;
            }
            if(!HierarchyOnly&&(b.ButtonIndex==MouseButton.Middle||b.ButtonIndex==MouseButton.Left&&App.AnimationNavigationSpaceHeld))
            {_panning=true;_panLast=b.Position;App.MarkAnimationNavigationPan();GrabFocus();AcceptEvent();return;}
            if(b.ButtonIndex is not(MouseButton.Left or MouseButton.Right))return;
            GrabFocus();int index=RowAt(b.Position);
            if(index<0||index>=App._animationRows.Count){if(b.ButtonIndex==MouseButton.Left&&!HierarchyOnly&&b.Position.X>=Left){_keys.Clear();_marquee=true;_dragFrom=_marqueeTo=b.Position;_marqueeBase=new();App.RefreshAnimationKeyFields();QueueRedraw();AcceptEvent();}return;}
            var row=App._animationRows[index];bool add=b.CtrlPressed||b.ShiftPressed;
            if(row.IsMore)
            {
                if(b.Position.X>=Left||b.ButtonIndex!=MouseButton.Left)return;
                if(!App._animationAllProperties.Add(row.TargetId))App._animationAllProperties.Remove(row.TargetId);App._animationStructureHash=0;App.RefreshAnimationWorkspace();
                App.Status(App._animationAllProperties.Contains(row.TargetId)?"All properties of the object. The diamond next to a value keys it at the playhead.":"Animated properties and the transform of the object.");AcceptEvent();return;
            }
            if(row.Lane!=""&&!row.IsGroup&&b.Position.X<Left){App._timeline.SelectLane(index,b.ButtonIndex==MouseButton.Right,b.Position);AcceptEvent();return;}
            if(b.Position.X<Left||HierarchyOnly)
            {
                if(b.ButtonIndex==MouseButton.Right){App.SelectAnimationChannels(row,add);ShowMenu(b.Position);AcceptEvent();return;}
                float indent=8+row.Depth*14;
                if(row.IsGroup&&(b.Position.X<indent+16||b.DoubleClick))App.ToggleAnimationRow(row.Key);
                else if(!row.IsGroup&&b.Position.X>=Left-20)
                {
                    var c=Channels(row).First();if(!App._animationPinnedChannels.Add(c.Identity))App._animationPinnedChannels.Remove(c.Identity);App.ExpandAnimationChannel(c);App._animationStructureHash=0;App.RefreshAnimationWorkspace();
                }
                else if(!row.IsGroup&&b.Position.X>=Left-43)App.ToggleKeyAnimationChannel(Channels(row).First());
                else{_keys.Clear();App.SelectAnimationChannels(row,add);}
                App.RefreshAnimationKeyFields();QueueRedraw();AcceptEvent();return;
            }
            var hit=HitKeys(row,b.Position.X);
            if(b.ButtonIndex==MouseButton.Right)
            {
                if(hit.Count>0&&!hit.Any(k=>_keys.Contains((k.Channel.Identity,k.Key.Id)))){_keys.Clear();foreach(var k in hit)_keys.Add((k.Channel.Identity,k.Key.Id));}
                App.SelectAnimationChannels(row,add);ShowMenu(b.Position);App.RefreshAnimationKeyFields();AcceptEvent();return;
            }
            if(hit.Count>0)
            {
                if(b.DoubleClick&&!add&&!b.AltPressed)
                {
                    _keys.Clear();foreach(var k in hit)_keys.Add((k.Channel.Identity,k.Key.Id));
                    App.StopHistoryPlayback();App.SetTime(hit[0].Key.Time);
                    App.RefreshAnimationKeyFields();QueueRedraw();AcceptEvent();return;
                }
                bool selected=hit.Any(k=>_keys.Contains((k.Channel.Identity,k.Key.Id)));
                bool allSelected=hit.All(k=>_keys.Contains((k.Channel.Identity,k.Key.Id)));
                if(b.CtrlPressed&&allSelected){foreach(var k in hit)_keys.Remove((k.Channel.Identity,k.Key.Id));}
                else
                {
                    if(!add&&!selected){_keys.Clear();App._animationSelectedChannels.Clear();}
                    // An existing selection is a group: pressing one of its keys must
                    // not replace it, including a collapsed summary with mixed keys.
                    if(add||!selected)foreach(var k in hit){_keys.Add((k.Channel.Identity,k.Key.Id));App._animationSelectedChannels.Add(k.Channel.Identity);}
                    App.RefreshAnimationWorkspace();
                    if(b.AltPressed&&TrySelectedSpan(out double altMin,out double altMax))
                    {
                        double hitT=hit[0].Key.Time;
                        bool nearLeft=Math.Abs(hitT-altMin)<Math.Abs(hitT-altMax);
                        BeginSelectedDrag(b.Position,nearLeft?-1:1,nearLeft?altMax:altMin,nearLeft?altMin:altMax,altMin,altMax);
                    }
                    else BeginSelectedDrag(b.Position);
                }
            }
            else if(b.DoubleClick){App.SetTime(Snap(Time(b.Position.X)));App.KeyAnimationChannels(Channels(row).ToList());}
            else{_marquee=true;_dragFrom=_marqueeTo=b.Position;_marqueeBase=add?new(_keys):new();_keys.Clear();_keys.UnionWith(_marqueeBase);}
            App.RefreshAnimationKeyFields();QueueRedraw();AcceptEvent();
        }
        public override void _Input(InputEvent input)
        {
            if(_panning)
            {
                if(input is InputEventMouseMotion panMotion){var panAt=GetGlobalTransformWithCanvas().AffineInverse()*panMotion.Position;App._animationTimeRange.Pan(-(panAt.X-_panLast.X)/TrackWidth*(End-_viewStart));_panLast=panAt;GetViewport().SetInputAsHandled();return;}
                if(input is InputEventMouseButton{Pressed:false,ButtonIndex:MouseButton.Left or MouseButton.Middle}){_panning=false;GetViewport().SetInputAsHandled();return;}
            }
            if(!_dragging&&!_marquee)return;
            if(input is InputEventMouseButton{ButtonIndex:MouseButton.Left,Pressed:false}){bool edited=_mutation;_mutation=_dragging=_marquee=false;_scaleDrag=0;_dragOriginal.Clear();if(edited)App.FollowMovedKeys();App.RefreshAnimationKeyFields();QueueRedraw();return;}
            if(input is not InputEventMouseMotion motion)return;var at=GetGlobalTransformWithCanvas().AffineInverse()*motion.Position;
            if(_marquee)
            {
                _marqueeTo=at;_keys.Clear();_keys.UnionWith(_marqueeBase);var rect=new Rect2(_dragFrom.Min(at),(at-_dragFrom).Abs());
                for(int i=0;i<App._animationRows.Count;i++)foreach(var item in RowKeys(App._animationRows[i]))if(rect.HasPoint(new Vector2(X(item.Key.Time),Top+i*RowHeight+KeyHeight(App._animationRows[i]))))_keys.Add((item.Channel.Identity,item.Key.Id));
                foreach(var item in _keys)App._animationSelectedChannels.Add(item.Channel);App.RefreshAnimationWorkspace();App.RefreshAnimationKeyFields();QueueRedraw();GetViewport().SetInputAsHandled();return;
            }
            if(!_mutation&&Math.Abs(at.X-_dragFrom.X)<3)return;
            if(_scaleDrag!=0)
            {
                double startDist=_scaleDraggedEdgeT-_scaleAnchorT;
                if(Math.Abs(startDist)<1e-6)return;
                double deltaT=(at.X-_dragFrom.X)/TrackWidth*(End-_viewStart);
                double sT=Math.Clamp((startDist+deltaT)/startDist,0.05,50.0);
                // Keep scaled keys within [0, Duration]
                foreach(var pair in _dragOriginal)
                    foreach(var orig in pair.Value.Keys.Where(k=>_keys.Contains((pair.Key,k.Id))))
                    {
                        double rel=orig.Time-_scaleAnchorT;
                        if(rel>1e-9&&_scaleAnchorT+rel*sT>App._duration)sT=Math.Min(sT,Math.Max(0.05,(App._duration-_scaleAnchorT)/rel));
                        if(rel<-1e-9&&_scaleAnchorT+rel*sT<0)sT=Math.Min(sT,Math.Max(0.05,-_scaleAnchorT/rel));
                    }
                if(!_mutation&&Math.Abs(sT-1.0)<1e-4)return;
                if(!_mutation){App.StopHistoryPlayback();App.PushUndo();_mutation=true;}
                _scaleReadout=sT;
                foreach(var pair in _dragOriginal)
                {
                    if(!App._animationChannelMap.TryGetValue(pair.Key,out var binding))continue;
                    var curve=binding.EnsureCurve();curve.Keys.Clear();curve.Keys.AddRange(PropertyCurveRuntime.Copy(pair.Value).Keys);
                    foreach(var k in curve.Keys.Where(k=>_keys.Contains((pair.Key,k.Id))))
                    {
                        k.Time=Snap(Math.Clamp(_scaleAnchorT+(k.Time-_scaleAnchorT)*sT,0,App._duration));
                        if(k.Interpolation=="Bezier"&&Math.Abs(sT)>1e-6){k.InSlope/=sT;k.OutSlope/=sT;}
                    }
                    curve.Keys.Sort((a,b)=>a.Time.CompareTo(b.Time));
                }
                App.AnimationWorkspaceChanged();QueueRedraw();GetViewport().SetInputAsHandled();return;
            }
            var originals=_dragOriginal.SelectMany(pair=>pair.Value.Keys.Where(k=>_keys.Contains((pair.Key,k.Id))).Select(k=>new KeyGroupPoint(pair.Key,k.Id,k.Time))).ToArray();if(originals.Length==0)return;
            var all=_dragOriginal.SelectMany(pair=>pair.Value.Keys.Select(k=>new KeyGroupPoint(pair.Key,k.Id,k.Time))).ToArray();
            double desiredDelta=(at.X-_dragFrom.X)/TrackWidth*(End-_viewStart);
            double delta=GroupKeyRetiming.ResolveDelta(originals,all,desiredDelta,App._duration,App._fps);
            if(!_mutation&&Math.Abs(delta)<.0000001)return;
            if(!_mutation){App.StopHistoryPlayback();App.PushUndo();_mutation=true;}
            foreach(var pair in _dragOriginal)
            {
                if(!App._animationChannelMap.TryGetValue(pair.Key,out var binding))continue;var curve=binding.EnsureCurve();curve.Keys.Clear();curve.Keys.AddRange(PropertyCurveRuntime.Copy(pair.Value).Keys);
                var moving=curve.Keys.Where(k=>_keys.Contains((pair.Key,k.Id))).ToArray();foreach(var k in moving)k.Time+=delta;curve.Keys.Sort((a,b)=>a.Time.CompareTo(b.Time));
            }
            App.AnimationWorkspaceChanged();QueueRedraw();GetViewport().SetInputAsHandled();
        }

        List<(AnimationChannelBinding Channel,ScalarKeyData Key)> SelectedKeys()=>_keys.Select(item=>
        {
            var binding=App._animationChannelMap.GetValueOrDefault(item.Channel);var key=binding?.Curve()?.Keys.FirstOrDefault(k=>k.Id==item.Key);return(binding,key);
        }).Where(item=>item.binding!=null&&item.key!=null).Select(item=>(item.binding!,item.key!)).ToList();
        public void DeleteSelection()
        {
            var keys=SelectedKeys();var channels=App.ActiveAnimationChannels.Where(AnimationHasKeys).ToList();
            if(keys.Count==0&&channels.Count==0){App.Status("Nothing is selected in the timeline. Over the view or the tree, Delete removes the selected object.");return;}
            App.StopHistoryPlayback();App.PushUndo();if(keys.Count>0)foreach(var item in keys)PropertyCurveRuntime.Remove(item.Channel.EnsureCurve(),item.Key.Id);else foreach(var channel in channels)channel.Clear();
            _keys.Clear();App.AnimationWorkspaceChanged();QueueRedraw();
        }
        public void ApplySelectedPreset(string preset)
        {var keys=SelectedKeys();if(keys.Count==0)return;App.StopHistoryPlayback();App.PushUndo();foreach(var item in keys)PropertyCurveRuntime.ApplyPreset(item.Channel.EnsureCurve(),item.Key.Id,preset);App.AnimationWorkspaceChanged();}
        static ScalarKeyData CloneKey(ScalarKeyData k)=>new(){Id=k.Id,Time=k.Time,Value=k.Value,Interpolation=k.Interpolation,InSlope=k.InSlope,OutSlope=k.OutSlope,InWeight=k.InWeight,OutWeight=k.OutWeight,BrokenTangents=k.BrokenTangents};
        public void SelectAllKeys()
        {
            _keys.Clear();
            foreach(var row in App._animationRows.Where(r=>!r.IsGroup))
                foreach(var item in RowKeys(row))_keys.Add((item.Channel.Identity,item.Key.Id));
            QueueRedraw();
            App.Status($"Selected {_keys.Count} key(s).");
        }
        static double ClampBindingValue(AnimationChannelBinding binding,double value)
        {
            if(!double.IsFinite(value))return binding.Read();
            double next=double.IsFinite(binding.Minimum)&&double.IsFinite(binding.Maximum)&&binding.Maximum>binding.Minimum
                ?Math.Clamp(value,binding.Minimum,binding.Maximum):value;
            return binding.Discrete?Math.Round(next):next;
        }
        public void CopySelection()
        {
            var keys=SelectedKeys();if(keys.Count==0)return;_clipboard.Clear();double first=keys.Min(k=>k.Key.Time);
            foreach(var item in keys)_clipboard.Add(new(item.Channel.Identity,item.Channel.Path,item.Key.Time-first,CloneKey(item.Key)));
            App.Status($"Copied {keys.Count} animation key(s).");
        }
        public void CutSelection()
        {
            var keys=SelectedKeys();if(keys.Count==0)return;
            CopySelection();
            DeleteSelection();
            App.Status($"Cut {keys.Count} animation key(s).");
        }
        public void PasteSelection()
        {
            if(_clipboard.Count==0)return;
            var active=App.ActiveAnimationChannels;
            var sourceChannels=_clipboard.Select(k=>k.Channel).Distinct(StringComparer.Ordinal).ToList();
            var operations=new List<(AnimationChannelBinding Channel,ClipboardKey Source,double Time)>();
            if(sourceChannels.Count==1&&active.Count>=1)
            {
                // Cross-parameter / cross-axis paste: paste copied single-channel curve into every selected target channel.
                foreach(var dest in active)
                    foreach(var source in _clipboard)
                    {
                        double time=Snap(App._time+source.Offset);
                        if(App._time+source.Offset<=App._duration+.000001)operations.Add((dest,source,time));
                    }
            }
            else
            {
                var channelIndex=new Dictionary<string,int>(StringComparer.Ordinal);
                for(int i=0;i<sourceChannels.Count;i++)channelIndex[sourceChannels[i]]=i;
                foreach(var source in _clipboard)
                {
                    var destination=active.FirstOrDefault(c=>c.Path==source.Path)
                        ??(active.Count>0?active[channelIndex[source.Channel]%active.Count]:App._animationChannelMap.GetValueOrDefault(source.Channel));
                    double time=Snap(App._time+source.Offset);
                    if(destination!=null&&App._time+source.Offset<=App._duration+.000001)operations.Add((destination,source,time));
                }
            }
            if(operations.Count==0)return;
            App.StopHistoryPlayback();App.PushUndo();_keys.Clear();
            foreach(var operation in operations)
            {
                var src=operation.Source.Data;
                double clampedVal=ClampBindingValue(operation.Channel,src.Value);
                var key=PropertyCurveRuntime.Upsert(operation.Channel.EnsureCurve(),operation.Time,clampedVal);
                key.Interpolation=src.Interpolation;key.InSlope=src.InSlope;key.OutSlope=src.OutSlope;key.InWeight=src.InWeight;key.OutWeight=src.OutWeight;key.BrokenTangents=src.BrokenTangents;
                _keys.Add((operation.Channel.Identity,key.Id));
            }
            var targetNames=operations.Select(o=>o.Channel.Group+" / "+o.Channel.Label).Distinct().ToArray();
            App.AnimationWorkspaceChanged();QueueRedraw();
            App.Status($"Pasted {operations.Count} key(s) to {(targetNames.Length==1?targetNames[0]:targetNames.Length+" parameters")} at {App._time:0.##} s.");
        }
        public void DuplicateSelection()
        {
            var keys=SelectedKeys();if(keys.Count==0)return;
            double offset=1.0/Math.Max(1,App._fps);
            if(keys.Max(k=>k.Key.Time)+offset>App._duration+.000001){App.Status(PropertyGraphEditor.NoRoomToDuplicate);return;}
            var clones=keys.Select(item=>(item.Channel,Data:CloneKey(item.Key),Time:Snap(item.Key.Time+offset))).ToArray();
            App.StopHistoryPlayback();App.PushUndo();_keys.Clear();
            foreach(var item in clones)
            {
                var src=item.Data;var key=PropertyCurveRuntime.Upsert(item.Channel.EnsureCurve(),item.Time,src.Value);
                key.Interpolation=src.Interpolation;key.InSlope=src.InSlope;key.OutSlope=src.OutSlope;key.InWeight=src.InWeight;key.OutWeight=src.OutWeight;key.BrokenTangents=src.BrokenTangents;
                _keys.Add((item.Channel.Identity,key.Id));
            }
            App.AnimationWorkspaceChanged();QueueRedraw();
        }
        void ShowMenu(Vector2 at)
        {
            string[] presets={"Linear","Bezier","Hold","Ease in/out","Ease in","Ease out","Stop","Auto","Flat"};
            _menuTime=HierarchyOnly?App._time:Snap(Time(at.X));
            if(_menu==null){_menu=new PopupMenu();AddChild(_menu);_menu.IdPressed+=id=>{if(id==0){App.SetTime(_menuTime);App.KeyAnimationChannels(App.ActiveAnimationChannels);}else if(id==1)DeleteSelection();else if(id==2)CopySelection();else if(id==3)PasteSelection();else if(id==4)CutSelection();else if(id==5&&App._selected!=null)App.PasteMotionClip(App._selected,App._time);else if(id==6&&App._selected!=null)App._timeline.DeleteAllMotion(App._selected);else if(id>=10)ApplySelectedPreset(presets[id-10]);};}
            _menu.Clear();_menu.AddItem("Add key at this time",0);_menu.AddItem("Delete selected animation",1);_menu.AddItem("Cut keys (Ctrl+X)",4);_menu.AddItem("Copy keys (Ctrl+C)",2);_menu.AddItem("Paste keys at playhead (Ctrl+V)",3);if(App._selected is {} actor&&(actor.Node is RiggedActor||actor.NativeTrack!=null)){_menu.AddSeparator();_menu.AddItem("Paste motion clip at playhead",5);_menu.SetItemDisabled(_menu.GetItemIndex(5),App._motionClipboard==null);_menu.AddItem("Delete all motion clips",6);_menu.SetItemDisabled(_menu.GetItemIndex(6),actor.Data.MotionClips.Count==0);}
            _menu.AddSeparator();int n=10;foreach(string preset in presets)_menu.AddItem(preset,n++);
            _menu.Position=(Vector2I)(GetViewport().GuiEmbedSubwindows?GetGlobalTransformWithCanvas()*at:GetScreenTransform()*at);_menu.Popup();
        }
    }
}
