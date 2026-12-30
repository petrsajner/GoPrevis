using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace GoPrevis;

public partial class GoPrevisApp
{
    enum TimelinePropertyReveal { All, Groups, Animated, Modified, Selected }
    TimelinePropertyReveal _timelinePropertyReveal;
    readonly HashSet<string> _timelinePropertyGroups=new(StringComparer.Ordinal);
    readonly HashSet<string> _timelineAdditionalVisibleChannels=new(StringComparer.Ordinal);
    readonly HashSet<string> _timelineRevealedSelection=new(StringComparer.Ordinal);
    readonly HashSet<string> _timelineBeforePropertySelection=new(StringComparer.Ordinal);
    Key _timelineLastPropertyKey;
    ulong _timelineLastPropertyTick;

    void ClearTimelinePropertyReveal()
    {
        bool animatedReveal=_timelinePropertyReveal==TimelinePropertyReveal.Animated;
        _timelinePropertyReveal=TimelinePropertyReveal.All;_timelinePropertyGroups.Clear();_timelineAdditionalVisibleChannels.Clear();_timelineRevealedSelection.Clear();_animationStructureHash=0;
        if(animatedReveal&&_animationAnimatedOnly?.ButtonPressed==true)_animationAnimatedOnly.ButtonPressed=false;
    }

    bool TimelineShortcutAllows(AnimationChannelBinding channel)=>_timelinePropertyReveal switch
    {
        TimelinePropertyReveal.Groups=>_timelineAdditionalVisibleChannels.Contains(channel.Identity)||_timelinePropertyGroups.Any(group=>TimelineGroupMatches(channel,group)),
        TimelinePropertyReveal.Animated=>AnimationIsAnimated(channel),
        TimelinePropertyReveal.Modified=>TimelinePropertyModified(channel),
        TimelinePropertyReveal.Selected=>_timelineRevealedSelection.Contains(channel.Identity),
        _=>true
    };
    bool TimelineGroupMatches(AnimationChannelBinding b,string group)
    {
        string p=b.Path;
        return group switch
        {
            "Position"=>p.StartsWith("Transform.Position.")||p.StartsWith("Correction.Position."),
            "Rotation"=>p.StartsWith("Transform.Rotation.")||p.StartsWith("Correction.Rotation."),
            "Scale"=>p.StartsWith("Transform.Scale."),
            "Opacity"=>p=="Opacity"||p=="Light.Energy"||p=="Reference.Opacity"||p=="Scene.GroundOpacity",
            "Aim"=>p.StartsWith("Movement.TargetPosition.")||p.StartsWith("Movement.TargetOffset.")||p.StartsWith("Movement.AimPath.Points.")||p.StartsWith("Tracking.LookAtOffset."),
            "Time remap"=>p.StartsWith("Motion.")&&(p.EndsWith(".SourceOffset")||p.EndsWith(".Speed")),
            "Material"=>p.StartsWith("Color.")||p=="Opacity"||p.StartsWith("Light.Color."),
            _=>false
        };
    }
    bool TimelinePropertyModified(AnimationChannelBinding b)
    {
        if(AnimationHasKeys(b))return true;
        string p=b.Path;double value=b.BaseRead?.Invoke()??b.Read();
        if(p.StartsWith("Transform.Scale."))return Math.Abs(value-1)>1e-6;
        if(p.StartsWith("Transform.")||p.StartsWith("Correction.")||p.StartsWith("Pose."))return Math.Abs(value)>1e-6;
        if(p=="Opacity"||p=="Visible"||p=="ShowLabel")return Math.Abs(value-1)>1e-6;
        if(p.StartsWith("Color."))return _entries.FirstOrDefault(e=>e.Data.Id==b.TargetId)?.Data.Appearance.ColorOverride!=null;
        if(p=="Scene.StudioKeyEnabled")return value>.5;
        if(p=="Lens")return Math.Abs(value-35)>1e-6;
        if(p.StartsWith("Path.Points.")||p.StartsWith("Movement.Path.Points.")||p.StartsWith("Movement.AimPath.Points."))return true;
        object? defaults=null;string[] parts=p.Split('.');
        switch(parts[0])
        {
            case "Scene":defaults=new SceneSettingsData();break;
            case "Light":defaults=new SceneLightData();break;
            case "Path":defaults=new ActorPathData();break;
            case "Tracking":defaults=new CameraTrackingData();break;
            case "Movement":defaults=new CameraMovementData();break;
            case "Reference":defaults=new CameraReferenceData();break;
            case "Link":defaults=new ObjectLinkData();break;
            case "Motion" when parts.Length>2:defaults=new MotionClipData();parts=parts.Skip(1).ToArray();break;
        }
        foreach(string part in parts.Skip(1))
        {
            if(defaults is float[] array)
            {int axis="XYZW".IndexOf(part,StringComparison.Ordinal);if(axis<0)axis="RGBA".IndexOf(part,StringComparison.Ordinal);defaults=axis>=0&&axis<array.Length?array[axis]:null;}
            else defaults=defaults?.GetType().GetProperty(part)?.GetValue(defaults);
        }
        if(defaults is bool flag)return Math.Abs(value-(flag?1:0))>1e-6;
        if(defaults is float or double or int)return Math.Abs(value-Convert.ToDouble(defaults))>1e-6;
        return false;
    }
    bool TimelineGlobalShortcutContext()
    {
        if(_animationWorkspace==null||!_animationWorkspace.IsVisibleInTree()||_exportBusy||_aiBusy)return false;
        if(Descendants(this).OfType<Window>().Any(w=>w.Visible))return false;
        return !Typing;
    }
    bool TimelineKeyboardContext()
    {
        if(!TimelineGlobalShortcutContext())return false;
        var focus=GetViewport().GuiGetFocusOwner();
        return focus!=null&&(_animationWorkspace==focus||_animationWorkspace!.IsAncestorOf(focus));
    }
    void ApplyTimelinePropertyReveal(string? group=null,bool add=false,TimelinePropertyReveal mode=TimelinePropertyReveal.Groups)
    {
        ShowTimeline();
        string? target=_selected?.Data.Id??_selectedCamera?.Id;
        var channels=AnimationBindings().Where(b=>target==null||b.TargetId==target).ToArray();
        bool collapse=mode==TimelinePropertyReveal.Groups&&group!=null&&!add&&_timelinePropertyReveal==mode&&_timelineAdditionalVisibleChannels.Count==0&&_timelinePropertyGroups.SetEquals(new[]{group});
        if(mode==TimelinePropertyReveal.Animated&&_timelinePropertyReveal==mode)collapse=true;
        if(collapse)
        {
            ClearTimelinePropertyReveal();
            if(target!=null)_animationExpanded.RemoveWhere(key=>key=="target:"+target||key.StartsWith("target:"+target+"/",StringComparison.Ordinal));
            else _animationExpanded.Clear();
        }
        else
        {
            if(mode==TimelinePropertyReveal.Selected){_timelineRevealedSelection.Clear();_timelineRevealedSelection.UnionWith(_animationSelectedChannels);}
            if(mode==TimelinePropertyReveal.Groups&&group!=null)
            {
                var visible=_animationRows.Where(r=>!r.IsGroup&&(target==null||r.TargetId==target)).SelectMany(AnimationRowChannels).Select(b=>b.Identity).ToHashSet(StringComparer.Ordinal);
                var matching=channels.Where(b=>TimelineGroupMatches(b,group)).ToArray();bool remove=add&&matching.Length>0&&matching.All(b=>visible.Contains(b.Identity));
                if(!add){_timelinePropertyGroups.Clear();_timelineAdditionalVisibleChannels.Clear();}
                else if(_timelinePropertyReveal!=TimelinePropertyReveal.Groups)
                {_timelinePropertyGroups.Clear();_timelineAdditionalVisibleChannels.Clear();_timelineAdditionalVisibleChannels.UnionWith(visible);}
                foreach(var channel in matching)_timelineAdditionalVisibleChannels.Remove(channel.Identity);
                if(remove)_timelinePropertyGroups.Remove(group);else _timelinePropertyGroups.Add(group);
            }
            else _timelineAdditionalVisibleChannels.Clear();
            _timelinePropertyReveal=mode;
            if(mode==TimelinePropertyReveal.Groups&&_timelinePropertyGroups.Count==0&&_timelineAdditionalVisibleChannels.Count==0)
            {collapse=true;ClearTimelinePropertyReveal();if(target!=null)_animationExpanded.RemoveWhere(k=>k=="target:"+target||k.StartsWith("target:"+target+"/",StringComparison.Ordinal));}
            else
            {
                // Collapse non-matching branches so only genuinely revealed/animated properties expand.
                if(target!=null)_animationExpanded.RemoveWhere(k=>k=="target:"+target||k.StartsWith("target:"+target+"/",StringComparison.Ordinal));
                else _animationExpanded.Clear();
                foreach(var channel in channels.Where(TimelineShortcutAllows))ExpandAnimationChannel(channel);
            }
        }
        if(_animationWorkspaceMode=="Clips")SetAnimationWorkspaceMode("Dope sheet");
        if(_animationSearch!=null)_animationSearch.Text="";
        if(_animationPinnedOnly!=null)_animationPinnedOnly.ButtonPressed=false;
        if(_animationSelectedOnly!=null)_animationSelectedOnly.ButtonPressed=target!=null;
        if(_animationAnimatedOnly!=null)_animationAnimatedOnly.ButtonPressed=!collapse&&_timelinePropertyReveal==TimelinePropertyReveal.Animated;
        if(!collapse&&_timelinePropertyReveal!=TimelinePropertyReveal.Selected&&_animationWorkspaceMode!="Graph")
        {
            var allowed=channels.Where(TimelineShortcutAllows).ToArray();
            if(allowed.Length<=1){_animationSelectedChannels.Clear();foreach(var b in allowed)_animationSelectedChannels.Add(b.Identity);_animationSelectionFromGroup=false;}
            else{_animationSelectedChannels.RemoveWhere(id=>!allowed.Any(a=>a.Identity==id));}
        }
        _animationStructureHash=0;RefreshAnimationWorkspace();
        int revealedCount=collapse?0:channels.Count(TimelineShortcutAllows);
        Status(collapse?"Animated property tracks collapsed.":_timelinePropertyReveal==TimelinePropertyReveal.Animated?(revealedCount==0?"No animated properties on selection (press U again to restore).":$"Revealed {revealedCount} animated {(revealedCount==1?"property":"properties")} (press U again to collapse)."):"Timeline: "+(_timelinePropertyReveal==TimelinePropertyReveal.Groups?string.Join(" + ",_timelinePropertyGroups):_timelinePropertyReveal.ToString())+" · Shift + property shortcut adds or hides tracks.");
    }
    bool HandleTimelinePropertyShortcut(InputEvent input)
    {
        if(input is not InputEventKey{Pressed:true,Echo:false} key)return false;
        bool command=key.CtrlPressed||key.MetaPressed;
        // After Effects-style U / UU works globally from viewport, outliner, or timeline (as long as not typing text).
        if(!command&&!key.ShiftPressed&&!key.AltPressed&&key.Keycode==Key.U)
        {
            if(!TimelineGlobalShortcutContext())return false;
            ulong nowU=Time.GetTicksMsec();
            bool twiceU=_timelineLastPropertyKey==Key.U&&nowU-_timelineLastPropertyTick<380;
            _timelineLastPropertyKey=twiceU?Key.None:Key.U;_timelineLastPropertyTick=nowU;
            ApplyTimelinePropertyReveal(mode:twiceU?TimelinePropertyReveal.Modified:TimelinePropertyReveal.Animated);
            return true;
        }
        if(!TimelineKeyboardContext())return false;
        if(command&&key.Keycode==Key.F){ClearTimelinePropertyReveal();RefreshAnimationWorkspace();_animationSearch?.GrabFocus();_animationSearch?.SelectAll();return true;}
        if(command&&key.Keycode==Key.Quoteleft)
        {
            ClearTimelinePropertyReveal();string? id=_selected?.Data.Id??_selectedCamera?.Id;
            var channels=AnimationBindings(id);var prefixes=channels.Select(b=>"target:"+b.TargetId).Distinct().ToArray();
            bool expanded=_animationExpanded.Any(k=>prefixes.Any(p=>k==p||k.StartsWith(p+"/",StringComparison.Ordinal)));
            if(expanded)_animationExpanded.RemoveWhere(k=>prefixes.Any(p=>k==p||k.StartsWith(p+"/",StringComparison.Ordinal)));
            else foreach(var channel in channels)ExpandAnimationChannel(channel);
            _animationStructureHash=0;RefreshAnimationWorkspace();return true;
        }
        if(command)return false;
        ulong now=Time.GetTicksMsec();bool twice=!key.ShiftPressed&&!key.AltPressed&&_timelineLastPropertyKey==key.Keycode&&now-_timelineLastPropertyTick<380;
        string? group=key.Keycode switch{Key.P=>"Position",Key.R=>twice?"Time remap":"Rotation",Key.S=>"Scale",Key.T=>"Opacity",Key.A=>twice?"Material":"Aim",_=>null};
        if(group==null)return false;
        if(!twice){_timelineBeforePropertySelection.Clear();_timelineBeforePropertySelection.UnionWith(_animationSelectedChannels);}
        _timelineLastPropertyKey=twice?Key.None:key.Keycode;_timelineLastPropertyTick=now;
        if(key.AltPressed&&!key.ShiftPressed)return false;
        if(key.AltPressed&&key.ShiftPressed)
        {ToggleTimelinePropertyKeys(group);return true;}
        if(key.Keycode==Key.S&&twice){_animationSelectedChannels.Clear();_animationSelectedChannels.UnionWith(_timelineBeforePropertySelection);ApplyTimelinePropertyReveal(mode:TimelinePropertyReveal.Selected);}
        else if(group=="Aim"&&_selectedCamera==null){Status("This object has no anchor-point tracks. P, R and S reveal its transform properties.");}
        else ApplyTimelinePropertyReveal(group,key.ShiftPressed);
        return true;
    }
    void ToggleTimelinePropertyKeys(string group)
    {
        string? id=_selected?.Data.Id??_selectedCamera?.Id;
        if(id==null){Status("Select an object or camera to key its properties.");return;}
        var channels=AnimationBindings(id).Where(b=>TimelineGroupMatches(b,group)).ToArray();if(channels.Length==0)return;
        bool remove=channels.All(b=>b.Curve()?.Keys.Any(k=>Math.Abs(k.Time-_time)<1e-6)==true);
        StopHistoryPlayback();PushUndo();
        foreach(var channel in channels)
        {var curve=channel.EnsureCurve();if(remove)curve.Keys.RemoveAll(k=>Math.Abs(k.Time-_time)<1e-6);else PropertyCurveRuntime.Upsert(curve,_time,channel.Read());}
        AnimationWorkspaceChanged();Status((remove?"Removed ":"Captured ")+group+" keys at the playhead.");
    }
    void ConfigureTimelineEditMenu(PopupMenu menu)
    {
        menu.AddSeparator();menu.AddItem("Save animation to library…",900);menu.AddItem("Timeline shortcuts…",901);
        menu.IdPressed+=id=>{if(id==900)ShowSaveAnimationDialog();else if(id==901)ShowTimelineShortcutGuide();};
    }
    void ShowTimelineShortcutGuide()
    {
        var dialog=new AcceptDialog{Title="Timeline controls",MinSize=new Vector2I(620,400)};
        dialog.DialogText="U  Toggle animated properties (works anywhere)     UU  Modified properties     SS  Selected properties\nP  Position     R  Rotation     S  Scale     T  Opacity / light intensity\nA  Camera point of interest     AA  Material     RR  Motion time remap\nShift + property key  Add or hide another property group\nAlt + Shift + property key  Capture or remove a key at the playhead\nCtrl + F  Find properties     Ctrl + `  Collapse / expand properties\n\nKeys and Curves:\nClick parameter  Show only that curve in Curves     Shift+Click  Add/remove extra curves\nAlt + Click curve (or double-click)  Insert keyframe directly on that exact curve\nShift + Drag key in Curves  Lock strictly to Time OR Value axis\nSelect 2+ keys in Keys or Curves  Drag the gold handles (or Alt+Drag a key) to retime / scale group\nDouble-click key  Jump playhead to key     Shift + Scrub ruler  Catch keys, shots, clips and sounds\nF9  Easy Ease (Ease in/out)     Shift+F9  Ease in     Ctrl+Shift+F9  Ease out\nCtrl + X / C / V  Cut, copy & paste keyframes (cross-axis supported)     Ctrl + A  Select all     Ctrl + D  Duplicate\nClick gold ◆ diamond in Inspector  Remove keyframe at playhead\n\nShortcuts belong to the panel under the mouse.\nF  Frame the selected keys, clip or curves     Shift + F  Whole shot     Home / End  First / last frame     , .  or  ← →  Frame by frame (Shift: 10)\nCurves: wheel  Zoom time and values     Alt + wheel  Only time     Ctrl + wheel  Only values     Shift + wheel  Pan time\nMMB or Space + drag  Pan freely     Alt + MMB drag  Zoom each way     Drag the numbers on the left  Stretch values\nWheel over any other lane  Zoom time\n\nNumbers: click into one, then the wheel or Up / Down changes the digit behind the text cursor (Shift: ten times more, Alt: less)";
        AddChild(dialog);dialog.Confirmed+=()=>dialog.QueueFree();dialog.Canceled+=()=>dialog.QueueFree();dialog.PopupCentered(new Vector2I(640,420));
    }
}
