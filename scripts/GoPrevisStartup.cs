using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    void ApplyStartupProjectArguments()
    {
        var arguments=OS.GetCmdlineUserArgs();
        if(arguments.Contains("--demo=car-chase")){OpenCarChaseDemo();return;}
        var open=arguments.FirstOrDefault(value=>value.StartsWith("--open=",StringComparison.Ordinal));
        string? file = open == null ? OS.GetCmdlineUserArgs().Concat(OS.GetCmdlineArgs())
            .FirstOrDefault(arg => !arg.StartsWith('-') && (arg.EndsWith(".goprevis", StringComparison.OrdinalIgnoreCase) || SceneArchive.IsArchive(arg)))
            : open[7..];
        if(file==null)return;
        try
        {
            LoadProjectFromPath(file);SetTime(0);
            if(arguments.Contains("--camera-view")){SelectCamera(_cameras.First(camera=>camera.Rig==_shot));if(!_pilot)TogglePilot();}
            else if(_selected?.Data.Path.Points.Count>0)ShowInspectorSection("Path");
        }
        catch(Exception ex){Error(ex.Message);}
    }
    void OpenCarChaseDemo()=>RequestProjectTransition(OpenCarChaseDemoCore,"opening the demo");
    void OpenCarChaseDemoCore()
    {
        if(_exportBusy)return;
        try
        {
            GetViewport().GuiReleaseFocus();if(_drawingPath)CancelDrawingPath();StopPoseEditing();StopHistoryPlayback();
            string adjacent=Path.Combine(Path.GetDirectoryName(OS.GetExecutablePath())!,"examples","car-chase.goprevis");
            string path=File.Exists(adjacent)?adjacent:SamplePath("samples/car-chase.goprevis");
            LoadProjectFromPath(path);_projectPath="";SetTime(0);
            SelectCamera(_cameras.First(camera=>camera.Rig==_shot));if(!_pilot)TogglePilot();MarkProjectClean();
            Status("Car chase demo · Space: play / pause · Camera background…: this camera's image or video · Save creates your own project.");
        }
        catch(Exception ex){Error("The car chase demo could not be opened: "+ex.Message);}
    }
}
