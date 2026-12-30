using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace GoPrevis;

public partial class GoPrevisApp
{
    CameraEntry? _selectedCamera;
    bool _autoKey;
    int ActiveCameraKeyCount(){var camera=_cameras.FirstOrDefault(c=>c.Rig==_shot);return camera==null?0:camera.Animation.Position.Concat(camera.Animation.Rotation).Concat(camera.Animation.Scale).Select(k=>k.Time).Concat(camera.LensKeys.Select(k=>k.Time)).Concat(camera.PropertyAnimation.Channels.Values.SelectMany(c=>c.Keys).Select(k=>k.Time)).Distinct().Count();}
    readonly Dictionary<string,Button> _parameterKeyButtons=new();
    readonly Dictionary<string,Button> _axisKeyButtons=new();
    readonly Dictionary<string,Label> _parameterLabels=new();

    void ResetSelectedTransformGroup(string group)
    {
        if(_selected==null&&_selectedCamera==null)return;
        PushUndo();
        var value=group=="Scale"?Vector3.One:Vector3.Zero;
        if(_selectedCamera is {} live&&TryEditLiveAnimatedCamera(live,group,value))return;
        if(HasMultiObjectSelection)
        {
            var targets=MultiTransformTargets();
            if(targets.Count==0){Status("Selected objects are locked.");return;}
            foreach(var entry in targets)
            {
                if(entry.Data.Parent!=null&&!string.IsNullOrEmpty(entry.Data.Parent.TargetId))
                {
                    if(group=="Position")entry.Data.Parent.OffsetPosition=Array3(Vector3.Zero);
                    else if(group=="Rotation")entry.Data.Parent.OffsetRotation=Array3(Vector3.Zero);
                    else entry.Data.Scale=Array3(Vector3.One);
                }
                else
                {
                    WriteEntryManualValueNoRefresh(entry,group,value);
                }
            }
            SetTime(_time);
            UpdateTransformFields();
            Status($"{group} reset to default for {targets.Count} objects.");
            return;
        }
        if(_selectedCamera==null)value=MoveFollowed(_selected!,group,value+FromPlaceInParent(_selected!,group));
        if(!TryWritePropertyTransform(group,value))ApplySelectedManualTransform(group,value);
        UpdateTransformFields();
        Status(group+" reset to default.");
    }

    void WriteEntryManualValueNoRefresh(Entry entry,string group,Vector3 manual,int? onlyAxis=null)
    {
        if(!manual.IsFinite())return;
        if(group=="Scale")
            manual=new Vector3(Math.Clamp(manual.X,.05f,1000f),Math.Clamp(manual.Y,.05f,1000f),Math.Clamp(manual.Z,.05f,1000f));
        manual=MoveFollowed(entry,group,manual);
        if(WriteStateTransform(entry,group,manual,onlyAxis))return;
        bool hasProp=entry.Data.PropertyAnimation.Channels.Keys.Any(k=>k.StartsWith("Transform."+group+".",StringComparison.Ordinal));
        var list=TransformLayerRuntime.Channel(entry.Data.TransformAnimation,group);
        if(_autoKey||hasProp)
        {
            var channels=AnimationBindings(entry.Data.Id).Where(b=>b.Path.StartsWith("Transform."+group+".",StringComparison.Ordinal)).ToList();
            if(channels.Count==3)
            {
                for(int a=0;a<3;a++)
                {
                    if(onlyAxis.HasValue&&onlyAxis.Value!=a||Followed(entry,group,a))continue;
                    var binding=channels.First(b=>b.Label=="XYZ"[a].ToString());
                    SetAnimationBindingValue(binding,manual[a]);
                }
                return;
            }
        }
        var baseline=group=="Position"?(entry.Data.Path.Enabled?Vector(entry.Data.PathOffset):Vector(entry.Data.Position)):group=="Rotation"?Vector(entry.Data.Rotation):Vector(entry.Data.Scale,Vector3.One);
        if(_autoKey||list.Count>0)
        {
            var correction=group=="Scale"?new Vector3(manual.X/Math.Max(1e-5f,baseline.X),manual.Y/Math.Max(1e-5f,baseline.Y),manual.Z/Math.Max(1e-5f,baseline.Z)):manual-baseline;
            TransformLayerRuntime.Upsert(list,_time,correction);
        }
        else if(group=="Position")
        {
            if(entry.Data.Path.Enabled)entry.Data.PathOffset=Array3(manual);
            else entry.Data.Position=Array3(manual);
        }
        else if(group=="Rotation")entry.Data.Rotation=Array3(manual);
        else entry.Data.Scale=Array3(manual);
    }

    static void StyleKeyDiamondButton(Button button,bool keyedNow,bool animatedElsewhere)
    {
        string sign=keyedNow?"◆":animatedElsewhere?"◈":"◇";
        if(button.Text==sign&&button.HasThemeColorOverride("font_color"))return;
        button.Text=sign;
        button.AddThemeColorOverride("font_color",keyedNow?new Color("ffdc62"):animatedElsewhere?new Color("d4a45e"):new Color("7d7b8a"));
    }

    void SelectCamera(CameraEntry camera)
    {
        if(_selected!=null)_lastTrackingTargetId=_selected.Data.Id;
        if(_drawingPath)CancelDrawingPath();CancelPlacement();_selected=null;_multiSelectedIds.Clear();SyncPoseEditorSelection();_selectedCamera=camera;_selectionState.SelectCamera(camera.Id);SetActiveCamera(camera.Id);_refreshing=true;_name.Text=camera.Name;
        _cameraQuickControls.Visible=true;ShowInspectorSection("Object");UpdateTransformFields();SyncOutlinerSelection();_refreshing=false;UpdateSelection();RefreshAllObjectLabels();UpdateObjectAppearanceInspector();UpdatePlacementInspector();UpdateParentingInspector();UpdateFollowInspector();RefreshAnimatedProperties();
    }
    void EnsureCameraAnimation(CameraEntry camera)
    {
        if(camera.AnimationInitialized)return;camera.AnimationInitialized=true;
        if(camera.Animation.Position.Count+camera.Animation.Rotation.Count+camera.Animation.Scale.Count+camera.LensKeys.Count>0)return;
        foreach(var key in camera.Rig.Keys)
        {
            TransformLayerRuntime.Upsert(camera.Animation.Position,key.TimeSeconds,key.Position);
            TransformLayerRuntime.Upsert(camera.Animation.Rotation,key.TimeSeconds,new Basis(key.Rotation).GetEuler()*180f/Mathf.Pi);
            camera.LensKeys.Add(new LensKeyData{Time=key.TimeSeconds,Value=key.FocalLengthMm});
        }
    }
    void EvaluateCamera(CameraEntry camera,double time)
    {
        EnsureCameraAnimation(camera);camera.Rig.GlobalPosition=CameraBasePosition(camera,time);
        // Scale goes first: a rotation assigned after a position takes its scale from the previous basis, and the camera would then creep by a few bits on every evaluation.
        camera.Rig.Scale=AnimatedCameraVector(camera,"Scale",time,TransformLayerRuntime.EvaluateVector(camera.Animation.Scale,time,camera.BaseScale));
        camera.Rig.Quaternion=CameraBaseRotation(camera,time);
        camera.Rig.SensorWidthMm=camera.Optics.SensorWidth;camera.Rig.Shift=new(camera.Optics.ShiftX,camera.Optics.ShiftY);camera.Rig.FocalLengthMm=EvaluateLens(camera,time);
        ApplyCameraTracking(camera,time);
        ApplyCameraPropertyCorrections(camera,time);
        camera.Rig.DepthOfField=camera.Optics.DepthOfField;camera.Rig.Aperture=camera.Optics.Aperture;camera.Rig.FocusDistance=CameraFocusDistance(camera);
    }
    float EvaluateLens(CameraEntry camera,double time)
        =>(float)PropertyCurveRuntime.Evaluate(camera.PropertyAnimation.Channels.GetValueOrDefault("Lens"),time,camera.PropertyAnimation.Channels.ContainsKey("Lens")?camera.BaseLens:EvaluateLensLegacy(camera,time));
    float EvaluateLensLegacy(CameraEntry camera,double time)
    {
        var keys=camera.LensKeys.OrderBy(k=>k.Time).ToList();if(keys.Count==0)return camera.BaseLens;if(time<=keys[0].Time)return keys[0].Value;
        for(int i=1;i<keys.Count;i++)if(!PropertyCurveRuntime.Reached(keys[i].Time,time)){var a=keys[i-1];var b=keys[i];return Mathf.Lerp(a.Value,b.Value,KeyInterpolation.Weight(a.Interpolation,(time-a.Time)/Math.Max(.00001,b.Time-a.Time)));}return keys[^1].Value;
    }
    void SyncCameraFromRig(CameraEntry camera)
    {
        AnimationChannelPolicy.ClearCameraSync(camera.PropertyAnimation);
        camera.PositionCorrection=Vector3.Zero;camera.RotationCorrection=Vector3.Zero;camera.BasePosition=camera.Rig.GlobalPosition;camera.BaseRotation=camera.Rig.GlobalRotationDegrees;camera.BaseScale=camera.Rig.Scale;camera.BaseLens=camera.Rig.FocalLengthMm;
        camera.Animation=new();camera.LensKeys.Clear();camera.AnimationInitialized=false;EnsureCameraAnimation(camera);
    }
    void ClearCameraAnimation()
    {
        PushUndo();var camera=_cameras.First(c=>c.Rig==_shot);camera.PropertyAnimation=new();camera.PositionCorrection=Vector3.Zero;camera.RotationCorrection=Vector3.Zero;camera.BasePosition=camera.Rig.GlobalPosition;camera.BaseRotation=camera.Rig.GlobalRotationDegrees;camera.BaseScale=camera.Rig.Scale;camera.BaseLens=camera.Rig.FocalLengthMm;camera.Animation=new();camera.Movement=new();camera.LensKeys.Clear();camera.Rig.ClearKeys();camera.AnimationInitialized=true;SetTime(_time);Status("Camera animation cleared.");
    }
    Vector3 ManualValue(Entry entry,string group)
        =>group=="Position"?FollowedManual(entry,AnimatedObjectManual(entry,group,_time)):AnimatedObjectManual(entry,group,_time);
    void UpdateTransformFields()
    {
        bool old=_refreshing;_refreshing=true;
        bool multi=HasMultiObjectSelection;
        var multiTargets=multi?SelectedEntries():null;
        foreach(var pair in _fields)
        {
            string group=pair.Key[..^1];int axis=pair.Key[^1]-'0';Vector3 value=group=="Scale"?Vector3.One:Vector3.Zero;
            if(_selectedCamera!=null)value=group=="Position"?_selectedCamera.Rig.GlobalPosition:group=="Rotation"?_selectedCamera.Rig.GlobalRotationDegrees:_selectedCamera.Rig.Scale;
            else if(_selected!=null)value=FieldValue(_selected,group);
            pair.Value.Value=value[axis];pair.Value.Editable=_selectedCamera!=null||_selected!=null;
            if(multi&&multiTargets!=null&&multiTargets.Count>1)
            {
                bool mixed=multiTargets.Any(e=>Math.Abs(FieldValue(e,group)[axis]-value[axis])>1e-3f);
                pair.Value.TooltipText=mixed
                    ? $"Mixed {group} {"XYZ"[axis]} across {multiTargets.Count} selected objects (showing {_selected!.Data.Name}). Editing applies cleanly to all selected objects."
                    : $"Shared {group} {"XYZ"[axis]} across {multiTargets.Count} selected objects.";
            }
            else pair.Value.TooltipText=!multi&&_selectedCamera==null&&group=="Position"&&_selected!=null&&FollowOn(_selected.Data,axis) is {} follow?$"Follows {PointName(new ProjectData{Objects=_entries.Select(e=>e.Data).ToList()},follow)}. Moving it changes the offset; the rest is under Follow a point.":"";
        }
        foreach(var pair in _parameterKeyButtons)
        {
            var animation=_selectedCamera?.Animation??_selected?.Data.TransformAnimation;
            var properties=_selectedCamera?.PropertyAnimation??_selected?.Data.PropertyAnimation;
            var legacyChannel=animation!=null?TransformLayerRuntime.Channel(animation,pair.Key):null;
            bool keyed=legacyChannel!=null&&legacyChannel.Any(k=>Math.Abs(k.Time-_time)<.5/_fps)
                ||AnimationChannelPolicy.HasKeyNear(properties,pair.Key,_time,_fps);
            bool animated=(legacyChannel!=null&&legacyChannel.Count>0)
                ||(properties?.Channels.Any(c=>AnimationChannelPolicy.IsTransformPath(c.Key,pair.Key)&&PropertyCurveRuntime.HasKeys(c.Value))==true);
            bool controlled=_selectedCamera is {} constrained&&(pair.Key=="Position"&&CameraPositionControlled(constrained)||pair.Key=="Rotation"&&CameraRotationControlled(constrained));
            StyleKeyDiamondButton(pair.Value,keyed,animated&&!keyed);
            pair.Value.Disabled=animation==null;pair.Value.TooltipText=controlled?"This channel is controlled by camera movement / Follow / Look at. Adjust its offsets, or disable the constraint to edit the retained keys.":"Key all XYZ axes of "+pair.Key;
        }
        foreach(var pair in _axisKeyButtons)
        {
            string group=pair.Key[..^1];int axis=pair.Key[^1]-'0';char axisChar="XYZ"[axis];
            var animation=_selectedCamera?.Animation??_selected?.Data.TransformAnimation;
            var properties=_selectedCamera?.PropertyAnimation??_selected?.Data.PropertyAnimation;
            var legacyChannel=animation!=null?TransformLayerRuntime.Channel(animation,group):null;
            string propPath=$"Transform.{group}.{axisChar}",corrPath=$"Correction.{group}.{axisChar}";
            ScalarAnimationCurve? curve=null;
            if(properties?.Channels!=null&&(properties.Channels.TryGetValue(propPath,out curve)||properties.Channels.TryGetValue(corrPath,out curve))) { }
            bool keyed=(curve!=null&&curve.Keys.Any(k=>Math.Abs(k.Time-_time)<.5/_fps))||(legacyChannel!=null&&legacyChannel.Any(k=>Math.Abs(k.Time-_time)<.5/_fps));
            bool animated=(curve!=null&&curve.Keys.Count>0)||(legacyChannel!=null&&legacyChannel.Count>0);
            StyleKeyDiamondButton(pair.Value,keyed,animated&&!keyed);
            pair.Value.Disabled=animation==null;
        }
        foreach(var pair in _parameterLabels){bool offset=_selectedCamera==null&&_selected?.Data.Path.Enabled==true;string multiTag=multi&&multiTargets!=null?$" · {multiTargets.Count}":"";pair.Value.Text=pair.Key+(_selectedCamera is {} tracking&&(pair.Key=="Position"&&CameraPositionControlled(tracking)||pair.Key=="Rotation"&&CameraRotationControlled(tracking))?" · live":"")+(offset&&pair.Key!="Scale"?" offset":"")+(pair.Key=="Position"?" (m)":pair.Key=="Rotation"?" (°)":"")+multiTag;}
        _refreshing=old;ColorFollowedFields();RefreshFollowOffsets();RefreshKeyInterpolationInspector();
    }
    void StorePilotedCameraPose()
    {
        var camera=_cameras.First(c=>c.Rig==_shot);StoreCameraView(camera,_shot.GlobalPosition,_shot.GlobalRotationDegrees,false);UpdateTransformFields();_timeline.QueueRedraw();
    }
    void EditSelectedTransform(string group,int axis,float value)
    {
        if(_refreshing||_selected==null&&_selectedCamera==null)return;
        if(HasMultiObjectSelection)
        {
            var targets=MultiTransformTargets();
            if(targets.Count==0){Status("Selected objects are locked.");return;}
            float oldPrimary=FieldValue(_selected!,group)[axis];
            float delta=value-oldPrimary;
            if(group=="Scale"&&value<=0)return;
            PushUndo();
            foreach(var entry in targets)
            {
                var cur=ManualValue(entry,group);
                cur[axis]=group=="Scale"?value:cur[axis]+delta;
                if(AttachedNow(entry)&&group is "Position" or "Rotation")
                {
                    var desiredWorld=group=="Position"?entry.Node.GlobalPosition:entry.Node.GlobalRotationDegrees;
                    desiredWorld[axis]+=delta;
                    WriteEntryLocalTransformNoRefresh(entry,group,desiredWorld);
                }
                else
                {
                    WriteEntryManualValueNoRefresh(entry,group,cur,axis);
                }
            }
            SetTime(_time);
            return;
        }
        var vector=_selectedCamera is {} camera?group=="Position"?camera.Rig.GlobalPosition:group=="Rotation"?camera.Rig.GlobalRotationDegrees:camera.Rig.Scale:FieldValue(_selected!,group);
        vector[axis]=value;PushUndo();if(_selectedCamera==null)vector=MoveFollowed(_selected!,group,vector+FromPlaceInParent(_selected!,group));if(_selectedCamera is {} live&&TryEditLiveAnimatedCamera(live,group,vector))return;if(TryWritePropertyTransform(group,vector,axis))return;ApplySelectedManualTransform(group,vector);
    }

    void ToggleSelectedTransformKey(string group)
    {
        if(_selected==null&&_selectedCamera==null){Status("Select an object or camera to toggle a key.");return;}
        double tol=.5/Math.Max(1,_fps);
        bool keyed=false;
        if(_selectedCamera is {} camera)
        {
            var legacy=TransformLayerRuntime.Channel(camera.Animation,group);
            keyed=(legacy!=null&&legacy.Any(k=>Math.Abs(k.Time-_time)<=tol))
                ||AnimationChannelPolicy.HasKeyNear(camera.PropertyAnimation,group,_time,_fps);
            if(keyed)
            {
                PushUndo();
                if(legacy!=null)TransformLayerRuntime.RemoveAtTime(legacy,_time);
                foreach(var b in AnimationBindings(camera.Id).Where(b=>AnimationChannelPolicy.IsTransformPath(b.Path,group)))
                    PropertyCurveRuntime.RemoveAtTime(b.EnsureCurve(),_time,tol);
                SetTime(_time);RefreshAnimatedProperties();_timeline.QueueRedraw();
                Status($"{group} key removed at {_time:0.###} s.");
                return;
            }
        }
        else if(_selected!=null)
        {
            var targets=SelectedEntries();
            keyed=targets.All(entry=>
                TransformLayerRuntime.Channel(entry.Data.TransformAnimation,group).Any(k=>Math.Abs(k.Time-_time)<=tol)
                ||AnimationChannelPolicy.HasKeyNear(entry.Data.PropertyAnimation,group,_time,_fps));
            if(keyed)
            {
                PushUndo();
                foreach(var entry in targets)
                {
                    TransformLayerRuntime.RemoveAtTime(TransformLayerRuntime.Channel(entry.Data.TransformAnimation,group),_time);
                    foreach(var b in AnimationBindings(entry.Data.Id).Where(b=>AnimationChannelPolicy.IsTransformPath(b.Path,group)))
                        PropertyCurveRuntime.RemoveAtTime(b.EnsureCurve(),_time,tol);
                }
                SetTime(_time);RefreshAnimatedProperties();_timeline.QueueRedraw();
                Status((targets.Count>1?$"{group} keys removed for {targets.Count} objects":$"{group} key removed")+$" at {_time:0.###} s.");
                return;
            }
        }
        CaptureSelectedTransformKey(group);
    }

    void CaptureSelectedTransformKey(string group)
    {
        if(_selected==null&&_selectedCamera==null){Status("Select an object or camera to add a key.");return;}
        if(_selectedCamera is {} constrained&&LiveAnimationPath(constrained,group) is string livePath){PushUndo();foreach(var b in AnimationBindings().Where(b=>b.TargetId==constrained.Id&&b.Path.StartsWith(livePath+".")))PropertyCurveRuntime.Upsert(b.EnsureCurve(),_time,b.Read());SetTime(_time);return;}PushUndo();
        var targets=_selectedCamera!=null?new List<Entry>():SelectedEntries();
        foreach(string channel in group=="All"?new[]{"Position","Rotation","Scale"}:group=="Lens"?Array.Empty<string>():new[]{group})
        {
            if(_selectedCamera is {} camera){if(channel=="Position"&&CameraPositionControlled(camera)||channel=="Rotation"&&CameraRotationControlled(camera))continue;EnsureCameraAnimation(camera);var value=channel=="Position"?camera.Rig.GlobalPosition:channel=="Rotation"?camera.Rig.GlobalRotationDegrees:camera.Rig.Scale;TransformLayerRuntime.Upsert(TransformLayerRuntime.Channel(camera.Animation,channel),_time,value);}
            else foreach(var entry in targets){var list=TransformLayerRuntime.Channel(entry.Data.TransformAnimation,channel);var correction=TransformLayerRuntime.EvaluateVector(list,_time,channel=="Scale"?Vector3.One:Vector3.Zero,channel=="Rotation");TransformLayerRuntime.Upsert(list,_time,correction);}
        }
        if(_selectedCamera is {} cam&&(group=="All"||group=="Lens"))UpsertLens(cam,_time,cam.Rig.FocalLengthMm);
        CapturePropertyTransform(group,false);
        _timeline.QueueRedraw();foreach(var entry in targets)_timeline.ExpandObject(entry.Data.Id);UpdateTransformFields();SelectKeyInterpolation("Transform",_selected,_selectedCamera,group,_time);Status((targets.Count>1?$"{group} keys added for {targets.Count} objects":$"{group} key added")+" at "+_time.ToString("0.###")+" s.");
    }
    void UpsertLens(CameraEntry camera,double time,float value){var existing=camera.LensKeys.FirstOrDefault(k=>Math.Abs(k.Time-time)<.00001);if(existing==null)camera.LensKeys.Add(new LensKeyData{Time=time,Value=value});else existing.Value=value;}
    void ChangeCameraLens(double value)
    {
        if(_refreshing||_shot==null)return;var camera=_cameras.FirstOrDefault(c=>c.Rig==_shot);if(camera==null)return;PushUndo();EnsureCameraAnimation(camera);if(camera.PropertyAnimation.Channels.ContainsKey("Lens")){var binding=AnimationBindings().First(b=>b.TargetId==camera.Id&&b.Path=="Lens");SetAnimationBindingValue(binding,value);SetTime(_time);return;}if(_autoKey||camera.LensKeys.Count>0)UpsertLens(camera,_time,(float)value);else camera.BaseLens=(float)value;SetTime(_time);
    }
    void SelectTransformTimeline(Entry? entry,CameraEntry? camera,string channel,double time)
    {if(camera!=null)SelectCamera(camera);else Select(entry);SetTime(time);ShowInspectorSection("Object");SelectKeyInterpolation("Transform",entry,camera,channel,time);}
    void RetimeTransform(Entry? entry,CameraEntry? camera,string channel,double from,double to)
    {
        var animation=camera?.Animation??entry?.Data.TransformAnimation;if(animation==null)return;
        foreach(string name in channel=="All"?new[]{"Position","Rotation","Scale"}:channel=="Lens"?Array.Empty<string>():new[]{channel})
        {var list=TransformLayerRuntime.Channel(animation,name);var key=list.FirstOrDefault(k=>Math.Abs(k.Time-from)<.00001);if(key!=null){list.RemoveAll(k=>k!=key&&Math.Abs(k.Time-to)<.00001);key.Time=to;}}
        if(camera!=null&&(channel=="Lens"||channel=="All")){var key=camera.LensKeys.FirstOrDefault(k=>Math.Abs(k.Time-from)<.00001);if(key!=null){camera.LensKeys.RemoveAll(k=>k!=key&&Math.Abs(k.Time-to)<.00001);key.Time=to;}}
        SetTime(to);
    }
    void RemoveTransformKey(Entry? entry,CameraEntry? camera,string channel,double time)
    {
        var animation=camera?.Animation??entry?.Data.TransformAnimation;if(animation==null)return;PushUndo();foreach(string name in channel=="All"?new[]{"Position","Rotation","Scale"}:channel=="Lens"?Array.Empty<string>():new[]{channel})TransformLayerRuntime.RemoveAtTime(TransformLayerRuntime.Channel(animation,name),time);
        if(camera!=null&&(channel=="Lens"||channel=="All"))camera.LensKeys.RemoveAll(k=>Math.Abs(k.Time-time)<.00001);SetTime(_time);
    }
}
