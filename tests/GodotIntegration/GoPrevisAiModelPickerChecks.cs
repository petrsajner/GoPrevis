using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    async Task RunAiModelPickerChecksAndQuit()
    {
        var folder=Path.GetFullPath(ProjectSettings.GlobalizePath("res://output/ai-model-picker-checks/run-"+Guid.NewGuid().ToString("N")[..10]));
        Directory.CreateDirectory(folder);
        int checks=0;
        void Check(bool ok,string note){Require(ok,"AI model picker: "+note);checks++;}
        var window=GetWindow();var size=window.Size;var mode=window.Mode;float scale=window.ContentScaleFactor;
        var settings=_aiSettings;var catalog=_directorModelCatalog;var originalFetch=_refreshDirectorModels;
        var before=File.Exists(AiSettingsPath)?File.ReadAllBytes(AiSettingsPath):null;
        async Task Settle(){for(int i=0;i<4;i++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);}
        void Search(DirectorModelBrowser browser,string query)
        {browser.SearchField.Text=query;browser.SearchField.EmitSignal(LineEdit.SignalName.TextChanged,query);}
        void SelectPreset(OptionButton choice,string id)
        {
            var index=Enumerable.Range(0,choice.ItemCount).Single(i=>!choice.GetPopup().IsItemSeparator(i)&&choice.GetItemMetadata(i).AsString()==id);
            choice.Select(index);choice.EmitSignal(OptionButton.SignalName.ItemSelected,(long)index);
        }
        try
        {
            window.Mode=Window.ModeEnum.Windowed;window.ContentScaleFactor=1;window.Size=new Vector2I(1100,700);
            _aiSettings=new AiConnectionSettings();
            _directorModelCatalog=new DirectorCatalogSnapshot(DirectorModelCatalog.Bundled,DateTimeOffset.UtcNow,DirectorCatalogSource.Bundled);
            int downloads=0;
            _refreshDirectorModels=(_,_)=>{downloads++;return Task.FromException<DirectorCatalogSnapshot>(new IOException("Fixture offline"));};
            await OpenAiDirectorAsync();await Settle();
            Check(_aiDialog!.Size.Y<window.Size.Y-24&&_aiBuild.GetGlobalRect().End.Y<=_aiDialog.GetVisibleRect().Size.Y+1,
                "the Director's main model and build controls fit the 1100 × 700 desktop");
            Check(_aiModelChoice.GetSelectedMetadata().AsString()==AiConnectionSettings.DefaultProfile,"the model control resolves the default by stable ID");
            var labels=Enumerable.Range(0,_aiModelChoice.ItemCount).Select(_aiModelChoice.GetItemText).ToArray();
            Check(labels.Contains("GPT-6.2 Astra")&&labels.Contains("GPT-6.2 Sol")&&labels.Contains("Claude Fable 5.2")&&labels.Contains("Gemini 4 Neon"),"all four requested models appear by name");
            Check(labels.Contains("Budget")&&labels.Contains("GPT-6 Luna")&&labels.Contains("Claude Haiku 5.5")&&labels.Contains("Gemini 3.8 Flash"),"the three economical models have a visible Budget group");
            SelectPreset(_aiModelChoice,"google/gemini-3.8-flash");
            Check(AiSettings.Provider=="openrouter"&&AiSettings.Model=="google/gemini-3.8-flash","the budget Gemini choice routes through OpenRouter");
            _aiBrowseModels.EmitSignal(BaseButton.SignalName.Pressed);await Settle();
            var browser=_directorModelBrowser!;
            Check(browser.Visible&&browser.GetParent()==_aiDialog&&browser.SearchField.HasFocus(),"Browse models opens the catalog and focuses the search");
            Check(downloads==1&&browser.MatchCount==DirectorModelCatalog.Bundled.Count&&browser.CatalogStatus.Text.Contains("Update unavailable"),"a failed refresh leaves the included catalog usable");
            Search(browser,"fable");Check(browser.MatchCount>0&&browser.Highlighted!=null,"typing a partial model name finds compatible results");
            var chosen=browser.Results.GetRoot().GetChildren().First(row=>row.GetMetadata(0).AsString()=="anthropic/claude-fable-5.2");
            chosen.Select(0);browser.Results.EmitSignal(Tree.SignalName.ItemActivated);await Settle();
            Check(AiSettings.Model=="anthropic/claude-fable-5.2"&&_aiModelChoice.GetSelectedMetadata().AsString()==AiSettings.ProfileId,"activating a result selects its exact route and synchronizes the main control");
            var persisted=AiConnectionSettings.Load(AiSettingsPath);
            Check(persisted.ProfileId==AiSettings.ProfileId&&persisted.Model==AiSettings.Model,"a confirmed selection survives reloading settings");
            await OpenAiConnectionAsync();await Settle();
            Check(_connectionModelChoice!.GetSelectedMetadata().AsString()==AiSettings.ProfileId&&_aiModelPrice!.Text.Contains("1M"),"connection settings mirror the current model and its catalog price");
            _aiKeyInput.Text="unsubmitted-fixture-key";
            SelectPreset(_connectionModelChoice,"direct:google/gemini-3.8-flash");
            Check(AiSettings.Provider=="gemini"&&_aiKeyInput.Text==""&&_aiConnectionDialog!.Title.Contains("Google"),"changing providers clears an unsubmitted key and updates the provider label");
            var extra=new DirectorCatalogModel("fixture/studio-model","Fixture Studio Model",.25m,1.2m,64000,8192,false);
            var provided=new DirectorCatalogSnapshot(DirectorModelCatalog.Bundled.Concat(new[]{extra}).ToArray(),DateTimeOffset.UtcNow,DirectorCatalogSource.Live);
            var update=new TaskCompletionSource<DirectorCatalogSnapshot>();
            _refreshDirectorModels=(_,_)=>update.Task;
            var browse=Descendants(_aiConnectionDialog!).OfType<Button>().Single(b=>b.Text=="Browse models…");
            browse.EmitSignal(BaseButton.SignalName.Pressed);await Settle();browser=_directorModelBrowser!;
            Check(browser.Visible&&browser.GetParent()==_aiConnectionDialog&&browser.CatalogStatus.Text.Contains("Updating")&&browser.RefreshButton.Disabled,"the connection dialog can browse while refresh is pending");
            Search(browser,"zz_no_such_model");Check(browser.MatchCount==0&&browser.GetOkButton().Disabled,"an empty search result cannot be confirmed");
            Search(browser,"fixture studio");update.SetResult(provided);await Settle();
            Check(browser.SearchField.Text=="fixture studio"&&browser.MatchCount==1&&browser.Highlighted?.Id==extra.Id,"refresh preserves the query and exposes newly listed models");
            browser.SearchField.EmitSignal(LineEdit.SignalName.TextSubmitted,browser.SearchField.Text);await Settle();
            var custom=AiConnectionSettings.Load(AiSettingsPath);
            Check(custom.IsCustom&&custom.Model==extra.Id&&custom.DisplayName==extra.Name&&_aiModelChoice.GetItemText(_aiModelChoice.Selected).Contains(extra.Name),"Enter persists a catalog choice and its friendly name without manual ID entry");
            Check(_aiModelPrice!.Text.Contains(extra.PriceLabel)&&_aiKeyInput.Text==""&&_aiConnectionDialog!.Title.Contains("OpenRouter"),"a catalog selection updates the connection price and destination");
            browse.EmitSignal(BaseButton.SignalName.Pressed);await Settle();browser=_directorModelBrowser!;
            Search(browser,"gemini");await Settle();
            var budgetGemini=browser.Results.GetRoot().GetChildren().Single(r=>r.GetMetadata(0).AsString()=="google/gemini-3.8-flash");
            budgetGemini.Select(0);browser.Results.ScrollToItem(budgetGemini);await Settle();
            Check(browser.Results.Size.Y>=85&&browser.GetOkButton().IsVisibleInTree()&&browser.Size.X<=window.Size.X&&browser.Size.Y<=window.Size.Y,"model results and confirmation fit a compact desktop window");
            Check(browser.Results.GetGlobalRect().End.Y<=browser.Details.GetGlobalRect().Position.Y+1&&browser.Details.GetGlobalRect().End.Y<=browser.GetOkButton().GetGlobalRect().Position.Y,
                $"the scrollable results, selected model details and confirmation occupy separate rows (list end {browser.Results.GetGlobalRect().End.Y:0}, details {browser.Details.GetGlobalRect().Position.Y:0}–{browser.Details.GetGlobalRect().End.Y:0}, buttons {browser.GetOkButton().GetGlobalRect().Position.Y:0})");
            if(DisplayServer.GetName()!="headless")
            {
                await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                using var shot=GetViewport().GetTexture().GetImage();shot.SavePng(Path.Combine(folder,"search-gemini.png"));
            }
            browser.GetCancelButton().EmitSignal(BaseButton.SignalName.Pressed);await Settle();
            Check(AiSettings.IsCustom&&AiSettings.Model==extra.Id,"Cancel preserves the current model while a different query is highlighted");
            await OpenAiConnectionAsync("gemini","gemini-3.8-flash");await Settle();
            Check(ConnectionProvider=="gemini"&&_aiConnectionDialog!.Title.Contains("Google")&&_aiKeyInput.PlaceholderText.StartsWith("Google")&&
                _connectionModelChoice==null&&AiSettings.IsCustom&&AiSettings.Model==extra.Id,
                "a paused request's connection uses its saved provider and model while keeping the current Director choice");
            GD.Print($"AI_MODEL_PICKER_OK checks={checks} output={folder}");GetTree().Quit(0);
        }
        catch(Exception error){GD.PushError("AI_MODEL_PICKER_FAILED "+error);GetTree().Quit(1);}
        finally
        {
            _refreshDirectorModels=originalFetch;_directorModelCatalog=catalog;_aiSettings=settings;
            if(before==null){if(File.Exists(AiSettingsPath))File.Delete(AiSettingsPath);}else File.WriteAllBytes(AiSettingsPath,before);
            window.Mode=mode;window.ContentScaleFactor=scale;window.Size=size;
        }
    }
}
