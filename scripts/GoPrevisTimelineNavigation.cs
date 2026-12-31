using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace GoPrevis;

public partial class GoPrevisApp
{
    readonly TimelineNavigationRange _animationTimeRange=new();
    TimelineNavigator? _animationNavigator;
    HBoxContainer? _animationNavigationControls;
    Label? _animationViewRangeLabel;
    Button? _animationFitValues, _autoKeyButton, _timeDisplayButton;
    bool _showFrameCounter => UiPrefs.ShowFrameNumbers;
    bool _animationSpaceHeld,_animationSpacePanned;

    void SetAutoKey(bool enabled)
    {
        _autoKey = enabled;
        StyleAutoKeyButton();
        Status(enabled ? "Auto key ON · transform and parameter edits record keyframes automatically." : "Auto key off.");
    }
    void StyleAutoKeyButton()
    {
        if (_autoKeyButton == null) return;
        _autoKeyButton.ButtonPressed = _autoKey;
        var normal = CompactStyle(_autoKey ? new Color("7d2027") : new Color("222228"), 6, 3);
        var hover = CompactStyle(_autoKey ? new Color("962831") : new Color("303039"), 6, 3);
        var pressed = CompactStyle(new Color("8c242b"), 6, 3);
        if (_autoKey) { normal.BorderColor = new Color("e05555"); normal.SetBorderWidthAll(1); hover.BorderColor = new Color("f06868"); hover.SetBorderWidthAll(1); }
        pressed.BorderColor = new Color("e05555"); pressed.SetBorderWidthAll(1);
        _autoKeyButton.AddThemeStyleboxOverride("normal", normal);
        _autoKeyButton.AddThemeStyleboxOverride("hover", hover);
        _autoKeyButton.AddThemeStyleboxOverride("pressed", pressed);
        _autoKeyButton.AddThemeColorOverride("font_color", _autoKey ? new Color("ffd2d2") : new Color("b8b5c4"));
        _autoKeyButton.AddThemeColorOverride("font_pressed_color", new Color("ffd8d8"));
    }
    void ToggleTimeDisplayFormat()
    {
        UiPrefs.ShowFrameNumbers = !UiPrefs.ShowFrameNumbers; SaveUiPreferences();
        SetTime(_time);
    }
    void StepFrame(int deltaFrames)
    {
        StopHistoryPlayback();
        double step = 1.0 / Math.Max(1, _fps);
        double next = Math.Clamp(Math.Round(_time / step + deltaFrames) * step, 0, _duration);
        SetTime(next);
    }
    void JumpToAdjacentKey(int direction)
    {
        if (CutMode) { JumpToAdjacentCut(direction); return; }
        StopHistoryPlayback();
        var times = new SortedSet<double>();
        string selectedId = _selected?.Data.Id ?? _selectedCamera?.Id ?? "";
        IEnumerable<AnimationChannelBinding> source = _animationAllChannels.Count > 0 ? _animationAllChannels : AnimationBindings();
        if (!string.IsNullOrEmpty(selectedId))
        {
            var focused = source.Where(c => c.TargetId == selectedId).ToList();
            if (focused.Any(c => (c.Curve()?.Keys.Count ?? 0) > 0)) source = focused;
        }
        foreach (var ch in source)
            if (ch.Curve() is { } curve)
                foreach (var k in curve.Keys) times.Add(Math.Round(k.Time, 5));
        if (_selected != null)
        {
            foreach (var k in _selected.Data.TransformAnimation.Position) times.Add(Math.Round(k.Time, 5));
            foreach (var k in _selected.Data.TransformAnimation.Rotation) times.Add(Math.Round(k.Time, 5));
            foreach (var k in _selected.Data.TransformAnimation.Scale) times.Add(Math.Round(k.Time, 5));
            foreach (var list in _selected.Data.PoseCorrections.Bones.Values)
                foreach (var k in list) times.Add(Math.Round(k.Time, 5));
            foreach (var k in _selected.Data.PoseCorrections.Root) times.Add(Math.Round(k.Time, 5));
            if (_selected.Data.Path.Enabled)
                foreach (var t in ActorPathRuntime.PointTimes(_selected.Data.Path)) times.Add(Math.Round(t, 5));
        }
        if (_selectedCamera != null)
        {
            foreach (var k in _selectedCamera.Animation.Position) times.Add(Math.Round(k.Time, 5));
            foreach (var k in _selectedCamera.Animation.Rotation) times.Add(Math.Round(k.Time, 5));
            foreach (var k in _selectedCamera.Animation.Scale) times.Add(Math.Round(k.Time, 5));
            foreach (var k in _selectedCamera.LensKeys) times.Add(Math.Round(k.Time, 5));
        }
        if (times.Count == 0) { Status("No keyframes to jump to."); return; }
        double eps = 0.002;
        double? target = direction < 0
            ? times.Where(t => t < _time - eps).Cast<double?>().LastOrDefault()
            : times.Where(t => t > _time + eps).Cast<double?>().FirstOrDefault();
        if (target == null) { Status(direction < 0 ? "At first keyframe." : "At last keyframe."); return; }
        SetTime(Math.Clamp(target.Value, 0, _duration));
    }
    (double From,double To)? _animationBeforeSingleFrame;
    (double From,double To,double Minimum,double Maximum)? _animationBeforeFullShot;
    internal bool AnimationNavigationSpaceHeld=>_animationSpaceHeld;
    internal void MarkAnimationNavigationPan()=>_animationSpacePanned=true;
    void AnimationHandCursor(bool held)
    {foreach(var control in new Control?[]{_animationGraph,_animationDope,_timeline})if(control!=null)control.MouseDefaultCursorShape=held?Control.CursorShape.Drag:Control.CursorShape.Arrow;}
    internal TimelineNavigationRange AnimationTimeRange=>_animationTimeRange;
    /// <summary>The time window under the lanes: its ends zoom, its body moves, and the buttons stand in the label column.</summary>
    Control BuildTimeNavigator()
    {
        _animationTimeRange.SetDocument(_duration,_fps);
        _animationViewRangeLabel=Text("",10,true);_animationViewRangeLabel.CustomMinimumSize=new Vector2(64,0);_animationViewRangeLabel.SizeFlagsHorizontal=SizeFlags.ExpandFill;_animationViewRangeLabel.ClipText=true;
        _animationNavigator=new TimelineNavigator{Range=_animationTimeRange,Column=()=>TimeColumnIn(_animationNavigator!),Playhead=()=>_time,WorkArea=()=>(_workArea.Enabled,_workArea.Start,_workArea.End),WorkAreaBeginEdit=()=>{StopHistoryPlayback();PushUndo();},WorkAreaChanged=UpdateWorkAreaFromNavigator,SizeFlagsHorizontal=SizeFlags.ExpandFill};
        _workAreaToggle=Button("In/Out",ToggleWorkArea,true);_workAreaToggle.AddThemeFontSizeOverride("font_size",10);_workAreaToggle.AddThemeStyleboxOverride("normal",CompactStyle(new Color("26262d"),6,1));ApplyWorkArea(_workArea,false);_timeRuler!.AddChild(_workAreaToggle);
        var outButton=Button("−",()=>ZoomAnimationTime(1.4));outButton.TooltipText="Zoom time out (-). Wheel over tracks also zooms time.";outButton.AddThemeFontSizeOverride("font_size",11);
        var inButton=Button("+",()=>ZoomAnimationTime(1/1.4));inButton.TooltipText="Zoom time in (=). The playhead stays anchored when it is visible.";inButton.AddThemeFontSizeOverride("font_size",11);
        foreach(var zoom in new[]{outButton,inButton}){zoom.CustomMinimumSize=new Vector2(24,20);foreach(string state in new[]{"normal","hover"})zoom.AddThemeStyleboxOverride(state,CompactStyle(new Color(state=="hover"?"33333d":"26262d"),5,0));}
        var row=Row(_animationViewRangeLabel,outButton,inButton);row.AddThemeConstantOverride("separation",3);_animationNavigationControls=row;_animationNavigator.AddChild(row);
        _animationTimeRange.Changed+=()=>
        {
            if(_animationViewRangeLabel!=null)_animationViewRangeLabel.Text=AnimationTimeLabel(_animationTimeRange.Start)+" – "+AnimationTimeLabel(_animationTimeRange.End);
            RedrawTimeAxis();_animationHierarchy?.QueueRedraw();_animationGraph?.RefreshView();
            if(_motionSourceViewButton!=null)_motionSourceViewButton.Text=_animationTimeRange.Minimum<0||_animationTimeRange.Maximum>_duration+1e-6?"Shot range":"Fit source";
        };
        _animationTimeRange.FitShot();return _animationNavigator;
    }
    static string AnimationTimeLabel(double time)
    {
        string sign=time<0?"−":"";time=Math.Abs(time);
        return time>=60?sign+((int)(time/60)).ToString(CultureInfo.InvariantCulture)+":"+(time%60).ToString("00.##",CultureInfo.InvariantCulture):sign+time.ToString("0.###",CultureInfo.InvariantCulture)+"s";
    }
    void ZoomAnimationTime(double factor)
    {
        double centre=(_animationTimeRange.Start+_animationTimeRange.End)*.5;
        _animationTimeRange.Zoom(factor,_time>=_animationTimeRange.Start&&_time<=_animationTimeRange.End?_time:centre);
    }
    internal void FitAnimationShot(){_animationTimeRange.SetDocument(_duration,_fps);_animationTimeRange.FitShot();}
    /// <summary>F: the selected keys, else the selected clip, else the selected properties, else the whole shot. In the graph their values too.</summary>
    internal void FrameAnimation()
    {
        if(_animationWorkspaceMode=="Graph"){if(_animationGraph?.FrameSelection()!=true)FitWholeAnimation();return;}
        double[] times=_animationWorkspaceMode=="Dope sheet"?_animationDope?.SelectedKeyTimes()??Array.Empty<double>():Array.Empty<double>();
        if(times.Length==0)times=_timeline.SelectedNavigationKeyTimes();
        if(times.Length==0&&_timeline.HasFocus()&&_selected?.Data.MotionClips.FirstOrDefault(c=>c.Id==_selectedClipId) is {} clip)times=new[]{clip.Start,clip.Start+clip.Duration};
        if(times.Length==0)times=ActiveAnimationChannels.SelectMany(b=>PropertyCurveRuntime.OrderedKeys(b.Curve())).Select(k=>k.Time).ToArray();
        if(times.Length==0||!_animationTimeRange.FitKeys(times))FitWholeAnimation();
    }
    /// <summary>Shift+F: the whole shot, in the graph with all its values.</summary>
    internal void FitWholeAnimation(){FitAnimationShot();if(_animationWorkspaceMode=="Graph")_animationGraph?.FitValues();}
    bool AnimationNavigationContext()
    {
        if(_animationWorkspace==null||!_animationWorkspace.IsVisibleInTree()||_exportBusy||_aiBusy)return false;
        var focus=GetViewport().GuiGetFocusOwner();if(Typing)return false;
        // A visible modal dialog owns keyboard shortcuts until it closes.
        if(Descendants(this).OfType<Window>().Any(w=>w.Visible))return false;
        var place=PlaceUnderMouse();if(place!=ShortcutPlace.None)return place==ShortcutPlace.Time;
        return focus!=null&&(_animationWorkspace==focus||_animationWorkspace.IsAncestorOf(focus));
    }
    internal bool HandleTimelineNavigationInput(InputEvent input)
    {
        if(input is not InputEventKey key)return false;
        // Frame by frame: comma and period anywhere, the arrows where no list needs them. Holding the key goes on.
        if(key.Pressed&&!key.AltPressed&&!key.CtrlPressed&&!key.MetaPressed&&key.Keycode is Key.Comma or Key.Period or Key.Left or Key.Right&&!Typing&&!Descendants(this).OfType<Window>().Any(w=>w.Visible)
            &&(key.Keycode is Key.Comma or Key.Period||GetViewport().GuiGetFocusOwner() is not {} owner||_layoutTimelinePane.IsAncestorOf(owner)&&owner is not Godot.Range and not LineEdit))
        {StepFrame((key.Keycode is Key.Comma or Key.Left?-1:1)*(key.ShiftPressed?10:1));return true;}
        if(key.Echo)return false;
        if(key.Keycode==Key.Space)
        {
            if(key.Pressed)
            {
                if(!AnimationNavigationContext()||key.CtrlPressed||key.MetaPressed||key.AltPressed)return false;
                _animationSpaceHeld=true;_animationSpacePanned=false;AnimationHandCursor(true);return true;
            }
            if(!_animationSpaceHeld)return false;
            _animationSpaceHeld=false;AnimationHandCursor(false);
            if(!_animationSpacePanned&&AnimationNavigationContext())TogglePlay();
            _animationSpacePanned=false;return true;
        }
        if(!key.Pressed)return false;
        if(key.AltPressed&&!key.CtrlPressed&&!key.MetaPressed&&!Typing)
        {
            if(key.Keycode==Key.Left){JumpToAdjacentKey(-1);return true;}
            if(key.Keycode==Key.Right){JumpToAdjacentKey(1);return true;}
        }
        if(!key.AltPressed&&!key.CtrlPressed&&!key.MetaPressed&&!Typing&&!Descendants(this).OfType<Window>().Any(w=>w.Visible))
        {
            if(key.Keycode==Key.Bracketleft){JumpToAdjacentKey(-1);return true;}
            if(key.Keycode==Key.Bracketright){JumpToAdjacentKey(1);return true;}
        }
        if(key.AltPressed||!AnimationNavigationContext())return false;
        if(key.Keycode==Key.Home){StopHistoryPlayback();SetTime(0);return true;}
        if(key.Keycode==Key.End){StopHistoryPlayback();SetTime(Math.Max(0,_duration-1.0/Math.Max(1,_fps)));return true;}
        if(key.CtrlPressed||key.MetaPressed)return false;
        if(key.Keycode is Key.Equal or Key.Plus or Key.KpAdd){ZoomAnimationTime(1/1.4);return true;}
        if(key.Keycode is Key.Minus or Key.KpSubtract){ZoomAnimationTime(1.4);return true;}
        if(key.Keycode==Key.F){if(key.ShiftPressed)FitWholeAnimation();else FrameAnimation();return true;}
        if(key.Keycode==Key.B){if(key.ShiftPressed)ToggleWorkArea();else SetWorkAreaIn(_time);return true;}
        if(key.Keycode==Key.N){if(key.ShiftPressed)ToggleWorkArea();else SetWorkAreaOut(_time);return true;}
        if(key.Keycode==Key.Semicolon)
        {
            if(key.ShiftPressed)
            {
                if(!_animationTimeRange.IsShotRange)
                {_animationBeforeFullShot=(_animationTimeRange.Start,_animationTimeRange.End,_animationTimeRange.Minimum,_animationTimeRange.Maximum);FitAnimationShot();}
                else if(_animationBeforeFullShot is {} previous)
                {
                    if(previous.Minimum<0||previous.Maximum>_duration)_animationTimeRange.FitSource(previous.Minimum,previous.Maximum);
                    _animationTimeRange.SetWindow(previous.From,previous.To);_animationBeforeFullShot=null;
                }
            }
            else if(_animationTimeRange.Span<=1.001/Math.Max(1,_fps))
            {if(_animationBeforeSingleFrame is {} old)_animationTimeRange.SetWindow(old.From,old.To);else FitAnimationShot();_animationBeforeSingleFrame=null;}
            else{_animationBeforeSingleFrame=(_animationTimeRange.Start,_animationTimeRange.End);_animationTimeRange.SetWindow(_time,_time+1.0/Math.Max(1,_fps));}
            return true;
        }
        return false;
    }
    partial class TimelineView
    {
        bool _navigationPanning;
        Vector2 _navigationLast;
        internal double[] SelectedNavigationKeyTimes()=>AtomicTimelineKeys().Where(k=>_selectedKeys.Contains(k.Ref)).Select(k=>k.OriginalTime).ToArray();
        bool BeginTimelineNavigation(InputEvent input)
        {
            if(input is not InputEventMouseButton{Pressed:true} mouse)return false;
            if(mouse.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown)
            {
                if(mouse.Position.X<Left&&!mouse.CtrlPressed&&!mouse.AltPressed)return false;
                if(mouse.ShiftPressed)App._animationTimeRange.Pan(App._animationTimeRange.Span*(mouse.ButtonIndex==MouseButton.WheelUp?-.12:.12));
                else App._animationTimeRange.Zoom(mouse.ButtonIndex==MouseButton.WheelUp?.8:1.25,ViewStart+(mouse.Position.X-Left)/TrackWidth*ViewDuration);
                AcceptEvent();return true;
            }
            if(mouse.ButtonIndex!=MouseButton.Middle&&!(mouse.ButtonIndex==MouseButton.Left&&App.AnimationNavigationSpaceHeld))return false;
            _navigationPanning=true;_navigationLast=mouse.Position;App.MarkAnimationNavigationPan();GrabFocus();AcceptEvent();return true;
        }
        bool UpdateTimelineNavigation(InputEvent input)
        {
            if(!_navigationPanning)return false;
            if(input is InputEventMouseMotion motion)
            {var at=GetGlobalTransformWithCanvas().AffineInverse()*motion.Position;App._animationTimeRange.Pan(-(at.X-_navigationLast.X)/TrackWidth*ViewDuration);_navigationLast=at;GetViewport().SetInputAsHandled();return true;}
            if(input is InputEventMouseButton{Pressed:false,ButtonIndex:MouseButton.Left or MouseButton.Middle}){_navigationPanning=false;GetViewport().SetInputAsHandled();return true;}
            return false;
        }
    }
}
