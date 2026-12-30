using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    static readonly JsonSerializerOptions ChangeJson=CreateChangeJson();
    bool _projectDirty=>_documentStore.IsDirty;
    int _dirtyTrackingSuspended{get=>_documentStore.DirtyTrackingSuspended;set=>_documentStore.DirtyTrackingSuspended=value;}
    bool _projectTransitionActive;
    double _dirtyPollTime;
    ConfirmationDialog? _unsavedDialog;
    Button? _unsavedDiscard;
    Action? _pendingProjectAction;

    static JsonSerializerOptions CreateChangeJson()
    {
        var resolver=new DefaultJsonTypeInfoResolver();
        // SnapshotObject persists the selected animation instead of this cached source field.
        resolver.Modifiers.Add(info=>{if(info.Type==typeof(ObjectData))foreach(var property in info.Properties)if(property.Name==nameof(ObjectData.ModelAnimation))property.ShouldSerialize=(_,_)=>false;});
        return new(){TypeInfoResolver=resolver};
    }
    string ProjectContentHash()
    {
        // Godot vectors are fields rather than properties. Arrays match persisted XYZ values.
        var serializable=new{fps=_fps,duration=_duration,setup=_projectSetup,workArea=_workArea,shots=_shots,states=_states,stateChanges=_stateChanges,checks=_checks.Select(c=>new{c.Id,c.Name,c.CameraId,c.StateId,c.Start,c.End,c.Expect,c.Points,c.AllowedBlockers}),sounds=_sounds,folders=_folders.Select(f=>new{f.Id,f.Name,f.ParentId,f.Section,f.Hidden,f.Locked}),scene=_sceneSettings,sceneAnimation=_sceneAnimation,directional=StudioKeyBase,
            objects=_entries.Select(e=>new{data=e.Data,animation=e.OwnAnimation}),
            cameras=_cameras.Select(c=>new{c.Id,c.Name,c.FolderId,c.ShowLabel,c.Reference,c.Optics,c.Tracking,c.Movement,c.PropertyAnimation,position=Array3(c.BasePosition),rotation=Array3(c.BaseRotation),scale=Array3(c.BaseScale),positionCorrection=Array3(c.PositionCorrection),rotationCorrection=Array3(c.RotationCorrection),c.BaseLens,c.Animation,c.LensKeys})};
        // The camera in view is saved with the project, but looking through another one does not change the scene.
        return ProjectDocumentStore.ComputeSha256Hex(JsonSerializer.SerializeToUtf8Bytes(serializable,ChangeJson))+"|"+ActiveCameraId+"|"+_workingStateId;
    }
    void MarkProjectClean(string? fileText=null){_documentStore.MarkClean(_projectPath,ProjectContentHash(),fileText);ClearRecoverySnapshot();RememberRecentProject();}
    void SetProjectDirty(bool dirty)=>_documentStore.SetDirty(dirty);
    void RefreshProjectDirtyState()=>_documentStore.RefreshDirty(_projectPath,ProjectContentHash);
    void PollProjectDirtyState(double delta)
    {
        if(_aiBusy||_exportBusy||_playing||_dirtyTrackingSuspended>0)return;
        _dirtyPollTime+=delta;if(_dirtyPollTime<1.0)return;_dirtyPollTime=0;RefreshProjectDirtyState();
    }
    void InitializeProjectProtection()
    {
        GetTree().AutoAcceptQuit=false;GetWindow().CloseRequested+=RequestProjectClose;MarkProjectClean();
    }
    void RequestProjectClose()=>RequestProjectTransition(()=>GetTree().Quit(),"closing GoPrevis");
    void RequestProjectTransition(Action action,string description)=>RunSafeAsync(()=>RequestProjectTransitionAsync(action,description),"Project transition");
    async Task RequestProjectTransitionAsync(Action action,string description)
    {
        if(_projectTransitionActive)return;_projectTransitionActive=true;
        try
        {
            if(_aiBusy||_exportBusy)
            {
                _aiCancellation?.Cancel();_exportCancellation?.Cancel();
                while(_aiBusy||_exportBusy)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            }
            ReleasePoseViewportDrag();ReleaseObjectGizmoDrag();EndArrangeDrag();StopHistoryPlayback();_rightDown=false;_middleDown=false;
            if(GetViewport().GuiGetFocusOwner() is LineEdit edit&&_inspector.IsAncestorOf(edit))
                if(edit!=_name||edit.Text.Trim()!=(_selectedCamera?.Name??_selected?.Data.Name))edit.EmitSignal(LineEdit.SignalName.TextSubmitted,edit.Text);
            GetViewport().GuiReleaseFocus();
            // An exclusive child (for example AI Director) must release the main window first.
            foreach(var dialog in Descendants(this).OfType<Window>().Where(w=>w.Visible).Reverse())dialog.Hide();
            _fileAction=null;_fileCancelled=null;
            RefreshProjectDirtyState();_pendingProjectAction=action;
            if(!_projectDirty){CompleteProjectTransition();return;}
            if(_unsavedDialog==null)
            {
                _unsavedDialog=new ConfirmationDialog{Title="Unsaved changes",Exclusive=true,Transient=true,WrapControls=false,DialogHideOnOk=false};AddChild(_unsavedDialog);
                _unsavedDialog.GetOkButton().Text="Save";_unsavedDialog.GetCancelButton().Text="Cancel";_unsavedDiscard=_unsavedDialog.AddButton("Discard",false,"discard");
                _unsavedDialog.Confirmed+=SaveBeforeProjectTransition;_unsavedDialog.Canceled+=CancelProjectTransition;
                _unsavedDialog.CustomAction+=name=>{if(name=="discard")CompleteProjectTransition();};
            }
            _unsavedDialog.DialogText="Save changes to \""+ProjectDisplayName+"\" before "+description+"?";_unsavedDialog.PopupCentered(new Vector2I(520,180));
        }
        catch(Exception error){CancelProjectTransition();Error(error.Message);}
    }
    void CompleteProjectTransition()
    {
        _unsavedDialog?.Hide();var action=_pendingProjectAction;_pendingProjectAction=null;_projectTransitionActive=false;
        try{action?.Invoke();}catch(Exception error){RefreshProjectDirtyState();Error(error.Message);}
    }
    void CancelProjectTransition()
    {_unsavedDialog?.Hide();_pendingProjectAction=null;_projectTransitionActive=false;}
    void SaveBeforeProjectTransition()
    {
        _unsavedDialog!.Hide();
        if(_projectPath==""){ChooseProjectSaveAs(SavePendingProjectTo,CancelProjectTransition);return;}
        try{SavePendingProjectTo(_projectPath);}catch(Exception error){Error(error.Message);}
    }
    void SavePendingProjectTo(string path)
    {try{SaveTo(path);CompleteProjectTransition();}catch{CancelProjectTransition();throw;}}
}
