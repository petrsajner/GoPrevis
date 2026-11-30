using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis;

/// <summary>Search and select an exact route in the public OpenRouter catalog.</summary>
internal partial class DirectorModelBrowser : ConfirmationDialog
{
    internal LineEdit SearchField { get; private set; }=null!;
    internal Tree Results { get; private set; }=null!;
    internal Button RefreshButton { get; private set; }=null!;
    internal Label CatalogStatus { get; private set; }=null!;
    internal Label Details { get; private set; }=null!;
    internal int MatchCount=>_matches.Count;
    internal DirectorCatalogModel? Highlighted { get; private set; }
    DirectorCatalogSnapshot _snapshot=null!;
    IReadOnlyList<DirectorCatalogModel> _matches=Array.Empty<DirectorCatalogModel>();
    Func<CancellationToken,Task<DirectorCatalogSnapshot>> _fetch=null!;
    Action<DirectorCatalogSnapshot> _onFetched=null!;
    Action<DirectorCatalogModel> _onAccepted=null!;
    CancellationTokenSource? _fetchCancellation;
    string _preferredId="";
    bool _closed,_rebuilding,_failed;

    internal void ShowModels(DirectorCatalogSnapshot snapshot,string selectedId,
        Func<CancellationToken,Task<DirectorCatalogSnapshot>> fetch,Action<DirectorCatalogSnapshot> onFetched,
        Action<DirectorCatalogModel> onAccepted)
    {
        _snapshot=snapshot;_preferredId=selectedId;
        _fetch=fetch;_onFetched=onFetched;_onAccepted=onAccepted;
        Title="Choose an OpenRouter model";Exclusive=true;Transient=true;WrapControls=false;
        MinSize=new Vector2I(440,350);DialogHideOnOk=false;
        GetOkButton().Text="Use model";
        var content=new VBoxContainer();content.AddThemeConstantOverride("separation",7);
        AddChild(content);
        var header=new HBoxContainer();content.AddChild(header);
        SearchField=new LineEdit{PlaceholderText="Search by model name or provider…",ClearButtonEnabled=true,
            SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
        header.AddChild(SearchField);
        RefreshButton=new Button{Text="Refresh",TooltipText="Update the public OpenRouter catalog."};
        header.AddChild(RefreshButton);
        CatalogStatus=new Label{ClipText=true};CatalogStatus.AddThemeFontSizeOverride("font_size",11);
        content.AddChild(CatalogStatus);
        Results=new Tree{Columns=2,ColumnTitlesVisible=true,HideRoot=true,SelectMode=Tree.SelectModeEnum.Row,
            SizeFlagsVertical=Control.SizeFlags.ExpandFill,SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,
            FocusMode=Control.FocusModeEnum.All};
        Results.SetColumnTitle(0,"Model");Results.SetColumnTitle(1,"USD / 1M · in / out");
        Results.SetColumnExpand(1,false);Results.SetColumnCustomMinimumWidth(1,150);
        content.AddChild(Results);
        Details=new Label{AutowrapMode=TextServer.AutowrapMode.WordSmart,CustomMinimumSize=new Vector2(0,42)};
        Details.AddThemeFontSizeOverride("font_size",12);content.AddChild(Details);
        SearchField.TextChanged+=_=>Populate();
        SearchField.TextSubmitted+=_=>AcceptSelection();
        SearchField.GuiInput+=NavigateSearch;
        Results.ItemSelected+=UpdateDetails;
        Results.ItemActivated+=AcceptSelection;
        RefreshButton.Pressed+=()=>_=Fetch();
        Confirmed+=AcceptSelection;Canceled+=CloseBrowser;
        VisibilityChanged+=()=>{if(!Visible)CloseBrowser();};
        TreeExiting+=()=>{_closed=true;_fetchCancellation?.Cancel();};
        Populate();
        PopupCenteredClamped(new Vector2I(620,465),.92f);
        // Embedded Godot dialogs place their action buttons directly on the viewport.
        // Lay out the scrolling content above that area, including after resize.
        void FitContent()
        {
            content.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            content.OffsetLeft=10;content.OffsetRight=-10;content.OffsetTop=8;content.OffsetBottom=-50;
            content.QueueSort();
        }
        SizeChanged+=FitContent;FitContent();
        SearchField.GrabFocus();
        if(!snapshot.IsFresh)_=Fetch();
    }

    void Populate()
    {
        _matches=DirectorModelCatalog.Search(_snapshot.Models,SearchField.Text);
        RefreshStatus();
        _rebuilding=true;
        try
        {
            Results.Clear();var root=Results.CreateItem();TreeItem? active=null,first=null;
            foreach(var model in _matches)
            {
                var row=Results.CreateItem(root);first??=row;
                row.SetText(0,model.Name);
                row.SetMetadata(0,model.Id);
                row.SetTooltipText(0,model.Id);
                row.SetText(1,Price(model.InputPerMillionUsd)+" / "+Price(model.OutputPerMillionUsd));
                row.SetTooltipText(1,model.PriceLabel);
                if(model.Id==_preferredId)active=row;
            }
            active??=first;active?.Select(0);
            if(active!=null)Results.ScrollToItem(active);
        }
        finally{_rebuilding=false;}
        UpdateDetails();
    }
    static string Price(decimal? price)=>price?.ToString("0.######",CultureInfo.InvariantCulture)??"—";

    void UpdateDetails()
    {
        if(_rebuilding)return;
        var selected=Results.GetSelected();
        string id=selected?.GetMetadata(0).AsString()??"";
        Highlighted=_matches.FirstOrDefault(m=>m.Id==id);
        GetOkButton().Disabled=Highlighted==null;
        if(Highlighted is not {} model)
        {Details.Text="No matching models. Try a different model name or provider.";return;}
        string context=model.ContextLength is {} length?" · "+length.ToString("N0",CultureInfo.InvariantCulture)+" context tokens":"";
        Details.Text=model.Id+"\n"+model.PriceLabel+context;
    }
    void NavigateSearch(InputEvent input)
    {
        if(input is not InputEventKey {Pressed:true} key||key.Keycode is not (Key.Up or Key.Down))return;
        var current=Results.GetSelected();
        var row=key.Keycode==Key.Down?current?.GetNext():current?.GetPrev();
        if(row!=null){row.Select(0);Results.ScrollToItem(row);}
        SearchField.AcceptEvent();
    }
    void RefreshStatus()
    {
        string origin=_snapshot.Source switch { DirectorCatalogSource.Bundled=>"Included catalog",DirectorCatalogSource.Live=>"Online catalog",_=>"Saved catalog" };
        string prefix=_fetchCancellation!=null?"Updating…":_failed?"Update unavailable · "+origin:origin;
        CatalogStatus.Text=prefix+" · "+_matches.Count.ToString(CultureInfo.InvariantCulture)+" models with tools and image input";
        CatalogStatus.TooltipText=_snapshot.FetchedAtUtc is {} time
            ?"Catalog recorded "+time.ToUniversalTime().ToString("yyyy-MM-dd HH:mm 'UTC'",CultureInfo.InvariantCulture)
            :"Models that support AI Director's tools and visual review.";
    }
    async Task Fetch()
    {
        if(_closed||_fetchCancellation!=null)return;
        using var cancellation=new CancellationTokenSource();
        _fetchCancellation=cancellation;_failed=false;RefreshButton.Disabled=true;RefreshStatus();
        try
        {
            var fetched=await _fetch(cancellation.Token);
            if(_closed||cancellation.IsCancellationRequested)return;
            _preferredId=Highlighted?.Id??_preferredId;
            _snapshot=fetched;_onFetched(fetched);Populate();
        }
        catch(OperationCanceledException) when(cancellation.IsCancellationRequested){}
        catch(Exception)
        {
            if(!_closed){_failed=true;RefreshButton.TooltipText="The catalog refresh failed. Click to retry.";}
        }
        finally
        {
            _fetchCancellation=null;
            if(!_closed){RefreshButton.Disabled=false;RefreshStatus();}
        }
    }
    void AcceptSelection()
    {
        if(_closed||Highlighted==null)return;
        var model=Highlighted;
        try{_onAccepted(model);CloseBrowser();}
        catch(Exception e){Details.Text="Could not save this model: "+e.Message;}
    }
    void CloseBrowser()
    {
        if(_closed)return;
        _closed=true;_fetchCancellation?.Cancel();Hide();QueueFree();
    }
}
