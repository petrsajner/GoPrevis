using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    async Task RunTimelineWorkflowChecksAndQuit()
    {
        string folder=Path.GetFullPath(ProjectSettings.GlobalizePath("res://output/timeline-workflow-checks/run-"+Guid.NewGuid().ToString("N")[..10]));Directory.CreateDirectory(folder);
        int count=0;bool passed=false;string? failure=null;var observations=new List<object>();
        void Check(bool yes,string message){observations.Add(new{description=message,passed=yes});Require(yes,"Timeline workflow: "+message);count++;}
        try
        {
            await RunTimelineShortcutChecks(Check,folder);
            await RunTimelineNavigationChecks(Check,folder);
            await RunSavedAnimationChecks(Check);
            await RunAnimationLibraryUiChecks(Check);
            passed=true;GD.Print("TIMELINE_WORKFLOW_OK checks="+count+" output="+folder);GetTree().Quit(0);
        }
        catch(Exception error){failure=error.ToString();GD.PushError("TIMELINE_WORKFLOW_FAILED "+error);GetTree().Quit(1);}
        finally{File.WriteAllText(Path.Combine(folder,"report.json"),JsonSerializer.Serialize(new{status=passed?"passed":"failed",checks=count,failure,observations},_json));}
    }
    /// <summary>Shortcuts belong to the panel under the mouse; the real one may be anywhere.</summary>
    void PointAtTimeline(){var at=_layoutTimelinePane.GetGlobalRect().GetCenter();GetViewport().PushInput(new InputEventMouseMotion{Position=at,GlobalPosition=at,Relative=Vector2.One},true);}
    async Task RunTimelineShortcutChecks(Action<bool,string> check,string folder)
    {
        var original=Snapshot();string project=_projectPath,mode=_animationWorkspaceMode;double time=_time;bool auto=_autoKey,playing=_playing;
        var undo=_undo.ToArray();var redo=_redo.ToArray();var reveal=_timelinePropertyReveal;var groups=_timelinePropertyGroups.ToArray();var selectedReveal=_timelineRevealedSelection.ToArray();var additional=_timelineAdditionalVisibleChannels.ToArray();
        var expanded=_animationExpanded.ToArray();var selected=_animationSelectedChannels.ToArray();
        string search=_animationSearch!.Text;bool onlyAnimated=_animationAnimatedOnly!.ButtonPressed,onlySelected=_animationSelectedOnly!.ButtonPressed,pinned=_animationPinnedOnly!.ButtonPressed;
        async Task Settle(){for(int i=0;i<5;i++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);}
        string[] Paths()=>_animationRows.Where(r=>!r.IsGroup).SelectMany(AnimationRowChannels).Select(b=>b.Path).Distinct().ToArray();
        void Press(Key key,bool shift=false,bool alt=false,bool ctrl=false,bool fresh=true)
        {if(fresh)_timelineLastPropertyKey=Key.None;_animationDope!.GrabFocus();PointAtTimeline();_Input(new InputEventKey{Pressed=true,Keycode=key,ShiftPressed=shift,AltPressed=alt,CtrlPressed=ctrl});}
        try
        {
            StopHistoryPlayback();_autoKey=false;ClearTimelinePropertyReveal();ClearObjects();ClearCameras();CreateCamera("Shortcut camera",null,true);
            var box=AddObject("box",Vector3.Zero,"Shortcut object");Select(box);SetTime(1);SetAnimationWorkspaceMode("Dope sheet");
            _animationPinnedOnly.ButtonPressed=false;_animationAnimatedOnly.ButtonPressed=false;_animationSelectedOnly.ButtonPressed=true;_animationSearch.Text="";await Settle();
            var position=AnimationBindings(box.Data.Id).Single(b=>b.Path=="Transform.Position.X").EnsureCurve();PropertyCurveRuntime.Upsert(position,0,0);PropertyCurveRuntime.Upsert(position,2,2);
            var opacity=AnimationBindings(box.Data.Id).Single(b=>b.Path=="Opacity").EnsureCurve();PropertyCurveRuntime.Upsert(opacity,0,0);PropertyCurveRuntime.Upsert(opacity,2,1);
            box.Data.Scale=new float[]{1,1,1.25f};SetTime(1);string before=JsonSerializer.Serialize(Snapshot(),_json);int history=_undo.Count;
            Press(Key.P);await Settle();check(Paths().Length==3&&Paths().All(p=>p.StartsWith("Transform.Position.")),"P reveals Position XYZ only");
            Press(Key.R);check(Paths().Length==3&&Paths().All(p=>p.StartsWith("Transform.Rotation.")),"R reveals Rotation XYZ only");
            Press(Key.S);check(Paths().Length==3&&Paths().All(p=>p.StartsWith("Transform.Scale.")),"S reveals Scale XYZ only");
            Press(Key.T);check(Paths().SequenceEqual(new[]{"Opacity"}),"T reveals actual keyable object opacity, following After Effects");
            Press(Key.P,shift:true);check(Paths().Contains("Opacity")&&Paths().Count(p=>p.StartsWith("Transform.Position."))==3,"Shift+P adds Position while keeping Opacity visible");
            Press(Key.T,shift:true);check(!Paths().Contains("Opacity")&&Paths().Length==3,"Shift+T hides only the already revealed Opacity group");
            Press(Key.P);check(!_animationRows.Any(r=>!r.IsGroup),"repeating a property shortcut collapses its tracks");
            Press(Key.U);check(Paths().Contains("Opacity")&&Paths().Contains("Transform.Position.X")&&Paths().Length==2,"U reveals only keyed properties");
            Press(Key.P,shift:true);check(Paths().Contains("Opacity")&&Paths().Count(p=>p.StartsWith("Transform.Position."))==3,"Shift+P after U adds Position while retaining the other animated tracks");
            Press(Key.P,shift:true);check(Paths().SequenceEqual(new[]{"Opacity"}),"Shift+P again hides Position without discarding the remaining animated tracks");
            Press(Key.T,shift:true);check(!_animationRows.Any(r=>!r.IsGroup),"hiding the final revealed group collapses tracks instead of revealing unrelated properties");
            Press(Key.U);
            Press(Key.U,fresh:false);check(_timelinePropertyReveal==TimelinePropertyReveal.Modified&&Paths().Contains("Transform.Scale.Z"),"UU additionally reveals authored values changed from their defaults");
            _animationSelectedChannels.Clear();string opacityId=AnimationBindings(box.Data.Id).Single(b=>b.Path=="Opacity").Identity;_animationSelectedChannels.Add(opacityId);
            Press(Key.S);Press(Key.S,fresh:false);check(Paths().SequenceEqual(new[]{"Opacity"}),"SS reveals the original property selection rather than the intervening Scale group");
            check(_undo.Count==history&&JsonSerializer.Serialize(Snapshot(),_json)==before,"property reveal shortcuts do not change the document or Undo history");
            var last=_timelinePropertyReveal;_animationSearch.GrabFocus();_Input(new InputEventKey{Pressed=true,Keycode=Key.R});check(_timelinePropertyReveal==last,"typing inside a text field does not trigger property shortcuts");
            Press(Key.F,ctrl:true);check(_animationSearch.HasFocus()&&_timelinePropertyReveal==TimelinePropertyReveal.All,"Ctrl+F focuses property search and clears the shortcut reveal mask");
            Press(Key.U);Press(Key.F,ctrl:true);check(_animationSearch.HasFocus()&&!_animationAnimatedOnly.ButtonPressed,"searching after U also clears its owned animated-only filter so unkeyed properties can be found");
            Press(Key.T);SetTime(1);Press(Key.T,shift:true,alt:true);
            check(opacity.Keys.Any(k=>Math.Abs(k.Time-1)<1e-8)&&_undo.Count==history+1,"Alt+Shift+T captures an Opacity key in one Undo action");
            Press(Key.T,shift:true,alt:true);check(!opacity.Keys.Any(k=>Math.Abs(k.Time-1)<1e-8)&&_undo.Count==history+2,"Alt+Shift+T again removes only the playhead key");
            Press(Key.Quoteleft,ctrl:true);check(!_animationRows.Any(r=>!r.IsGroup),"Ctrl+` collapses the selected object's properties");
            Press(Key.Quoteleft,ctrl:true);check(_animationRows.Any(r=>!r.IsGroup),"Ctrl+` again expands all selected-object properties");
            Press(Key.T);_animationSearch.Text="rotation";_animationSearch.EmitSignal(LineEdit.SignalName.TextChanged,"rotation");await Settle();check(_timelinePropertyReveal==TimelinePropertyReveal.All&&Paths().Any(p=>p.StartsWith("Transform.Rotation.")),"typing a search reveals matching properties beyond the previous shortcut group");
            _animationSearch.Text="";ClearTimelinePropertyReveal();opacity.Keys.Clear();box.Data.Appearance.Opacity=1;ApplyObjectAppearance(box);
            var mesh=Descendants(box.Node).OfType<MeshInstance3D>().First(m=>m.Mesh!=null);var originalMaterial=mesh.GetActiveMaterial(0);
            box.Data.Appearance.Opacity=.25f;ApplyObjectAppearance(box);var material=mesh.GetActiveMaterial(0) as BaseMaterial3D;
            check(material!=null&&Math.Abs(material.AlbedoColor.A-.25)<1e-6&&material.Transparency==BaseMaterial3D.TransparencyEnum.Alpha,"object opacity changes the actual rendered material alpha");
            box.Data.Appearance.Opacity=.6f;ApplyObjectAppearance(box);check(material?.GetInstanceId()==mesh.GetActiveMaterial(0).GetInstanceId()&&Math.Abs(material!.AlbedoColor.A-.6)<1e-6,"opacity scrubbing reuses the existing material rather than rebuilding it each frame");
            box.Data.Appearance.Opacity=1;ApplyObjectAppearance(box);check(originalMaterial.GetInstanceId()==mesh.GetActiveMaterial(0).GetInstanceId(),"returning to full opacity restores the original authored material");
            PropertyCurveRuntime.Upsert(opacity,0,0);PropertyCurveRuntime.Upsert(opacity,2,1);SetTime(1);
            check(Math.Abs(((BaseMaterial3D)mesh.GetActiveMaterial(0)).AlbedoColor.A-.5)<1e-6&&box.Data.Appearance.Opacity==1,"animated opacity evaluates at the playhead while preserving the base value");
            SetTime(0);check(!box.Node.IsVisibleInTree()&&!mesh.IsVisibleInTree()&&box.Data.Visible,"zero opacity hides source geometry from depth and pose passes without changing authored visibility");SetTime(1);
            box.Data.PropertyAnimation.Channels.Remove("Opacity");SetTime(1);check(originalMaterial.GetInstanceId()==mesh.GetActiveMaterial(0).GetInstanceId(),"deleting the opacity animation restores authored materials instead of leaving a stale fade");
            var roundTrip=JsonSerializer.Deserialize<ObjectAppearanceData>(JsonSerializer.Serialize(new ObjectAppearanceData{Opacity=.4f}));check(roundTrip?.Opacity==.4f&&JsonSerializer.Deserialize<ObjectAppearanceData>("{}")?.Opacity==1,"saved opacity round-trips and earlier projects retain an opaque default");
            box.Data.PropertyAnimation.Channels["Opacity"]=opacity;SetTime(1);Press(Key.T);await Settle();
            if(DisplayServer.GetName()!="headless"){await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);using var image=GetViewport().GetTexture().GetImage();image.SavePng(Path.Combine(folder,"opacity-shortcut.png"));}
        }
        finally
        {
            ClearTimelinePropertyReveal();Restore(original,"");_projectPath=project;_autoKey=auto;_playing=playing;SetTime(time);SetAnimationWorkspaceMode(mode);
            _timelinePropertyReveal=reveal;_timelinePropertyGroups.UnionWith(groups);_timelineRevealedSelection.UnionWith(selectedReveal);_timelineAdditionalVisibleChannels.UnionWith(additional);
            _animationExpanded.Clear();_animationExpanded.UnionWith(expanded);_animationSelectedChannels.Clear();_animationSelectedChannels.UnionWith(selected);
            _animationSearch!.Text=search;_animationAnimatedOnly!.ButtonPressed=onlyAnimated;_animationSelectedOnly!.ButtonPressed=onlySelected;_animationPinnedOnly!.ButtonPressed=pinned;
            _undo.Clear();_redo.Clear();foreach(var state in undo.Reverse())_undo.Push(state);foreach(var state in redo.Reverse())_redo.Push(state);RefreshAnimationWorkspace();
        }
    }
}
