using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    async Task RunBlenderChecksAndQuit()
    {
        try { await RunBlenderChecks(); GetTree().Quit(0); }
        catch (Exception error) { GD.PushError("BLENDER_CHECKS_FAILED " + error); GetTree().Quit(1); }
    }

    /// <summary>Runs a verification script on a saved .blend in the installed Blender and returns the line it reports.</summary>
    static async Task<string> VerifyInBlender(string blender, string blend, string script, string samples, string marker)
    {
        var info = new ProcessStartInfo(blender) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in new[] { "--background", "--factory-startup", blend, "--python-exit-code", "1", "--python", ProjectSettings.GlobalizePath("res://tests/blender/" + script), "--", samples }) info.ArgumentList.Add(argument);
        using var process = Process.Start(info)!; var output = process.StandardOutput.ReadToEndAsync(); var errors = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync(); string text = await output + await errors;
        return process.ExitCode == 0 && text.Split('\n').FirstOrDefault(line => line.StartsWith(marker, StringComparison.Ordinal)) is { } result ? result.Trim() : throw new IOException("Blender verification failed:\n" + text);
    }

    /// <summary>The lens, focus and film rate of a shot, read back and projected by the installed Blender.</summary>
    async Task RunBlenderChecks()
    {
        int checks = 0; void Check(bool value, string message) { Require(value, "Blender: " + message); checks++; GD.Print("PASS Blender: " + message); }
        string root = Path.GetFullPath(ProjectSettings.GlobalizePath("res://output/blender-checks/run-" + Guid.NewGuid().ToString("N")[..10])); Directory.CreateDirectory(root);
        string binary = OperatingSystem.IsWindows() ? "blender.exe" : "blender";
        foreach (string folder in new[] { "blender-4.5.17-windows-x64", "blender-5.3.0-beta", "Blender 5.1", "blender-empty" })
        { Directory.CreateDirectory(Path.Combine(root, "found", folder)); if (folder != "blender-empty") File.WriteAllText(Path.Combine(root, "found", folder, binary), ""); }
        Check(BlenderSceneExporter.FindInstalled(Path.Combine(root, "found"), binary).Select(path => Path.GetFileName(Path.GetDirectoryName(path))).SequenceEqual(new[] { "blender-5.3.0-beta", "Blender 5.1", "blender-4.5.17-windows-x64" }), "unpacked and installed folders are found, the newest first");
        string? blender = BlenderSceneExporter.FindExecutable(Path.Combine(root, "gone", binary));
        if (blender == null) { GD.Print($"BLENDER_OK checks={checks} conversion skipped: no Blender on this computer"); return; }
        Check(File.Exists(blender), "a stored path that no longer exists is replaced by the installed Blender");

        NewSceneCore(); for (int i = 0; i < 4; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        const int Width = 1920, Height = 804; ApplyProjectSetup(new ProjectSetupData { Width = Width, Height = Height }); ChangeProjectFps(23.976); _durationField.Value = 1;
        AddObject("cube", new Vector3(0, .5f, 0)); var camera = _cameras[0]; SelectCamera(camera); camera.Animation = new(); camera.LensKeys.Clear(); camera.Rig.ClearKeys(); camera.AnimationInitialized = true;
        camera.BasePosition = new Vector3(1.5f, 1.7f, 6); camera.BaseRotation = new Vector3(-8, 12, 0); camera.BaseLens = 32;
        camera.Optics = new CameraOpticsData { SensorWidth = 24.89f, ShiftX = -.08f, ShiftY = .146f, DepthOfField = true, Aperture = 2, FocusDistance = 6 };
        void Key(string path, double time, double value) => PropertyCurveRuntime.Upsert(AnimationBindings(camera.Id).First(b => b.Path == path).EnsureCurve(), time, value);
        int last = (int)Math.Ceiling(_duration * _fps - 1e-8) - 1; double end = last / _fps;
        Key("Optics.FocusDistance", 0, 6); Key("Optics.FocusDistance", end, 2.5); Key("Optics.ShiftY", 0, .146); Key("Optics.ShiftY", end, -.05); Key("Optics.Aperture", 0, 2); Key("Optics.Aperture", end, 8);
        SetTime(0); string blend = Path.Combine(root, "lens.blend"), expected = Path.Combine(root, "lens.json");
        await WriteAnimatedSceneAsync(blend, blender); Check(File.Exists(blend), "the shot is saved as a Blender scene");
        var samples = new System.Collections.Generic.List<object>();
        for (int frame = 0; frame <= last; frame++)
        {
            SetTime(frame / _fps); var rig = camera.Rig; var setup = CameraProjectionMath.ResolveCameraSetup(rig.ShotCamera, rig.FocalLengthMm, Width, Height, ProjectAspect, null, rig.SensorWidthMm, rig.Shift);
            var points = new[] { new Vector2(100, 90), new Vector2(1800, 700), new Vector2(960, 402) }.Select(pixel =>
            { var world = rig.GlobalPosition + CameraProjectionMath.UnprojectPixelRayDirection(setup, pixel.X, pixel.Y) * 9; return new { world = Array3(world), pixel = new[] { pixel.X, pixel.Y } }; }).ToArray();
            samples.Add(new { frame, sensorWidth = rig.SensorWidthMm, focalLength = rig.FocalLengthMm, shiftX = rig.Shift.X, shiftY = rig.Shift.Y, depthOfField = rig.DepthOfField, aperture = rig.Aperture, focusDistance = rig.FocusDistance, points });
        }
        File.WriteAllText(expected, JsonSerializer.Serialize(new { fps = _fps, width = Width, height = Height, samples }));
        string report = await VerifyInBlender(blender, blend, "verify_optics_samples.py", expected, "BLENDER_OPTICS_VERIFIED"); GD.Print(report);
        Check(true, "Blender shows every frame with the same lens, focus and picture points");
        GD.Print($"BLENDER_OK checks={checks}");
    }
}
