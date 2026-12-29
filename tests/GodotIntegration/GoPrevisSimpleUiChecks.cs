using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    async Task RunSimpleUiChecksAndQuit()
    {
        try { await RunSimpleUiChecks(); GetTree().Quit(0); }
        catch (Exception error) { GD.PushError("SIMPLE_UI_FAILED " + error); GetTree().Quit(1); }
    }

    delegate bool WindowVisitor(IntPtr window, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumWindows(WindowVisitor visit, IntPtr data);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, [Out] char[] text, int length);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr window, [Out] char[] text, int length);

    /// <summary>Clips on the main timeline, recent projects, the system's file window and the user's export presets.</summary>
    async Task RunSimpleUiChecks()
    {
        int checks = 0; bool window = DisplayServer.GetName() != "headless";
        void Check(bool value, string message) { Require(value, "Simple UI: " + message); checks++; GD.Print("PASS Simple UI: " + message); }
        async Task Settle(int frames = 4) { for (int i = 0; i < frames; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        string root = Path.GetFullPath(ProjectSettings.GlobalizePath("res://output/simple-ui-checks/run-" + Guid.NewGuid().ToString("N")[..10])); Directory.CreateDirectory(root);
        async Task Photo(string name) { if (window) { await Settle(); await DrawnFrame(); GetViewport().GetTexture().GetImage().SavePng(Path.Combine(root, name)); } }

        // ---- Clips above the keys ----
        LoadProjectFromPath(ProjectSettings.GlobalizePath("res://examples/city-street-15s.goprevis")); await Settle();
        SetAnimationWorkspaceMode("Dope sheet"); await Settle();
        var actor = _entries.First(e => e.Data.MotionClips.Count > 0); var clip = actor.Data.MotionClips[0];
        Check(_animationLegacyPanel!.Visible && _animationDopePanel!.Visible && _timeline.MotionOnly, "the dope sheet shows motion clips above the keys");
        var rect = _timeline.MotionClipRect(actor.Data.Id, clip.Id); var keys = _animationDope!.TimeColumn;
        Check(rect.Size.X > 10 && Math.Abs(rect.Position.X - keys.Position.X - keys.Size.X * (clip.Start - _animationTimeRange.Start) / _animationTimeRange.Span) < 1.5, "clips and keys share one time scale");
        await Photo("clips.png");
        double length = clip.Duration; int undo = _documentStore.UndoCount;
        void Press(Vector2 at, bool down) => _timeline._GuiInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = down, Position = at });
        var edge = new Vector2(rect.End.X - 3, rect.Position.Y + 9); float half = (float)(.5 / _animationTimeRange.Span * keys.Size.X);
        Press(edge, true); _timeline._GuiInput(new InputEventMouseMotion { Position = edge - new Vector2(half, 0) }); Press(edge - new Vector2(half, 0), false); await Settle();
        Check(Math.Abs(clip.Duration - (length - .5)) < 2.0 / _fps && _documentStore.UndoCount == undo + 1, "a clip is trimmed directly in the dope sheet"); Undo(); await Settle();
        actor = _entries.First(e => e.Data.Id == actor.Data.Id); clip = actor.Data.MotionClips[0]; Check(Math.Abs(clip.Duration - length) < 1e-9, "Undo returns its length");
        if (window)
        {
            rect = _timeline.MotionClipRect(actor.Data.Id, clip.Id); var middle = rect.GetCenter(); int count = actor.Data.MotionClips.Count; Press(middle, true); Press(middle, false); await Settle();
            Check(_timeline.HasFocus(), "a click selects the clip");
            _UnhandledInput(new InputEventKey { Pressed = true, Keycode = Key.Delete }); await Settle();
            Check(actor.Data.MotionClips.Count == count - 1, "Delete removes the selected clip, not the keys below"); Undo(); await Settle();
        }
        SetAnimationWorkspaceMode("Graph"); Check(!_animationLegacyPanel.Visible, "the graph keeps its whole height");
        SetAnimationWorkspaceMode("Clips"); Check(_animationLegacyPanel.Visible && !_timeline.MotionOnly, "the Clips tab still shows every track"); SetAnimationWorkspaceMode("Dope sheet");
        NewSceneCore(); AddFromLibrary("box"); await Settle(); Check(!_animationLegacyPanel.Visible, "a scene without motion gives the space to the keys");

        // ---- Recent projects ----
        RecentProjects.Clear(); string first = Path.Combine(root, "first.goprevis"), second = Path.Combine(root, "second.goprevis"); SaveTo(first); SaveTo(second);
        Check(RecentProjects.SequenceEqual(new[] { second, first }), "saved projects head the recent list"); LoadProjectFromPath(first);
        Check(RecentProjects.SequenceEqual(new[] { first, second }) && LoadEditorSettings<List<string>>("recent-projects.json").SequenceEqual(RecentProjects), "an opened project moves to the top and the list survives a restart");
        FillRecentMenu(); Check(_recentMenu!.GetParent() is PopupMenu file && file.GetItemIndex(2) == 3 && file.GetItemText(3) == "Save project", "Open recent does not take the place of Save project"); Check(_recentMenu!.GetItemText(0).StartsWith("first", StringComparison.Ordinal) && _recentMenu.ItemCount == 4 && BuildCommandPaletteEntries()[1].Label == "second", "the File menu and the command palette offer them");
        OpenRecentProject(second); await Settle(); Check(AssetLocator.Paths.Equals(_projectPath, second), "a recent project opens");
        File.Delete(first); OpenRecentProject(first); await Settle(); Check(_message.Visible && RecentProjects.Count == 1 && AssetLocator.Paths.Equals(_projectPath, second), "a project that is gone is explained and taken off the list"); _message.Hide();

        // ---- Export presets ----
        ExportPresets.Presets.Clear(); ExportPresets.Last = null; BuildShotExportDialog();
        ApplyShotExportPreset("QuickPreview"); _shotExportNormal.ButtonPressed = true; _shotExportDepthFar.Value = 12.5; _shotExportFolder.Text = root; SaveExportPreset("Review");
        ApplyShotExportPreset("FullFivePass"); _shotExportDepthFar.Value = 80; RememberExportSettings(); _exportPresets = null;
        Check(ExportPresets.Presets.Count == 1 && ExportPresets.Last!.DepthFar == 80, "presets and the last settings are kept between starts");
        ApplyExportPreset(ExportPresets.Presets[0]);
        Check(_shotExportFormat.Selected == 1 && _shotExportResolution.Selected == 1 && _shotExportNormal.ButtonPressed && !_shotExportPose.ButtonPressed && _shotExportDepthFar.Value == 12.5 && _shotExportFolder.Text == root, "a saved preset brings back every setting");
        FillExportPresetMenu(); Check(_exportPresetMenu.GetPopup().GetItemText(0) == "Review", "the export dialog lists the user's presets");
        if (window) { await OpenShotExportAsync(); _exportPresetMenu.ShowPopup(); await Photo("presets.png"); _exportPresetMenu.GetPopup().Hide(); _shotExportDialog!.Hide(); }

        // ---- The system's file window ----
        if (window && OperatingSystem.IsWindows())
        {
            async Task<string> SystemWindow(string title)
            {
                for (int i = 0; i < 300; i++)
                {
                    IntPtr found = IntPtr.Zero;
                    EnumWindows((handle, data) =>
                    {
                        _ = GetWindowThreadProcessId(handle, out uint process); if (process != System.Environment.ProcessId || !IsWindowVisible(handle)) return true;
                        var name = new char[200]; if (new string(name, 0, GetClassName(handle, name, 200)) != "#32770") return true;
                        if (new string(name, 0, GetWindowText(handle, name, 200)) == title) found = handle; return true;
                    }, IntPtr.Zero);
                    if (found != IntPtr.Zero) { PostMessage(found, 0x0010, IntPtr.Zero, IntPtr.Zero); return title; }
                    await Settle(1);
                }
                return "";
            }
            _fileDialog.UseNativeDialog = true; bool cancelled = false, chosen = false;
            ChooseFile("GoPrevis system window check", FileDialog.FileModeEnum.SaveFile, new[] { "*.goprevis ; GoPrevis project" }, _ => chosen = true, () => cancelled = true, root, "Shot.goprevis");
            Check(await SystemWindow("GoPrevis system window check") != "", "files are chosen in the window of the system");
            for (int i = 0; i < 200 && !cancelled; i++) await Settle(1);
            Check(cancelled && !chosen, "closing it cancels the action"); _fileDialog.UseNativeDialog = false;
        }
        GD.Print($"SIMPLE_UI_OK checks={checks} output={root}");
    }
}
