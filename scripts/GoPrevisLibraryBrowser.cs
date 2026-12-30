using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace GoPrevis;

public partial class GoPrevisApp
{
    LibraryPreferences? _libraryPreferences;
    // A diagnostic run starts from the default Library, whatever an earlier run saved; it still saves to its own file.
    LibraryPreferences LibraryPrefs=>_libraryPreferences??=DiagnosticRun?new():LibraryPreferences.Load(LibraryPreferencesPath);
    string LibraryPreferencesPath=>ProjectSettings.GlobalizePath(DiagnosticRun?"res://output/test-settings/library-browser.json":"user://settings/library-browser.json");
    bool _libraryExpanded,_refreshingBrowser,_libraryFiltersOpen;
    Button? _libraryExpandButton,_libraryFavorite,_libraryUseButton,_libraryFilterToggle,_libraryResetFilters,_libraryRenamePoseButton,_libraryDeletePoseButton;
    LibraryAssetList? _libraryGrid;
    LineEdit? _librarySearch;
    OptionButton? _libraryGroup,_libraryFamily,_librarySource,_libraryScope,_librarySort;
    Label? _libraryCount,_libraryDetails;
    HBoxContainer? _libraryDetailRow,_libraryPoseManageRow;
    VBoxContainer? _libraryPreviewHost,_libraryFilterDrawer,_libraryActionBox;
    MenuButton? _libraryCollection;
    ContentCard[] _browserCatalog=Array.Empty<ContentCard>(),_browserResults=Array.Empty<ContentCard>();
    ContentCard? _browserSelected;
    readonly Dictionary<string,Texture2D?> _libraryIcons=new(StringComparer.Ordinal);
    Timer? _librarySearchDelay,_libraryScrollSaveDelay;
    string BrowserKey(ContentCard item)=>(item.Animation!=null?"animation:":item.Pose!=null?"pose:":item.Motion!=null?"motion:":"asset:")+item.Id;
    static string BrowserCategory(ContentCard item)=>item.Animation!=null?"My animations":item.Motion?.Category??item.Pose?.Category??item.Model?.Category??"Other";
    static string BrowserFamily(ContentCard item)=>item.Animation is {} animation?animation.TargetKind=="Camera"?"camera":animation.ActorFamily??"":item.Motion?.ActorFamily??(item.Pose!=null?(item.Pose.Pose.RigModelId==null?"human":ContentCatalog.Find(item.Pose.Pose.RigModelId)?.ActorFamily??""):item.Model?.ActorFamily??"");
    static string BrowserSource(ContentCard item)=>item.Animation!=null?"My animations":item.Id.StartsWith("human-ual1-",StringComparison.Ordinal)?"Universal Animation Library 1":item.Id.StartsWith("human-ual2-",StringComparison.Ordinal)?"Universal Animation Library 2":item.Motion?.License=="CMU"?"CMU recorded motion":item.Pose!=null?(item.Pose.Category=="My poses"?"My poses":"GoPrevis poses"):item.Model?.IsBuiltin==true?"GoPrevis models":(item.Motion?.Attribution??item.Model?.Attribution??"").Contains("Quaternius",StringComparison.OrdinalIgnoreCase)?"Quaternius":item.Model?.Attribution??item.Motion?.Attribution??"GoPrevis";
    static string BrowserFamilyLabel(string family)=>family=="camera"?"Camera":family=="human"?"Human":ContentCatalog.ForFamily(family).FirstOrDefault()?.Name??family;
    void SaveLibraryPreferences(){try{LibraryPrefs.Save(LibraryPreferencesPath);}catch(System.IO.IOException e){Status("Could not save library preferences: "+e.Message);}}
    void RecordLibraryUse(string kind,string id){LibraryPrefs.Used(kind+":"+id);SaveLibraryPreferences();}
    void ToggleLibrarySize()
    {
        _libraryExpanded=!_libraryExpanded;LibraryPrefs.Expanded=_libraryExpanded;SaveLibraryPreferences();_layoutBreakpoint=-1;ApplyResponsiveLayout();UpdateLibraryGridSize();UpdateLibraryFilterLayout();
        if(_libraryExpandButton!=null)_libraryExpandButton.Text=_libraryExpanded?"Collapse":"Expand";
    }
    void UpdateLibraryGridSize()
    {
        if(_libraryGrid==null||!GodotObject.IsInstanceValid(_libraryGrid))return;
        float panel=_libraryGrid.GetThemeStylebox("panel").GetMinimumSize().X;
        float scrollbar=Math.Max(14,_libraryGrid.GetVScrollBar().GetCombinedMinimumSize().X);
        float separation=Math.Max(4,_libraryGrid.GetThemeConstant("h_separation"));
        int twoColumns=Math.Max(64,(int)Math.Floor((_libraryGrid.Size.X-panel-scrollbar-separation*3)/2));
        // A narrow window leaves the expanded Library less than two full columns; it then keeps two narrower ones rather than a single column.
        int column=_libraryExpanded?Math.Min(132,twoColumns):twoColumns;
        _libraryGrid.MaxColumns=_libraryExpanded?0:2;_libraryGrid.FixedColumnWidth=column;
        _libraryGrid.FixedIconSize=_libraryExpanded?new Vector2I(column-20,82):new Vector2I(Math.Min(78,Math.Max(42,column-10)),58);
    }
    int ActiveLibraryFilterCount()
    {
        int count=0;
        if(_libraryScope!=null&&_libraryScope.Selected>0)count++;
        if(_libraryGroup!=null&&_libraryGroup.GetSelectedMetadata().AsString()!="")count++;
        if(_libraryFamily!=null&&_libraryFamily.Visible&&_libraryFamily.GetSelectedMetadata().AsString()!="")count++;
        if(_librarySource!=null&&_librarySource.GetSelectedMetadata().AsString()!="")count++;
        return count;
    }
    void UpdateLibraryFilterLayout()
    {
        if(_libraryFilterDrawer==null||!GodotObject.IsInstanceValid(_libraryFilterDrawer))return;
        if(_libraryScope!=null&&_libraryGroup!=null&&_libraryFamily!=null&&_librarySource!=null&&_libraryResetFilters!=null)
        {
            foreach(Node child in _libraryFilterDrawer.GetChildren())
            {
                if(child is HBoxContainer hb)
                {
                    foreach(Node inner in hb.GetChildren())hb.RemoveChild(inner);
                    _libraryFilterDrawer.RemoveChild(hb);hb.QueueFree();
                }
                else _libraryFilterDrawer.RemoveChild(child);
            }
            if(_libraryExpanded)
            {
                _libraryFilterDrawer.AddChild(Row(_libraryScope,_libraryGroup));
                _libraryFilterDrawer.AddChild(Row(_libraryFamily,_librarySource));
            }
            else
            {
                _libraryFilterDrawer.AddChild(_libraryScope);
                _libraryFilterDrawer.AddChild(_libraryGroup);
                _libraryFilterDrawer.AddChild(_libraryFamily);
                _libraryFilterDrawer.AddChild(_librarySource);
            }
            _libraryFilterDrawer.AddChild(_libraryResetFilters);
        }
        int active=ActiveLibraryFilterCount();
        if(_libraryFilterToggle!=null&&GodotObject.IsInstanceValid(_libraryFilterToggle))
        {
            _libraryFilterToggle.Visible=!_libraryExpanded;
            _libraryFilterToggle.ButtonPressed=_libraryFiltersOpen||active>0;
            _libraryFilterToggle.Text=active>0?$"Filters ({active})":"Filters";
        }
        _libraryFilterDrawer.Visible=_libraryExpanded||_libraryFiltersOpen;
        if(_libraryResetFilters!=null&&GodotObject.IsInstanceValid(_libraryResetFilters))_libraryResetFilters.Visible=active>0;
    }
    void ResetLibraryFilters()
    {
        if(_libraryScope==null||_libraryGroup==null||_libraryFamily==null||_librarySource==null)return;
        _refreshingBrowser=true;
        _libraryScope.Select(0);_libraryGroup.Select(0);_libraryFamily.Select(0);_librarySource.Select(0);
        if(_librarySearch!=null)_librarySearch.Text="";
        _refreshingBrowser=false;
        PopulateLibraryBrowser(true);
    }
    void BuildLibraryBrowser(string section,IEnumerable<ContentCard> items)
    {
        _browserCatalog=items.ToArray();_browserSelected=null;var state=LibraryPrefs.View(section);_refreshingBrowser=true;
        _librarySearch=new LineEdit{PlaceholderText="Search "+section.ToLowerInvariant()+"…",ClearButtonEnabled=true,Text=state.Query,SizeFlagsHorizontal=SizeFlags.ExpandFill};
        _librarySearch.AddThemeFontSizeOverride("font_size",11);
        _libraryFilterToggle=Button("Filters",()=>{_libraryFiltersOpen=!_libraryFiltersOpen;UpdateLibraryFilterLayout();},true);
        _libraryFilterToggle.TooltipText="Show or hide category, actor, source, and collection filters";
        _libraryFilterToggle.AddThemeFontSizeOverride("font_size",11);
        _libraryFilterToggle.AddThemeStyleboxOverride("normal",CompactStyle(new Color("222228"),6,4));
        _libraryFilterToggle.AddThemeStyleboxOverride("hover",CompactStyle(new Color("303039"),6,4));
        var filterPressed=CompactStyle(new Color("383045"),6,4);filterPressed.BorderColor=new Color("706185");filterPressed.SetBorderWidthAll(1);
        _libraryFilterToggle.AddThemeStyleboxOverride("pressed",filterPressed);
        var searchRow=Row(_librarySearch,_libraryFilterToggle);searchRow.AddThemeConstantOverride("separation",4);
        _library.AddChild(searchRow);

        _libraryScope=new OptionButton{FitToLongestItem=false,ClipText=true,SizeFlagsHorizontal=SizeFlags.ExpandFill};FillLibraryScopes(state.Scope);
        _libraryGroup=new OptionButton{FitToLongestItem=false,ClipText=true,SizeFlagsHorizontal=SizeFlags.ExpandFill};AddBrowserOptions(_libraryGroup,"All categories",_browserCatalog.Select(BrowserCategory),state.Category);
        _libraryFamily=new OptionButton{FitToLongestItem=false,ClipText=true,SizeFlagsHorizontal=SizeFlags.ExpandFill};_libraryFamily.AddItem("All actors");_libraryFamily.SetItemMetadata(0,"");foreach(string family in _browserCatalog.Select(BrowserFamily).Where(f=>f!="").Distinct().OrderBy(BrowserFamilyLabel)){_libraryFamily.AddItem(BrowserFamilyLabel(family));_libraryFamily.SetItemMetadata(_libraryFamily.ItemCount-1,family);if(family==state.Family)_libraryFamily.Select(_libraryFamily.ItemCount-1);}_libraryFamily.Visible=section is "Motions" or "Poses" or "Models";
        _librarySource=new OptionButton{FitToLongestItem=false,ClipText=true,SizeFlagsHorizontal=SizeFlags.ExpandFill};AddBrowserOptions(_librarySource,"All sources",_browserCatalog.Select(BrowserSource),state.Source);
        _libraryFilterDrawer=new VBoxContainer{SizeFlagsHorizontal=SizeFlags.ExpandFill};_libraryFilterDrawer.AddThemeConstantOverride("separation",3);
        if(_libraryExpanded)
        {
            _libraryFilterDrawer.AddChild(Row(_libraryScope,_libraryGroup));
            _libraryFilterDrawer.AddChild(Row(_libraryFamily,_librarySource));
        }
        else
        {
            _libraryFilterDrawer.AddChild(_libraryScope);
            _libraryFilterDrawer.AddChild(_libraryGroup);
            _libraryFilterDrawer.AddChild(_libraryFamily);
            _libraryFilterDrawer.AddChild(_librarySource);
        }
        _libraryResetFilters=Button("Reset filters",ResetLibraryFilters);_libraryResetFilters.AddThemeFontSizeOverride("font_size",10);_libraryResetFilters.Visible=false;
        _libraryFilterDrawer.AddChild(_libraryResetFilters);
        _library.AddChild(_libraryFilterDrawer);

        _librarySort=new OptionButton{FitToLongestItem=false,ClipText=true,CustomMinimumSize=new Vector2(72,0)};foreach(string sort in new[]{"Name","Category","Recently used"})_librarySort.AddItem(sort);_librarySort.Select(Array.IndexOf(new[]{"Name","Category","Recently used"},state.Sort) is int selected&&selected>=0?selected:0);_librarySort.AddThemeFontSizeOverride("font_size",10);
        _libraryCount=Text("",10,true);_libraryCount.ClipText=true;_libraryCount.SizeFlagsHorizontal=SizeFlags.ExpandFill;_library.AddChild(Row(_libraryCount,_librarySort));
        _libraryGrid=new LibraryAssetList{App=this,CustomMinimumSize=new Vector2(0,150),SizeFlagsHorizontal=SizeFlags.ExpandFill,SizeFlagsVertical=SizeFlags.ExpandFill,IconMode=ItemList.IconModeEnum.Top,MaxColumns=0,SameColumnWidth=true,MaxTextLines=2,TextOverrunBehavior=TextServer.OverrunBehavior.TrimEllipsis,SelectMode=ItemList.SelectModeEnum.Single};
        _libraryGrid.AddThemeFontSizeOverride("font_size",10);
        _library.AddChild(_libraryGrid);_libraryGrid.Resized+=UpdateLibraryGridSize;UpdateLibraryGridSize();
        _libraryGrid.ItemSelected+=index=>SelectBrowserItem((int)index,true);_libraryGrid.ItemActivated+=index=>UseBrowserItem((int)index);
        _libraryGrid.ItemClicked+=(index,position,button)=>{if(button==(long)MouseButton.Right){_libraryGrid.Select((int)index);SelectBrowserItem((int)index,true);if(_browserSelected?.Animation!=null)ShowAnimationLibraryContextMenu(position);else if(_browserSelected?.Pose is {Category:"My poses"} savedPose)ShowSavedPoseContextMenu(savedPose,position);else _libraryFavorite?.GrabFocus();}};
        _libraryScrollSaveDelay=new Timer{OneShot=true,WaitTime=.4};_library.AddChild(_libraryScrollSaveDelay);_libraryScrollSaveDelay.Timeout+=SaveLibraryPreferences;
        _libraryGrid.GetVScrollBar().ValueChanged+=value=>{if(_refreshingBrowser)return;state.Scroll=(int)value;_libraryScrollSaveDelay.Start();};

        _libraryDetailRow=new HBoxContainer{CustomMinimumSize=new Vector2(0,22)};
        _libraryPreviewHost=new VBoxContainer{CustomMinimumSize=new Vector2(82,102),Visible=false};_libraryDetailRow.AddChild(_libraryPreviewHost);
        _libraryDetails=Text("Drag or double-click an item to use.",10,true);_libraryDetails.AutowrapMode=TextServer.AutowrapMode.WordSmart;_libraryDetails.SizeFlagsHorizontal=SizeFlags.ExpandFill;_libraryDetailRow.AddChild(_libraryDetails);_library.AddChild(_libraryDetailRow);
        _libraryActionBox=new VBoxContainer{Visible=false};_libraryActionBox.AddThemeConstantOverride("separation",4);
        _libraryFavorite=Button("☆ Favorite",()=>{if(_browserSelected==null)return;LibraryPrefs.ToggleFavorite(BrowserKey(_browserSelected));SaveLibraryPreferences();PopulateLibraryBrowser(false);});
        _libraryCollection=new MenuButton{Text="Collection…",TooltipText="Add the selected item to a reusable collection"};RefreshLibraryCollections();_libraryCollection.GetPopup().IdPressed+=id=>AddBrowserItemToCollection((int)id);
        _libraryActionBox.AddChild(Row(_libraryFavorite,_libraryCollection));
        _libraryRenamePoseButton=Button("Rename",()=>{if(_browserSelected?.Pose is {Category:"My poses"} sp)OpenRenameSavedPoseDialog(sp);});
        _libraryDeletePoseButton=Button("Delete",()=>{if(_browserSelected?.Pose is {Category:"My poses"} sp)ConfirmDeleteSavedPose(sp);});
        _libraryPoseManageRow=Row(_libraryRenamePoseButton,_libraryDeletePoseButton);
        _libraryPoseManageRow.Visible=false;
        _libraryActionBox.AddChild(_libraryPoseManageRow);
        _libraryUseButton=Button(section=="Motions"?"Apply motion / add actor":section=="Poses"?"Apply pose / add actor":"Add to scene",()=>{if(_browserSelected!=null)UseBrowserCard(_browserSelected);});_libraryActionBox.AddChild(_libraryUseButton);
        _library.AddChild(_libraryActionBox);
        _librarySearchDelay=new Timer{OneShot=true,WaitTime=.16};_library.AddChild(_librarySearchDelay);_librarySearchDelay.Timeout+=()=>PopulateLibraryBrowser(true);
        _librarySearch.TextChanged+=_=>{if(!_refreshingBrowser)_librarySearchDelay.Start();};foreach(var filter in new[]{_libraryScope,_libraryGroup,_libraryFamily,_librarySource,_librarySort})filter.ItemSelected+=_=>{if(!_refreshingBrowser)PopulateLibraryBrowser(true);};
        _refreshingBrowser=false;PopulateLibraryBrowser(false);UpdateLibraryFilterLayout();Callable.From(()=>{if(GodotObject.IsInstanceValid(_libraryGrid))_libraryGrid.GetVScrollBar().Value=state.Scroll;}).CallDeferred();
    }
    static void AddBrowserOptions(OptionButton option,string all,IEnumerable<string> values,string selected)
    {option.AddItem(all);option.SetItemMetadata(0,"");foreach(string value in values.Where(v=>v!="").Distinct().Order(StringComparer.OrdinalIgnoreCase)){option.AddItem(value);option.SetItemMetadata(option.ItemCount-1,value);if(value==selected)option.Select(option.ItemCount-1);}}
    void FillLibraryScopes(string selected)
    {
        _libraryScope!.Clear();foreach(string value in new[]{"All items","Favorites","Recently used"}.Concat(LibraryPrefs.Collections.Keys.Order().Select(n=>"Collection: "+n))){_libraryScope.AddItem(value);if(value==selected)_libraryScope.Select(_libraryScope.ItemCount-1);}
    }
    void PopulateLibraryBrowser(bool resetScroll)
    {
        if(_libraryGrid==null||!GodotObject.IsInstanceValid(_libraryGrid))return;_refreshingBrowser=true;var state=LibraryPrefs.View(_category);
        state.Query=_librarySearch!.Text;state.Category=_libraryGroup!.GetSelectedMetadata().AsString();state.Family=_libraryFamily!.GetSelectedMetadata().AsString();state.Source=_librarySource!.GetSelectedMetadata().AsString();state.Scope=_libraryScope!.GetItemText(_libraryScope.Selected);state.Sort=_librarySort!.GetItemText(_librarySort.Selected);
        var query=_browserCatalog.Where(item=>LibraryPrefs.InScope(BrowserKey(item),state.Scope)&&(state.Category==""||BrowserCategory(item)==state.Category)&&(state.Family==""||BrowserFamily(item)==state.Family)&&(state.Source==""||BrowserSource(item)==state.Source)&&LibraryPreferences.Matches(item.Name+" "+item.Detail+" "+BrowserCategory(item)+" "+BrowserSource(item)+" "+string.Join(' ',item.Motion?.Tags??item.Pose?.Tags??Array.Empty<string>()),state.Query));
        _browserResults=(state.Sort=="Recently used"||state.Scope=="Recently used"?query.OrderBy(item=>{int index=LibraryPrefs.Recent.IndexOf(BrowserKey(item));return index<0?int.MaxValue:index;}):state.Sort=="Category"?query.OrderBy(BrowserCategory).ThenBy(item=>item.Name):query.OrderBy(item=>item.Name,StringComparer.OrdinalIgnoreCase)).ToArray();
        _libraryGrid.Clear();foreach(var item in _browserResults){string key=BrowserKey(item);_libraryGrid.AddItem((LibraryPrefs.Favorites.Contains(key)?"★ ":"")+item.Name,LibraryIcon(item));int index=_libraryGrid.ItemCount-1;_libraryGrid.SetItemMetadata(index,key);_libraryGrid.SetItemTooltip(index,item.Name+"\n"+item.Detail);}
        _libraryCount!.Text=_browserResults.Length+" / "+_browserCatalog.Length+" items";
        int selected=Array.FindIndex(_browserResults,item=>BrowserKey(item)==state.Selected);
        if(selected>=0){_libraryGrid.Select(selected);SelectBrowserItem(selected,false);}
        else
        {
            _browserSelected=null;ClearBrowserPreview();
            if(_libraryPreviewHost!=null)_libraryPreviewHost.Visible=false;
            if(_libraryDetailRow!=null)_libraryDetailRow.CustomMinimumSize=new Vector2(0,20);
            if(_libraryActionBox!=null)_libraryActionBox.Visible=false;
            _libraryDetails!.Text=_browserResults.Length==0?"No matching items. Change the filters or search.":"Drag or double-click an item to use.";
            _libraryFavorite!.Disabled=true;_libraryCollection!.Disabled=true;
            if(_libraryUseButton!=null){_libraryUseButton.Disabled=true;_libraryUseButton.Text=_category=="Motions"?"Apply motion / add actor":_category=="Poses"?"Apply pose / add actor":"Add to scene";}
        }
        if(resetScroll){state.Scroll=0;_libraryGrid.GetVScrollBar().Value=0;}_refreshingBrowser=false;UpdateLibraryFilterLayout();SaveLibraryPreferences();
    }
    Texture2D? LibraryIcon(ContentCard item)
    {
        if(item.Animation!=null)return SavedAnimationIcon(item.Animation);
        if(_libraryIcons.TryGetValue(item.Id,out var icon)&&icon!=null)return icon;
        string path="res://assets/content/thumbnails/"+item.Id+".png";
        icon=ResourceLoader.Exists(path)?GD.Load<Texture2D>(path):null;string local=ProjectSettings.GlobalizePath(path);
        if(icon==null&&System.IO.File.Exists(local))icon=ImageTexture.CreateFromImage(Image.LoadFromFile(local));
        if(icon==null&&item.Pose!=null){string saved=SavedPoseLibrary.ThumbnailPath(item.Id);if(System.IO.File.Exists(saved))icon=ImageTexture.CreateFromImage(Image.LoadFromFile(saved));}
        if(icon!=null)icon=CoverWithTrueSides(item.Pose,item.Motion,icon);
        if(icon!=null||item.Pose==null||item.Pose.Category!="My poses")_libraryIcons[item.Id]=icon;
        return icon;
    }
    /// <summary>The covers of human motions and poses were taken of figures with the sides swapped, so they are turned over.</summary>
    static Texture2D CoverWithTrueSides(LibraryPose? pose,LibraryMotion? motion,Texture2D cover)
    {
        if(!(motion?.ActorFamily=="human"||pose!=null&&pose.Pose.RigModelId==null&&!pose.Pose.TrueSides))return cover;
        var image=cover.GetImage();if(image==null||image.IsEmpty()||image.IsCompressed()&&image.Decompress()!=Godot.Error.Ok)return cover;
        image.FlipX();return ImageTexture.CreateFromImage(image);
    }
    void RefreshSavedPoseIcon(string poseId)
    {
        _libraryIcons.Remove(poseId);
        string saved=SavedPoseLibrary.ThumbnailPath(poseId);
        if(!System.IO.File.Exists(saved))return;
        var image=Image.LoadFromFile(saved);
        if(image==null||image.IsEmpty())return;
        var tex=CoverWithTrueSides(FindLibraryPose(poseId),null,ImageTexture.CreateFromImage(image));
        _libraryIcons[poseId]=tex;
        if(_category=="Poses"&&_libraryGrid!=null&&GodotObject.IsInstanceValid(_libraryGrid))
        {
            for(int i=0;i<_browserResults.Length&&i<_libraryGrid.ItemCount;i++)
            {
                if(_browserResults[i].Id!=poseId)continue;
                _libraryGrid.SetItemIcon(i,tex);
                if(_browserSelected?.Id==poseId)SelectBrowserItem(i,false);
                break;
            }
        }
    }
    void ClearBrowserPreview(){if(_libraryPreviewHost==null)return;foreach(Node child in _libraryPreviewHost.GetChildren()){_libraryPreviewHost.RemoveChild(child);child.QueueFree();}}
    void SelectBrowserItem(int index,bool save)
    {
        if(index<0||index>=_browserResults.Length)return;var item=_browserSelected=_browserResults[index];string key=BrowserKey(item);LibraryPrefs.View(_category).Selected=key;
        if(_libraryPreviewHost!=null)_libraryPreviewHost.Visible=true;
        if(_libraryDetailRow!=null)_libraryDetailRow.CustomMinimumSize=new Vector2(0,106);
        if(_libraryActionBox!=null)_libraryActionBox.Visible=true;
        _libraryDetails!.Text=item.Name+"\n"+BrowserCategory(item)+"\n"+BrowserSource(item)+(item.Animation is {} animation?"\n"+animation.Duration.ToString("0.##")+" s · "+AnimationTargetLabel(animation)+"\nEditable keys · replaces target animation":item.Motion!=null?"\n"+item.Motion.Duration.ToString("0.##")+" s · "+BrowserFamilyLabel(item.Motion.ActorFamily):"");
        if(_libraryUseButton!=null){_libraryUseButton.Disabled=false;_libraryUseButton.Text=item.Animation!=null?"Apply and edit animation":_category=="Motions"?"Apply motion / add actor":_category=="Poses"?"Apply pose / add actor":"Add to scene";}
        _libraryFavorite!.Disabled=false;_libraryFavorite.Text=LibraryPrefs.Favorites.Contains(key)?"★ Favorited":"☆ Favorite";_libraryCollection!.Disabled=false;
        if(_libraryPoseManageRow!=null)_libraryPoseManageRow.Visible=item.Pose is {Category:"My poses"};
        ClearBrowserPreview();var preview=CreateContentCard(item);preview.CustomMinimumSize=new Vector2(82,102);_libraryPreviewHost!.AddChild(preview);if(item.Motion!=null)preview.EmitSignal(Control.SignalName.MouseEntered);if(save)SaveLibraryPreferences();
    }
    void UseBrowserItem(int index){if(index>=0&&index<_browserResults.Length)UseBrowserCard(_browserResults[index]);}
    void UseBrowserCard(ContentCard item)
    {try{if(item.Animation!=null)ApplyLibraryAnimation(item.Animation);else if(item.Pose!=null)DropPose(item.Id,_selected!=null&&CompatiblePose(_selected,item.Pose)?_selected:null,new Vector3(0,SceneGroundHeight,0));else if(item.Motion!=null)DropMotion(item.Id,_selected!=null&&CompatibleMotion(_selected,item.Motion)?_selected:null,new Vector3(0,SceneGroundHeight,0));else DropAsset(item.Id,new Vector3(0,SceneGroundHeight,0));}catch(Exception e){Error(e.Message);}}
    void RefreshLibraryCollections()
    {if(_libraryCollection==null)return;var popup=_libraryCollection.GetPopup();popup.Clear();popup.AddItem("New collection…",0);foreach(string name in LibraryPrefs.Collections.Keys.Order())popup.AddItem(name);}
    void AddBrowserItemToCollection(int index)
    {
        if(_browserSelected==null)return;string key=BrowserKey(_browserSelected);
        void Add(string name){LibraryPrefs.Collect(name,key);SaveLibraryPreferences();RefreshLibraryCollections();string scope=_libraryScope!.GetItemText(_libraryScope.Selected);FillLibraryScopes(scope);Status("Added to collection: "+name);}
        if(index>0){Add(_libraryCollection!.GetPopup().GetItemText(index));return;}
        var dialog=new ConfirmationDialog{Title="New library collection",Exclusive=true,Transient=true,MinSize=new Vector2I(360,150)};var content=new VBoxContainer();content.AddChild(Text("Collection name",12));var input=new LineEdit{PlaceholderText="Example: Street pedestrians",CustomMinimumSize=new Vector2(320,30)};content.AddChild(input);dialog.AddChild(content);AddChild(dialog);dialog.Confirmed+=()=>{try{Add(input.Text);}catch(Exception e){Status(e.Message);}dialog.QueueFree();};dialog.Canceled+=()=>dialog.QueueFree();dialog.PopupCentered(new Vector2I(380,160));input.GrabFocus();
    }
    partial class LibraryAssetList:ItemList
    {
        public GoPrevisApp App=null!;
        public override Variant _GetDragData(Vector2 position)
        {
            int index=GetItemAtPosition(position,true);
            if(index<0)
            {
                int near=GetItemAtPosition(position,false);
                if(near>=0&&near<ItemCount&&GetItemRect(near).Grow(6).HasPoint(position))index=near;
            }
            if(index<0||index>=App._browserResults.Length)return default;
            var item=App._browserResults[index];
            if(App._browserSelected!=item)
            {
                int pickedIndex=index;
                Callable.From(()=>{if(GodotObject.IsInstanceValid(this)&&pickedIndex<App._browserResults.Length&&App._browserResults[pickedIndex]==item){Select(pickedIndex);App.SelectBrowserItem(pickedIndex,true);}}).CallDeferred();
            }
            SetDragPreview(CreateLibraryDragPreview(item.Name,App.LibraryIcon(item)));
            return new Godot.Collections.Dictionary{{"goprevis_type",item.Animation!=null?"animation":item.Pose!=null?"pose":item.Motion!=null?"motion":"asset"},{"id",item.Id},{"label",item.Name}};
        }
        public override void _GuiInput(InputEvent input)
        {
            if(input is InputEventKey{Pressed:true,Keycode:Key.Delete})
            {
                AcceptEvent();
                if(App._browserSelected?.Pose is {Category:"My poses"} savedPose)App.ConfirmDeleteSavedPose(savedPose);
                else App.Status("Library assets stay in the catalog. Use Favorites or collections to organize them.");
            }
            else if(input is InputEventKey{Pressed:true,Keycode:Key.F2}&&App._browserSelected?.Pose is {Category:"My poses"} renamePose)
            {
                AcceptEvent();
                App.OpenRenameSavedPoseDialog(renamePose);
            }
        }
    }
}
