using Godot;
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    async Task<int> RunTimelineNavigationChecks(Action<bool,string> report,string? folder=null)
    {
        var original=Snapshot();string project=_projectPath,mode=_animationWorkspaceMode,search=_animationSearch!.Text;double time=_time;bool playing=_playing;
        var undo=_undo.ToArray();var redo=_redo.ToArray();var expanded=_animationExpanded.ToArray();var selected=_animationSelectedChannels.ToArray();
        bool animated=_animationAnimatedOnly!.ButtonPressed,selectedOnly=_animationSelectedOnly!.ButtonPressed,pinned=_animationPinnedOnly!.ButtonPressed;
        double rangeStart=_animationTimeRange.Start,rangeEnd=_animationTimeRange.End,rangeMin=_animationTimeRange.Minimum,rangeMax=_animationTimeRange.Maximum;int count=0;
        var singleFrameSaved=_animationBeforeSingleFrame;var fullShotSaved=_animationBeforeFullShot;
        void Check(bool value,string message){Require(value,"Timeline navigation: "+message);count++;report(value,"Timeline navigation: "+message);}
        async Task Settle(){for(int i=0;i<4;i++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);}
        void Wheel(Control control,Vector2 at,bool ctrl=false,bool shift=false,MouseButton button=MouseButton.WheelUp)
            =>control._GuiInput(new InputEventMouseButton{ButtonIndex=button,Pressed=true,Position=at,CtrlPressed=ctrl,ShiftPressed=shift});
        void Drag(Control control,Vector2 from,Vector2 to,MouseButton button=MouseButton.Left)
        {
            control._GuiInput(new InputEventMouseButton{ButtonIndex=button,Pressed=true,Position=from});
            control._Input(new InputEventMouseMotion{Position=control.GetGlobalTransformWithCanvas()*to,Relative=to-from});
            control._Input(new InputEventMouseButton{ButtonIndex=button,Pressed=false,Position=control.GetGlobalTransformWithCanvas()*to});
        }
        try
        {
            StopHistoryPlayback();_duration=300;_scrub.MaxValue=300;_refreshing=true;_durationField.Value=300;_refreshing=false;
            var entry=AddObject("box",new Vector3(0,1,0),"Navigation curve");Select(entry);
            var binding=AnimationBindings(entry.Data.Id).Single(b=>b.Path=="Transform.Position.X");var curve=binding.EnsureCurve();
            PropertyCurveRuntime.Upsert(curve,100,0);var middle=PropertyCurveRuntime.Upsert(curve,150,.005);PropertyCurveRuntime.Upsert(curve,180,0);
            _animationSearch.Text="Navigation curve";_animationAnimatedOnly.ButtonPressed=true;_animationSelectedOnly.ButtonPressed=true;_animationPinnedOnly.ButtonPressed=false;
            _animationSelectedChannels.Clear();_animationSelectedChannels.Add(binding.Identity);ExpandAnimationChannel(binding);SetTime(150);SetAnimationWorkspaceMode("Graph");FitAnimationShot();await Settle();
            var graph=_animationGraph!;graph.GrabFocus();string scene=JsonSerializer.Serialize(Snapshot(),_json);int history=_undo.Count;
            Check(_animationNavigator?.IsVisibleInTree()==true&&Math.Abs(graph.ViewBounds.To-300)<1e-9,"a visible overview fits a five-minute shot into one window");
            _animationTimeRange.SetWindow(100,200);var plot=graph.PlotRect;var pivot=plot.Position+plot.Size*new Vector2(.35f,.4f);var before=graph.ViewBounds;double anchored=before.From+(before.To-before.From)*.35;
            Wheel(graph,pivot);var after=graph.ViewBounds;
            Check(Math.Abs(after.To-after.From-80)<1e-5&&Math.Abs(after.From+(after.To-after.From)*.35-anchored)<1e-4,"unmodified mouse wheel zooms time around the cursor");
            Check(Math.Abs((after.High-after.Low)-(before.High-before.Low))<1e-10,"time zoom leaves the vertical value scale intact");
            before=after;Wheel(graph,pivot,true);after=graph.ViewBounds;
            Check(Math.Abs(after.From-before.From)<1e-9&&Math.Abs(after.To-before.To)<1e-9&&after.High-after.Low<before.High-before.Low,"Ctrl+wheel zooms the value axis independently for fine curve adjustments");
            double valuePivot=before.High-(before.High-before.Low)*.4,newPivot=after.High-(after.High-after.Low)*.4;
            Check(Math.Abs(valuePivot-newPivot)<1e-7,"vertical zoom preserves the parameter value underneath the pointer");
            _animationTimeRange.SetWindow(100,200);double low=graph.ViewBounds.Low;
            Check(HandleTimelineNavigationInput(new InputEventKey{Keycode=Key.Space,Pressed=true})&&AnimationNavigationSpaceHeld,"holding Space activates the temporary hand without starting playback");
            Drag(graph,plot.GetCenter(),plot.GetCenter()+new Vector2(-60,20));
            HandleTimelineNavigationInput(new InputEventKey{Keycode=Key.Space,Pressed=false});
            Check(_animationTimeRange.Start>100&&graph.ViewBounds.Low!=low&&!_playing,"Space+drag pans both graph axes and releasing Space does not play the shot");
            double from=_animationTimeRange.Start,to=_animationTimeRange.End;
            SetAnimationWorkspaceMode("Dope sheet");await Settle();Check(Math.Abs(_animationTimeRange.Start-from)<1e-9&&Math.Abs(_animationTimeRange.End-to)<1e-9,"switching to Dope sheet retains the same time window");
            var keyRect=_animationDope!.KeyRect(binding.Identity,middle.Id);var dopePoint=keyRect.GetCenter();double oldSpan=_animationTimeRange.Span;
            Wheel(_animationDope,dopePoint);Check(_animationTimeRange.Span<oldSpan,"wheel time zoom also works on the dope sheet");
            _animationDope.GrabFocus();from=_animationTimeRange.Start;HandleTimelineNavigationInput(new InputEventKey{Keycode=Key.Space,Pressed=true});
            Drag(_animationDope,dopePoint,dopePoint+new Vector2(-50,0));HandleTimelineNavigationInput(new InputEventKey{Keycode=Key.Space,Pressed=false});
            Check(_animationTimeRange.Start>from&&curve.Keys.Any(k=>k.Id==middle.Id&&k.Time==150),"Space dragging the dope sheet pans time without moving the key beneath the pointer");
            SetAnimationWorkspaceMode("Clips");await Settle();var clipRow=_timeline.KeyRowRect("Transform",entry.Data.Id,"All");from=_animationTimeRange.Start;oldSpan=_animationTimeRange.Span;
            Wheel(_timeline,clipRow.GetCenter());Check(_animationTimeRange.Span<oldSpan,"the Clips view shares wheel zoom with the property views");
            from=_animationTimeRange.Start;Drag(_timeline,clipRow.GetCenter(),clipRow.GetCenter()+new Vector2(-50,0),MouseButton.Middle);
            Check(_animationTimeRange.Start>from,"middle dragging the Clips view pans its time window");
            var nav=_animationNavigator!;_animationTimeRange.SetWindow(100,160);var window=nav.WindowRect;
            Drag(nav,window.GetCenter(),window.GetCenter()+new Vector2(nav.Size.X*.1f,0));
            Check(_animationTimeRange.Start>120&&Math.Abs(_animationTimeRange.Span-60)<1e-5,"dragging the overview window shifts the visible time range without changing magnification");
            window=nav.WindowRect;double end=_animationTimeRange.End;
            Drag(nav,new Vector2(window.Position.X,window.GetCenter().Y),new Vector2(window.Position.X+20,window.GetCenter().Y));
            Check(_animationTimeRange.Span<60&&Math.Abs(_animationTimeRange.End-end)<1e-6,"the overview's left handle zooms while preserving the opposite end");
            _animationTimeRange.SetWindow(145,155);_timeline.GrabFocus();HandleTimelineNavigationInput(new InputEventKey{Keycode=Key.Home,Pressed=true});
            Check(_time==0&&Math.Abs(_animationTimeRange.Start-145)<1e-9,"Home moves to the first frame without discarding the zoomed window");
            HandleTimelineNavigationInput(new InputEventKey{Keycode=Key.End,Pressed=true});Check(Math.Abs(_time-(_duration-1.0/_fps))<1e-8&&Math.Abs(_animationTimeRange.Start-145)<1e-9,"End moves to the last exported frame without changing the time window");
            HandleTimelineNavigationInput(new InputEventKey{Keycode=Key.F,Pressed=true});Check(_animationTimeRange.IsShotRange,"F and Fit shot restore the whole sequence");
            _animationTimeRange.FitKeys(new[]{150.0,180.0});Check(_animationTimeRange.Start<150&&_animationTimeRange.End>180&&_animationTimeRange.Span<50,"Fit keys adds useful padding around the selected timing");
            _animationTimeRange.SetWindow(120,180);SetTime(150);HandleTimelineNavigationInput(new InputEventKey{Keycode=Key.Semicolon,Pressed=true});
            Check(Math.Abs(_animationTimeRange.Span-1.0/_fps)<1e-6,"semicolon reveals a single-frame time detail");
            HandleTimelineNavigationInput(new InputEventKey{Keycode=Key.Semicolon,Pressed=true});Check(Math.Abs(_animationTimeRange.Start-120)<1e-9&&Math.Abs(_animationTimeRange.End-180)<1e-9,"semicolon again restores the preceding time view");
            HandleTimelineNavigationInput(new InputEventKey{Keycode=Key.Semicolon,Pressed=true,ShiftPressed=true});Check(_animationTimeRange.IsShotRange,"Shift+semicolon toggles from the detailed time window to the complete shot");
            HandleTimelineNavigationInput(new InputEventKey{Keycode=Key.Semicolon,Pressed=true,ShiftPressed=true});Check(Math.Abs(_animationTimeRange.Start-120)<1e-9&&Math.Abs(_animationTimeRange.End-180)<1e-9,"Shift+semicolon again restores the previous detailed time window");
            Check(!HandleTimelineNavigationInput(new InputEventKey{Keycode=Key.F,Pressed=true,MetaPressed=true})&&Math.Abs(_animationTimeRange.Start-120)<1e-9,"Command+F passes through navigation to property search without fitting the time view");
            SetAnimationWorkspaceMode("Graph");graph.GrabFocus();SetTime(150);await Settle();
            before=graph.ViewBounds;RefreshAnimationWorkspace();await Settle();after=graph.ViewBounds;
            Check(before==after,"refreshing graph channels preserves the detailed time and value view");
            graph.GrabFocus();HandleTimelineNavigationInput(new InputEventKey{Keycode=Key.Space,Pressed=true});HandleTimelineNavigationInput(new InputEventKey{Keycode=Key.Space,Pressed=false});
            Check(_playing,"tapping Space still starts playback");StopHistoryPlayback();
            Check(_undo.Count==history&&JsonSerializer.Serialize(Snapshot(),_json)==scene,"navigation changes no authored property, project data or Undo history");
            var field=_animationHierarchy!.ValueEditor(binding.Identity)!.GetLineEdit();field.GrabFocus();
            Check(!HandleTimelineNavigationInput(new InputEventKey{Keycode=Key.Space,Pressed=true})&&!HandleTimelineNavigationInput(new InputEventKey{Keycode=Key.Minus,Pressed=true}),"numeric text entry keeps Space and minus instead of invoking navigation");
            field.ReleaseFocus();graph.GrabFocus();_animationTimeRange.SetWindow(140,185);graph.FitValues();await Settle();
            if(folder!=null&&DisplayServer.GetName()!="headless"){Directory.CreateDirectory(folder);await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);using var image=GetViewport().GetTexture().GetImage();image.SavePng(Path.Combine(folder,"timeline-navigation.png"));}
            return count;
        }
        finally
        {
            _animationSpaceHeld=_animationSpacePanned=false;AnimationHandCursor(false);StopHistoryPlayback();Restore(original,"");_projectPath=project;SetTime(time);_playing=playing;
            _animationExpanded.Clear();_animationExpanded.UnionWith(expanded);_animationSelectedChannels.Clear();_animationSelectedChannels.UnionWith(selected);
            _animationSearch!.Text=search;_animationAnimatedOnly!.ButtonPressed=animated;_animationSelectedOnly!.ButtonPressed=selectedOnly;_animationPinnedOnly!.ButtonPressed=pinned;SetAnimationWorkspaceMode(mode);
            _animationTimeRange.SetDocument(_duration,_fps);if(rangeMin<0||rangeMax>_duration)_animationTimeRange.FitSource(rangeMin,rangeMax);else _animationTimeRange.FitShot();_animationTimeRange.SetWindow(rangeStart,rangeEnd);
            _animationBeforeSingleFrame=singleFrameSaved;_animationBeforeFullShot=fullShotSaved;
            _undo.Clear();_redo.Clear();foreach(var state in undo.Reverse())_undo.Push(state);foreach(var state in redo.Reverse())_redo.Push(state);
        }
    }
}
