using Godot;
using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    bool _poseEditing,_poseGestureActive,_posePinFeet=true,_poseAnchorZero=true,_poseAnchorZeroUserSet;
    string _poseBone="Head",_poseTool="Rotate",_poseSelectionId="",_poseNameEntryId="";
    PoseCorrectionAnimationData? _poseCorrectionBaseline;
    readonly Dictionary<string,StaticPoseData> _poseBaseSnapshots=new();
    readonly HashSet<string> _poseGestureBones=new(StringComparer.Ordinal);
    RiggedActor? _poseGestureActor;
    StaticPoseData? _poseGestureInitial;
    bool _poseGestureRoot;
    sealed class PoseFrameClipboard
    {
        public string RigSignature="";
        public bool TrueSides;
        public Dictionary<string,float[]> BoneDeltas=new(StringComparer.Ordinal);
        public float[]? RootDelta;
    }
    PoseFrameClipboard? _poseClipboard;
    Button _poseKeyJoint=null!,_poseKeyAll=null!;
    VBoxContainer _posePanel=null!,_posePreciseBox=null!;
    Button _poseToolbarButton=null!,_editPoseShortcut=null!,_poseStartButton=null!,_poseMoveButton=null!,_poseRotateButton=null!;
    Label _poseEditInfo=null!,_posePositionLabel=null!;
    OptionButton _poseJointChoice=null!;
    readonly SpinBox[] _poseRotationFields=new SpinBox[3],_posePositionFields=new SpinBox[3];
    SpinBox _poseHipHeight=null!;
    CheckButton _poseKeepFeet=null!,_poseAnchorZeroToggle=null!;
    LineEdit _poseSaveName=null!;
    Button _poseSaveButton=null!,_poseResetButton=null!,_poseDoneButton=null!,_poseResetJointButton=null!,_poseResetFrameButton=null!,_poseMirrorButton=null!,_poseCopyButton=null!,_posePasteButton=null!;

    bool ShouldAnchorPoseAtZero(Entry? entry)
    {
        if(entry==null)return false;
        if(!_poseAnchorZeroUserSet)return entry.Data.MotionClips.Count>0;
        return _poseAnchorZero;
    }

    static string? FindMirrorBonePartner(string bone,IReadOnlyList<string> allBones)
    {
        var set=new HashSet<string>(allBones,StringComparer.Ordinal);
        string? TrySwap(string candidate)=>candidate!=bone&&set.Contains(candidate)?candidate:null;
        // 1. Left / Right prefix or substring (e.g. LeftHand, FrontLeftLeg, ThighLeft)
        if(bone.Contains("Left",StringComparison.Ordinal))
            if(TrySwap(bone.Replace("Left","Right",StringComparison.Ordinal)) is {} p)return p;
        if(bone.Contains("Right",StringComparison.Ordinal))
            if(TrySwap(bone.Replace("Right","Left",StringComparison.Ordinal)) is {} p)return p;
        // 2. Suffixes: _L / _R, .L / .R, -L / -R, trailing L / R (e.g. FrontLowerLegL <-> FrontLowerLegR)
        foreach(var (a,b) in new[]{("_L","_R"),("_l","_r"),(".L",".R"),(".l",".r"),("-L","-R"),("-l","-r"),("L","R")})
        {
            if(bone.EndsWith(a,StringComparison.Ordinal)&&bone.Length>a.Length)
                if(TrySwap(bone[..^a.Length]+b) is {} p)return p;
            if(bone.EndsWith(b,StringComparison.Ordinal)&&bone.Length>b.Length)
                if(TrySwap(bone[..^b.Length]+a) is {} p)return p;
        }
        // 3. Prefixes: L_ / R_, L. / R., L- / R-
        foreach(var (a,b) in new[]{("L_","R_"),("l_","r_"),("L.","R."),("L-","R-")})
        {
            if(bone.StartsWith(a,StringComparison.Ordinal))
                if(TrySwap(b+bone[a.Length..]) is {} p)return p;
            if(bone.StartsWith(b,StringComparison.Ordinal))
                if(TrySwap(a+bone[b.Length..]) is {} p)return p;
        }
        return null;
    }

    void BuildPoseInspector()
    {
        _posePanel=new VBoxContainer();_posePanel.AddThemeConstantOverride("separation",6);_inspector.AddChild(_posePanel);
        _poseEditInfo=Text("Select a human or animal figure.",11,true);_poseEditInfo.AutowrapMode=TextServer.AutowrapMode.WordSmart;_posePanel.AddChild(_poseEditInfo);
        _poseStartButton=Button("Edit pose",StartPoseEditing);_poseStartButton.TooltipText="Edit a keyed correction above the current motion. Source clips are preserved.";_posePanel.AddChild(_poseStartButton);
        _poseJointChoice=new OptionButton{FitToLongestItem=false,ClipText=true};_poseJointChoice.ItemSelected+=i=>{if(!_refreshing&&i>=0)SelectPoseBone(_poseJointChoice.GetItemMetadata((int)i).AsString());};_posePanel.AddChild(_poseJointChoice);
        _poseMoveButton=Button("Move",()=>SetPoseTool("Move"),true);_poseRotateButton=Button("Rotate",()=>SetPoseTool("Rotate"),true);_posePanel.AddChild(Row(_poseMoveButton,_poseRotateButton));BuildReachInspector();
        _poseKeyJoint=Button("◇ Key joint",()=>CapturePoseCorrectionKey(_poseBone));_poseKeyAll=Button("◆ Key pose",()=>CapturePoseCorrectionKey("All"));_posePanel.AddChild(Row(_poseKeyJoint,_poseKeyAll));
        _poseResetJointButton=Button("↺ Reset joint",ResetSelectedPoseJoint);_poseResetJointButton.TooltipText="Reset only the selected bone's correction back to the source animation at this frame.";
        _poseResetFrameButton=Button("↺ Reset frame",ResetPoseAtCurrentFrame);_poseResetFrameButton.TooltipText="Reset ALL pose corrections to neutral strictly at this frame, keeping other keyframes untouched.";
        _posePanel.AddChild(Row(_poseResetJointButton,_poseResetFrameButton));
        _poseMirrorButton=Button("⇄ Mirror L/R",MirrorSelectedPoseLeftRight);_poseMirrorButton.TooltipText="Mirror pose corrections left-to-right across limbs and spine (humanoids & animals).";
        _poseCopyButton=Button("Copy pose",CopyPoseAtCurrentFrame);_poseCopyButton.TooltipText="Copy the current frame's pose corrections so you can paste them onto another frame.";
        _posePasteButton=Button("Paste pose",PastePoseAtCurrentFrame);_posePasteButton.TooltipText="Paste the copied pose corrections onto the current frame.";
        _posePanel.AddChild(Row(_poseCopyButton,_posePasteButton,_poseMirrorButton));
        var precise=Button("Precise values",()=>_posePreciseBox.Visible=!_posePreciseBox.Visible,true);_posePanel.AddChild(precise);_posePreciseBox=new VBoxContainer{Visible=false};_posePanel.AddChild(_posePreciseBox);
        _posePreciseBox.AddChild(Text("Rotation (local degrees)",11,true));_posePreciseBox.AddChild(PoseVectorFields(_poseRotationFields,-180,180,.1,axis=>EditPoseNumber(()=>{var value=SelectedPoseRotation();value[axis]=(float)_poseRotationFields[axis].Value;UpdatePoseBoneRotation(value);})));
        _posePositionLabel=Text("Target position (world metres)",11,true);_posePreciseBox.AddChild(_posePositionLabel);_posePreciseBox.AddChild(PoseVectorFields(_posePositionFields,-1000,1000,.001,axis=>EditPoseNumber(()=>{var value=SelectedPoseWorldPosition();value[axis]=(float)_posePositionFields[axis].Value;UpdatePoseEffectorWorld(_poseBone,value);})));
        _poseHipHeight=Spin(-1000,1000,.001,1);_poseHipHeight.ValueChanged+=v=>EditPoseNumber(()=>{var actor=(RiggedActor)_selected!.Node;var world=actor.GlobalTransform*actor.GetPoseJointPosition("Hips");world.Y=(float)v;UpdatePoseEffectorWorld("Hips",world);});_posePreciseBox.AddChild(Row(Text("Hip height (m)",11,true),_poseHipHeight));
        _poseKeepFeet=new CheckButton{Text="Keep feet in place",TooltipText="Keep both feet planted when moving the pelvis.",ButtonPressed=true};_poseKeepFeet.Toggled+=v=>_posePinFeet=v;_posePanel.AddChild(_poseKeepFeet);
        _poseAnchorZeroToggle=new CheckButton{Text="Anchor neutral at 0s",TooltipText="When ON (default with motion clips), the first pose edit after 0s inserts a neutral key at 0s so the shot starts unchanged. Turn OFF for static or held pose edits.",ButtonPressed=true};
        _poseAnchorZeroToggle.Toggled+=v=>{if(!_refreshing){_poseAnchorZero=v;_poseAnchorZeroUserSet=true;}};
        _posePanel.AddChild(_poseAnchorZeroToggle);
        _posePanel.AddChild(new HSeparator());_poseSaveName=new LineEdit{PlaceholderText="Pose name"};_posePanel.AddChild(_poseSaveName);
        _poseSaveButton=Button("Save to My poses",()=>{try{SaveCapturedPose(string.IsNullOrWhiteSpace(_poseSaveName.Text)?DefaultPoseName():_poseSaveName.Text);}catch(Exception ex){Error(ex.Message);}});_posePanel.AddChild(_poseSaveButton);
        _poseResetButton=Button("Revert session",ResetManualPoseEdits);_poseResetButton.TooltipText="Revert all pose changes made since opening Edit pose.";_poseDoneButton=Button("Done",()=>{StopPoseEditing();ShowInspectorSection("Object");});_posePanel.AddChild(Row(_poseResetButton,_poseDoneButton));
        UpdatePoseInspector();ShowInspectorSection("Object");
    }
    HBoxContainer PoseVectorFields(SpinBox[] fields,double min,double max,double step,Action<int> change)
    {
        var row=new HBoxContainer();row.AddThemeConstantOverride("separation",3);
        for(int i=0;i<3;i++){int axis=i;var column=new VBoxContainer{SizeFlagsHorizontal=SizeFlags.ExpandFill};column.AddThemeConstantOverride("separation",1);column.AddChild(Text("XYZ"[i].ToString(),10,true));var field=Spin(min,max,step,0);field.CustomMinimumSize=new Vector2(70,0);fields[i]=field;field.ValueChanged+=_=>{if(!_refreshing)change(axis);};column.AddChild(field);row.AddChild(column);}return row;
    }
    static string PoseBoneLabel(string bone)=>bone switch
    {
        "Hips"=>"Pelvis","Spine"=>"Lower spine","LeftLowerArm"=>"Left forearm","RightLowerArm"=>"Right forearm","LeftUpperLeg"=>"Left thigh","RightUpperLeg"=>"Right thigh","LeftLowerLeg"=>"Left knee","RightLowerLeg"=>"Right knee",_=>System.Text.RegularExpressions.Regex.Replace(bone,"(?<!^)([A-Z])"," $1")
    };
    static bool PoseCanMove(string bone)=>bone is "Hips" or "Spine" or "Chest" or "Neck" or "Head" or "LeftShoulder" or "RightShoulder" or "LeftUpperArm" or "RightUpperArm" or "LeftLowerArm" or "RightLowerArm" or "LeftHand" or "RightHand" or "LeftUpperLeg" or "RightUpperLeg" or "LeftLowerLeg" or "RightLowerLeg" or "LeftFoot" or "RightFoot" or "LeftToe" or "RightToe";
    static string DefaultPoseTool(string bone)=>bone is "Hips" or "LeftHand" or "RightHand" or "LeftFoot" or "RightFoot"?"Move":"Rotate";
    void SetPoseTool(string tool)
    {
        if(tool is not ("Move" or "Rotate"))return;_poseTool=tool;UpdatePoseInspector();_poseViewportOverlay?.QueueRedraw();
    }
    void OpenPoseInspector(){ShowInspectorSection("Pose");UpdatePoseInspector();}
    static PoseCorrectionAnimationData CopyPoseCorrections(PoseCorrectionAnimationData data)=>JsonSerializer.Deserialize<PoseCorrectionAnimationData>(JsonSerializer.Serialize(data))!;
    void StartPoseEditing()
    {
        if(_selected?.NativeTrack!=null){StartAnimalPoseEditing();return;}
        if(_selected?.Node is not RiggedActor actor){Status("Select a human figure to edit pose corrections.");return;}
        SetPlaying(false);SetTime(_time);
        if(!_poseEditing||_poseSelectionId!=_selected.Data.Id)
        {
            ReleasePoseViewportDrag();EndPoseGesture();_poseEditing=true;_poseSelectionId=_selected.Data.Id;_poseCorrectionBaseline=CopyPoseCorrections(_selected.Data.PoseCorrections);CapturePropertyPoseBaseline(_selected);
        }
        if(ProjectedActorBounds(_selected).Size.Y<260)
        {
            FrameSelected();var facing=actor.GlobalBasis*actor.AnimatedForward;facing.Y=0;
            if(facing.LengthSquared()>.00001f){_yaw=Mathf.Atan2(facing.X,facing.Z)+.45f;_pitch=.25f;UpdateOrbit();}
        }
        ShowInspectorSection("Pose");UpdatePoseInspector();UpdateSelection();RefreshUnifiedWorkflow();Status("Pose corrections · edit at the playhead to add a key. Existing motion stays active.");
    }
    void StopPoseEditing()
    {
        ReleasePoseViewportDrag();EndPoseGesture();_poseEditing=false;_poseCorrectionBaseline=null;UpdatePoseInspector();UpdateSelection();RefreshUnifiedWorkflow();
    }
    void BeginPoseGesture()
    {
        if(_selected?.NativeTrack!=null){BeginAnimalPoseGesture();return;}
        if(_poseGestureActive)return;if(!_poseEditing)StartPoseEditing();if(!_poseEditing||_selected?.Node is not RiggedActor actor)return;
        SetPlaying(false);PushUndo();SetTime(_time);_poseGestureActive=true;_poseGestureActor=actor;actor.BeginPoseCorrectionEdit();_poseGestureInitial=actor.GetPoseCorrectionEditSnapshot();_poseGestureBones.Clear();_poseGestureRoot=false;
    }
    void EndPoseGesture()
    {
        _animalGestureTrack=null;
        _poseGestureActor?.EndPoseCorrectionEdit();_poseGestureActor=null;_poseGestureInitial=null;_poseGestureActive=false;_poseGestureBones.Clear();_poseGestureRoot=false;UpdatePoseInspector();
    }
    void SelectPoseBone(string bone)
    {
        if(_selected?.NativeTrack is {} native){if(!native.PoseBoneNames.Contains(bone))return;if(_poseBone!=bone){_poseBone=bone;_poseTool=native.IsEndJoint(bone)||native.IsFootEffector(bone)?"Move":"Rotate";}UpdatePoseInspector();return;}
        if(_selected?.Node is not RiggedActor actor||!actor.PoseBoneNames.Contains(bone))return;
        if(_poseBone!=bone){_poseBone=bone;_poseTool=DefaultPoseTool(bone);}UpdatePoseInspector();
    }
    void UpdatePoseEffectorWorld(string bone,Vector3 world)
    {
        if(_selected?.NativeTrack is {} native){native.MovePoseJointWorld(bone,world);CommitAnimalPose();return;}
        if(_selected?.Node is not RiggedActor actor||!PoseCanMove(bone))return;
        var local=actor.GlobalTransform.AffineInverse()*world;
        if(bone=="Hips")actor.MovePosePelvis(actor.GetPoseRootOffset()+local-actor.GetPoseJointPosition("Hips"),_posePinFeet);else actor.MovePoseJoint(bone,local);
        CommitEditedPose();
    }
    void UpdatePoseBoneRotation(Vector3 degrees)
    {
        if(_selected?.NativeTrack is {} native){native.SetPoseBoneRotationDegrees(_poseBone,degrees);CommitAnimalPose();return;}
        if(_selected?.Node is not RiggedActor actor)return;actor.SetPoseBoneRotationDegrees(_poseBone,degrees);CommitEditedPose();
    }
    void CommitEditedPose()
    {
        if(_selected?.Node is not RiggedActor actor||!_poseBaseSnapshots.TryGetValue(_selected.Data.Id,out var source))return;
        var edited=actor.GetPoseCorrectionEditSnapshot();var initial=_poseGestureInitial??source;
        foreach(string bone in PoseCorrectionRuntime.ChangedBones(initial,edited))_poseGestureBones.Add(bone);
        _poseGestureRoot|=PoseCorrectionRuntime.RootChanged(initial,edited);
        PoseCorrectionRuntime.WriteDifferences(_selected.Data.PoseCorrections,source,edited,_time,_poseGestureBones,_poseGestureRoot,addIdentityAtZero:ShouldAnchorPoseAtZero(_selected));
        SyncPropertyPoseEdits(_selected,_poseGestureBones,_poseGestureRoot);
        SetTime(_time);RefreshTimelineSize();UpdatePoseInspector();
    }
    void CapturePoseCorrectionKey(string channel)
    {
        if(_selected?.NativeTrack!=null){CaptureAnimalPoseCorrectionKey(channel);return;}
        if(_selected?.Node is not RiggedActor actor)return;ReleasePoseViewportDrag();EndPoseGesture();SetTime(_time);
        if(!_poseBaseSnapshots.TryGetValue(_selected.Data.Id,out var source))return;PushUndo();var displayed=actor.CaptureEvaluatedPose();
        var bones=channel=="All"?actor.PoseBoneNames:channel=="Root"?Array.Empty<string>():new[]{channel};
        bool anchorZero=ShouldAnchorPoseAtZero(_selected);
        PoseCorrectionRuntime.WriteDifferences(_selected.Data.PoseCorrections,source,displayed,_time,bones,false,addIdentityAtZero:anchorZero);
        if(channel is "All" or "Root")
        {
            var keys=_selected.Data.PoseCorrections.Root;if(anchorZero&&keys.Count==0&&_time>0)TransformLayerRuntime.Upsert(keys,0,Vector3.Zero);
            TransformLayerRuntime.Upsert(keys,_time,PoseCorrectionRuntime.RootValue(displayed)-PoseCorrectionRuntime.RootValue(source));
        }
        SyncPropertyPoseEdits(_selected,bones,channel is "All" or "Root");
        SetTime(_time);RefreshTimelineSize();UpdatePoseInspector();Status("Pose correction key added at "+_time.ToString("0.###")+" s.");
    }
    void EditPoseNumber(Action update)
    {
        if(_refreshing||!_poseEditing||(_selected?.Node is not RiggedActor&&_selected?.NativeTrack==null))return;
        bool own=!_poseGestureActive;try{if(own)BeginPoseGesture();update();}catch(Exception ex){Error(ex.Message);}finally{if(own)EndPoseGesture();}
    }
    void ResetSelectedPoseJoint()
    {
        if(_selected==null||(_selected.Node is not RiggedActor&&_selected.NativeTrack==null))return;
        ReleasePoseViewportDrag();EndPoseGesture();
        PushUndo();
        _selected.Data.PoseCorrections.Bones??=new(StringComparer.Ordinal);
        if(!_selected.Data.PoseCorrections.Bones.TryGetValue(_poseBone,out var keys))
            _selected.Data.PoseCorrections.Bones[_poseBone]=keys=new();
        PoseCorrectionRuntime.UpsertRotation(keys,_time,Quaternion.Identity);
        bool resetRoot=_poseBone=="Hips";
        if(resetRoot)TransformLayerRuntime.Upsert(_selected.Data.PoseCorrections.Root,_time,Vector3.Zero);
        SyncPropertyPoseEdits(_selected,new[]{_poseBone},resetRoot);
        SetTime(_time);RefreshTimelineSize();UpdatePoseInspector();
        Status($"Reset {PoseBoneLabel(_poseBone)} to source pose at {_time:0.##} s.");
    }
    internal void ResetPoseAtCurrentFrame()
    {
        if(_selected==null||(_selected.Node is not RiggedActor&&_selected.NativeTrack==null))return;
        IReadOnlyList<string> allBones=_selected.Node is RiggedActor actor?actor.PoseBoneNames:_selected.NativeTrack!.PoseBoneNames;
        ReleasePoseViewportDrag();EndPoseGesture();
        PushUndo();
        var data=_selected.Data.PoseCorrections;
        data.Bones??=new(StringComparer.Ordinal);
        var touched=new List<string>();
        foreach(string bone in allBones)
        {
            if(data.Bones.TryGetValue(bone,out var keys)&&keys.Count>0)
            {
                PoseCorrectionRuntime.UpsertRotation(keys,_time,Quaternion.Identity);
                touched.Add(bone);
            }
        }
        bool hadRoot=data.Root.Count>0;
        if(hadRoot)TransformLayerRuntime.Upsert(data.Root,_time,Vector3.Zero);
        if(touched.Count==0&&!hadRoot){Status("Pose is already neutral at this frame.");return;}
        SyncPropertyPoseEdits(_selected,touched,hadRoot);
        SetTime(_time);RefreshTimelineSize();UpdatePoseInspector();
        Status($"Reset {touched.Count} bone(s) to neutral strictly at {_time:0.##} s.");
    }
    string CurrentPoseRigSignature(Entry entry)
        =>entry.Node is RiggedActor?"human":"animal:"+(string.IsNullOrEmpty(entry.Data.LibraryModelId)?entry.NativeTrack?.RootBoneName??"":entry.Data.LibraryModelId);
    internal void CopyPoseAtCurrentFrame()
    {
        if(_selected==null||(_selected.Node is not RiggedActor&&_selected.NativeTrack==null))return;
        IReadOnlyList<string> allBones=_selected.Node is RiggedActor actor?actor.PoseBoneNames:_selected.NativeTrack!.PoseBoneNames;
        var data=_selected.Data.PoseCorrections;
        var clip=new PoseFrameClipboard{RigSignature=CurrentPoseRigSignature(_selected),TrueSides=_selected.Data.TrueSides};
        foreach(string bone in allBones)
        {
            var q=data.Bones.TryGetValue(bone,out var list)?PoseCorrectionRuntime.EvaluateRotation(list,_time):Quaternion.Identity;
            clip.BoneDeltas[bone]=PoseCorrectionRuntime.Values(q);
        }
        if(_selected.Node is RiggedActor)
            clip.RootDelta=Array3(PoseCorrectionRuntime.EvaluateRoot(data,_time));
        _poseClipboard=clip;
        UpdatePoseInspector();
        Status($"Copied pose at {_time:0.##} s ({clip.BoneDeltas.Count} joints). Scrub to another frame and click Paste pose.");
    }
    internal void PastePoseAtCurrentFrame()
    {
        if(_selected==null||(_selected.Node is not RiggedActor&&_selected.NativeTrack==null))return;
        if(_poseClipboard==null){Status("Copy a pose first before pasting.");return;}
        if(_poseClipboard.RigSignature!=CurrentPoseRigSignature(_selected))
        {
            Status("Copied pose belongs to a different rig type and cannot be pasted here.");
            return;
        }
        IReadOnlyList<string> allBones=_selected.Node is RiggedActor actor?actor.PoseBoneNames:_selected.NativeTrack!.PoseBoneNames;
        ReleasePoseViewportDrag();EndPoseGesture();
        PushUndo();
        var data=_selected.Data.PoseCorrections;
        data.Bones??=new(StringComparer.Ordinal);
        static bool IsIdentity(Quaternion q)=>Math.Abs(q.W)>.99999f&&q.X*q.X+q.Y*q.Y+q.Z*q.Z<1e-8f;
        var touched=new List<string>();
        foreach(string bone in allBones)
        {
            if(!_poseClipboard.BoneDeltas.TryGetValue(bone,out var raw))continue;
            var q=PoseCorrectionRuntime.ReadRotation(_poseClipboard.TrueSides==_selected.Data.TrueSides?raw:StaticPoseData.SwapSides(raw));
            bool alreadyHas=data.Bones.TryGetValue(bone,out var list)&&list.Count>0;
            if(!alreadyHas&&IsIdentity(q))continue;
            if(!data.Bones.TryGetValue(bone,out var keys))data.Bones[bone]=keys=new();
            PoseCorrectionRuntime.UpsertRotation(keys,_time,q);
            touched.Add(bone);
        }
        bool wroteRoot=false;
        if(_selected.Node is RiggedActor&&_poseClipboard.RootDelta!=null)
        {
            var r=Vector(_poseClipboard.RootDelta);if(_poseClipboard.TrueSides!=_selected.Data.TrueSides)r.X=-r.X;
            if(r.LengthSquared()>1e-8f||data.Root.Count>0)
            {
                TransformLayerRuntime.Upsert(data.Root,_time,r);
                wroteRoot=true;
            }
        }
        SyncPropertyPoseEdits(_selected,touched,wroteRoot);
        SetTime(_time);RefreshTimelineSize();UpdatePoseInspector();
        Status($"Pasted pose onto {_time:0.##} s ({touched.Count} joints).");
    }
    void MirrorSelectedPoseLeftRight()
    {
        if(_selected==null||(_selected.Node is not RiggedActor&&_selected.NativeTrack==null))
        {
            Status("Select a humanoid or animal rig to mirror its pose.");
            return;
        }
        IReadOnlyList<string> allBones=_selected.Node is RiggedActor actor?actor.PoseBoneNames:_selected.NativeTrack!.PoseBoneNames;
        ReleasePoseViewportDrag();EndPoseGesture();
        PushUndo();
        var data=_selected.Data.PoseCorrections;
        data.Bones??=new(StringComparer.Ordinal);
        static Quaternion MirrorQuat(Quaternion q)=>new Quaternion(q.X,-q.Y,-q.Z,q.W).Normalized();
        static bool IsIdentity(Quaternion q)=>Math.Abs(q.W)>.99999f&&q.X*q.X+q.Y*q.Y+q.Z*q.Z<1e-8f;
        var current=new Dictionary<string,Quaternion>(StringComparer.Ordinal);
        foreach(string bone in allBones)
            current[bone]=data.Bones.TryGetValue(bone,out var list)?PoseCorrectionRuntime.EvaluateRotation(list,_time):Quaternion.Identity;
        bool anchorZero=ShouldAnchorPoseAtZero(_selected);
        var touched=new List<string>();
        foreach(string bone in allBones)
        {
            string? partner=FindMirrorBonePartner(bone,allBones);
            Quaternion next=partner!=null&&current.TryGetValue(partner,out var pq)
                ? MirrorQuat(pq)
                : MirrorQuat(current[bone]);
            if(IsIdentity(current[bone])&&IsIdentity(next))continue;
            if(!data.Bones.TryGetValue(bone,out var keys))data.Bones[bone]=keys=new();
            if(anchorZero&&_time>PoseCorrectionRuntime.TimeTolerance&&keys.Count==0)PoseCorrectionRuntime.UpsertRotation(keys,0,Quaternion.Identity);
            PoseCorrectionRuntime.UpsertRotation(keys,_time,next);
            touched.Add(bone);
        }
        if(touched.Count==0){Status("No pose corrections to mirror at this frame.");return;}
        SyncPropertyPoseEdits(_selected,touched,false);
        SetTime(_time);RefreshTimelineSize();UpdatePoseInspector();
        Status($"Mirrored {touched.Count} pose joints left ↔ right at {_time:0.##} s.");
    }
    void ResetManualPoseEdits()
    {
        if((_selected?.Node is not RiggedActor&&_selected?.NativeTrack==null)||_poseCorrectionBaseline==null)return;ReleasePoseViewportDrag();EndPoseGesture();PushUndo();_selected!.Data.PoseCorrections=CopyPoseCorrections(_poseCorrectionBaseline);RestorePropertyPoseBaseline(_selected);SetTime(_time);RefreshTimelineSize();
    }
    void SyncPoseEditorSelection()
    {
        if(_poseEditing&&(_selected?.Data.Id!=_poseSelectionId||(_selected?.Node is not RiggedActor&&_selected?.NativeTrack==null))){ReleasePoseViewportDrag();EndPoseGesture();_poseEditing=false;_poseCorrectionBaseline=null;}
        UpdatePoseInspector();
    }
    void RestorePoseEditorSelection(string? id)
    {
        if(id==null)return;var entry=_entries.FirstOrDefault(e=>e.Data.Id==id&&(e.Node is RiggedActor||e.NativeTrack!=null));if(entry==null)return;Select(entry);_poseEditing=true;_poseSelectionId=id;_poseCorrectionBaseline=CopyPoseCorrections(entry.Data.PoseCorrections);CapturePropertyPoseBaseline(entry);OpenPoseInspector();
    }
    void UpdatePoseInspector()
    {
        if(_selected?.NativeTrack!=null&&_posePanel!=null){UpdateAnimalPoseInspector();return;}
        if(_posePanel==null)return;bool old=_refreshing;_refreshing=true;
        var actor=_selected?.Node as RiggedActor;bool human=actor!=null;
        _poseHipHeight.GetParent<Control>().Visible=true;_poseKeepFeet.Visible=true;UpdateReachInspector();
        if(human&&!actor!.PoseBoneNames.Contains(_poseBone))_poseBone="Head";
        _poseToolbarButton.Disabled=!human;_poseToolbarButton.ButtonPressed=_poseEditing&&human;_editPoseShortcut.Visible=human&&_inspectorSection=="Object";
        _poseStartButton.Visible=human&&!_poseEditing;_poseEditInfo.Text=!human?"Select a prepared human figure.":_poseEditing?"Edits add correction keys at the playhead. Existing motion stays active.":actor!.MotionTrackClipCount>0?"Adjust this motion with an additive pose correction.":"Edit this figure's head, body, arms and legs.";
        if(human&&(_poseJointChoice.ItemCount!=actor!.PoseBoneNames.Count||Enumerable.Range(0,_poseJointChoice.ItemCount).Any(i=>_poseJointChoice.GetItemMetadata(i).AsString()!=actor.PoseBoneNames[i]))){_poseJointChoice.Clear();foreach(string bone in actor.PoseBoneNames){_poseJointChoice.AddItem(PoseBoneLabel(bone));_poseJointChoice.SetItemMetadata(_poseJointChoice.ItemCount-1,bone);}}
        Vector3 rotation=Vector3.Zero,position=Vector3.Zero;float hip=0;
        if(human)
        {
            for(int i=0;i<_poseJointChoice.ItemCount;i++)if(_poseJointChoice.GetItemMetadata(i).AsString()==_poseBone)_poseJointChoice.Select(i);
            rotation=actor!.GetPoseBoneRotationDegrees(_poseBone);position=actor.GlobalTransform*actor.GetPoseJointPosition(_poseBone);hip=(actor.GlobalTransform*actor.GetPoseJointPosition("Hips")).Y;
            if(_poseNameEntryId!=_selected!.Data.Id){_poseNameEntryId=_selected.Data.Id;_poseSaveName.Text=_selected.Data.StaticPose?.Name??_selected.Data.Name+" pose";}
        }
        bool editable=human&&_poseEditing;
        for(int i=0;i<3;i++){_poseRotationFields[i].Value=rotation[i];_poseRotationFields[i].Editable=editable;_posePositionFields[i].Value=position[i];_posePositionFields[i].Editable=editable&&PoseCanMove(_poseBone);}
        _poseHipHeight.Value=hip;_poseHipHeight.Editable=editable;_poseKeepFeet.Disabled=!editable;_poseKeepFeet.ButtonPressed=_posePinFeet;
        _poseAnchorZeroToggle.Disabled=!human;_poseAnchorZeroToggle.ButtonPressed=ShouldAnchorPoseAtZero(_selected);
        _poseJointChoice.Disabled=!human;_poseMoveButton.Disabled=!editable||!PoseCanMove(_poseBone);_poseRotateButton.Disabled=!editable;_poseMoveButton.ButtonPressed=EffectivePoseTool=="Move";_poseRotateButton.ButtonPressed=EffectivePoseTool=="Rotate";
        _poseKeyJoint.Disabled=!human;_poseKeyAll.Disabled=!human;_poseResetJointButton.Disabled=!editable;_poseResetFrameButton.Disabled=!editable;_poseMirrorButton.Disabled=!editable;_poseCopyButton.Disabled=!human;_posePasteButton.Disabled=!human||_poseClipboard==null||(_selected!=null&&_poseClipboard.RigSignature!=CurrentPoseRigSignature(_selected));_poseKeyJoint.Text=human&&PoseCorrectionTimes(_selected!,_poseBone).Any(t=>Math.Abs(t-_time)<.5/_fps)?"◆ Key joint":"◇ Key joint";_poseSaveButton.Disabled=!human;_poseResetButton.Disabled=!editable;_poseDoneButton.Disabled=!editable;_refreshing=old;
    }
}
