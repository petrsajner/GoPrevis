using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace GoPrevis;

/// <summary>Everything that is set for the program and not for a project, in one window. A change holds at once.</summary>
public partial class GoPrevisApp
{
    AcceptDialog? _settingsDialog; string _settingsPage = "View";
    readonly Dictionary<string, (Button Tab, Control Page)> _settingsPages = new(StringComparer.Ordinal);
    OptionButton? _navigationSetting, _pictureSetting, _timeSetting; Label? _navigationHint; CheckButton? _frustumSetting;
    CheckButton? _agentsSwitch; Label? _agentsState; LineEdit? _agentsAddress; Button? _agentsRetry, _agentsCopyAddress, _agentsCopyConfiguration;
    Label? _directorSetting, _blenderSetting; PythonEnvironmentPanel? _pythonSetting;
    static readonly string[] NavigationPresets = { "GoPrevis", "Blender", "Maya" };

    void OpenSettings(string page = "")
    {
        if (_settingsDialog == null) BuildSettings();
        _settingsDialog!.PopupCentered(new Vector2I(760, 460)); ShowSettingsPage(page == "" ? _settingsPage : page);
    }

    void BuildSettings()
    {
        _settingsDialog = new AcceptDialog { Title = "Settings", Exclusive = false, Transient = true, OkButtonText = "Close", WrapControls = false, MinSize = new Vector2I(700, 420) }; AddChild(_settingsDialog);
        var columns = new HBoxContainer(); columns.AddThemeConstantOverride("separation", 18); _settingsDialog.AddChild(columns);
        var tabs = new VBoxContainer { CustomMinimumSize = new Vector2(150, 0) }; tabs.AddThemeConstantOverride("separation", 4); columns.AddChild(tabs);
        foreach (var (id, title, page) in new[] { ("View", "Mouse & view", BuildViewSettings()), ("Agents", "AI agents (MCP)", BuildAgentSettings()), ("Director", "AI Director", BuildDirectorSettings()), ("Programs", "Blender & Python", BuildProgramSettings()) })
        {
            var tab = Button(title, () => ShowSettingsPage(id), true); tab.Alignment = HorizontalAlignment.Left; tab.CustomMinimumSize = new Vector2(0, 32);
            tab.AddThemeStyleboxOverride("normal", CompactStyle(new Color("222228"), 10, 5)); tab.AddThemeStyleboxOverride("hover", CompactStyle(new Color("303039"), 10, 5));
            foreach (string state in new[] { "pressed", "hover_pressed" }) tab.AddThemeStyleboxOverride(state, CompactStyle(new Color("4a3d70"), 10, 5));
            page.Visible = false; page.SizeFlagsHorizontal = SizeFlags.ExpandFill; page.AddThemeConstantOverride("separation", 9); tabs.AddChild(tab); columns.AddChild(page); _settingsPages[id] = (tab, page);
        }
    }

    void ShowSettingsPage(string page)
    {
        _settingsPage = page;
        // One page at a time: a window keeps the width that two pages beside each other would need.
        foreach (var (id, (tab, control)) in _settingsPages) { tab.SetPressedNoSignal(id == page); if (id != page) control.Visible = false; }
        _settingsPages[page].Page.Visible = true;
        switch (page)
        {
            case "View": RefreshViewSettings(); break;
            case "Agents": UpdateMcpAccess(0, true); RefreshAgentSettings(); break;
            case "Director": if (_aiDialog == null) BuildAiDirector(); RefreshAiConnection(); RefreshDirectorSettings(); break;
            case "Programs": RefreshBlenderSetting(); _pythonSetting!.Check(); break;
        }
    }

    Label SettingsNote(string text) { var note = Text(text, 11, true); note.AutowrapMode = TextServer.AutowrapMode.WordSmart; note.SizeFlagsHorizontal = SizeFlags.ExpandFill; return note; }
    HBoxContainer SettingsRow(string label, params Control[] fields)
    {
        var name = Text(label, 12); name.CustomMinimumSize = new Vector2(130, 0); var row = Row(fields.Prepend(name).ToArray()); row.AddThemeConstantOverride("separation", 8); return row;
    }

    // ---- Mouse & view ----

    VBoxContainer BuildViewSettings()
    {
        var page = new VBoxContainer();
        OptionButton Choice(IEnumerable<string> items, Action<int> choose) { var choice = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill, FitToLongestItem = false }; foreach (string item in items) choice.AddItem(item); choice.ItemSelected += i => { choose((int)i); RefreshViewSettings(); }; return choice; }
        _navigationSetting = Choice(NavigationPresets.Select(NavigationPresetLabel), i => SetNavigationPreset(NavigationPresets[i])); _navigationHint = SettingsNote("");
        _pictureSetting = Choice(new[] { "Closed", "Small, in the corner of the view", "Large, beside the view" }, i => ChooseCameraPicture(CameraPictures[i]));
        _timeSetting = Choice(new[] { "Timecode · minutes : seconds : frames", "Frame numbers" }, i => { if (i == 1 != _showFrameCounter) ToggleTimeDisplayFormat(); });
        _frustumSetting = new CheckButton { Text = "Show what the cameras see as a frame in the view" }; _frustumSetting.Toggled += shown => { if (shown != _showCameraFrustums) ToggleCameraFrustums(); };
        page.AddChild(SettingsRow("Mouse like in", _navigationSetting)); page.AddChild(_navigationHint); page.AddChild(new HSeparator());
        page.AddChild(SettingsRow("Camera picture", _pictureSetting)); page.AddChild(SettingsRow("Time", _timeSetting)); page.AddChild(_frustumSetting); return page;
    }
    void RefreshViewSettings()
    {
        if (_navigationSetting == null) return;
        _navigationSetting.Select(Array.IndexOf(NavigationPresets, NavigationPreset)); _navigationHint!.Text = NavigationPresetHint(NavigationPreset);
        _pictureSetting!.Select(UiPrefs.MonitorOpen ? CameraPicture == "Large" ? 2 : 1 : 0); _timeSetting!.Select(_showFrameCounter ? 1 : 0); _frustumSetting!.SetPressedNoSignal(_showCameraFrustums);
    }

    // ---- AI agents ----

    VBoxContainer BuildAgentSettings()
    {
        var page = new VBoxContainer();
        _agentsSwitch = new CheckButton { Text = "Let AI agents work in GoPrevis" }; _agentsSwitch.Toggled += AllowMcp;
        _agentsState = SettingsNote(""); _agentsState.AddThemeFontSizeOverride("font_size", 13);
        _agentsAddress = new LineEdit { Editable = false, SizeFlagsHorizontal = SizeFlags.ExpandFill }; _agentsAddress.AddThemeColorOverride("font_uneditable_color", _text);
        _agentsCopyAddress = Button("Copy", CopyMcpAddress); _agentsCopyConfiguration = Button("Copy configuration for the client", CopyMcpConfiguration); _agentsRetry = Button("Try again now", () => AllowMcp(true));
        page.AddChild(_agentsSwitch); page.AddChild(_agentsState); page.AddChild(SettingsRow("Address", _agentsAddress, _agentsCopyAddress)); page.AddChild(Row(_agentsCopyConfiguration, _agentsRetry));
        page.AddChild(new HSeparator()); page.AddChild(SettingsNote("Claude Code, Codex and other MCP clients read and edit the open scene through this address. The switch holds for all GoPrevis windows on this account and stays as it is after a restart.")); return page;
    }
    void RefreshAgentSettings()
    {
        if (_agentsSwitch == null || _settingsDialog?.Visible != true) return;
        var state = McpState; _agentsSwitch.SetPressedNoSignal(state != McpAccess.Off); _agentsState!.Text = "●  " + McpStateText;
        _agentsState.AddThemeColorOverride("font_color", state switch { McpAccess.Running => new Color("8fd694"), McpAccess.NotRunning => new Color("ff8f80"), _ => _muted });
        string address = state == McpAccess.Running ? CurrentMcpHttpUrl : ""; if (_agentsAddress!.Text != address) _agentsAddress.Text = address;
        _agentsCopyAddress!.Disabled = _agentsCopyConfiguration!.Disabled = state != McpAccess.Running; _agentsRetry!.Visible = state == McpAccess.NotRunning;
    }

    // ---- AI Director ----

    VBoxContainer BuildDirectorSettings()
    {
        var page = new VBoxContainer(); _directorSetting = SettingsNote(""); _directorSetting.AddThemeFontSizeOverride("font_size", 13);
        page.AddChild(_directorSetting); page.AddChild(Row(Button("Model & connection…", OpenAiConnection), Button("Open AI Director…", () => { _settingsDialog!.Hide(); OpenAiDirector(); })));
        page.AddChild(new HSeparator()); page.AddChild(SettingsNote("AI Director builds and edits shots from a description. It works with a key of your provider or with a local model of Marvin on this computer. Everything else in GoPrevis works without it.")); return page;
    }
    void RefreshDirectorSettings()
    {
        if (_directorSetting == null || _settingsDialog?.Visible != true || _settingsPage != "Director" || _aiDialog == null) return;
        string text = (_aiModelChoice.Selected < 0 ? AiSettings.Model : _aiModelChoice.GetItemText(_aiModelChoice.Selected)) + "\n" + _aiConnectionStatus.Text; if (_directorSetting.Text != text) _directorSetting.Text = text;
    }

    // ---- Blender & Python ----

    VBoxContainer BuildProgramSettings()
    {
        var page = new VBoxContainer(); _blenderSetting = SettingsNote("");
        page.AddChild(Text("BLENDER", 11, true)); page.AddChild(_blenderSetting);
        page.AddChild(Row(Button("Choose…", () => ChooseBlenderExecutable(path => { RefreshBlenderSetting(); Status("Blender chosen: " + path); })), Button("Find automatically", FindBlenderAutomatically)));
        page.AddChild(new HSeparator()); page.AddChild(Text("PYTHON FOR SCRIPTS", 11, true)); page.AddChild(_pythonSetting = new PythonEnvironmentPanel()); return page;
    }
    void FindBlenderAutomatically()
    {
        try { File.Delete(BlenderPathSetting); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error("Could not forget the chosen Blender: " + e.Message); }
        RefreshBlenderSetting(); Status(ConfiguredBlender() is { } found ? "Blender found: " + found : "No installed Blender was found. Choose it by hand.");
    }
    void RefreshBlenderSetting()
    {
        if (_blenderSetting == null) return;
        try { _blenderSetting.Text = ConfiguredBlender() is { } path ? path : "Not found. It is needed only to export a .blend scene."; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _blenderSetting.Text = "The saved path could not be read: " + e.Message; }
    }
}
