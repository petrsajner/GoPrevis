using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    async Task<int> RunSavedAnimationChecks(Action<bool,string> report)
    {
        int checks=0;void Check(bool value,string text){report(value,"Saved animations: "+text);checks++;}
        var original=Snapshot();string project=_projectPath,mode=_animationWorkspaceMode;double time=_time;bool auto=_autoKey,playing=_playing;
        string? objectId=_selected?.Data.Id,cameraId=_selectedCamera?.Id;var undo=_undo.ToArray();var redo=_redo.ToArray();
        string? directoryOverride=_savedAnimationDirectoryOverride;string editing=_savedAnimationEditingId,editingTarget=_savedAnimationEditingTarget;
        string directory=Path.GetFullPath(ProjectSettings.GlobalizePath("res://output/saved-animation-checks/run-"+Guid.NewGuid().ToString("N")[..10]));Directory.CreateDirectory(directory);
        try
        {
            _savedAnimationDirectoryOverride=directory;_autoKey=false;StopHistoryPlayback();StopPoseEditing();ClearObjects();ClearCameras();CreateCamera("Action test camera",null,true);_duration=20;_scrub.MaxValue=20;SetTime(0);
            var source=AddObject("box",new Vector3(1,0,0),"Authored box action");
            var x=source.Data.PropertyAnimation.Channels["Transform.Position.X"]=new();var first=PropertyCurveRuntime.Upsert(x,2,1);var last=PropertyCurveRuntime.Upsert(x,4,5);first.Interpolation="Bezier";first.OutSlope=1;first.OutWeight=.2;last.InSlope=1;last.InWeight=.4;
            var turn=source.Data.PropertyAnimation.Channels["Transform.Rotation.Y"]=new();PropertyCurveRuntime.Upsert(turn,2,0);PropertyCurveRuntime.Upsert(turn,4,720);
            var color=source.Data.PropertyAnimation.Channels["Color.R"]=new();PropertyCurveRuntime.Upsert(color,2,.2);PropertyCurveRuntime.Upsert(color,4,.8);
            Select(source);SetTime(2);int history=_undo.Count;var boxAction=SaveSelectedAnimation("Box glide and turn");
            Check(boxAction.SourceStart==2&&boxAction.Duration==2&&boxAction.Object!.PropertyAnimation.Channels["Transform.Position.X"].Keys.Select(k=>k.Time).SequenceEqual(new double[]{0,2}),"capture normalizes the complete action to zero while recording its original frame interval");
            Check(boxAction.Object!.PropertyAnimation.Channels.Count==3&&boxAction.Object.PropertyAnimation.Channels["Transform.Rotation.Y"].Keys.Last().Value==720&&boxAction.Object.PropertyAnimation.Channels["Transform.Position.X"].Keys[0].OutWeight==.2,"independent property channels, authored turns and weighted Bezier handles remain editable");
            Check(_undo.Count==history&&SavedAnimations.Count==1&&SavedAnimationEditingId==boxAction.Id,"saving adds a named library item without changing document history");
            var independent=SavedAnimationLibrary.Find(boxAction.Id,directory)!;independent.Object!.PropertyAnimation.Channels["Transform.Position.X"].Keys[0].Value=99;
            Check(SavedAnimationLibrary.Find(boxAction.Id,directory)!.Object!.PropertyAnimation.Channels["Transform.Position.X"].Keys[0].Value==1,"library loads return independent curves rather than sharing mutable preset data");
            var target=AddObject("box",new Vector3(10,3,0),"Action target");string targetId=target.Data.Id;Select(target);SetTime(5);history=_undo.Count;
            Check(ApplySavedAnimation(boxAction.Id)&&_undo.Count==history+1&&target.Data.Position.SequenceEqual(new float[]{10,3,0}),"applying replaces target animation at the playhead in one Undo and preserves its base placement");
            SetTime(5);Check(target.Node.Position.DistanceTo(new Vector3(10,3,0))<.0001f,"relative placement starts the action at the selected object's current position");
            SetTime(7);Check(Math.Abs(target.Node.Position.X-14)<.0001&&target.Data.PropertyAnimation.Channels["Transform.Rotation.Y"].Keys.Last().Value==720,"the complete translated trajectory and full rotation remain live editable channels");
            Check(target.Data.PropertyAnimation.Channels["Transform.Position.X"].Keys[0].Id!=boxAction.Object.PropertyAnimation.Channels["Transform.Position.X"].Keys[0].Id,"applied actions get independent key identities");
            Undo();target=_entries.Single(e=>e.Data.Id==targetId);Check(target.Data.PropertyAnimation.Channels.Count==0&&target.Node.Position.DistanceTo(new Vector3(10,3,0))<.0001f,"Undo restores the original target without losing its object identity");
            Select(target);SetTime(5);Check(ApplySavedAnimation(boxAction.Id),"an action can be reopened on its target for further key editing");
            PropertyCurveRuntime.Upsert(target.Data.PropertyAnimation.Channels["Transform.Position.X"],6,12.25);Select(target);var updated=SaveSelectedAnimation("Updated glide",boxAction.Id);
            Check(updated.Id==boxAction.Id&&updated.Name=="Updated glide"&&updated.Object!.PropertyAnimation.Channels["Transform.Position.X"].Keys.Count==3&&SavedAnimations.Count==1,"editing and updating writes new keys back to the same named library action");
            var variant=SaveSelectedAnimation("Glide variation");Check(variant.Id!=updated.Id&&SavedAnimations.Count==2,"Save as new creates a separate editable variation");
            SavedAnimationLibrary.Rename(variant.Id,"Renamed variation",directory);Check(SavedAnimationLibrary.Find(variant.Id,directory)!.Name=="Renamed variation","library names can be changed without touching animation curves");
            SavedAnimationLibrary.Delete(variant.Id,directory);Check(SavedAnimationLibrary.Find(variant.Id,directory)==null&&SavedAnimations.Count==1,"deleting an action removes that library entry only");

            var camera=_cameras[0];camera.Animation=new();camera.LensKeys.Clear();camera.Rig.ClearKeys();camera.AnimationInitialized=true;camera.PropertyAnimation=new();camera.Movement=new(){Mode="Orbit",Start=2,Duration=3,Radius=5,StartHeight=2,EndHeight=3,OrbitDegrees=180,TargetPosition=new float[]{0,0,0}};
            var lens=camera.PropertyAnimation.Channels["Lens"]=new();PropertyCurveRuntime.Upsert(lens,2,35);PropertyCurveRuntime.Upsert(lens,5,70);
            SelectCamera(camera);SetTime(3.5);var orbitPosition=camera.Rig.GlobalPosition;float orbitLens=camera.Rig.FocalLengthMm;var orbitAction=SaveSelectedAnimation("Editable half orbit");
            var secondCamera=CreateCamera("Reusable flight",null,false);SelectCamera(secondCamera);SetTime(8);history=_undo.Count;
            Check(ApplySavedAnimation(orbitAction.Id,false)&&_undo.Count==history+1&&secondCamera.Movement.Mode=="Orbit"&&secondCamera.Movement.Start==8&&secondCamera.Animation.Position.Count==0,"camera actions retain analytic movement and independent keys instead of baking a flight");
            SetTime(9.5);Check(secondCamera.Rig.GlobalPosition.DistanceTo(orbitPosition)<.0001f&&Math.Abs(secondCamera.Rig.FocalLengthMm-orbitLens)<.0001f,"a saved camera flight and lens evaluate the original framing after time translation");
            camera.Movement=new(){Mode="Path",Start=1,Duration=2,Path=new(){Enabled=true,Start=1,Duration=2,Points=new(){new float[]{0,3,5},new float[]{4,1,0}},PointTimes=new(){0,2}},AimPathEnabled=true,AimPath=new(){Enabled=true,Start=1,Duration=2,Points=new(){new float[]{0,1,0},new float[]{2,1,0}},PointTimes=new(){0,2}}};camera.PropertyAnimation=new();SelectCamera(camera);SetTime(1);var pathAction=SaveSelectedAnimation("Editable camera path");
            var thirdCamera=CreateCamera("Path destination",null,false);thirdCamera.BasePosition=new Vector3(20,10,5);SelectCamera(thirdCamera);SetTime(6);var destination=thirdCamera.Rig.GlobalPosition;
            Check(ApplySavedAnimation(pathAction.Id)&&thirdCamera.Movement.Path.Start==6&&thirdCamera.Movement.AimPath.Start==6&&thirdCamera.Movement.Path.PointTimes.SequenceEqual(new double[]{0,2}),"camera position and aim paths keep editable points and synchronized relative arrival times");
            SetTime(6);Check(thirdCamera.Rig.GlobalPosition.DistanceTo(destination)<.0001f,"relative camera-path placement begins at the destination camera");

            camera.Movement=new();camera.Tracking=new();camera.BasePosition=new Vector3(0,3,5);camera.PositionCorrection=new Vector3(0,2,0);camera.PropertyAnimation=new();
            var partialX=camera.PropertyAnimation.Channels["Transform.Position.X"]=new();PropertyCurveRuntime.Upsert(partialX,1,0);PropertyCurveRuntime.Upsert(partialX,3,2);
            var rotation=camera.PropertyAnimation.Channels["Transform.Rotation.Y"]=new();PropertyCurveRuntime.Upsert(rotation,1,0);PropertyCurveRuntime.Upsert(rotation,3,30);
            SelectCamera(camera);SetTime(1);var correctionAction=SaveSelectedAnimation("Partial axes with final correction");var correctionTarget=CreateCamera("Correction placement",null,false);correctionTarget.BasePosition=new Vector3(20,10,5);SelectCamera(correctionTarget);SetTime(6);var correctedDestination=correctionTarget.Rig.GlobalPosition;
            Check(ApplySavedAnimation(correctionAction.Id)&&correctionTarget.Rig.GlobalPosition.DistanceTo(correctedDestination)<.0001f,"relative camera actions align unkeyed axes and constant final corrections without a position jump");

            var subject=AddObject("box",Vector3.Zero,"Moving action target");var subjectX=subject.Data.PropertyAnimation.Channels["Transform.Position.X"]=new();PropertyCurveRuntime.Upsert(subjectX,0,0);PropertyCurveRuntime.Upsert(subjectX,10,10);
            var subjectY=subject.Data.PropertyAnimation.Channels["Transform.Rotation.Y"]=new();PropertyCurveRuntime.Upsert(subjectY,0,0);PropertyCurveRuntime.Upsert(subjectY,10,90);
            camera.Movement=new();camera.PositionCorrection=Vector3.Zero;camera.PropertyAnimation=new();camera.Tracking=new(){FollowEnabled=true,FollowTargetId=subject.Data.Id,FollowSmoothness=.25,FollowOffset=new float[]{0,3,6},LookAtEnabled=true,LookAtTargetId=subject.Data.Id};
            var followX=camera.PropertyAnimation.Channels["Tracking.FollowOffset.X"]=new();PropertyCurveRuntime.Upsert(followX,0,.5);PropertyCurveRuntime.Upsert(followX,10,1.5);
            SelectCamera(camera);SetTime(0);var followAction=SaveSelectedAnimation("Filtered follow with animated offset");var followTarget=CreateCamera("Follow placement",null,false);followTarget.BasePosition=new Vector3(20,10,5);SelectCamera(followTarget);SetTime(5);var followDestination=followTarget.Rig.GlobalPosition;
            Check(ApplySavedAnimation(followAction.Id)&&followTarget.Rig.GlobalPosition.DistanceTo(followDestination)<.001f,"relative Follow aligns against the moving target at the new paste time using its filtered basis and animated offsets");
            SetTime(6);Check(followTarget.Rig.GlobalPosition.DistanceTo(followDestination)>.1f&&followTarget.Animation.Position.Count==0&&followTarget.Tracking.FollowTargetId==subject.Data.Id,"the applied Follow continues tracking the live target with editable offsets rather than baked position keys");
            var subjectProperties=CloneAnimationState(subject.Data.PropertyAnimation);_entries.Remove(subject);_world.RemoveChild(subject.Node);subject.Node.QueueFree();var replacementSubject=AddObject("box",Vector3.Zero,"Moving action target");replacementSubject.Data.PropertyAnimation=subjectProperties;
            var remappedCamera=CreateCamera("Remapped follow",null,false);Select(replacementSubject);SelectCamera(remappedCamera);SetTime(8);
            Check(ApplySavedAnimation(followAction.Id)&&remappedCamera.Tracking.FollowTargetId==replacementSubject.Data.Id,"camera target references rebind to a uniquely named replacement object before evaluating the pasted flight");
            camera.Tracking=new(){FollowEnabled=false,FollowTargetId=replacementSubject.Data.Id,FollowOffset=new float[]{0,3,6}};camera.PropertyAnimation=new();
            var futureFollow=camera.PropertyAnimation.Channels["Tracking.FollowEnabled"]=new(){Discrete=true};PropertyCurveRuntime.Upsert(futureFollow,1,0);PropertyCurveRuntime.Upsert(futureFollow,3,1);
            followX=camera.PropertyAnimation.Channels["Tracking.FollowOffset.X"]=new();PropertyCurveRuntime.Upsert(followX,1,.5);PropertyCurveRuntime.Upsert(followX,3,1.5);SelectCamera(camera);SetTime(1);var futureAction=SaveSelectedAnimation("Keyed Follow activation");
            var futureCamera=CreateCamera("Future follow placement",null,false);futureCamera.BasePosition=new Vector3(30,10,2);SelectCamera(futureCamera);SetTime(5);var futureDestination=futureCamera.Rig.GlobalPosition;
            Check(ApplySavedAnimation(futureAction.Id)&&futureCamera.Rig.GlobalPosition.DistanceTo(futureDestination)<.001f&&futureCamera.PropertyAnimation.Channels["Tracking.FollowOffset.X"].Keys[0].Value!=.5,"relative alignment also updates offset curves when Follow is enabled by a later key");
            SetTime(7);Check(futureCamera.Rig.GlobalPosition.DistanceTo(futureDestination)>.1f,"the saved keyed Follow activation still takes effect later in the action");
            camera.Tracking=new();camera.PositionCorrection=Vector3.Zero;camera.PropertyAnimation=new();camera.Movement=new(){Mode="Orbit",Start=1,Duration=2,Radius=4,TargetId=replacementSubject.Data.Id};
            var orbitX=camera.PropertyAnimation.Channels["Movement.PositionOffset.X"]=new();PropertyCurveRuntime.Upsert(orbitX,1,1);PropertyCurveRuntime.Upsert(orbitX,3,2);SelectCamera(camera);SetTime(1);var targetOrbitAction=SaveSelectedAnimation("Target orbit with editable offset");
            var targetOrbit=CreateCamera("Target orbit placement",null,false);targetOrbit.BasePosition=new Vector3(40,12,3);SelectCamera(targetOrbit);SetTime(6);var orbitDestination=targetOrbit.Rig.GlobalPosition;
            Check(ApplySavedAnimation(targetOrbitAction.Id)&&targetOrbit.Rig.GlobalPosition.DistanceTo(orbitDestination)<.001f&&targetOrbit.PropertyAnimation.Channels["Movement.PositionOffset.X"].Keys[0].Value!=1,"relative target orbits translate animated position-offset curves as well as their base values");

            var legacySource=AddObject("box",Vector3.Right,"Legacy action source");TransformLayerRuntime.Upsert(legacySource.Data.TransformAnimation.Position,1,new Vector3(2,0,0));TransformLayerRuntime.Upsert(legacySource.Data.TransformAnimation.Position,3,new Vector3(4,0,0));Select(legacySource);SetTime(1);var legacyAction=SaveSelectedAnimation("Legacy additive transform");
            var legacyTarget=AddObject("box",new Vector3(10,3,0),"Legacy action destination");TransformLayerRuntime.Upsert(legacyTarget.Data.TransformAnimation.Position,0,new Vector3(0,7,0));Select(legacyTarget);SetTime(5);var legacyDestination=legacyTarget.Node.GlobalPosition;
            Check(ApplySavedAnimation(legacyAction.Id)&&legacyTarget.Node.GlobalPosition.DistanceTo(legacyDestination)<.001f,"relative legacy actions preserve the current displayed destination, including unkeyed axes and a nonzero first additive key");

            var actor=AddObject("actor",Vector3.Zero,"Saved mocap actor");var motion=MotionCatalog.Find("human-walk-gesture")!;string input=MotionCatalog.MaterializeSource(motion),temporaryBvh=Path.Combine(directory,"project-owned-source.bvh");File.Copy(input,temporaryBvh);
            actor.Data.MotionClips=new(){new(){MotionPath=temporaryBvh,Name="Owned source",Start=1,Duration=2,SourceScale=motion.SourceScale,SourceOffset=.25,Loop=true,InPlace=true,BlendIn=0}};
            var rate=actor.Data.MotionClips[0].PropertyAnimation.Channels["Speed"]=new();PropertyCurveRuntime.Upsert(rate,1,1);PropertyCurveRuntime.Upsert(rate,3,1.5);
            var head=actor.Data.PropertyAnimation.Channels["Pose.Bones.Head.Rotation.Y"]=new();PropertyCurveRuntime.Upsert(head,1,0);PropertyCurveRuntime.Upsert(head,3,25);RebuildTrack(actor);Select(actor);SetTime(1.75);var originalPose=((RiggedActor)actor.Node).CaptureEvaluatedPose();var humanAction=SaveSelectedAnimation("Walk with editable head turn");
            File.Delete(temporaryBvh);string retainedSource=humanAction.Object!.MotionClips[0].MotionPath;
            Check(File.Exists(retainedSource)&&retainedSource.StartsWith(Path.Combine(directory,"sources"),StringComparison.OrdinalIgnoreCase),"saving owns BVH source data so deleting the original project source cannot break the action");
            var secondActor=AddObject("actor",new Vector3(3,0,0),"Reusable body action");Select(secondActor);SetTime(4);history=_undo.Count;
            Check(ApplySavedAnimation(humanAction.Id)&&_undo.Count==history+1&&secondActor.Data.MotionClips[0].Start==4&&secondActor.Data.PropertyAnimation.Channels["Pose.Bones.Head.Rotation.Y"].Keys[0].Time==4,"body actions preserve and retime mocap, playback-rate curves and additive editable joint keys together");
            SetTime(4.75);var appliedPose=((RiggedActor)secondActor.Node).CaptureEvaluatedPose();
            Check(originalPose.BoneRotations.Keys.All(b=>Math.Abs(PoseCorrectionRuntime.ReadRotation(originalPose.BoneRotations[b]).Dot(PoseCorrectionRuntime.ReadRotation(appliedPose.BoneRotations[b])))>.9999f),"the applied body action reproduces the evaluated original skeletal pose");
            SavedAnimationLibrary.Delete(humanAction.Id,directory);SetTime(4.8);Check(File.Exists(retainedSource)&&secondActor.Data.MotionClips.Count==1,"deleting a library entry does not delete shared sources used by an applied project");
            var prop=AddObject("car",Vector3.Zero,"Incompatible body target");Select(prop);history=_undo.Count;var bodyCopy=SavedAnimationLibrary.Copy(humanAction);SavedAnimationLibrary.Save(bodyCopy,directory);
            Check(!ApplySavedAnimation(bodyCopy.Id)&&_undo.Count==history&&prop.Data.MotionClips.Count==0,"incompatible body actions leave the target and Undo history unchanged");

            var fox=AddFox(Vector3.Zero,true);fox.Data.MotionClips[0].Duration=2;fox.Data.MotionClips[0].Start=1;RebuildTrack(fox);Select(fox);SetTime(1);var foxAction=SaveSelectedAnimation("Fox action");var otherFox=AddFox(new Vector3(2,0,0),false);Select(otherFox);SetTime(4);
            Check(ApplySavedAnimation(foxAction.Id)&&otherFox.NativeTrack!.ClipCount==1&&otherFox.Data.MotionClips[0].Start==4,"native animal actions reuse real embedded motions on a compatible prepared rig");
            Select(secondActor);history=_undo.Count;Check(!ApplySavedAnimation(foxAction.Id)&&_undo.Count==history,"native animal actions cannot silently replace a human skeleton's animation");
            var broken=SavedAnimationLibrary.Copy(foxAction);broken.Id="animation-"+Guid.NewGuid().ToString("N");broken.Object!.MotionClips[0].SourceAnimation="Missing source action";SavedAnimationLibrary.Save(broken,directory);Select(otherFox);history=_undo.Count;int clipsBefore=otherFox.Data.MotionClips.Count;
            Check(!ApplySavedAnimation(broken.Id)&&_undo.Count==history&&otherFox.Data.MotionClips.Count==clipsBefore,"missing native source actions fail before mutating the project");
            Select(target);_duration=600;_scrub.MaxValue=600;SetTime(599);history=_undo.Count;Check(ApplySavedAnimation(boxAction.Id)&&_undo.Count==history+1&&_duration>600,"an action near the end makes the scene longer than the former ten minutes");Undo();
            bool invalid=false;try{SavedAnimationLibrary.Find("../escape",directory);}catch(InvalidDataException){invalid=true;}Check(invalid,"saved animation file IDs cannot escape their library directory");
            int validItems=SavedAnimations.Count;string corruptId="animation-"+Guid.NewGuid().ToString("N");File.WriteAllText(Path.Combine(directory,corruptId+".json"),"{\"Id\":\""+corruptId+"\",\"Object\":{\"TransformAnimation\":null}}");
            Check(SavedAnimationLibrary.Load(directory).Count==validItems,"an incomplete or corrupt preset is skipped without blocking the valid animation library");
            invalid=false;try{SavedAnimationLibrary.Find(corruptId,directory);}catch(InvalidDataException){invalid=true;}Check(invalid,"opening an incomplete action reports a validation error rather than crashing the editor");
            invalid=false;var outside=SavedAnimationLibrary.Copy(boxAction);outside.Object!.PropertyAnimation.Channels["Transform.Position.X"].Keys.Last().Time=500;try{SavedAnimationLibrary.Validate(outside);}catch(InvalidDataException){invalid=true;}Check(invalid,"a preset cannot hide out-of-range keys behind a shorter advertised duration");
            invalid=false;outside=SavedAnimationLibrary.Copy(legacyAction);outside.Duration=1;outside.Object!.TransformAnimation=new();outside.Object.Path=new(){Enabled=true,Duration=8,Points=new(){new float[]{0,0,0},new float[]{1,0,0}},PointTimes=new(){0,8}};try{SavedAnimationLibrary.Validate(outside);}catch(InvalidDataException){invalid=true;}Check(invalid,"an active path must fit its complete travel range inside the saved action duration");
            for(int i=0;i<3;i++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            return checks;
        }
        finally
        {
            _savedAnimationDirectoryOverride=directoryOverride;_savedAnimationEditingId=editing;_savedAnimationEditingTarget=editingTarget;Restore(original,"");_projectPath=project;SetTime(time);RestoreInteractionSelection(objectId,cameraId);_autoKey=auto;_playing=playing;SetAnimationWorkspaceMode(mode);
            _undo.Clear();_redo.Clear();foreach(var state in undo.Reverse())_undo.Push(state);foreach(var state in redo.Reverse())_redo.Push(state);
        }
    }
}
