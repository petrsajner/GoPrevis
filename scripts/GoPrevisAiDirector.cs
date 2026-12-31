using Godot;
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    bool _aiBusy,_aiReplaceScene;
    bool _aiShuttingDown;
    AcceptDialog? _aiDialog,_aiConnectionDialog;
    OptionButton _aiModelChoice=null!,_aiModeChoice=null!;
    TextEdit _aiPrompt=null!;
    Label _aiProgress=null!,_aiConnectionStatus=null!;
    RichTextLabel _aiResult=null!;
    Button _aiBuild=null!,_aiCancel=null!,_aiView=null!,_aiResume=null!;
    LineEdit _aiKeyInput=null!;
    ProgressBar _aiActivity=null!;
    MenuButton _aiExamples=null!;
    CancellationTokenSource? _aiCancellation;
    AiDirectorClient? _aiService;
    AiDirectorResult? _aiLastResult;
    AiConnectionSettings? _aiSettings;
    AiGenerationSession? _aiSession;
    readonly System.Collections.Generic.List<AiPreviewImage> _aiReferences=new();
    DateTime _aiStarted;
    string AiSettingsPath=>ProjectSettings.GlobalizePath(DiagnosticRun?"res://output/test-settings/ai-connections.json":"user://settings/ai-connections.json");
    AiConnectionSettings AiSettings=>_aiSettings??=AiConnectionSettings.Load(AiSettingsPath);
    string AiSessionPath=>ProjectSettings.GlobalizePath(DiagnosticRun?"res://output/test-settings/ai-session.json":"user://ai-sessions/current.json");
    static readonly string[] AiExamplePrompts={
        "Create a 10 second shot. A blue car starts parked, accelerates, turns left along a curved road and comes to a smooth stop. Add a few trees and two roadside buildings. A 35 mm camera follows the car from behind and to its right, looking at the car throughout. Keep it in frame. Use editable paths and an eased start and stop.",
        "Create an 8 second cafe shot with a table, two chairs and two people. One person is seated on a chair; the other walks toward the table with a walking motion. A wide camera slowly dollies closer while looking at the walking person. Add a second static overview camera.",
        "Create an 8 second shot in a park. A dog runs along a curved path toward a standing person and stops near them. Use actual compatible dog animation clips and transition from run to idle. The camera tracks the dog. Add a bench and a few trees."};
    void OpenAiDirector()=>RunSafeAsync(OpenAiDirectorAsync,"AI Director");
    async Task OpenAiDirectorAsync()
    {
        if(_exportBusy)return;
        if(_aiDialog==null)BuildAiDirector();RefreshAiConnection();
        var size=new Vector2I(650,Math.Clamp((int)GetViewportRect().Size.Y-56,600,700));
        _aiDialog!.Size=size;
        // Wrapped labels need their real width before AcceptDialog measures its minimum.
        for(int i=0;i<3;i++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
        if(_aiShuttingDown||!IsInsideTree())return;_aiDialog.Size=size;_aiDialog.PopupCentered(size);FitAiDialogContent(_aiDialog);
    }
    void BuildAiDirector()
    {
        _=CurrentDirectorModels();
        _aiDialog=new AcceptDialog{Title="AI Director",Exclusive=true,Transient=true,Unresizable=false,WrapControls=false,MinSize=new Vector2I(620,600)};AddChild(_aiDialog);_aiDialog.GetOkButton().Hide();_aiDialog.CloseRequested+=()=>_aiCancellation?.Cancel();_aiDialog.Canceled+=()=>_aiCancellation?.Cancel();
        var panel=new VBoxContainer{CustomMinimumSize=new Vector2(610,575)};panel.AddThemeConstantOverride("separation",9);_aiDialog.AddChild(panel);
        var intro=Text("Optional AI assistance for building and editing shots. All manual tools and exports work without a key. Describe a shot or a scene with several shots below; AI uses your library and changes stay editable and undoable.",12,true);intro.CustomMinimumSize=new Vector2(600,0);intro.AutowrapMode=TextServer.AutowrapMode.WordSmart;panel.AddChild(intro);
        _aiModelChoice=NewDirectorModelChoice();
        _aiBrowseModels=Button("Browse models…",()=>OpenAiModelBrowser(_aiDialog));
        _aiBrowseModels.TooltipText="Search all compatible OpenRouter models by name.";
        panel.AddChild(Row(_aiModelChoice,_aiBrowseModels,Button("Connection…",OpenAiConnection)));
        _aiConnectionStatus=Text("",11,true);_aiConnectionStatus.ClipText=true;_aiConnectionStatus.SizeFlagsHorizontal=SizeFlags.ExpandFill;
        _aiThinking=NewMarvinThinkingChoice();panel.AddChild(Row(_aiConnectionStatus,_aiThinking));
        _aiModeChoice=new OptionButton();_aiModeChoice.AddItem("Edit current scene");_aiModeChoice.AddItem("New scene · replace current shot (Undo available)");panel.AddChild(_aiModeChoice);
        var examples=_aiExamples=new MenuButton{Text="Examples"};foreach(string title in new[]{"Car starts, turns and stops","Cafe with seated and walking people","Dog runs to a person"})examples.GetPopup().AddItem(title);examples.GetPopup().IdPressed+=index=>{_aiPrompt.Text=AiExamplePrompts[(int)index];_aiModeChoice.Select(1);};_aiReferencesButton=Button("References · 0",OpenAiReferences);panel.AddChild(Row(Text("Shot description",12,true),Space(),_aiReferencesButton,examples));
        _aiPrompt=new TextEdit{PlaceholderText="Example: A woman walks to a table, stops and turns her head. The camera follows her, then slowly moves closer.",CustomMinimumSize=new Vector2(0,185),SizeFlagsVertical=SizeFlags.ExpandFill,WrapMode=TextEdit.LineWrappingMode.Boundary};panel.AddChild(_aiPrompt);
        _aiPrompt.GuiInput+=input=>{if(input is InputEventKey{Pressed:true,Echo:false,CtrlPressed:true,Keycode:Key.Enter}){_aiPrompt.AcceptEvent();_=BuildAiShot();}};
        _aiProgress=Text("Ready · Ctrl+Enter to build",11,true);_aiProgress.ClipText=true;panel.AddChild(_aiProgress);
        _aiActivity=new ProgressBar{Indeterminate=true,ShowPercentage=false,CustomMinimumSize=new Vector2(0,5),Visible=false};panel.AddChild(_aiActivity);
        _aiResult=new RichTextLabel{BbcodeEnabled=false,ScrollActive=true,CustomMinimumSize=new Vector2(0,82),SizeFlagsVertical=SizeFlags.ExpandFill};panel.AddChild(_aiResult);
        _aiBuild=Button("Build shot",()=>{_=BuildAiShot();});
        _aiBuild.AddThemeStyleboxOverride("normal",Style(new Color("684dcc"),6,new Color("8f76f0")));
        _aiBuild.AddThemeStyleboxOverride("hover",Style(new Color("785de0"),6,new Color("a893f8")));
        _aiBuild.AddThemeStyleboxOverride("disabled",Style(new Color("262333"),6,new Color("3a354d")));
        _aiBuild.AddThemeColorOverride("font_color",Colors.White);
        _aiCancel=Button("Cancel",()=>_aiCancellation?.Cancel());_aiCancel.Disabled=true;
        _aiResume=Button("Resume",()=>{_=BuildAiShot(true);});_aiResume.TooltipText="Continue the saved request. Its starting scene is restored when necessary; your current scene remains in Undo.";_aiSession??=AiGenerationSession.Load(AiSessionPath);_aiResume.Disabled=_aiSession==null||_aiSession.Status=="Completed";
        _aiView=Button("View shot",()=>{_aiDialog.Hide();SelectCamera(_cameras.First(c=>c.Id==ActiveCameraId));if(!_pilot)TogglePilot();});_aiView.Disabled=true;panel.AddChild(Row(_aiBuild,_aiCancel,_aiResume,Space(),_aiView,Button("Close",()=>{if(_aiBusy){_aiCancellation?.Cancel();Status("Cancelling AI Director…");}else _aiDialog.Hide();})));
        RefreshAiConnection();
    }
    static void FitAiDialogContent(AcceptDialog dialog)
    {
        if(dialog.GetChildren().OfType<VBoxContainer>().FirstOrDefault() is not {} content)return;
        content.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);content.OffsetLeft=9;content.OffsetTop=9;content.OffsetRight=-9;content.OffsetBottom=-16;
        content.UpdateMinimumSize();content.Size=dialog.GetVisibleRect().Size-new Vector2(18,25);content.QueueSort();
    }
    void RefreshAiConnection()
    {
        if(_aiDialog==null)return;
        SynchronizeModelChoices();_aiThinking.Visible=AiSettings.IsLocal;_marvinWatch++;
        if(AiSettings.IsLocal)
        {
            _aiBuild.Disabled=_aiBusy;RefreshModelConnectionPanel();_=WatchMarvinAsync();return;
        }
        _aiConnectionStatus.TooltipText="";
        bool available=AiCredentials.Has(AiSettings.Provider,AiSettings.UseVividia);
        bool listed=AiSettings.Provider!="openrouter"||CurrentDirectorModels().Models.Any(model=>model.Id==AiSettings.Model);
        _aiConnectionStatus.Text=!listed?"Model unavailable in this catalog · Browse models to refresh or choose another":
            available?"API key available · "+AiCredentials.Source(AiSettings.Provider,AiSettings.UseVividia):"No API key · open Connection to add your provider key";
        _aiBuild.Disabled=_aiBusy||!available||!listed;
        RefreshModelConnectionPanel();RefreshDirectorSettings();
    }
    void OpenAiConnection()=>RunSafeAsync(()=>OpenAiConnectionAsync(),"AI connection");
    async Task OpenAiConnectionAsync(string? resumeProvider=null,string? resumeModel=null)
    {
        if(_aiBusy)return;
        if(_aiDialog==null)BuildAiDirector();
        if(_aiConnectionDialog!=null){_aiConnectionDialog.GetParent().RemoveChild(_aiConnectionDialog);_aiConnectionDialog.QueueFree();}
        _resumeConnectionProvider=resumeProvider;_resumeConnectionModel=resumeModel;
        _aiConnectionDialog=new AcceptDialog{Title="AI connection · "+ProviderLabel(ConnectionProvider),Exclusive=true,Transient=true,WrapControls=false,MinSize=new Vector2I(520,270)};(_aiDialog!.Visible||_settingsDialog==null?_aiDialog:_settingsDialog).AddChild(_aiConnectionDialog);_aiConnectionDialog.GetOkButton().Hide();
        var panel=new VBoxContainer{CustomMinimumSize=new Vector2(500,225)};panel.AddThemeConstantOverride("separation",10);_aiConnectionDialog.AddChild(panel);
        if(resumeProvider==null)
        {
            _connectionModelChoice=NewDirectorModelChoice();
            panel.AddChild(Row(_connectionModelChoice,Button("Browse models…",()=>OpenAiModelBrowser(_aiConnectionDialog))));
        }
        else
        {
            _connectionModelChoice=null;
            var resumed=Text("Resume with "+resumeModel,12);resumed.ClipText=true;resumed.TooltipText=resumeModel;
            panel.AddChild(resumed);
        }
        var info=_aiConnectionInfo=Text("",12,true);info.CustomMinimumSize=new Vector2(500,0);info.AutowrapMode=TextServer.AutowrapMode.WordSmart;panel.AddChild(info);
        _aiKeyInput=new LineEdit{Secret=true,PlaceholderText="API key · leave blank to keep the current connection"};panel.AddChild(_aiKeyInput);
        _aiMarvinAddress=new LineEdit{Text=AiSettings.MarvinAddress,PlaceholderText="Marvin address · "+MarvinConnection.DefaultAddress};panel.AddChild(_aiMarvinAddress);
        var budgetSpin=Spin(0,100,.25,(double)AiSettings.MaxEstimatedUsd);budgetSpin.TooltipText="Optional soft spend cap in USD per request (0 = unlimited).";
        var requestLimitSpin=Spin(0,500,1,AiSettings.MaxRequests);requestLimitSpin.TooltipText="Optional soft provider-request cap per session (0 = unlimited).";
        _aiSpendingRow=Row(Text("Soft budget ($ · 0=off)",11,true),budgetSpin,Text("Max req",11,true),requestLimitSpin);panel.AddChild(_aiSpendingRow);
        var connectionError=Text("",11,true);connectionError.AutowrapMode=TextServer.AutowrapMode.WordSmart;panel.AddChild(connectionError);
        panel.AddChild(Button("Save connection",()=>{try{if(!string.IsNullOrWhiteSpace(_aiKeyInput.Text))AiCredentials.Save(ConnectionProvider,_aiKeyInput.Text);_aiKeyInput.Text="";AiSettings.MaxEstimatedUsd=(decimal)budgetSpin.Value;AiSettings.MaxRequests=(int)requestLimitSpin.Value;AiSettings.MarvinAddress=MarvinConnection.Address(_aiMarvinAddress.Text);AiSettings.Save(AiSettingsPath);RefreshAiConnection();_aiConnectionDialog.Hide();}catch(Exception error){connectionError.Text=error.Message;}}));
        // Vividia's key, read where Vividia keeps it — offered when Vividia has one for this provider.
        _vividiaConnectionButton=Button("",()=>{try{AiSettings.UseVividia=!AiSettings.UseVividia;AiSettings.Save(AiSettingsPath);RefreshAiConnection();_aiConnectionDialog.Hide();}catch(Exception error){connectionError.Text=error.Message;}});
        panel.AddChild(_vividiaConnectionButton);
        _aiModelPrice=Text("",11,true);_aiModelPrice.CustomMinimumSize=new Vector2(500,0);_aiModelPrice.AutowrapMode=TextServer.AutowrapMode.WordSmart;panel.AddChild(_aiModelPrice);
        RefreshAiConnection();
        panel.AddChild(Button("Close",()=>{_aiKeyInput.Text="";_aiConnectionDialog.Hide();}));_aiConnectionDialog.CloseRequested+=()=>_aiKeyInput.Text="";_aiConnectionDialog.VisibilityChanged+=()=>{if(!_aiConnectionDialog.Visible)_aiKeyInput.Text="";};
        _aiConnectionDialog.Size=new Vector2I(550,400);for(int i=0;i<3;i++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
        if(_aiShuttingDown||!IsInsideTree())return;_aiConnectionDialog.Size=new Vector2I(550,400);_aiConnectionDialog.PopupCentered(new Vector2I(550,400));FitAiDialogContent(_aiConnectionDialog);
    }
    async Task<AiDirectorResult> RunAiDirector(string prompt,bool replace,AiDirectorConnection connection,CancellationToken cancellation,AiDirectorClient? service=null,AiGenerationSession? session=null)
    {
        if(_exportBusy)throw new InvalidOperationException("Wait until the shot export finishes.");
        StopHistoryPlayback();StopPoseEditing();ReleaseObjectGizmoDrag();EndArrangeDrag();_rightDown=false;_middleDown=false;
        _aiReplaceScene=replace;string fingerprint=StableAiSceneSignature();
        if(session!=null){if(session.SceneSignature!=""&&session.SceneSignature!=fingerprint)throw new InvalidOperationException("The saved starting scene could not be restored. The draft and provider work remain saved.");session.OriginalScene??=Snapshot();if(session.SceneSignature==""){session.OriginalProjectPath=_projectPath;session.OriginalTime=_time;}session.SceneSignature=fingerprint;session.ReplaceScene=replace;}
        var result=await (service??(_aiService??=new())).GenerateAsync(connection,prompt,AiSceneContext(replace),AiReadTool,plan=>{_=CompileAiPlan(plan,replace);},message=>{if(_aiProgress!=null)_aiProgress.Text=message.StartsWith("Correcting plan:",StringComparison.Ordinal)?"Correcting scene plan…":message;if(OS.GetCmdlineUserArgs().Any(argument=>argument.Contains("live-test",StringComparison.Ordinal)))GD.Print("AI_PROGRESS "+message);},cancellation,(proposal,token)=>PreviewAiPlan(proposal,replace,token),session,state=>{state.Save(AiSessionPath);if(_aiResult!=null)_aiResult.Text=AiUsageText(state)+"\nDraft and completed provider work are saved. Cancel pauses; Resume continues this request.";},_aiReferences,connection.IsLocal?0:AiSettings.MaxEstimatedUsd,connection.IsLocal?0:AiSettings.MaxRequests,inspectView:InspectAiView);
        cancellation.ThrowIfCancellationRequested();
        if(fingerprint!=StableAiSceneSignature())throw new InvalidOperationException("The scene changed while AI was planning. Run the request again to use the updated scene.");
        if(_aiShuttingDown)throw new OperationCanceledException();await ApplyAiPlan(result.Plan,replace,cancellation);if(session!=null){session.Status="Completed";session.Save(AiSessionPath);}return result;
    }
    static string AiUsageText(AiGenerationSession state)=>state.Requests+" provider request(s) · "+state.InputTokens+" input / "+state.OutputTokens+" output tokens"+(state.Provider==AiConnectionSettings.LocalProvider?" · on this computer":state.EstimatedUsd is {} cost?" · usage $"+cost.ToString("0.0000",System.Globalization.CultureInfo.InvariantCulture):"")+(state.Draft is {} draft?"\nSaved draft: "+draft.Objects.Count+" objects · "+draft.Cameras.Count+" cameras":"");
    async Task BuildAiShot(bool resume=false)
    {
        if(IsBusy||_aiPrompt==null)return;
        if(resume)_aiSession=AiGenerationSession.Load(AiSessionPath);
        if(resume&&(_aiSession==null||_aiSession.Status=="Completed")){_aiResult.Text="There is no paused request to resume.";return;}
        string prompt=resume?_aiSession!.Prompt:_aiPrompt.Text.Trim();if(prompt==""){_aiResult.Text="Describe the shot first.";return;}
        string provider=resume?_aiSession!.Provider:AiSettings.Provider,model=resume?_aiSession!.Model:AiSettings.Model;
        bool local=provider==AiConnectionSettings.LocalProvider;
        string? key=local?"":AiCredentials.Read(provider,AiSettings.UseVividia);
        if(local&&(!await MarvinAnswersAsync()||IsBusy))return;
        if(key==null)
        {
            await OpenAiConnectionAsync(resume?provider:null,resume?model:null);
            return;
        }
        if(resume&&_aiSession!.SceneSignature!=""&&StableAiSceneSignature()!=_aiSession.SceneSignature)
        {
            var starting=_aiSession.OriginalScene??JsonSerializer.Deserialize<ProjectData>(_aiSession.SceneSignature)??throw new InvalidOperationException("The saved starting scene is unavailable.");
            PushUndo();Restore(starting,"");_projectPath=_aiSession.OriginalProjectPath;SetTime(_aiSession.OriginalTime);
        }
        if(!resume)
        {
            if(File.Exists(AiSessionPath))
            {
                string directory=Path.GetDirectoryName(AiSessionPath)!;
                string archive=Path.Combine(directory,"previous-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff")+".json");
                File.Copy(AiSessionPath,archive);
                foreach(string stale in Directory.EnumerateFiles(directory,"previous-*.json").OrderDescending().Skip(5))try{File.Delete(stale);}catch(IOException){}
            }
            _aiSession=new(){Provider=provider,Model=model,Prompt=prompt,ReplaceScene=_aiModeChoice.Selected==1};
        }
        _aiLastResult=null;_aiBusy=true;RefreshHistoryControls();_aiStarted=DateTime.UtcNow;_aiExamples.Disabled=true;_aiBrowseModels.Disabled=true;_aiCancellation=new();_aiBuild.Disabled=true;_aiModelChoice.Disabled=true;_aiModeChoice.Disabled=true;_aiPrompt.Editable=false;_aiCancel.Disabled=false;_aiActivity.Visible=true;_aiView.Disabled=true;_aiResult.Text="Planning your shot…";
        try
        {
            _aiResume.Disabled=true;AiSettings.Save(AiSettingsPath);var connection=new AiDirectorConnection(provider,model,key);if(local)connection=await ConnectMarvinAsync(connection,_aiCancellation.Token);var result=await RunAiDirector(prompt,_aiSession!.ReplaceScene,connection,_aiCancellation.Token,session:_aiSession);
            _aiLastResult=result;string cost=local?" · on this computer, no cost":result.EstimatedUsd is {} amount?" · estimated $"+amount.ToString("0.0000",System.Globalization.CultureInfo.InvariantCulture):" · cost not supplied by provider";
            _aiResult.Text=result.Plan.Summary+"\n\n"+string.Join("\n",result.VerifiedOperations)+"\n\n"+result.Requests+" request(s) · "+result.InputTokens+" input / "+result.OutputTokens+" output tokens"+cost+"\nAll scene changes are editable. Ctrl+Z undoes this complete request.";
            _aiProgress.Text="Shot ready · "+(DateTime.UtcNow-_aiStarted).TotalSeconds.ToString("0")+" s";_aiView.Disabled=false;_aiModeChoice.Select(0);
        }
        catch(OperationCanceledException){if(_aiShuttingDown)return;if(_aiSession!=null){_aiSession.Status="Paused";_aiSession.Save(AiSessionPath);}_aiResult.Text="Paused. Draft and completed provider work are saved. Resume continues the same request.\n"+(_aiSession==null?"":AiUsageText(_aiSession));_aiProgress.Text="Paused · scene unchanged";}
        catch(Exception error){if(_aiShuttingDown)return;if(_aiSession!=null){_aiSession.Status="Paused";_aiSession.Save(AiSessionPath);}_aiResult.Text="Request paused. "+error.Message+"\nSaved work is available through Resume.\n"+(_aiSession==null?"":AiUsageText(_aiSession));_aiProgress.Text="Paused · draft saved · scene unchanged";}
        finally{_aiBusy=false;_aiCancellation?.Dispose();_aiCancellation=null;RefreshHistoryControls();if(!_aiShuttingDown){_aiExamples.Disabled=false;_aiBrowseModels.Disabled=false;_aiModelChoice.Disabled=false;_aiModeChoice.Disabled=false;_aiPrompt.Editable=true;_aiCancel.Disabled=true;_aiActivity.Visible=false;_aiResume.Disabled=_aiSession==null||_aiSession.Status=="Completed";RefreshAiConnection();}}
    }
}
