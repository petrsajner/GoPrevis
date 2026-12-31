using Godot;
using GoPrevis.Mcp;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    /// <summary>Every menu item does its own thing, and the window of settings really sets them.</summary>
    async Task RunSettingsChecksAndQuit()
    {
        int checks = 0; void Check(bool value, string message) { Require(value, "Settings: " + message); checks++; }
        async Task Settle(int frames = 6) { for (int i = 0; i < frames; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        string output = ProjectSettings.GlobalizePath("res://output/settings-checks/run-" + Guid.NewGuid().ToString("N")[..8]); Directory.CreateDirectory(output);
        async Task Snap(string name)
        {
            await Settle(); if (DisplayServer.GetName() == "headless") return;
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); using var image = GetViewport().GetTexture().GetImage(); image.SavePng(Path.Combine(output, name + ".png"));
        }
        var blockers = new List<TcpListener>(); using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        LocalMcpAccess.TestDirectory = Path.Combine(output, "mcp");
        try
        {
            GetWindow().Mode = Window.ModeEnum.Windowed; GetWindow().Size = new(1920, 1080); NewSceneCore(); await Settle(8);
            Select(AddObject("box", new(0, .5f, 0), "Box"));

            // ---- Menus ----
            foreach (var popup in Descendants(this).OfType<PopupMenu>().ToArray())
            {
                var ids = Enumerable.Range(0, popup.ItemCount).Where(i => !popup.IsItemSeparator(i)).Select(popup.GetItemId).ToArray();
                Check(ids.Distinct().Count() == ids.Length, "no two items share a number: " + string.Join(" | ", Enumerable.Range(0, popup.ItemCount).Select(popup.GetItemText)));
            }
            PopupMenu Menu(string text) => Descendants(_layoutRoot).OfType<MenuButton>().Single(b => b.Text == text).GetPopup();
            Check(Descendants(_layoutRoot).OfType<MenuButton>().All(b => b.Text != "Tools"), "Tools is gone");
            Window[] Open() => Descendants(this).OfType<Window>().Where(w => w.Visible).ToArray();
            async Task Choose(string menu, string item, string window)
            {
                var popup = Menu(menu); int index = Enumerable.Range(0, popup.ItemCount).Single(i => popup.GetItemText(i) == item); var before = (_uiPreferences?.NavigationPreset, McpState, _mcpAllowed);
                popup.EmitSignal(PopupMenu.SignalName.IdPressed, popup.GetItemId(index)); await Settle(12);
                Check(Open().Length == 1 && Open()[0].Title == window, $"{menu} > {item} opens {window} and nothing else: {string.Join(", ", Open().Select(w => w.Title))}"); Check(before == (_uiPreferences?.NavigationPreset, McpState, _mcpAllowed), item + " changes no setting"); Open()[0].Hide(); await Settle();
            }
            await Choose("Scene", "Scene states…", "Scene states"); await Choose("Scene", "Check the set…", "Check the set"); await Choose("Scene", "Continuity checks…", "Continuity checks"); await Choose("Help", "Find a command… (Ctrl+K)", "Command Palette (Ctrl+K)");
            Menu("Scene").Popup(new Rect2I(330, 34, 10, 10)); await Snap("scene-menu"); Menu("Scene").Hide(); await Settle();

            // ---- The window ----
            var button = Descendants(_layoutRoot).OfType<Button>().Single(b => b.Text == "Settings"); button.EmitSignal(BaseButton.SignalName.Pressed); await Settle();
            Check(_settingsDialog!.Visible && _settingsPages["View"].Page.Visible && _settingsPages.Values.Count(p => p.Page.Visible) == 1, "Settings opens with the mouse and the view"); await Snap("view");
            void Pick(OptionButton choice, int index) { choice.Select(index); choice.EmitSignal(OptionButton.SignalName.ItemSelected, index); }
            Pick(_navigationSetting!, 1); Check(NavigationPreset == "Blender" && _navigationHint!.Text == NavigationPresetHint("Blender"), "the mouse of Blender"); Pick(_navigationSetting!, 0); Check(NavigationPreset == "GoPrevis", "and of GoPrevis");
            Pick(_pictureSetting!, 2); await Settle(); Check(CameraMonitorBeside, "the large camera picture"); Pick(_pictureSetting!, 1); await Settle(); Check(MonitorShown && !CameraMonitorBeside, "the small one"); Pick(_pictureSetting!, 0); await Settle(); Check(!MonitorShown, "and none");
            Pick(_timeSetting!, 1); Check(_timeDisplayButton!.Text.StartsWith("F ", StringComparison.Ordinal), "time in frames"); Pick(_timeSetting!, 0); Check(_timeDisplayButton.Text.Contains(':'), "time as a timecode");
            bool frustums = _showCameraFrustums; _frustumSetting!.ButtonPressed = !frustums; Check(_showCameraFrustums != frustums, "frames of the cameras"); _frustumSetting.ButtonPressed = frustums; Check(_showCameraFrustums == frustums, "and back");

            // ---- AI agents ----
            _mcpManaged = true; LocalMcpAccess.SetEnabled(false); ShowSettingsPage("Agents"); await Settle();
            Check(!_agentsSwitch!.ButtonPressed && _agentsState!.Text.Contains("Off.", StringComparison.Ordinal) && _agentsAddress!.Text == "" && _agentsCopyAddress!.Disabled && !_agentsRetry!.Visible, "off is said clearly: " + _agentsState!.Text); await Snap("agents-off");
            _agentsSwitch.ButtonPressed = true; await Settle();
            Check(LocalMcpAccess.Enabled && McpState == McpAccess.Running && _agentsState.Text.Contains("Running", StringComparison.Ordinal) && _agentsAddress!.Text == _mcpHttp!.EndpointUrl && !_agentsCopyAddress!.Disabled, "the switch starts it: " + _agentsState.Text);
            async Task<bool> Answers(string url) { try { return (await http.GetStringAsync(url)).Contains("\"ok\":true", StringComparison.Ordinal); } catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return false; } }
            string health = _mcpHttp!.HealthUrl; Check(await Answers(health), "and it answers at " + health); await Snap("agents-running");
            foreach (string page in new[] { "View", "Director", "Programs", "Agents" }) { ShowSettingsPage(page); await Settle(3); Check(McpState == McpAccess.Running && LocalMcpAccess.Enabled, page + " leaves it running"); }
            _agentsSwitch.ButtonPressed = false; await Settle(); Check(!LocalMcpAccess.Enabled && McpState == McpAccess.Off && !await Answers(health), "the switch stops it");
            async Task Follow() { _nextMcpPreferenceCheck = 0; await Settle(); }
            LocalMcpAccess.SetEnabled(true); await Follow(); Check(McpState == McpAccess.Running && _agentsSwitch.ButtonPressed, "another window that turns it on turns it on here"); LocalMcpAccess.SetEnabled(false); await Follow(); Check(McpState == McpAccess.Off && !_agentsSwitch.ButtonPressed, "and off");
            for (int port = GoPrevisMcpHttpServer.DefaultPortStart; port <= GoPrevisMcpHttpServer.DefaultPortEnd; port++) { var taken = new TcpListener(IPAddress.Loopback, port); taken.Server.ExclusiveAddressUse = true; try { taken.Start(); blockers.Add(taken); } catch (SocketException) { taken.Dispose(); } }
            _agentsSwitch.ButtonPressed = true; await Settle(); Check(McpState == McpAccess.NotRunning && _agentsSwitch.ButtonPressed && _agentsRetry!.Visible && _agentsState.Text.Contains("43900-43909", StringComparison.Ordinal), "on without a server says why: " + _agentsState.Text); await Snap("agents-problem");
            foreach (var taken in blockers) taken.Dispose(); blockers.Clear(); _agentsRetry!.EmitSignal(BaseButton.SignalName.Pressed); await Settle(); Check(McpState == McpAccess.Running && !_agentsRetry.Visible && await Answers(_mcpHttp!.HealthUrl), "Try again now starts it"); _agentsSwitch.ButtonPressed = false; await Settle();

            // ---- The rest ----
            ShowSettingsPage("Director"); await Settle(); Check(_directorSetting!.Text.Length > 5, "the model of AI Director: " + _directorSetting.Text.Replace("\n", " / ")); await Snap("director");
            OpenAiConnection(); await Settle(12); Check(_aiConnectionDialog!.Visible && _aiConnectionDialog.GetParent() == _settingsDialog, "its connection opens over the settings"); await Snap("director-connection"); _aiConnectionDialog.Hide(); await Settle();
            ShowSettingsPage("Programs"); await Settle(); for (int i = 0; i < 1200 && Descendants(_pythonSetting!).OfType<Button>().Any(b => b.Text == "Check again" && b.Disabled); i++) await Settle(1);
            Check(_blenderSetting!.Text.Length > 5, "Blender: " + _blenderSetting.Text); await Snap("programs");
            foreach (var (id, (_, page)) in _settingsPages) { ShowSettingsPage(id); await Settle(); Check(page.GetGlobalRect().End.X <= _settingsDialog.Size.X && page.GetGlobalRect().End.Y <= _settingsDialog.GetOkButton().GetGlobalRect().Position.Y, $"{id} fits the window: {page.GetGlobalRect()} in {_settingsDialog.Size}"); }
            _settingsDialog.Hide(); await Settle(); foreach (bool down in new[] { true, false }) GetViewport().PushInput(new InputEventKey { Keycode = Key.Comma, PhysicalKeycode = Key.Comma, Pressed = down, CtrlPressed = true }, true); await Settle(); Check(_settingsDialog.Visible, "Ctrl+, opens it");
            StopMcp(); GD.Print($"SETTINGS_OK {checks} checks output={output}"); GetTree().Quit(0);
        }
        catch (Exception error) { StopMcp(); GD.PrintErr("SETTINGS_FAILED " + error); GetTree().Quit(1); }
        finally { foreach (var taken in blockers) taken.Dispose(); }
    }
}
