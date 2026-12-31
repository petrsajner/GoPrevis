using Godot;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    Button _aiBrowseModels=null!;
    OptionButton? _connectionModelChoice;
    Label? _aiModelPrice;
    Button? _vividiaConnectionButton;
    DirectorCatalogSnapshot? _directorModelCatalog;
    DirectorModelBrowser? _directorModelBrowser;
    string? _resumeConnectionProvider,_resumeConnectionModel;
    string ConnectionProvider=>_resumeConnectionProvider??AiSettings.Provider;
    string ModelCatalogCachePath=>ProjectSettings.GlobalizePath(DiagnosticRun
        ?"res://output/test-settings/openrouter-models.json":"user://cache/openrouter-models.json");
    Func<string,CancellationToken,Task<DirectorCatalogSnapshot>> _refreshDirectorModels=
        (path,token)=>DirectorModelCatalog.RefreshAsync(path,token);

    static string ProviderLabel(string provider)=>provider switch
    {
        "openrouter"=>"OpenRouter","openai"=>"OpenAI", "gemini"=>"Google",AiConnectionSettings.LocalProvider=>"Marvin", _=>provider
    };

    OptionButton NewDirectorModelChoice()
    {
        var choice=new OptionButton
        {
            FitToLongestItem=false,ClipText=true,SizeFlagsHorizontal=SizeFlags.ExpandFill,
            TooltipText="Choose a featured or budget model. Browse models searches the OpenRouter catalog."
        };
        choice.ItemSelected+=index=>
        {
            if(_aiBusy)return;
            string id=choice.GetItemMetadata((int)index).AsString();
            if(id=="custom")return;
            if(AiConnectionSettings.Presets.Any(model=>model.Id==id))
                ChangeDirectorModel(()=>AiSettings.ProfileId=id);
        };
        return choice;
    }

    void SynchronizeModelChoices()
    {
        void Sync(OptionButton? choice)
        {
            if(choice==null||!GodotObject.IsInstanceValid(choice)||!choice.IsInsideTree())return;
            choice.Clear();
            string lastSection="";
            foreach(var model in AiConnectionSettings.Presets)
            {
                string section=model.Provider==AiConnectionSettings.LocalProvider?"On this computer":model.Provider!="openrouter"?"Direct connections":model.IsBudget?"Budget":"Featured";
                if(section!=lastSection){choice.AddSeparator(section);lastSection=section;}
                string name=model.Provider=="openrouter"?model.Name:model.Name+" · "+ProviderLabel(model.Provider);
                choice.AddItem(name);
                int index=choice.ItemCount-1;
                choice.SetItemMetadata(index,model.Id);
                choice.GetPopup().SetItemTooltip(index,model.Provider==AiConnectionSettings.LocalProvider
                    ?"The model Marvin runs on this computer. No key and no cost.":model.Model+" · "+ProviderLabel(model.Provider));
                if(model.Id==AiSettings.ProfileId)choice.Select(index);
            }
            if(AiSettings.IsCustom)
            {
                choice.AddSeparator("From catalog");
                string caption=_directorModelCatalog?.Models.FirstOrDefault(m=>m.Id==AiSettings.Model)?.Name??AiSettings.DisplayName;
                choice.AddItem(caption);
                int index=choice.ItemCount-1;
                choice.SetItemMetadata(index,"custom");
                choice.GetPopup().SetItemTooltip(index,AiSettings.Model+" · OpenRouter");
                choice.Select(index);
            }
        }
        Sync(_aiModelChoice);Sync(_connectionModelChoice);
    }

    void ChangeDirectorModel(Action change)
    {
        string previousProvider=AiSettings.Provider;
        change();
        // A key that is still being typed belongs only to its original provider.
        if(previousProvider!=AiSettings.Provider && _aiKeyInput!=null && GodotObject.IsInstanceValid(_aiKeyInput))
            _aiKeyInput.Clear();
        AiSettings.Save(AiSettingsPath);
        RefreshAiConnection();
    }

    DirectorCatalogSnapshot CurrentDirectorModels()=>_directorModelCatalog??=DirectorModelCatalog.Load(ModelCatalogCachePath);

    void RefreshModelConnectionPanel()
    {
        if(_aiConnectionDialog==null||!GodotObject.IsInstanceValid(_aiConnectionDialog)||!_aiConnectionDialog.IsInsideTree())return;
        if(_aiModelPrice==null||!GodotObject.IsInstanceValid(_aiModelPrice)||!_aiConnectionDialog.IsAncestorOf(_aiModelPrice))return;
        string provider=ConnectionProvider;bool local=provider==AiConnectionSettings.LocalProvider;
        _aiKeyInput.Visible=_aiSpendingRow.Visible=!local;_aiMarvinAddress.Visible=local;
        _aiConnectionInfo.Text=local?"Marvin runs the model on this computer, so no key is needed. Leave the address empty to find Marvin by itself."
            :"Use your provider key. Keys stay on this computer and are excluded from saved projects and exports.";
        string modelId=_resumeConnectionModel??AiSettings.Model;
        _aiConnectionDialog.Title="AI connection · "+ProviderLabel(provider);
        _aiKeyInput.PlaceholderText=ProviderLabel(provider)+" API key · leave blank to keep current key";
        string? price=provider=="openrouter"
            ?CurrentDirectorModels().Models.FirstOrDefault(m=>m.Id==modelId)?.PriceLabel:null;
        if(local){_aiModelPrice.Text="No cost. The model can be changed in Marvin; choose one that sees images.";_aiModelPrice.TooltipText="";}
        else{
        _aiModelPrice.Text=price==null?ProviderLabel(provider)+" pricing applies to "+(_resumeConnectionModel??AiSettings.DisplayName)+".":price;
        _aiModelPrice.TooltipText=modelId;}
        if(_vividiaConnectionButton!=null&&GodotObject.IsInstanceValid(_vividiaConnectionButton))
        {
            bool offered=AiCredentials.VividiaTarget(provider)!=null && (AiSettings.UseVividia||AiCredentials.VividiaHas(provider));
            _vividiaConnectionButton.Visible=offered;
            _vividiaConnectionButton.Text=offered?(AiSettings.UseVividia?"Stop using the Vividia key":"Use existing Vividia key"):"";
        }
    }

    void OpenAiModelBrowser(Window parent)
    {
        if(_aiBusy)return;
        if(_directorModelBrowser!=null&&GodotObject.IsInstanceValid(_directorModelBrowser)&&_directorModelBrowser.Visible)return;
        var browser=new DirectorModelBrowser();
        _directorModelBrowser=browser;
        parent.AddChild(browser);
        browser.ShowModels(CurrentDirectorModels(),AiSettings.Provider=="openrouter"?AiSettings.Model:"",
            token=>_refreshDirectorModels(ModelCatalogCachePath,token),
            snapshot=>{_directorModelCatalog=snapshot;RefreshAiConnection();},
            model=>ChangeDirectorModel(()=>
            {
                var preset=AiConnectionSettings.Presets.FirstOrDefault(p=>p.Provider=="openrouter"&&p.Model==model.Id);
                if(preset!=null)AiSettings.ProfileId=preset.Id;
                else AiSettings.SelectCustom(model.Id,model.Name);
            }));
    }
}
