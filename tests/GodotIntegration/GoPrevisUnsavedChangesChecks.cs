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
    async Task RunUnsavedChangesChecksAndQuit()
    {try{await RunUnsavedChangesChecks();GetTree().Quit(0);}catch(Exception error){GD.PushError("UNSAVED_CHANGES_FAILED "+error);GetTree().Quit(1);}}
    public async Task RunUnsavedChangesChecks()
    {
        string folder=Path.GetFullPath(ProjectSettings.GlobalizePath("res://output/unsaved-changes-checks/run-"+Guid.NewGuid().ToString("N")[..10]));Directory.CreateDirectory(folder);
        int checks=0;bool passed=false;string? failure=null;var observations=new List<object>();
        void Check(bool value,string message){Require(value,"Unsaved changes: "+message);checks++;observations.Add(new{message,passed=value});GD.Print("PASS Unsaved changes: "+message);}
        async Task Settle(){for(int i=0;i<5;i++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);}
        void Edit(){PushUndo();_entries[0].Data.Position[0]+=.7f;SetTime(_time);RefreshProjectDirtyState();}
        void Choose(string path)=>_fileDialog.EmitSignal(FileDialog.SignalName.FileSelected,path);
        void Cancel()=>_unsavedDialog!.GetCancelButton().EmitSignal(BaseButton.SignalName.Pressed);
        void Save()=>_unsavedDialog!.GetOkButton().EmitSignal(BaseButton.SignalName.Pressed);
        void Discard()=>_unsavedDiscard!.EmitSignal(BaseButton.SignalName.Pressed);
        async Task Screenshot(string name){await Settle();if(DisplayServer.GetName()!="headless"){await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);GetViewport().GetTexture().GetImage().SavePng(Path.Combine(folder,name));}}
        try
        {
            Check(!GetTree().AutoAcceptQuit&&!_projectDirty&&_projectNameLabel!.Text=="Untitled","native auto-quit is disabled and the untouched starter is clean");
            string first=Path.Combine(folder,"Unsaved shot.goprevis"),second=Path.Combine(folder,"Other shot.goprevis");SaveTo(first);
            for(int i=0;i<9;i++)SetTime(_duration*i/9);Select(_entries[0]);FrameSelected();RefreshProjectDirtyState();
            Check(!_projectDirty&&!_projectNameLabel!.Text.EndsWith(" *",StringComparison.Ordinal),"scrubbing and working-view navigation do not mark an animated project dirty");
            Edit();Check(_projectDirty&&_projectNameLabel!.Text=="Unsaved shot *"&&GetWindow().Title.Contains(" — Unsaved shot * —",StringComparison.Ordinal),"an object edit adds the star to both header and native title");
            Undo();Check(!_projectDirty&&_projectNameLabel!.Text=="Unsaved shot","Undo to the saved content removes the star");Redo();Check(_projectDirty,"Redo restores the dirty state");
            SaveProject();Check(!_projectDirty&&_projectNameLabel!.Text=="Unsaved shot","successful Save removes the star");
            var camera=_cameras[0];float lens=camera.BaseLens;camera.BaseLens+=1;RefreshProjectDirtyState();Check(_projectDirty,"camera lens changes are included in the saved-content comparison");camera.BaseLens=lens;RefreshProjectDirtyState();Check(!_projectDirty,"restoring the original value clears the star without relying on history counts");
            _entries[0].Data.PoseCorrections.Bones["Head"]=new(){new(){Time=1,Rotation=new[]{0f,.1f,0f,.9949874f}}};RefreshProjectDirtyState();Check(_projectDirty,"additive pose keys participate in dirty tracking");LoadProjectFromPath(first);
            PropertyCurveRuntime.Upsert(_cameras[0].PropertyAnimation.Channels["Lens"]=new(),1,42);RefreshProjectDirtyState();Check(_projectDirty,"schema-14 camera property curves participate in dirty tracking");_cameras[0].PropertyAnimation.Channels.Clear();RefreshProjectDirtyState();Check(!_projectDirty,"clearing camera property curves restores clean state");
            PropertyCurveRuntime.Upsert(_sceneAnimation.Channels["Scene.Brightness"]=new(),1,1.4);RefreshProjectDirtyState();Check(_projectDirty,"schema-14 scene property curves participate in dirty tracking");_sceneAnimation.Channels.Clear();RefreshProjectDirtyState();Check(!_projectDirty,"clearing scene property curves restores clean state");
            var savedCorr=_cameras[0].PositionCorrection;_cameras[0].PositionCorrection=new Vector3(.5f,0,0);RefreshProjectDirtyState();Check(_projectDirty,"camera position corrections participate in dirty tracking");_cameras[0].PositionCorrection=savedCorr;RefreshProjectDirtyState();Check(!_projectDirty,"restoring camera position correction clears dirty state");
            string animatedLight=Path.Combine(folder,"Animated light.goprevis");var keyCurve=new ScalarAnimationCurve{Discrete=true};PropertyCurveRuntime.Upsert(keyCurve,0,1);PropertyCurveRuntime.Upsert(keyCurve,2,0);_sceneAnimation.Channels["Scene.StudioKeyEnabled"]=keyCurve;SaveTo(animatedLight);SetTime(0);SetTime(2.5);RefreshProjectDirtyState();Check(!_projectDirty,"scrubbing an animated studio key-light channel does not cause false dirty state");LoadProjectFromPath(first);
            double duration=_duration;_duration+=1;RefreshProjectDirtyState();Check(_projectDirty,"project duration edits are detected even without an Undo push");_duration=duration;RefreshProjectDirtyState();
            int transitions=0;RequestProjectTransition(()=>transitions++,"opening another project");Check(transitions==1&&!_projectTransitionActive,"a clean project continues without an unnecessary prompt");
            Edit();RequestProjectTransition(()=>transitions++,"closing GoPrevis");await Settle();
            Check(_unsavedDialog?.Visible==true&&_unsavedDialog.GetOkButton().Text=="Save"&&_unsavedDialog.GetCancelButton().Text=="Cancel"&&_unsavedDiscard?.Text=="Discard","the real English modal offers Save, Discard and Cancel");
            await Screenshot("unsaved-dialog.png");string modified=ProjectContentHash();Cancel();
            Check(transitions==1&&!_projectTransitionActive&&_projectDirty&&ProjectContentHash()==modified,"Cancel keeps the edited scene and aborts the requested action");
            await Settle();GetWindow().EmitSignal(Window.SignalName.CloseRequested);await Settle();GD.Print("CLOSE_GUARD visible="+_unsavedDialog!.Visible+" pending="+_projectTransitionActive+" dirty="+_projectDirty);Check(_unsavedDialog!.Visible&&_projectTransitionActive,"the actual native close signal opens the protection dialog instead of quitting");Cancel();await Settle();
            RequestProjectTransition(()=>transitions++,"closing GoPrevis");Save();
            Check(transitions==2&&!_projectDirty&&!_projectTransitionActive&&JsonSerializer.Deserialize<ProjectData>(File.ReadAllText(first))!.Objects[0].Position[0]==_entries[0].Data.Position[0],"Save writes the edited project before continuing the requested action");
            Edit();byte[] beforeDiscard=File.ReadAllBytes(first);RequestProjectTransition(()=>transitions++,"opening another project");Discard();
            Check(transitions==3&&beforeDiscard.SequenceEqual(File.ReadAllBytes(first)),"Discard continues without writing the unsaved edits to disk");
            string blocker=Path.Combine(folder,"blocked");File.WriteAllText(blocker,"fixture");RequestProjectTransition(()=>transitions++,"closing GoPrevis");_unsavedDialog!.Hide();bool rejected=false;try{SavePendingProjectTo(Path.Combine(blocker,"Failed save"));}catch(IOException){rejected=true;}
            Check(rejected&&transitions==3&&!_projectTransitionActive&&_projectDirty,"a failed save aborts the action and preserves dirty content");
            LoadProjectFromPath(first);AddObject("box",Vector3.Zero,"Only in other project");SaveTo(second);LoadProjectFromPath(first);Edit();string beforeOpen=ProjectContentHash();
            OpenProject();Choose(second);await Settle();Cancel();Check(ProjectContentHash()==beforeOpen&&Path.GetFullPath(_projectPath)==first,"cancelling Open's unsaved prompt preserves the original project");
            OpenProject();Choose(second);await Settle();Discard();
            Check(Path.GetFullPath(_projectPath)==second&&!_projectDirty&&_entries.Any(e=>e.Data.Name=="Only in other project"),"Discard then Open loads the selected file and establishes its clean state");
            Undo();Check(_projectDirty&&Path.GetFullPath(_projectPath)==first,"Undo across an Open restores the previous project's unsaved content and star");Redo();Check(!_projectDirty&&Path.GetFullPath(_projectPath)==second,"Redo across Open restores the clean target without a false star");
            NewScene();Check(_entries.Count==0&&!_projectDirty&&_projectNameLabel!.Text=="Untitled","a new empty scene begins clean");AddObject("box",Vector3.Zero,"Untitled edit");NewScene();await Settle();
            Check(_unsavedDialog!.Visible&&_entries.Count==1,"New scene also protects unsaved edits");Save();await Settle();
            Check(_fileDialog.Visible&&_projectTransitionActive,"saving an untitled project opens Save As before continuing");_fileDialog.GetCancelButton().EmitSignal(BaseButton.SignalName.Pressed);await Settle();
            Check(!_projectTransitionActive&&_entries.Count==1&&_projectPath==""&&_projectDirty,"cancelling Save As also cancels the pending New scene");
            NewScene();await Settle();Save();await Settle();string untitled=Path.Combine(folder,"Saved before new.goprevis");Choose(untitled);await Settle();
            Check(File.Exists(untitled)&&JsonSerializer.Deserialize<ProjectData>(File.ReadAllText(untitled))!.Objects.Single().Name=="Untitled edit"&&_entries.Count==0&&!_projectDirty,"untitled Save completes before the pending New scene clears the editor");
            LoadProjectFromPath(first);Edit();RequestProjectTransition(()=>transitions++,"opening another project");RequestProjectTransition(()=>transitions+=100,"closing GoPrevis");Discard();Check(transitions==4,"repeated close/open requests cannot execute duplicate pending actions");
            if(!OS.HasFeature("editor"))Check(!DirAccess.GetDirectoriesAt("res://").Any(d=>d.EndsWith(".assets",StringComparison.OrdinalIgnoreCase))&&!DirAccess.GetFilesAt("res://").Any(f=>f.EndsWith(".goprevis",StringComparison.OrdinalIgnoreCase)),"portable resources exclude user-saved projects and adjacent asset folders");
            LoadProjectFromPath(first);string clean=ProjectContentHash();
            if(DisplayServer.GetName()!="headless")await PreviewAiPlan(AiFixturePlan(),true,System.Threading.CancellationToken.None);
            else
            {
                var beforeRehearsal=Snapshot();string savedPath=_projectPath;double savedTime=_time;var savedUndo=_undo.ToArray();var savedRedo=_redo.ToArray();_dirtyTrackingSuspended++;
                try{await ApplyAiPlan(AiFixturePlan(),true,System.Threading.CancellationToken.None);}
                finally{Restore(beforeRehearsal,"");_projectPath=savedPath;SetTime(savedTime);_undo.Clear();_redo.Clear();foreach(var item in savedUndo.Reverse())_undo.Push(item);foreach(var item in savedRedo.Reverse())_redo.Push(item);_dirtyTrackingSuspended--;RefreshProjectDirtyState();}
            }
            Check(!_projectDirty&&ProjectContentHash()==clean,"temporary AI rehearsal restores the clean project without a false unsaved star");
            Edit();OpenAiDirector();await Settle();RequestProjectTransition(()=>transitions++,"closing GoPrevis");await Settle();
            Check(_unsavedDialog!.Visible&&!_aiDialog!.Visible,"the save prompt can open even when AI Director was an exclusive child window");Cancel();await Settle();
            LoadProjectFromPath(first);Select(_entries[0]);await Settle();_name.GrabFocus();_name.Text="Pending inspector rename";RequestProjectTransition(()=>transitions++,"closing GoPrevis");await Settle();
            Check(_unsavedDialog!.Visible&&_projectDirty&&_entries[0].Data.Name=="Pending inspector rename","a pending inspector name is committed before checking whether it needs saving");Cancel();
            // Crash recovery beside another editor. A diagnostic run has recovery switched off, so these checks point it at a folder of their own.
            string recoveryFolder=Path.Combine(folder,"recovery");void Recover()=>_recoveryDialog!.GetOkButton().EmitSignal(BaseButton.SignalName.Pressed);void DiscardSnapshot()=>_recoveryDialog!.GetCancelButton().EmitSignal(BaseButton.SignalName.Pressed);
            bool RecoveryFolderEmpty()=>!Directory.Exists(recoveryFolder)||!Directory.EnumerateFileSystemEntries(recoveryFolder).Any();
            LoadProjectFromPath(first);UseRecoveryFolder(recoveryFolder);_recovery!.IntervalSeconds=1;
            var otherEditor=RecoveryService.ForRunningEditor(recoveryFolder);var otherScene=Snapshot();otherScene.Duration=_duration+3;otherEditor.SaveRecovery(otherScene,second,7);
            OfferCrashRecoveryIfPresent();await Settle();
            Check(_recoveryDialog==null&&otherEditor.HasRecovery,"a starting editor does not offer the recovery snapshot of an editor that is still running");
            Edit();PollAutoSave(2);
            Check(_recovery.HasRecovery&&_recovery.SnapshotPath!=otherEditor.SnapshotPath&&otherEditor.LoadRecovery()!.Value.Document.Duration==otherScene.Duration&&_recovery.LoadRecovery()!.Value.Document.Duration==_duration,"two running editors with unsaved work keep separate recovery snapshots");
            SaveProject();Check(!_recovery.HasRecovery&&otherEditor.HasRecovery,"saving clears this editor's recovery snapshot and leaves the other editor's alone");
            // The two calls _ExitTree makes when a clean editor closes.
            ClearRecoverySnapshot();ReleaseRecovery();Check(otherEditor.HasRecovery,"closing a clean editor leaves the other editor's recovery snapshot alone");
            // The other editor stops without clearing its snapshot, as it does in a crash, and this one starts again.
            otherEditor.Dispose();UseRecoveryFolder(recoveryFolder);OfferCrashRecoveryIfPresent();await Settle();
            Check(_recoveryDialog?.Visible==true&&_recoveryDialog.DialogText.Contains("Other shot.goprevis",StringComparison.Ordinal)&&!_recoveryDialog.DialogText.Contains("more snapshot",StringComparison.Ordinal)&&_recoveryDialog.GetOkButton().Text=="Recover"&&_recoveryDialog.GetCancelButton().Text=="Discard","the snapshot of an editor that stopped is offered at the next start");
            await Screenshot("recovery-dialog.png");Recover();await Settle();
            Check(_recoveryDialog==null&&_duration==otherScene.Duration&&_projectDirty&&Path.GetFullPath(_projectPath)==second&&RecoveryFolderEmpty(),"Recover loads the abandoned snapshot as unsaved work and removes it from disk");
            // Three editors stopped. The oldest wrote into the shared folder itself, as GoPrevis 0.31.5 and older did.
            LoadProjectFromPath(first);var stopped=new RecoveryService(recoveryFolder);stopped.SaveRecovery(Snapshot(),"",1);stopped.Dispose();File.Delete(Path.Combine(recoveryFolder,"editor.lock"));
            foreach(string path in new[]{first,second}){System.Threading.Thread.Sleep(30);stopped=RecoveryService.ForRunningEditor(recoveryFolder);stopped.SaveRecovery(Snapshot(),path,2);stopped.Dispose();}
            OfferCrashRecoveryIfPresent();await Settle();
            Check(_recoveryDialog?.Visible==true&&_recoveryDialog.DialogText.Contains("Other shot.goprevis",StringComparison.Ordinal)&&_recoveryDialog.DialogText.Contains("2 more snapshots were found",StringComparison.Ordinal),"several abandoned snapshots are offered newest first and the dialog says how many wait");
            await Screenshot("recovery-dialog-several.png");DiscardSnapshot();await Settle();
            Check(_recoveryDialog?.Visible==true&&_recoveryDialog.DialogText.Contains("Unsaved shot.goprevis",StringComparison.Ordinal)&&_recoveryDialog.DialogText.Contains("One more snapshot was found",StringComparison.Ordinal)&&!_projectDirty,"Discard removes that snapshot and shows the next one");
            Recover();await Settle();
            Check(_recoveryDialog==null&&Path.GetFullPath(_projectPath)==first&&File.Exists(Path.Combine(recoveryFolder,"autosave.goprevis"))&&Directory.GetDirectories(recoveryFolder).Length==0,"Recover keeps the snapshots that were not shown yet, here the one in the 0.31.5 layout");
            ReleaseRecovery();UseRecoveryFolder(recoveryFolder);OfferCrashRecoveryIfPresent();await Settle();
            Check(_recoveryDialog?.Visible==true&&_recoveryDialog.DialogText.Contains("Untitled",StringComparison.Ordinal)&&!_recoveryDialog.DialogText.Contains("more snapshot",StringComparison.Ordinal),"a snapshot that was kept is offered at the next start");
            DiscardSnapshot();await Settle();Check(_recoveryDialog==null&&RecoveryFolderEmpty(),"answering every offer leaves the recovery folder empty");
            // An editor started by opening a project file, as a double-click in Explorer does, loads that project before it offers.
            stopped=RecoveryService.ForRunningEditor(recoveryFolder);stopped.SaveRecovery(Snapshot(),second,3);stopped.Dispose();
            ReleaseRecovery();UseRecoveryFolder(recoveryFolder);LoadProjectFromPath(first);OfferCrashRecoveryIfPresent();await Settle();
            Check(_recoveryDialog?.Visible==true&&_recoveryDialog.DialogText.Contains("Other shot.goprevis",StringComparison.Ordinal),"an editor that starts by opening a project still offers the snapshot a stopped editor left");
            DiscardSnapshot();await Settle();ReleaseRecovery();
            LoadProjectFromPath(first);Edit();await Screenshot("dirty-project-header.png");passed=true;GD.Print("UNSAVED_CHANGES_OK checks="+checks+" output="+folder);
        }
        catch(Exception error){failure=error.ToString();throw;}
        finally{ReleaseRecovery();CancelProjectTransition();_fileDialog.Hide();File.WriteAllText(Path.Combine(folder,"report.json"),JsonSerializer.Serialize(new{status=passed?"passed":"failed",checks,failure,observations},_json));}
    }
}
