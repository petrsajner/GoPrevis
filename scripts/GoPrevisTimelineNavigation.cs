using Godot;
using System;
using System.Globalization;
using System.Linq;

namespace GoPrevis;

public partial class GoPrevisApp
{
    readonly TimelineNavigationRange _animationTimeRange=new();
    TimelineNavigator? _animationNavigator;
    HBoxContainer? _animationNavigationControls;
    Label? _animationViewRangeLabel;
    Button? _animationFitValues;
    bool _animationSpaceHeld,_animationSpacePanned;
    (double From,double To)? _animationBeforeSingleFrame;
    (double From,double To,double Minimum,double Maximum)? _animationBeforeFullShot;
    internal bool AnimationNavigationSpaceHeld=>_animationSpaceHeld;
    internal void MarkAnimationNavigationPan()=>_animationSpacePanned=true;
    void AnimationHandCursor(bool held)
    {foreach(var control in new Control?[]{_animationGraph,_animationDope,_timeline})if(control!=null)control.MouseDefaultCursorShape=held?Control.CursorShape.Drag:Control.CursorShape.Arrow;}
    internal TimelineNavigationRange AnimationTimeRange=>_animationTimeRange;
    void BuildTimelineNavigationControls(VBoxContainer workspace)
    {
        _animationTimeRange.SetDocument(_duration,_fps);
        _animationViewRangeLabel=Text("",10,true);_animationViewRangeLabel.CustomMinimumSize=new Vector2(126,0);
        _animationNavigator=new TimelineNavigator{Range=_animationTimeRange,Playhead=()=>_time,WorkArea=()=>(_workArea.Enabled,_workArea.Start,_workArea.End),WorkAreaBeginEdit=()=>{StopHistoryPlayback();PushUndo();},WorkAreaChanged=UpdateWorkAreaFromNavigator,SizeFlagsHorizontal=SizeFlags.ExpandFill};
        _workAreaToggle=Button("In/Out",ToggleWorkArea,true);_workAreaToggle.AddThemeFontSizeOverride("font_size",11);ApplyWorkArea(_workArea,false);
        var outButton=Button("−",()=>ZoomAnimationTime(1.4));outButton.TooltipText="Zoom time out (-). Wheel over tracks also zooms time.";
        var inButton=Button("+",()=>ZoomAnimationTime(1/1.4));inButton.TooltipText="Zoom time in (=). The playhead stays anchored when it is visible.";
        var full=Button("Fit shot",FitAnimationShot);full.TooltipText="Show the entire shot in every animation view (F). Home moves to the first frame.";
        var selected=Button("Fit keys",FitAnimationSelectedKeys);selected.TooltipText="Frame selected keys in time (Shift+F). With no selected keys, frame keys of the selected properties.";
        _animationFitValues=Button("Fit values",()=>_animationGraph?.FitValues());_animationFitValues.TooltipText="Fit the graph's vertical scale to values inside the visible time window.";
        var row=Row(_animationViewRangeLabel,_animationNavigator,_workAreaToggle,outButton,inButton,full,selected,_animationFitValues);row.AddThemeConstantOverride("separation",4);row.SizeFlagsHorizontal=SizeFlags.ExpandFill;_animationNavigationControls=row;
        // The transport already reserves a horizontal full-shot scrub strip.
        // Reuse it for the overview instead of taking another row from the graph.
        // Keep the old slider's bindings as the programmatic transport model;
        // users scrub through the track/graph ruler and see its playhead here.
        if(_scrub.GetParent() is HBoxContainer transport)
        {_scrub.Visible=false;transport.AddChild(row);transport.MoveChild(row,_scrub.GetIndex());}
        else workspace.AddChild(CompactPanel(row,5,1));
        _animationTimeRange.Changed+=()=>
        {
            if(_animationViewRangeLabel!=null)_animationViewRangeLabel.Text=AnimationTimeLabel(_animationTimeRange.Start)+" – "+AnimationTimeLabel(_animationTimeRange.End);
            _animationDope?.QueueRedraw();_animationHierarchy?.QueueRedraw();_animationGraph?.RefreshView();_timeline?.QueueRedraw();
            if(_motionSourceViewButton!=null)_motionSourceViewButton.Text=_animationTimeRange.Minimum<0||_animationTimeRange.Maximum>_duration+1e-6?"Shot range":"Fit source";
        };
        _animationTimeRange.FitShot();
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
    internal void FitAnimationSelectedKeys()
    {
        double[] times=_animationWorkspaceMode=="Graph"?_animationGraph?.SelectedKeyTimes()??Array.Empty<double>():_animationWorkspaceMode=="Dope sheet"?_animationDope?.SelectedKeyTimes()??Array.Empty<double>():_timeline.SelectedNavigationKeyTimes();
        if(times.Length==0)times=ActiveAnimationChannels.SelectMany(b=>PropertyCurveRuntime.OrderedKeys(b.Curve())).Select(k=>k.Time).ToArray();
        if(!_animationTimeRange.FitKeys(times)){Status("Select animation keys or properties to frame their timing.");return;}
        if(_animationWorkspaceMode=="Graph")_animationGraph?.FitValues();
    }
    bool AnimationNavigationContext()
    {
        if(_animationWorkspace==null||!_animationWorkspace.IsVisibleInTree()||_exportBusy||_aiBusy)return false;
        var focus=GetViewport().GuiGetFocusOwner();if(focus is LineEdit or TextEdit)return false;
        // A visible modal dialog owns keyboard shortcuts until it closes.
        if(Descendants(this).OfType<Window>().Any(w=>w.Visible))return false;
        if(GetViewport().GuiGetHoveredControl() is {} hovered&&(_animationWorkspace==hovered||_animationWorkspace.IsAncestorOf(hovered)))return true;
        return focus!=null&&(_animationWorkspace==focus||_animationWorkspace.IsAncestorOf(focus));
    }
    internal bool HandleTimelineNavigationInput(InputEvent input)
    {
        if(input is not InputEventKey{Echo:false} key)return false;
        if(key.Keycode==Key.Space)
        {
            if(key.Pressed)
            {
                if(!AnimationNavigationContext()||key.CtrlPressed||key.MetaPressed||key.AltPressed)return false;
                _animationSpaceHeld=true;_animationSpacePanned=false;AnimationHandCursor(true);return true;
            }
            if(!_animationSpaceHeld)return false;
            _animationSpaceHeld=false;AnimationHandCursor(false);
            if(!_animationSpacePanned&&AnimationNavigationContext())SetPlaying(!_playing);
            _animationSpacePanned=false;return true;
        }
        if(!key.Pressed||key.AltPressed||!AnimationNavigationContext())return false;
        if(key.Keycode==Key.Home){StopHistoryPlayback();SetTime(0);return true;}
        if(key.Keycode==Key.End){StopHistoryPlayback();SetTime(Math.Max(0,_duration-1.0/Math.Max(1,_fps)));return true;}
        if(key.CtrlPressed||key.MetaPressed)return false;
        if(key.Keycode is Key.Equal or Key.Plus or Key.KpAdd){ZoomAnimationTime(1/1.4);return true;}
        if(key.Keycode is Key.Minus or Key.KpSubtract){ZoomAnimationTime(1.4);return true;}
        if(key.Keycode==Key.F&&key.ShiftPressed){FitAnimationSelectedKeys();return true;}
        if(key.Keycode==Key.F){FitAnimationShot();if(_animationWorkspaceMode=="Graph")_animationGraph?.FitValues();return true;}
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
