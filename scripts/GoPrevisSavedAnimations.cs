using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace GoPrevis;

public partial class GoPrevisApp
{
    string? _savedAnimationDirectoryOverride;
    string SavedAnimationDirectory=>_savedAnimationDirectoryOverride??ProjectSettings.GlobalizePath(DiagnosticRun?"res://output/test-library/animations":"user://library/animations");
    IReadOnlyList<SavedAnimationPreset> SavedAnimations=>SavedAnimationLibrary.Load(SavedAnimationDirectory);
    string _savedAnimationEditingId="",_savedAnimationEditingTarget="";
    string SavedAnimationEditingId=>(_selectedCamera?.Id??_selected?.Data.Id)==_savedAnimationEditingTarget?_savedAnimationEditingId:"";

    SavedAnimationPreset SaveSelectedAnimation(string name,string? updateId=null)
    {
        if(_exportBusy||_aiBusy)throw new InvalidOperationException("Wait for the active export or AI operation before saving animation.");
        var preset=CaptureSelectedAnimation(name);
        if(updateId!=null)
        {
            var existing=SavedAnimationLibrary.Find(updateId,SavedAnimationDirectory)??throw new FileNotFoundException("The animation being updated no longer exists. Use Save as new.");
            if(existing.TargetKind!=preset.TargetKind)throw new InvalidOperationException("Select the original animation target before updating this action.");preset.Id=existing.Id;
        }
        SavedAnimationLibrary.Save(preset,SavedAnimationDirectory);preset=SavedAnimationLibrary.Find(preset.Id,SavedAnimationDirectory)!;
        _savedAnimationEditingId=preset.Id;_savedAnimationEditingTarget=_selectedCamera?.Id??_selected!.Data.Id;
        Status((updateId==null?"Saved editable animation: ":"Updated editable animation: ")+preset.Name);return preset;
    }
    SavedAnimationPreset CaptureSelectedAnimation(string name)
    {
        name=SavedAnimationLibrary.ValidName(name);CommitPendingPropertyEdits();
        var preset=new SavedAnimationPreset{Name=name,SourceFps=_fps};
        var times=new List<double>();
        if(_selectedCamera is {} camera)
        {
            preset.TargetKind="Camera";preset.Camera=SnapshotCamera(camera);var c=preset.Camera;
            AddSavedPropertyTimes(times,c.PropertyAnimation);AddSavedTransformTimes(times,c.TransformAnimation);times.AddRange(c.LensKeys.Select(k=>k.Time));times.AddRange(c.Keys.Select(k=>k.Time));
            bool controller=SavedCameraMovePresent(c);if(controller){AddSavedControllerTimes(times,c.PropertyAnimation,"Movement",c.Movement.Start,c.Movement.Duration);AddSavedPathTimes(times,c.Movement.Path,c.PropertyAnimation,"Movement.Path");if(c.Movement.AimPathEnabled)AddSavedPathTimes(times,c.Movement.AimPath,c.PropertyAnimation,"Movement.AimPath");}
            if(c.Tracking.FollowEnabled||c.Tracking.LookAtEnabled){times.Add(0);times.Add(_duration);}
            if(times.Count==0)throw new InvalidOperationException("The selected camera has no animation. Add keys or a camera movement first.");
            double start=times.Min(),old=_time;
            try{SetTime(start);preset.AnchorPosition=Array3(camera.Rig.GlobalPosition);}finally{SetTime(old);}
            foreach(string id in SavedCameraTargetIds(c).Where(id=>!string.IsNullOrEmpty(id)).Distinct())
                if(_entries.FirstOrDefault(e=>e.Data.Id==id) is {} target)preset.TargetNames[id]=target.Data.Name;
            // Background media belongs to the destination camera. Its animated
            // display parameters are reusable, while its file is not an action asset.
            c.Reference.Path="";
        }
        else if(_selected is {} entry)
        {
            var o=preset.Object=CloneAnimationState(entry.Data);o.MotionClips.RemoveAll(c=>c.IsPlaceholder);o.MotionPath=null;o.MotionName=null;
            preset.RigKind=entry.Node is RiggedActor?"Human":entry.NativeTrack!=null?"Native":"None";
            preset.ActorFamily=entry.Data.ActorFamily;preset.LibraryModelId=entry.Data.LibraryModelId;preset.ModelPath=entry.Data.ModelPath;
            AddSavedPropertyTimes(times,o.PropertyAnimation);AddSavedTransformTimes(times,o.TransformAnimation);times.AddRange(o.PoseCorrections.Root.Select(k=>k.Time));times.AddRange(o.PoseCorrections.Bones.Values.SelectMany(k=>k).Select(k=>k.Time));
            foreach(var clip in o.MotionClips){times.Add(clip.Start);times.Add(clip.Start+clip.Duration);AddSavedPropertyTimes(times,clip.PropertyAnimation);}
            if(SavedObjectPathPresent(o))AddSavedPathTimes(times,o.Path,o.PropertyAnimation,"Path");
            if(times.Count==0)throw new InvalidOperationException("The selected object has no animation. Add keys, motion or a path first.");
            preset.AnchorPosition=Array3(SampleTrackingTarget(entry,times.Min()).Position);
            if(o.Link is {} link)foreach(string id in new[]{link.StartTargetId,link.EndTargetId})if(_entries.FirstOrDefault(e=>e.Data.Id==id) is {} target)preset.TargetNames[id]=target.Data.Name;
        }
        else throw new InvalidOperationException("Select the object or camera whose animation you want to save.");
        if(times.Any(t=>!double.IsFinite(t)||t<0))throw new InvalidDataException("The action has keys before the start of the timeline.");
        preset.SourceStart=times.Min();preset.Duration=Math.Max(1.0/_fps,times.Max()-preset.SourceStart);
        ShiftSavedAction(preset,-preset.SourceStart,false);SavedAnimationLibrary.Validate(preset);return preset;
    }
    static bool SavedObjectPathPresent(ObjectData o)=>o.Path.Points.Count>=2&&(o.Path.Enabled||o.PropertyAnimation.Channels.Keys.Any(k=>k.StartsWith("Path.",StringComparison.Ordinal)));
    static bool SavedCameraMovePresent(CameraTrackData c)=>c.Movement.Mode!="None"||c.PropertyAnimation.Channels.Keys.Any(k=>k.StartsWith("Movement.",StringComparison.Ordinal));
    static void AddSavedPropertyTimes(List<double> result,PropertyAnimationData data)
    {
        foreach(var pair in data.Channels)
        {
            result.AddRange(pair.Value.Keys.Select(k=>k.Time));
            // Start is itself an animatable scene-time value, rather than a duration.
            if(SavedSceneTimeValue(pair.Key))result.AddRange(pair.Value.Keys.Select(k=>k.Value));
        }
    }
    static bool SavedSceneTimeValue(string path)=>path is "Path.Start" or "Movement.Start" or "Movement.Path.Start" or "Movement.AimPath.Start";
    static void AddSavedTransformTimes(List<double> result,TransformAnimationData transform)=>result.AddRange(transform.Position.Concat(transform.Rotation).Concat(transform.Scale).Select(k=>k.Time));
    static void AddSavedPathTimes(List<double> result,ActorPathData path,PropertyAnimationData properties,string prefix)
    {if(path.Points.Count>=2)AddSavedControllerTimes(result,properties,prefix,path.Start,Math.Max(path.Duration,path.PointTimes.Count>0?path.PointTimes.Max():0));}
    static void AddSavedControllerTimes(List<double> result,PropertyAnimationData properties,string prefix,double start,double duration)
    {
        double maxStart=properties.Channels.TryGetValue(prefix+".Start",out var starts)&&PropertyCurveRuntime.HasKeys(starts)?Math.Max(start,starts.Keys.Max(k=>k.Value)):start;
        double maxDuration=properties.Channels.TryGetValue(prefix+".Duration",out var durations)&&PropertyCurveRuntime.HasKeys(durations)?Math.Max(duration,durations.Keys.Max(k=>k.Value)):duration;
        result.Add(start);result.Add(maxStart+maxDuration);
    }
    static void ShiftSavedProperties(PropertyAnimationData properties,double delta,bool freshIds)
    {
        foreach(var pair in properties.Channels)foreach(var key in pair.Value.Keys)
        {key.Time=Math.Max(0,key.Time+delta);if(SavedSceneTimeValue(pair.Key))key.Value+=delta;if(freshIds)key.Id=Guid.NewGuid().ToString("N");}
    }
    static void ShiftSavedTransform(TransformAnimationData transform,double delta,bool freshIds)
    {foreach(var key in transform.Position.Concat(transform.Rotation).Concat(transform.Scale)){key.Time=Math.Max(0,key.Time+delta);if(freshIds)key.Id=Guid.NewGuid().ToString("N");}}
    static void ShiftSavedAction(SavedAnimationPreset preset,double delta,bool freshIds)
    {
        if(preset.Object is {} o)
        {
            ShiftSavedProperties(o.PropertyAnimation,delta,freshIds);ShiftSavedTransform(o.TransformAnimation,delta,freshIds);
            if(SavedObjectPathPresent(o))o.Path.Start+=delta;
            foreach(var key in o.PoseCorrections.Root){key.Time=Math.Max(0,key.Time+delta);if(freshIds)key.Id=Guid.NewGuid().ToString("N");}
            foreach(var key in o.PoseCorrections.Bones.Values.SelectMany(keys=>keys)){key.Time=Math.Max(0,key.Time+delta);if(freshIds)key.Id=Guid.NewGuid().ToString("N");}
            foreach(var clip in o.MotionClips)
            {
                string previous=clip.Id;if(freshIds)clip.Id=Guid.NewGuid().ToString("N");clip.IsPlaceholder=false;
                ShiftMotionPropertyKeys(clip,delta);clip.Start=Math.Max(0,clip.Start+delta);
                if(freshIds)foreach(var key in clip.PropertyAnimation.Channels.Values.SelectMany(c=>c.Keys))key.Id=Guid.NewGuid().ToString("N");
                if(freshIds)foreach(string key in o.PropertyAnimation.Channels.Keys.Where(k=>k.StartsWith("Motion."+previous+".",StringComparison.Ordinal)).ToArray())
                {var curve=o.PropertyAnimation.Channels[key];o.PropertyAnimation.Channels.Remove(key);o.PropertyAnimation.Channels["Motion."+clip.Id+key[("Motion."+previous).Length..]]=curve;}
            }
        }
        if(preset.Camera is {} c)
        {
            ShiftSavedProperties(c.PropertyAnimation,delta,freshIds);ShiftSavedTransform(c.TransformAnimation,delta,freshIds);
            foreach(var key in c.LensKeys){key.Time=Math.Max(0,key.Time+delta);if(freshIds)key.Id=Guid.NewGuid().ToString("N");}foreach(var key in c.Keys)key.Time=Math.Max(0,key.Time+delta);
            if(SavedCameraMovePresent(c)){c.Movement.Start+=delta;if(c.Movement.Path.Points.Count>=2)c.Movement.Path.Start+=delta;if(c.Movement.AimPath.Points.Count>=2)c.Movement.AimPath.Start+=delta;}
        }
    }
    bool CanApplySavedAnimation(SavedAnimationPreset preset,out string reason)=>CanApplySavedAnimation(preset,_selected,_selectedCamera,out reason);
    bool CanApplySavedAnimation(SavedAnimationPreset preset,Entry? target,CameraEntry? camera,out string reason)
    {
        reason="";
        try
        {
            SavedAnimationLibrary.Validate(preset);
            if(preset.TargetKind=="Camera")
            {
                if(camera==null){reason="Select a camera for this saved camera animation.";return false;}
                _=ResolveSavedCameraTargets(preset);return true;
            }
            if(target==null){reason="Select an object for this saved animation.";return false;}
            var source=preset.Object!;bool pose=SavedPosePresent(source),clips=source.MotionClips.Count>0;
            if(pose||clips)
            {
                if(preset.RigKind=="Human"&&target.Node is not RiggedActor){reason="This body animation requires a prepared human character.";return false;}
                if(preset.RigKind=="Native")
                {
                    if(target.NativeTrack==null||target.Player==null){reason="This animation requires its matching prepared animal or imported model.";return false;}
                    bool family=!string.IsNullOrEmpty(preset.ActorFamily)&&preset.ActorFamily==target.Data.ActorFamily;
                    bool model=!string.IsNullOrEmpty(preset.LibraryModelId)&&preset.LibraryModelId==target.Data.LibraryModelId||!string.IsNullOrEmpty(preset.ModelPath)&&!string.IsNullOrEmpty(target.Data.ModelPath)&&Path.GetFullPath(preset.ModelPath).Equals(Path.GetFullPath(target.Data.ModelPath),OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal);
                    if(!family&&!model){reason="This animation belongs to a different animal or model skeleton.";return false;}
                }
                var bones=target.Node is RiggedActor human?human.PoseBoneNames:target.NativeTrack?.PoseBoneNames??Array.Empty<string>();
                if(SavedPoseBones(source).Any(name=>!bones.Contains(name))){reason="The selected rig is missing a joint used by this animation.";return false;}
            }
            foreach(var clip in source.MotionClips)
            {
                if(preset.RigKind=="Human"&&!AssetLocator.Exists(clip.MotionPath)){reason="The saved motion source is unavailable. Restore the animation library's sources folder.";return false;}
                if(preset.RigKind=="Native"&&target.Player?.HasAnimation(clip.SourceAnimation??clip.Name)!=true){reason="The selected rig does not contain the saved source motion.";return false;}
            }
            if(source.PropertyAnimation.Channels.Keys.Any(k=>k.StartsWith("Light.",StringComparison.Ordinal))&&target.Data.Light==null){reason="This action contains animated light settings. Select a light object.";return false;}
            if(source.PropertyAnimation.Channels.Keys.Any(k=>k.StartsWith("Link.",StringComparison.Ordinal))&&target.Data.Link==null){reason="This action contains linked-line properties. Select a linked line.";return false;}
            if(source.Link is {} link&&source.PropertyAnimation.Channels.Keys.Any(k=>k.StartsWith("Link.",StringComparison.Ordinal)))
            {_=ResolveSavedTarget(preset,link.StartTargetId);_=ResolveSavedTarget(preset,link.EndTargetId);}
            return true;
        }
        catch(Exception e)when(e is InvalidDataException or ArgumentException or IOException or InvalidOperationException){reason=e.Message;return false;}
    }
    static bool SavedPosePresent(ObjectData data)=>PoseCorrectionRuntime.HasKeys(data.PoseCorrections)||data.PropertyAnimation.Channels.Any(p=>p.Key.StartsWith("Pose.",StringComparison.Ordinal)&&p.Value.Keys.Count>0);
    static IEnumerable<string> SavedPoseBones(ObjectData source)=>source.PoseCorrections.Bones.Keys.Concat(source.PropertyAnimation.Channels.Keys.Where(k=>k.StartsWith("Pose.Bones.",StringComparison.Ordinal)&&k.Contains(".Rotation.",StringComparison.Ordinal)).Select(k=>k["Pose.Bones.".Length..k.LastIndexOf(".Rotation.",StringComparison.Ordinal)])).Distinct();
    string ResolveSavedTarget(SavedAnimationPreset preset,string id)
    {
        if(string.IsNullOrEmpty(id))return "";if(_entries.Any(e=>e.Data.Id==id))return id;
        if(preset.TargetNames.TryGetValue(id,out string? name))
        {var named=_entries.Where(e=>e.Data.Name.Equals(name,StringComparison.OrdinalIgnoreCase)).ToArray();if(named.Length==1)return named[0].Data.Id;}
        int targetCount=preset.Camera is {} camera?SavedCameraTargetIds(camera).Distinct().Count():preset.TargetNames.Count;
        if(targetCount==1&&_entries.Any(e=>e.Data.Id==_lastTrackingTargetId))return _lastTrackingTargetId;
        throw new InvalidOperationException("The action's target object is missing. Select the intended target object, then select the camera and apply again, or restore its named scene objects.");
    }
    Dictionary<string,string> ResolveSavedCameraTargets(SavedAnimationPreset preset)
    {
        return SavedCameraTargetIds(preset.Camera!).Distinct().ToDictionary(id=>id,id=>ResolveSavedTarget(preset,id));
    }
    static bool SavedPotentialFlag(PropertyAnimationData properties,string path,bool basis)
        =>basis||properties.Channels.TryGetValue(path,out var curve)&&PropertyCurveRuntime.HasKeys(curve)&&curve.Keys.Any(k=>k.Value>=.5);
    static IEnumerable<string> SavedCameraTargetIds(CameraTrackData camera)
    {
        if(SavedPotentialFlag(camera.PropertyAnimation,"Tracking.FollowEnabled",camera.Tracking.FollowEnabled))
        {if(string.IsNullOrEmpty(camera.Tracking.FollowTargetId))throw new InvalidDataException("The saved Follow animation has no target object.");yield return camera.Tracking.FollowTargetId;}
        if(SavedPotentialFlag(camera.PropertyAnimation,"Tracking.LookAtEnabled",camera.Tracking.LookAtEnabled))
        {if(string.IsNullOrEmpty(camera.Tracking.LookAtTargetId))throw new InvalidDataException("The saved Look at animation has no target object.");yield return camera.Tracking.LookAtTargetId;}
        if((camera.Movement.Mode!="None"||SavedPotentialFlag(camera.PropertyAnimation,"Movement.Mode",false))&&!string.IsNullOrEmpty(camera.Movement.TargetId))yield return camera.Movement.TargetId;
    }
    bool ApplySavedAnimation(string id,bool relative=true)
    {
        if(_exportBusy||_aiBusy){Status("Wait for the active operation before applying an animation.");return false;}
        SavedAnimationPreset? preset;
        try{preset=SavedAnimationLibrary.Find(id,SavedAnimationDirectory);if(preset==null)throw new FileNotFoundException("The saved animation no longer exists.");}
        catch(Exception e){Status("Cannot apply animation: "+e.Message);return false;}
        if(!CanApplySavedAnimation(preset,out string reason)){Status("Cannot apply animation: "+reason);return false;}
        double start=Math.Round(_time*_fps)/_fps;
        // Validate source syntax before creating history or mutating the document.
        try{if(preset.Object is {} source&&preset.RigKind=="Human")foreach(string path in source.MotionClips.Select(c=>c.MotionPath).Distinct())if(_selected!.Node is RiggedActor human&&human.MotionSourceDuration(source.MotionClips.First(c=>c.MotionPath==path))<=0)_=BvhMotion.Parse(File.ReadAllText(path));}
        catch(Exception e){Status("Cannot apply animation: "+e.Message);return false;}
        var candidate=SavedAnimationLibrary.Copy(preset);ShiftSavedAction(candidate,start,true);
        var original=Snapshot();var undo=_undo.ToArray();var redo=_redo.ToArray();string project=_projectPath;string? entryId=_selected?.Data.Id,cameraId=_selectedCamera?.Id;double previousTime=_time;
        try
        {
            StopHistoryPlayback();StopPoseEditing();PushUndo();
            if(candidate.Object is {} source&&_selected is {} target)ApplySavedObject(source,target,preset,relative);
            else if(candidate.Camera is {} sourceCamera&&_selectedCamera is {} camera)ApplySavedCamera(sourceCamera,camera,preset,relative,start);
            _propertyEditBefore=null;EnsureDuration(start+preset.Duration);SetTime(start);RefreshObjects();RefreshTimelineSize();RefreshAnimatedProperties();RefreshSequenceInspector();
            _savedAnimationEditingId=preset.Id;_savedAnimationEditingTarget=cameraId??entryId!;
            Status("Applied editable animation: "+preset.Name+" · existing target animation replaced · Undo restores it.");return true;
        }
        catch(Exception e)
        {
            Restore(original,"");_projectPath=project;SetTime(previousTime);RestoreInteractionSelection(entryId,cameraId);
            _undo.Clear();_redo.Clear();foreach(var item in undo.Reverse())_undo.Push(item);foreach(var item in redo.Reverse())_redo.Push(item);RefreshHistoryControls();
            Status("Could not apply animation: "+e.Message);return false;
        }
    }
    void ApplySavedObject(ObjectData source,Entry target,SavedAnimationPreset original,bool relative)
    {
        var data=target.Data;if(target.Node is RiggedActor person&&source.TrueSides!=person.TrueSides)PoseCorrectionRuntime.SwapSides(source.PoseCorrections,source.PropertyAnimation);bool path=SavedObjectPathPresent(source);var delta=relative?target.Node.GlobalPosition-Vector(original.AnchorPosition):Vector3.Zero;
        if(relative)
        {
            ShiftSavedWorldProperties(source.PropertyAnimation,"Path.Points.",delta);
            if(path){foreach(var point in source.Path.Points)for(int axis=0;axis<3;axis++)point[axis]+=delta[axis];}
            else
            {
                ShiftSavedWorldProperties(source.PropertyAnimation,"Transform.Position.",delta);
            }
            // Unkeyed axes are part of the action's spatial baseline too. This
            // also reanchors legacy additive keys without changing their values.
            data.Position=Array3(Vector(source.Position)+delta);
            AdaptSavedTransformBasis(source.PropertyAnimation,Vector(source.Rotation),Vector(data.Rotation),Vector(source.Scale,Vector3.One),Vector(data.Scale,Vector3.One));
        }
        else{data.Position=source.Position.ToArray();data.Rotation=source.Rotation.ToArray();data.Scale=source.Scale.ToArray();}
        data.PropertyAnimation=source.PropertyAnimation;data.TransformAnimation=source.TransformAnimation;data.Path=source.Path;data.PathOffset=source.PathOffset.ToArray();data.MotionClips=source.MotionClips;data.PoseCorrections=source.PoseCorrections;
        if(SavedPosePresent(source)){data.StaticPose=source.StaticPose==null?null:CloneAnimationState(source.StaticPose);if(target.Node is RiggedActor human)human.SetStaticPose(data.StaticPose);}
        else if(source.MotionClips.Count>0){data.StaticPose=null;if(target.Node is RiggedActor human)human.SetStaticPose(null);}
        if(source.Link is {} link&&source.PropertyAnimation.Channels.Keys.Any(k=>k.StartsWith("Link.",StringComparison.Ordinal)))
        {var copy=link.ValidatedCopy();copy.StartTargetId=ResolveSavedTarget(original,link.StartTargetId);copy.EndTargetId=ResolveSavedTarget(original,link.EndTargetId);data.Link=copy;}
        target.Animation="";data.ModelAnimation="";if(target.Player!=null)target.Player.Stop();RebuildTrack(target);
        target.Node.Position=Vector(data.Position);target.Node.RotationDegrees=Vector(data.Rotation);target.Node.Scale=Vector(data.Scale,Vector3.One);
    }
    void ApplySavedCamera(CameraTrackData source,CameraEntry camera,SavedAnimationPreset original,bool relative,double start)
    {
        var references=ResolveSavedCameraTargets(original);Vector3 desired=camera.Rig.GlobalPosition;
        if(references.TryGetValue(source.Movement.TargetId,out string? movement))source.Movement.TargetId=movement;
        if(references.TryGetValue(source.Tracking.FollowTargetId,out string? follow))source.Tracking.FollowTargetId=follow;
        if(references.TryGetValue(source.Tracking.LookAtTargetId,out string? look))source.Tracking.LookAtTargetId=look;
        var delta=relative?desired-SavedCameraPositionAt(source,camera,start):Vector3.Zero;
        if(relative)
        {
            ShiftSavedWorldProperties(source.PropertyAnimation,"Transform.Position.",delta);ShiftSavedWorldProperties(source.PropertyAnimation,"Movement.Path.Points.",delta);ShiftSavedWorldProperties(source.PropertyAnimation,"Movement.AimPath.Points.",delta);ShiftSavedWorldProperties(source.PropertyAnimation,"Movement.TargetPosition.",delta);
            foreach(var key in source.TransformAnimation.Position)key.Value=Array3(Vector(key.Value)+delta);foreach(var key in source.Keys)key.Position=Array3(Vector(key.Position)+delta);
            foreach(var point in source.Movement.Path.Points.Concat(source.Movement.AimPath.Points))for(int axis=0;axis<3;axis++)point[axis]+=delta[axis];source.Movement.TargetPosition=Array3(Vector(source.Movement.TargetPosition)+delta);
            source.Position=Array3(Vector(source.Position)+delta);camera.BasePosition=Vector(source.Position);
            AdaptSavedTransformBasis(source.PropertyAnimation,Vector(source.Rotation),camera.BaseRotation,Vector(source.Scale,Vector3.One),camera.BaseScale);
            if(source.Movement.Mode=="Orbit"&&!string.IsNullOrEmpty(source.Movement.TargetId))
            {source.Movement.PositionOffset=Array3(Vector(source.Movement.PositionOffset)+delta);ShiftSavedWorldProperties(source.PropertyAnimation,"Movement.PositionOffset.",delta);}
            if(SavedPotentialFlag(source.PropertyAnimation,"Tracking.FollowEnabled",source.Tracking.FollowEnabled))
            {
                var target=_entries.FirstOrDefault(e=>e.Data.Id==source.Tracking.FollowTargetId);
                if(target!=null)
                {
                    var evaluated=SavedCameraEvaluation(source,camera,start);
                    var filtered=CameraTrackingRuntime.Filter(t=>SampleTrackingTarget(target,t),start,evaluated.Tracking.FollowSmoothness);
                    var basis=Math.Abs(filtered.Basis.Determinant())>.00001f?filtered.Basis:SampleTrackingTarget(target,start).Basis;
                    var offset=evaluated.Tracking.TargetRelativeOffsets?basis.Inverse()*delta:delta;
                    source.Tracking.FollowOffset=Array3(Vector(source.Tracking.FollowOffset)+offset);ShiftSavedWorldProperties(source.PropertyAnimation,"Tracking.FollowOffset.",offset);
                }
            }
            // A filtered target basis may be singular, or different controllers
            // may be keyed on/off. Keep the first displayed position exact using
            // the existing editable final-correction layer, without baking keys.
            var residual=desired-SavedCameraPositionAt(source,camera,start);
            source.PositionCorrection=Array3(Vector(source.PositionCorrection)+residual);ShiftSavedWorldProperties(source.PropertyAnimation,"Correction.Position.",residual);
        }
        else{camera.BasePosition=Vector(source.Position);camera.BaseRotation=Vector(source.Rotation);camera.BaseScale=Vector(source.Scale,Vector3.One);}
        camera.PropertyAnimation=source.PropertyAnimation;camera.Animation=source.TransformAnimation;camera.LensKeys=source.LensKeys;camera.Movement=source.Movement;camera.Tracking=source.Tracking;if(source.PropertyAnimation.Channels.Keys.Any(k=>k.StartsWith("Optics.",StringComparison.Ordinal)))camera.Optics=source.Optics.ValidatedCopy();
        camera.PositionCorrection=Vector(source.PositionCorrection);camera.RotationCorrection=Vector(source.RotationCorrection);camera.AnimationInitialized=true;camera.Rig.ClearKeys();
    }
    CameraEntry SavedCameraEvaluation(CameraTrackData source,CameraEntry destination,double time)
    {
        var c=new CameraEntry{Id=source.Id,Name=source.Name,Rig=destination.Rig,BasePosition=Vector(source.Position),BaseRotation=Vector(source.Rotation),BaseScale=Vector(source.Scale,Vector3.One),BaseLens=source.FocalLength,Animation=source.TransformAnimation,LensKeys=source.LensKeys,
            PropertyAnimation=source.PropertyAnimation,Movement=CloneAnimationState(source.Movement),Tracking=CloneAnimationState(source.Tracking),Reference=CloneAnimationState(source.Reference),Optics=CloneAnimationState(source.Optics),PositionCorrection=Vector(source.PositionCorrection),RotationCorrection=Vector(source.RotationCorrection),AnimationInitialized=true};
        foreach(var b in CameraPropertyBindings(c).Where(b=>GeneralProperty(b.Path)))if(b.Curve() is {Keys.Count:>0} curve)b.Apply?.Invoke(Math.Clamp(PropertyCurveRuntime.Evaluate(curve,time,b.BaseRead!()),b.Minimum,b.Maximum));
        return c;
    }
    Vector3 SavedCameraPositionAt(CameraTrackData source,CameraEntry destination,double time)
    {
        var evaluated=SavedCameraEvaluation(source,destination,time);
        return EvaluateTrackedCameraPose(evaluated,time).Position+PropertyVector(evaluated.PropertyAnimation,"Correction.Position",time,evaluated.PositionCorrection);
    }
    static void ShiftSavedWorldProperties(PropertyAnimationData data,string prefix,Vector3 delta)
    {
        foreach(var pair in data.Channels.Where(p=>p.Key.StartsWith(prefix,StringComparison.Ordinal)))
        {int axis="XYZ".IndexOf(pair.Key[^1]);if(axis>=0)foreach(var key in pair.Value.Keys)key.Value+=delta[axis];}
    }
    static void AdaptSavedTransformBasis(PropertyAnimationData properties,Vector3 oldRotation,Vector3 rotation,Vector3 oldScale,Vector3 scale)
    {
        ShiftSavedWorldProperties(properties,"Transform.Rotation.",rotation-oldRotation);
        foreach(var pair in properties.Channels.Where(p=>p.Key.StartsWith("Transform.Scale.",StringComparison.Ordinal)))
        {int axis="XYZ".IndexOf(pair.Key[^1]);if(axis<0)continue;double factor=scale[axis]/Math.Max(.000001,oldScale[axis]);foreach(var key in pair.Value.Keys){key.Value*=factor;key.InSlope*=factor;key.OutSlope*=factor;}}
    }
}
