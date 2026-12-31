using Godot;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis;

/// <summary>AI Director on the model Marvin runs on this computer.</summary>
public partial class GoPrevisApp
{
    MarvinConnection _marvin=new();
    OptionButton _aiThinking=null!;
    LineEdit _aiMarvinAddress=null!;
    HBoxContainer _aiSpendingRow=null!;
    Label _aiConnectionInfo=null!;
    int _marvinWatch;

    OptionButton NewMarvinThinkingChoice()
    {
        var choice=new OptionButton{TooltipText="How long the local model thinks before each step. Quick suits small edits, Thorough whole scenes; Maximum takes the longest."};
        foreach(var (id,name) in new[]{(MarvinConnection.Quick,"Quick"),(MarvinConnection.Thorough,"Thorough"),(MarvinConnection.Maximum,"Maximum")})
        {
            choice.AddItem("Thinking · "+name);choice.SetItemMetadata(choice.ItemCount-1,id);
            if(id==AiSettings.MarvinThinking)choice.Select(choice.ItemCount-1);
        }
        choice.ItemSelected+=index=>{AiSettings.MarvinThinking=choice.GetItemMetadata((int)index).AsString();AiSettings.Save(AiSettingsPath);};
        return choice;
    }

    /// <summary>Keep the connection line true while the window is open: Marvin can be started, closed or given another model at any time.</summary>
    async Task WatchMarvinAsync()
    {
        int watch=_marvinWatch;
        do
        {
            // During a run the model is busy with this very shot.
            if(!_aiBusy)
            {
                var status=await _marvin.ReadAsync(AiSettings.MarvinAddress,CancellationToken.None);
                if(watch!=_marvinWatch||_aiShuttingDown||!IsInsideTree())return;
                if(!_aiBusy){_aiConnectionStatus.Text=_aiConnectionStatus.TooltipText=MarvinConnection.Line(status);RefreshDirectorSettings();}
            }
            await ToSignal(GetTree().CreateTimer(2),SceneTreeTimer.SignalName.Timeout);
        }
        while(watch==_marvinWatch&&!_aiShuttingDown&&IsInsideTree()&&(_aiDialog!.Visible||_settingsDialog?.Visible==true));
    }

    /// <summary>A Marvin that is not there leaves the last paused request as it is.</summary>
    async Task<bool> MarvinAnswersAsync()
    {
        _aiBuild.Disabled=true;
        try
        {
            var status=await _marvin.ReadAsync(AiSettings.MarvinAddress,CancellationToken.None);
            if(_aiShuttingDown)return false;
            _aiConnectionStatus.Text=_aiConnectionStatus.TooltipText=MarvinConnection.Line(status);
            if(status.State!=MarvinState.NotRunning)return true;
            _aiResult.Text=MarvinConnection.NotRunningText;return false;
        }
        finally{if(!_aiShuttingDown)RefreshAiConnection();}
    }

    async Task<AiDirectorConnection> ConnectMarvinAsync(AiDirectorConnection connection,CancellationToken cancellation)
    {
        var model=await _marvin.ReadyAsync(AiSettings.MarvinAddress,message=>_aiProgress.Text=message,cancellation);
        return connection with{Marvin=model,MarvinThinking=model.ThinkingFields(AiSettings.MarvinThinking)};
    }
}
