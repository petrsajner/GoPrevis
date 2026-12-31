using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    async Task RunPythonEnvironmentChecksAndQuit()
    {
        var output = ProjectSettings.GlobalizePath("res://output/python-environment-checks/run-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(output);
        try
        {
            OpenSettings("Programs");
            var dialog = _pythonSetting ?? throw new InvalidOperationException("Settings did not open the Python environment.");
            var labels = Descendants(dialog).OfType<Label>().ToArray();
            var actions = Descendants(dialog).OfType<Button>().ToArray();
            var check = actions.Single(b => b.Text=="Check again");
            var copy = actions.Single(b => b.Text=="Copy path");
            var path = Descendants(dialog).OfType<LineEdit>().Single();
            async Task Refresh(string app)
            {
                dialog.ApplicationDirectory = app;
                check.EmitSignal(BaseButton.SignalName.Pressed);
                var deadline = DateTime.UtcNow.AddSeconds(20);
                do
                {
                    await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                    if (DateTime.UtcNow > deadline) throw new TimeoutException("Python environment did not finish checking.");
                } while (check.Disabled);
            }

            await Refresh(output);
            Require(dialog.IsVisibleInTree() && copy.Disabled && path.Text.Length==0 && labels.Any(l=>l.Text.Contains("not installed",StringComparison.Ordinal)),
                "An empty workstation reports the GoPrevis environment as missing");
            Directory.CreateDirectory(Path.Combine(output,"tools","python"));
            Directory.CreateDirectory(Path.Combine(output,"tools","runtime-setup"));
            File.WriteAllBytes(Path.Combine(output,"tools","runtime-setup","GoPrevis-Python-Setup.exe"),Array.Empty<byte>());
            await Refresh(output);
            Require(actions.Any(b=>b.Text=="Repair environment…" && b.IsVisibleInTree() && !b.Disabled) &&
                labels.Any(l=>l.Text.Contains("incomplete",StringComparison.Ordinal)), "Partial runtime offers the retained repair action");
            string? installed = OS.GetCmdlineUserArgs().FirstOrDefault(a=>a.StartsWith("--python-test-app=",StringComparison.Ordinal));
            if (installed != null)
            {
                await Refresh(installed["--python-test-app=".Length..]);
                Require(!copy.Disabled && Path.IsPathFullyQualified(path.Text) && File.Exists(path.Text) &&
                    labels.Any(l=>l.Text.Contains("NumPy ",StringComparison.Ordinal) && l.Text.Contains("Pillow ",StringComparison.Ordinal)),
                    "A working venv exposes its exact interpreter and verified package versions");
            }
            Require(check.GetGlobalRect().End.Y <= _settingsDialog!.GetOkButton().GetGlobalRect().Position.Y+1 &&
                copy.GetGlobalRect().End.X <= _settingsDialog.Size.X, "Path and actions fit inside the native dialog");
            if (DisplayServer.GetName()!="headless")
            {
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using var capture=GetViewport().GetTexture().GetImage();
                capture.SavePng(Path.Combine(output,"python-environment.png"));
            }
            GD.Print("PYTHON_ENVIRONMENT_UI_OK path=" + output); GetTree().Quit(0);
        }
        catch(Exception ex) { GD.PushError("PYTHON_ENVIRONMENT_UI_FAILED "+ex); GetTree().Quit(1); }
    }
}
