using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    /// <summary>--speed-test measures playback and export on the largest bundled scenes. It reports numbers and fails only on errors.</summary>
    async Task RunSpeedChecksAndQuit()
    {
        try
        {
            string root = ProjectSettings.GlobalizePath("res://output/speed-checks/run-" + Guid.NewGuid().ToString("N")[..10]);
            Directory.CreateDirectory(root);
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
            foreach (string scene in new[] { "examples/city-street-15s.goprevis", "examples/car-chase.goprevis", "examples/static-poses.goprevis" })
            {
                LoadProjectFromPath(ProjectSettings.GlobalizePath("res://" + scene));
                for (int i = 0; i < 6; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                var actor = _entries.FirstOrDefault(e => e.Node is RiggedActor) ?? _entries[0]; Select(actor);
                double length = Math.Min(_duration, 4);
                for (int i = 0; i < 10; i++) SetTime(length * i / 10);
                var watch = Stopwatch.StartNew();
                for (int i = 0; i < 60; i++) SetTime(length * i / 60);
                double scrub = watch.Elapsed.TotalMilliseconds / 60;
                SetTime(0); SetPlaying(true); int frames = 0; watch.Restart();
                while (watch.Elapsed.TotalSeconds < 1.5) { await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); if (!_playing) { SetTime(0); SetPlaying(true); } frames++; }
                double playback = frames / watch.Elapsed.TotalSeconds; SetPlaying(false); SetTime(0);
                double export = 0;
                if (DisplayServer.GetName() != "headless")
                {
                    string folder = Path.Combine(root, Path.GetFileNameWithoutExtension(scene));
                    watch.Restart();
                    await ExportShotAsync(new ShotExportSettings { OutputDirectory = folder, Width = 1920, Height = 1080, Fps = 24, EndSeconds = 1, IncludeNormal = true, IncludeSegmentation = true, Depth16Bit = true, IncludeNativeRigs = true });
                    export = 24 / watch.Elapsed.TotalSeconds;
                }
                GD.Print(FormattableString.Invariant($"SPEED {Path.GetFileName(scene)} objects={_entries.Count} scrub={scrub:0.00}ms playback={playback:0}fps export={export:0.00}fps"));
            }
            GD.Print("SPEED_OK checks=3 output=" + root); GetTree().Quit(0);
        }
        catch (Exception ex) { GD.PushError("SPEED_FAILED " + ex); GetTree().Quit(1); }
    }
}
