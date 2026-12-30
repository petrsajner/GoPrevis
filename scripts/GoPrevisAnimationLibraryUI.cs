using Godot;
using System;
using System.IO;
using System.Linq;

namespace GoPrevis;

public partial class GoPrevisApp
{
    Button? _animationLibrarySaveButton,_animationLibraryUpdateButton;
    CheckButton? _animationLibraryRelative;
    bool _savedAnimationRelativePlacement=true;
    PopupMenu? _animationLibraryMenu;
    ConfirmationDialog? _animationLibraryNameDialog;
    LineEdit? _animationLibraryNameInput;

    static string AnimationTargetLabel(SavedAnimationPreset preset)=>preset.TargetKind=="Camera"?"Camera":string.IsNullOrEmpty(preset.ActorFamily)?"Object":BrowserFamilyLabel(preset.ActorFamily);
    ContentCard AnimationContentCard(SavedAnimationPreset preset)=>new(preset.Id,preset.Name,
        $"My animations · {preset.Duration:0.###} s · {AnimationTargetLabel(preset)}\nEditable keys and animation controls.\nSelect an object or camera, then apply to replace its animation at the playhead.\nRight-click for editing and library actions.",null,null,Animation:preset);

    Texture2D SavedAnimationIcon(SavedAnimationPreset preset)
    {
        string key=preset.TargetKind=="Camera"?"saved-animation-camera":"saved-animation-object";
        if(_libraryIcons.TryGetValue(key,out var cached)&&cached!=null)return cached;
        string shape=preset.TargetKind=="Camera"?"<rect x='38' y='12' width='23' height='16' rx='3' fill='#c1b0f1'/><path d='M61 17L72 12V28L61 23Z' fill='#c1b0f1'/>":"<path d='M45 10L61 18L45 26L29 18Z M29 18V33L45 41V26 M45 41L61 33V18' fill='none' stroke='#c1b0f1' stroke-width='2'/>";
        string svg="<svg xmlns='http://www.w3.org/2000/svg' width='112' height='82' viewBox='0 0 112 82'><rect width='112' height='82' rx='6' fill='#222129'/>"+shape+"<path d='M13 69H99 M13 47V70' stroke='#53505e' fill='none'/><path d='M18 64C40 64 39 45 56 45S78 64 94 49' stroke='#ad91eb' stroke-width='2.5' fill='none'/><path d='M18 60L22 64L18 68L14 64Z M56 41L60 45L56 49L52 45Z M94 45L98 49L94 53L90 49Z' fill='#e4c57e'/></svg>";
        using var image=new Image();if(image.LoadSvgFromString(svg)!=Godot.Error.Ok)throw new InvalidOperationException("The saved animation icon could not be drawn.");
        var result=ImageTexture.CreateFromImage(image);_libraryIcons[key]=result;return result;
    }

    void BuildAnimationLibraryTools()
    {
        var tools=new AnimationLibraryTools{App=this};tools.AddThemeConstantOverride("separation",3);_library.AddChild(tools);
        _animationLibrarySaveButton=Button("Save animation…",()=>ShowSaveAnimationDialog());
        _animationLibrarySaveButton.TooltipText="Save all animated properties of the selected object or camera as an editable animation in My animations.";
        _animationLibrarySaveButton.SizeFlagsHorizontal=SizeFlags.ExpandFill;
        _animationLibraryUpdateButton=Button("Update saved",UpdateSelectedSavedAnimation);
        _animationLibraryUpdateButton.TooltipText="Replace the library action being edited with this target's current animation. Existing scene copies stay independent.";
        tools.AddChild(Row(_animationLibrarySaveButton,_animationLibraryUpdateButton));
        _animationLibraryRelative=new CheckButton{Text="Relative placement",ButtonPressed=_savedAnimationRelativePlacement};
        _animationLibraryRelative.TooltipText="On: start the saved trajectory at the selected target's current placement. Off: use the original authored placement. Applying replaces this target's animation at the playhead.";
        _animationLibraryRelative.Toggled+=enabled=>_savedAnimationRelativePlacement=enabled;tools.AddChild(_animationLibraryRelative);
        RefreshAnimationLibraryControls();
    }
    partial class AnimationLibraryTools:VBoxContainer
    {
        public GoPrevisApp App=null!;
        public override void _Process(double delta)=>App.RefreshAnimationLibraryControls();
    }
    void RefreshAnimationLibraryControls()
    {
        if(_animationLibrarySaveButton==null||!GodotObject.IsInstanceValid(_animationLibrarySaveButton)||!_animationLibrarySaveButton.IsInsideTree())return;
        bool target=_selected!=null||_selectedCamera!=null;
        _animationLibrarySaveButton.Text=SavedAnimationEditingId!=""?"Save as…":"Save animation…";
        _animationLibrarySaveButton.Disabled=!target||_exportBusy||_aiBusy;
        if(_animationLibraryUpdateButton!=null&&GodotObject.IsInstanceValid(_animationLibraryUpdateButton))
        {_animationLibraryUpdateButton.Visible=SavedAnimationEditingId!="";_animationLibraryUpdateButton.Disabled=!target||_exportBusy||_aiBusy;}
        if(_animationLibraryRelative!=null&&GodotObject.IsInstanceValid(_animationLibraryRelative))_animationLibraryRelative.Visible=_browserSelected?.Animation!=null;
    }

    void ShowSaveAnimationDialog()
    {
        if(_selected==null&&_selectedCamera==null){Status("Select an animated object or camera before saving an animation.");return;}
        string targetName=_selectedCamera?.Name??_selected!.Data.Name;
        ShowAnimationNameDialog("Save animation to library",targetName+" animation","Save animation",name=>
        {
            var saved=SaveSelectedAnimation(name);RevealSavedAnimationInLibrary(saved.Id);Status("Saved editable animation: "+saved.Name+". Apply it from Motions / My animations.");
        },"Captures all animated properties of "+targetName+".\nKeys, paths and camera movement remain editable.");
    }
    void ShowAnimationNameDialog(string title,string initial,string action,Action<string> commit,string explanation)
    {
        if(_animationLibraryNameDialog!=null&&GodotObject.IsInstanceValid(_animationLibraryNameDialog))_animationLibraryNameDialog.QueueFree();
        var dialog=_animationLibraryNameDialog=new ConfirmationDialog{Title=title,Exclusive=true,Transient=true,MinSize=new Vector2I(420,180),OkButtonText=action,DialogHideOnOk=false};
        var content=new VBoxContainer();content.AddThemeConstantOverride("separation",9);var info=Text(explanation,12,true);info.AutowrapMode=TextServer.AutowrapMode.WordSmart;content.AddChild(info);
        content.AddChild(Text("Animation name",12));var input=_animationLibraryNameInput=new LineEdit{Text=initial,PlaceholderText="Example: Slow shoulder-level orbit",CustomMinimumSize=new Vector2(390,30)};content.AddChild(input);dialog.AddChild(content);AddChild(dialog);
        var validation=Text("",11);validation.Modulate=new Color("efac9d");validation.AutowrapMode=TextServer.AutowrapMode.WordSmart;content.AddChild(validation);
        void Save()
        {
            try{commit(input.Text);dialog.Hide();dialog.QueueFree();if(_animationLibraryNameDialog==dialog){_animationLibraryNameDialog=null;_animationLibraryNameInput=null;}}
            catch(Exception error){validation.Text=error.Message;input.GrabFocus();}
        }
        dialog.Confirmed+=Save;dialog.Canceled+=()=>{dialog.QueueFree();if(_animationLibraryNameDialog==dialog){_animationLibraryNameDialog=null;_animationLibraryNameInput=null;}};
        input.TextSubmitted+=_=>Save();dialog.PopupCentered(new Vector2I(440,210));input.GrabFocus();input.SelectAll();
    }
    void RevealSavedAnimationInLibrary(string id)
    {
        var state=LibraryPrefs.View("Motions");state.Selected="animation:"+id;state.Category="My animations";state.Family="";state.Source="";state.Query="";state.Scope="All items";state.Scroll=0;ShowCategory("Motions");
    }
    void UpdateSelectedSavedAnimation()
    {
        string id=SavedAnimationEditingId;if(id==""){Status("Apply a saved animation to the selected target before updating it, or use Save animation for a new action.");return;}
        try{var existing=SavedAnimationLibrary.Find(id,SavedAnimationDirectory);if(existing==null){Status("This saved animation no longer exists. Use Save animation to create a new action.");return;}var saved=SaveSelectedAnimation(existing.Name,id);RevealSavedAnimationInLibrary(saved.Id);Status("Updated saved animation: "+saved.Name+". Other scene copies remain independent.");}
        catch(Exception error){Error(error.Message);}
    }
    bool ApplyLibraryAnimation(SavedAnimationPreset preset,bool? relative=null)
    {
        if(!CanApplySavedAnimation(preset,out string reason)){Status(reason);return false;}
        if(!ApplySavedAnimation(preset.Id,relative??_savedAnimationRelativePlacement))return false;
        RecordLibraryUse("animation",preset.Id);
        OpenAnimationLibraryEditingTarget();RefreshAnimationLibraryControls();return true;
    }
    void OpenAnimationLibraryEditingTarget()
    {
        ShowTimeline();
        ClearTimelinePropertyReveal();
        _animationSelectedChannels.Clear();
        if(_animationSearch!=null)_animationSearch.Text="";
        if(_animationSelectedOnly!=null)_animationSelectedOnly.ButtonPressed=true;
        if(_animationAnimatedOnly!=null)_animationAnimatedOnly.ButtonPressed=true;
        if(_animationPinnedOnly!=null)_animationPinnedOnly.ButtonPressed=false;
        SetAnimationWorkspaceMode("Dope sheet");
        string? target=_selectedCamera?.Id??_selected?.Data.Id;
        if(target!=null)foreach(var channel in AnimationBindings(target).Where(AnimationHasKeys))ExpandAnimationChannel(channel);
        _animationStructureHash=0;RefreshAnimationWorkspace();_animationDope?.GrabFocus();
        Status("Editing saved animation on the selected target. Change its keys, then Update saved to write the library action, or Save animation for a new one.");
    }
    void ShowAnimationLibraryContextMenu(Vector2 local)
    {
        if(_browserSelected?.Animation==null||_libraryGrid==null)return;
        _animationLibraryMenu??=CreateAnimationLibraryContextMenu();_animationLibraryMenu.Clear();
        _animationLibraryMenu.AddItem("Apply and edit (relative)",0);_animationLibraryMenu.AddItem("Apply and edit (absolute)",1);
        _animationLibraryMenu.AddSeparator();_animationLibraryMenu.AddItem("Update from selected target",2);_animationLibraryMenu.SetItemDisabled(_animationLibraryMenu.GetItemIndex(2),SavedAnimationEditingId!=_browserSelected.Id);
        _animationLibraryMenu.AddItem("Save selected animation as…",3);_animationLibraryMenu.AddItem("Rename…",4);_animationLibraryMenu.AddSeparator();_animationLibraryMenu.AddItem("Delete saved animation…",5);
        _animationLibraryMenu.Position=(Vector2I)(GetViewport().GuiEmbedSubwindows?_libraryGrid.GetGlobalTransformWithCanvas()*local:_libraryGrid.GetScreenTransform()*local);_animationLibraryMenu.Popup();
    }
    PopupMenu CreateAnimationLibraryContextMenu()
    {
        var menu=new PopupMenu();AddChild(menu);menu.IdPressed+=id=>
        {
            var preset=_browserSelected?.Animation;if(preset==null)return;
            switch(id)
            {
                case 0:ApplyLibraryAnimation(preset,true);break;
                case 1:ApplyLibraryAnimation(preset,false);break;
                case 2:UpdateSelectedSavedAnimation();break;
                case 3:ShowSaveAnimationDialog();break;
                case 4:ShowAnimationNameDialog("Rename saved animation",preset.Name,"Rename",name=>{SavedAnimationLibrary.Rename(preset.Id,name,SavedAnimationDirectory);RevealSavedAnimationInLibrary(preset.Id);},"This changes the library name. Existing project animation is preserved.");break;
                case 5:ShowDeleteSavedAnimationDialog(preset);break;
            }
        };return menu;
    }
    void ShowDeleteSavedAnimationDialog(SavedAnimationPreset preset)
    {
        var dialog=new ConfirmationDialog{Title="Delete saved animation",DialogText="Delete “"+preset.Name+"” from My animations?\nAnimation already applied to projects is preserved.",OkButtonText="Delete",Exclusive=true,Transient=true};AddChild(dialog);
        dialog.Confirmed+=()=>{try{SavedAnimationLibrary.Delete(preset.Id,SavedAnimationDirectory);string key="animation:"+preset.Id;LibraryPrefs.Favorites.Remove(key);LibraryPrefs.Recent.Remove(key);foreach(var collection in LibraryPrefs.Collections.Values)collection.Remove(key);if(_savedAnimationEditingId==preset.Id){_savedAnimationEditingId="";_savedAnimationEditingTarget="";}SaveLibraryPreferences();ShowCategory("Motions");Status("Deleted saved animation: "+preset.Name);}catch(Exception error){Error(error.Message);}dialog.QueueFree();};dialog.Canceled+=()=>dialog.QueueFree();dialog.PopupCentered(new Vector2I(420,160));
    }
    bool CanDropSavedAnimation(string id,Vector2 position)
    {
        try
        {
            var preset=_browserCatalog.FirstOrDefault(card=>card.Animation?.Id==id)?.Animation??SavedAnimationLibrary.Find(id,SavedAnimationDirectory);if(preset==null)return false;
            var camera=PickCamera(position);var entry=camera==null?PickMotionTarget(position):null;
            return CanApplySavedAnimation(preset,entry,camera,out _);
        }
        catch(IOException){return false;}
    }
    void DropSavedAnimation(string id,Vector2 position)
    {
        var preset=SavedAnimationLibrary.Find(id,SavedAnimationDirectory)??throw new InvalidDataException("This saved animation is no longer available.");
        var camera=PickCamera(position);var entry=camera==null?PickMotionTarget(position):null;
        if(!CanApplySavedAnimation(preset,entry,camera,out string reason)){Status(reason);return;}
        if(camera!=null)SelectCamera(camera);else Select(entry);ApplyLibraryAnimation(preset);
    }
}
