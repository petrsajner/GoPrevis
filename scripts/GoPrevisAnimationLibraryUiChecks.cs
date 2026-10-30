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
    async Task RunAnimationLibraryUiChecks(Action<bool,string> check)
    {
        var original=Snapshot();string project=_projectPath,mode=_animationWorkspaceMode,category=_category;double time=_time;
        string? selectedObject=_selected?.Data.Id,selectedCamera=_selectedCamera?.Id;var preferences=_libraryPreferences;
        var undo=_undo.ToArray();var redo=_redo.ToArray();string editing=_savedAnimationEditingId,editingTarget=_savedAnimationEditingTarget;
        var created=new HashSet<string>(StringComparer.Ordinal);string stamp=Guid.NewGuid().ToString("N")[..8];
        async Task Settle(){for(int i=0;i<5;i++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);}
        void ConfirmName(string value)
        {
            _animationLibraryNameInput!.Text=value;_animationLibraryNameDialog!.EmitSignal(ConfirmationDialog.SignalName.Confirmed);
            if(SavedAnimationEditingId!="")created.Add(SavedAnimationEditingId);
        }
        void Context(int id)
        {
            ShowAnimationLibraryContextMenu(new Vector2(20,20));_animationLibraryMenu!.EmitSignal(PopupMenu.SignalName.IdPressed,id);_animationLibraryMenu.Hide();
        }
        void SelectCard(string id)
        {
            int index=Array.FindIndex(_browserResults,item=>item.Animation?.Id==id);Require(index>=0,"Saved animation UI fixture card must be visible.");
            _libraryGrid!.Select(index);_libraryGrid.EmitSignal(ItemList.SignalName.ItemSelected,(long)index);
        }
        try
        {
            Require(DiagnosticRun,"Saved animation UI checks require an isolated diagnostic library.");
            StopHistoryPlayback();_libraryPreferences=new();ClearObjects();_duration=8;_scrub.MaxValue=8;SetTime(0);
            var source=AddObject("box",new Vector3(1,0,0),"Library action source");Select(source);
            var sourceCurve=AnimationBindings(source.Data.Id).Single(b=>b.Path=="Transform.Position.X").EnsureCurve();PropertyCurveRuntime.Upsert(sourceCurve,.5,1);PropertyCurveRuntime.Upsert(sourceCurve,1.5,3);
            SetTime(.5);ShowCategory("Motions");await Settle();
            check(_animationLibrarySaveButton?.IsVisibleInTree()==true&&!_animationLibrarySaveButton.Disabled,"My animations can be saved from the existing Motions library without another library tab");
            _animationLibrarySaveButton!.EmitSignal(Godot.Button.SignalName.Pressed);await Settle();
            check(_animationLibraryNameDialog?.Visible==true&&_animationLibraryNameInput!=null,"Save animation opens a named action dialog for the selected object");
            int countBeforeInvalid=SavedAnimations.Count;ConfirmName("");await Settle();
            check(_animationLibraryNameDialog?.Visible==true&&SavedAnimations.Count==countBeforeInvalid,"an empty animation name stays in the dialog with validation and creates no library entry");
            ConfirmName("UI object action "+stamp);await Settle();string actionId=SavedAnimationEditingId;created.Add(actionId);
            var saved=SavedAnimationLibrary.Find(actionId,SavedAnimationDirectory)!;
            check(saved!=null&&saved.TargetKind=="Object"&&_browserResults.Any(item=>item.Animation?.Id==actionId)&&_libraryGroup!.GetSelectedMetadata().AsString()=="My animations","the saved editable action appears under My animations with its stable identity");
            SelectCard(actionId);check(_libraryDetails!.Text.Contains("Editable keys",StringComparison.Ordinal)&&_libraryUseButton!.Text=="Apply and edit animation"&&_animationLibraryRelative?.Visible==true,"animation cards clearly distinguish editable actions and their replacement/placement behavior from captured motions");
            _libraryFavorite!.EmitSignal(Godot.Button.SignalName.Pressed);check(LibraryPrefs.Favorites.Contains("animation:"+actionId),"saved animations share Favorites using a distinct animation identity");
            Context(4);await Settle();ConfirmName("Renamed action "+stamp);await Settle();
            check(SavedAnimationLibrary.Find(actionId,SavedAnimationDirectory)?.Name=="Renamed action "+stamp&&LibraryPrefs.Favorites.Contains("animation:"+actionId),"Rename preserves the library action identity and favorites");
            SelectCard(actionId);Context(0);await Settle();
            check(_animationWorkspaceMode=="Dope sheet"&&_animationRows.Any(row=>!row.IsGroup&&row.TargetId==source.Data.Id),"Apply and edit opens the target's animated property tracks for direct key editing");

            var target=AddObject("box",new Vector3(10,0,0),"Library action destination");Select(target);SetTime(2);SelectCard(actionId);await Settle();
            string prior=JsonSerializer.Serialize(SavedAnimationLibrary.Find(actionId,SavedAnimationDirectory));int history=_undo.Count;
            _libraryUseButton!.EmitSignal(Godot.Button.SignalName.Pressed);await Settle();
            var applied=AnimationBindings(target.Data.Id).Single(b=>b.Path=="Transform.Position.X").Curve()!;
            check(applied.Keys.Count==2&&Math.Abs(applied.Keys[0].Time-2)<1e-8&&Math.Abs(applied.Keys[^1].Time-3)<1e-8&&_undo.Count==history+1,"the actual library Apply button loads editable keys at the playhead in one Undo action");
            applied.Keys[^1].Value+=2;AnimationWorkspaceChanged();await Settle();
            check(JsonSerializer.Serialize(SavedAnimationLibrary.Find(actionId,SavedAnimationDirectory))==prior,"editing an applied action leaves its saved library entry unchanged until Update saved");
            check(_animationLibraryUpdateButton?.Visible==true&&!_animationLibraryUpdateButton.Disabled,"the matching target exposes Update saved while editing the reusable action");
            _animationLibraryUpdateButton!.EmitSignal(Godot.Button.SignalName.Pressed);await Settle();
            check(SavedAnimationEditingId==actionId&&JsonSerializer.Serialize(SavedAnimationLibrary.Find(actionId,SavedAnimationDirectory))!=prior,"Update saved rewrites the current action rather than creating an unrelated motion");
            string updated=JsonSerializer.Serialize(SavedAnimationLibrary.Find(actionId,SavedAnimationDirectory));SelectCard(actionId);Context(3);await Settle();ConfirmName("Separate action "+stamp);await Settle();
            string separate=SavedAnimationEditingId;created.Add(separate);
            check(separate!=actionId&&SavedAnimationLibrary.Find(separate,SavedAnimationDirectory)?.Name=="Separate action "+stamp&&JsonSerializer.Serialize(SavedAnimationLibrary.Find(actionId,SavedAnimationDirectory))==updated,"Save selected animation as creates an independent named action and preserves the original library entry");

            var camera=_cameras.First();SelectCamera(camera);camera.Movement=new();camera.Tracking=new();camera.Animation=new();camera.LensKeys.Clear();camera.Rig.ClearKeys();camera.AnimationInitialized=true;
            var cameraCurve=AnimationBindings(camera.Id).Single(b=>b.Path=="Transform.Position.Y").EnsureCurve();PropertyCurveRuntime.Upsert(cameraCurve,1,2);PropertyCurveRuntime.Upsert(cameraCurve,3,4);SetTime(1);
            ShowCategory("Models");ShowSaveAnimationDialog();await Settle();ConfirmName("Camera action "+stamp);await Settle();string cameraId=SavedAnimationEditingId;created.Add(cameraId);
            check(SavedAnimationLibrary.Find(cameraId,SavedAnimationDirectory)?.TargetKind=="Camera"&&_browserSelected?.Animation?.Id==cameraId,"the same Save animation dialog accepts a selected camera outside the Motions section");
            SelectCard(cameraId);check(_libraryDetails!.Text.Contains("Camera",StringComparison.Ordinal)&&_libraryIcons.ContainsKey("saved-animation-camera"),"camera actions are labeled and illustrated as camera animation in My animations");
            Select(target);history=_undo.Count;SelectCard(cameraId);_libraryUseButton!.EmitSignal(Godot.Button.SignalName.Pressed);await Settle();
            check(_undo.Count==history&&_selected==target,"applying a camera action to an object leaves the target and Undo history untouched");

            SelectCard(separate);Context(5);await Settle();
            var delete=GetChildren().OfType<ConfirmationDialog>().Single(d=>d.Title=="Delete saved animation"&&d.Visible);delete.EmitSignal(ConfirmationDialog.SignalName.Confirmed);await Settle();
            check(SavedAnimationLibrary.Find(separate,SavedAnimationDirectory)==null&&SavedAnimationLibrary.Find(actionId,SavedAnimationDirectory)!=null,"Delete removes the chosen user action while retaining the other library entry");
            SelectCamera(camera);RevealSavedAnimationInLibrary(cameraId);await Settle();
            if(DisplayServer.GetName()!="headless")
            {
                string folder=ProjectSettings.GlobalizePath("res://output/saved-animation-ui-checks");Directory.CreateDirectory(folder);
                await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);using var image=GetViewport().GetTexture().GetImage();image.SavePng(Path.Combine(folder,"my-animations-camera.png"));
            }
        }
        finally
        {
            _animationLibraryMenu?.Hide();if(_animationLibraryNameDialog!=null&&GodotObject.IsInstanceValid(_animationLibraryNameDialog)){_animationLibraryNameDialog.Hide();_animationLibraryNameDialog.QueueFree();}_animationLibraryNameDialog=null;_animationLibraryNameInput=null;
            foreach(string id in created.Where(id=>id!=""))SavedAnimationLibrary.Delete(id,SavedAnimationDirectory);
            Restore(original,"");_projectPath=project;SetTime(time);RestoreInteractionSelection(selectedObject,selectedCamera);_libraryPreferences=preferences;ShowCategory(category);SetAnimationWorkspaceMode(mode);
            _savedAnimationEditingId=editing;_savedAnimationEditingTarget=editingTarget;
            _undo.Clear();_redo.Clear();foreach(var item in undo.Reverse())_undo.Push(item);foreach(var item in redo.Reverse())_redo.Push(item);
        }
    }
}
