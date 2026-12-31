using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace GoPrevis;

public partial class GoPrevisApp
{
    sealed record PaletteCommand(string Category, string Label, string Hint, Action Execute);

    Window? _commandPaletteWindow;
    LineEdit? _commandPaletteInput;
    ItemList? _commandPaletteList;
    List<PaletteCommand> _commandPaletteAll = new();
    List<PaletteCommand> _commandPaletteFiltered = new();

    void OpenCommandPalette()
    {
        if(OperationRunning())return;
        EnsureCommandPaletteBuilt();
        _commandPaletteAll = BuildCommandPaletteEntries();
        _commandPaletteInput!.Text = "";
        RefreshCommandPaletteList("");
        _commandPaletteWindow!.PopupCentered(new Vector2I(520, 420));
        _commandPaletteInput.GrabFocus();
    }

    void EnsureCommandPaletteBuilt()
    {
        if (_commandPaletteWindow != null && GodotObject.IsInstanceValid(_commandPaletteWindow)) return;
        _commandPaletteWindow = new Window
        {
            Title = "Command Palette (Ctrl+K)",
            Transient = true,
            Exclusive = true,
            Unresizable = false,
            MinSize = new Vector2I(440, 320),
            Size = new Vector2I(520, 420)
        };
        var panel = new PanelContainer();
        panel.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var style = CompactStyle(new Color("19191f"), 10, 10);
        style.BorderColor = new Color("5a5170");
        style.SetBorderWidthAll(1);
        panel.AddThemeStyleboxOverride("panel", style);

        var root = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        root.AddThemeConstantOverride("separation", 8);

        _commandPaletteInput = new LineEdit
        {
            PlaceholderText = "Type a command, object, camera, view, or workspace…",
            ClearButtonEnabled = true,
            CustomMinimumSize = new Vector2(0, 34),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _commandPaletteInput.AddThemeFontSizeOverride("font_size", 13);
        _commandPaletteInput.TextChanged += RefreshCommandPaletteList;
        _commandPaletteInput.TextSubmitted += _ => ExecuteSelectedPaletteCommand();
        _commandPaletteInput.GuiInput += input =>
        {
            if (input is not InputEventKey { Pressed: true } key) return;
            if (key.Keycode == Key.Escape) { _commandPaletteWindow!.Hide(); _commandPaletteInput.AcceptEvent(); return; }
            if (key.Keycode == Key.Down) { MovePaletteSelection(1); _commandPaletteInput.AcceptEvent(); return; }
            if (key.Keycode == Key.Up) { MovePaletteSelection(-1); _commandPaletteInput.AcceptEvent(); return; }
        };
        root.AddChild(_commandPaletteInput);

        _commandPaletteList = new ItemList
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SelectMode = ItemList.SelectModeEnum.Single
        };
        _commandPaletteList.AddThemeFontSizeOverride("font_size", 12);
        _commandPaletteList.ItemActivated += index => ExecutePaletteCommandAt((int)index);
        _commandPaletteList.ItemClicked += (index, _, button) => { if (button == (long)MouseButton.Left) ExecutePaletteCommandAt((int)index); };
        root.AddChild(_commandPaletteList);

        var hint = Text("Enter: run · ↑/↓: navigate · Esc: close", 10, true);
        root.AddChild(hint);

        panel.AddChild(root);
        _commandPaletteWindow.AddChild(panel);
        _commandPaletteWindow.CloseRequested += () => _commandPaletteWindow.Hide();
        AddChild(_commandPaletteWindow);
    }

    void MovePaletteSelection(int delta)
    {
        if (_commandPaletteList == null || _commandPaletteList.ItemCount == 0) return;
        int current = _commandPaletteList.IsAnythingSelected() ? _commandPaletteList.GetSelectedItems()[0] : 0;
        int next = Math.Clamp(current + delta, 0, _commandPaletteList.ItemCount - 1);
        _commandPaletteList.Select(next);
        _commandPaletteList.EnsureCurrentIsVisible();
    }

    void ExecuteSelectedPaletteCommand()
    {
        if (_commandPaletteList == null || _commandPaletteFiltered.Count == 0) return;
        int idx = _commandPaletteList.IsAnythingSelected() ? _commandPaletteList.GetSelectedItems()[0] : 0;
        ExecutePaletteCommandAt(idx);
    }

    void ExecutePaletteCommandAt(int index)
    {
        if (_commandPaletteWindow?.Visible != true) return;
        if (index < 0 || index >= _commandPaletteFiltered.Count) return;
        var cmd = _commandPaletteFiltered[index];
        _commandPaletteWindow?.Hide();
        try { cmd.Execute(); }
        catch (Exception ex) { Error(ex.Message); }
    }

    void RefreshCommandPaletteList(string query)
    {
        if (_commandPaletteList == null) return;
        string q = (query ?? "").Trim();
        var terms = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        _commandPaletteFiltered = _commandPaletteAll
            .Where(c => terms.All(t => (c.Category + " " + c.Label + " " + c.Hint).Contains(t, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        _commandPaletteList.Clear();
        foreach (var cmd in _commandPaletteFiltered)
        {
            string line = string.IsNullOrEmpty(cmd.Hint) ? $"[{cmd.Category}]  {cmd.Label}" : $"[{cmd.Category}]  {cmd.Label}   ·   {cmd.Hint}";
            _commandPaletteList.AddItem(line);
        }
        if (_commandPaletteList.ItemCount > 0) _commandPaletteList.Select(0);
    }

    List<PaletteCommand> BuildCommandPaletteEntries()
    {
        var list = RecentProjects.Select(path => new PaletteCommand("Open recent", System.IO.Path.GetFileNameWithoutExtension(path), System.IO.Path.GetDirectoryName(path) ?? "", () => OpenRecentProject(path))).ToList();
        list.AddRange(new List<PaletteCommand>
        {
            // Transform & Tools
            new("Tool", "Arrange (floor drag)", "Q", () => SetTransformTool(TransformToolMode.Arrange)),
            new("Tool", "Move gizmo", "W", () => SetTransformTool(TransformToolMode.Move)),
            new("Tool", "Rotate gizmo", "E", () => SetTransformTool(TransformToolMode.Rotate)),
            new("Tool", "Scale gizmo", "R", () => SetTransformTool(TransformToolMode.Scale)),
            new("Tool", "Toggle World / Local axes", _gizmoLocalSpace ? "Now: Local" : "Now: World", ToggleGizmoSpace),
            new("Tool", "Toggle Snap magnet", _gizmoSnapEnabled ? "Now: ON" : "Now: OFF", ToggleGizmoSnap),
            new("Tool", "Toggle Auto key", _autoKey ? "Now: ON" : "Now: OFF", () => SetAutoKey(!_autoKey)),
            new("Animation", "Toggle animated properties", "U (After Effects style)", () => ApplyTimelinePropertyReveal(mode: TimelinePropertyReveal.Animated)),
            new("Tool", "Edit body pose", "Pose corrections", StartPoseEditing),
            new("Tool", "Draw travel path", "Selected object", StartDrawingPath),
            new("Tool", "Place selected on ground", "Snap Y to floor", PlaceSelectedOnGround),
            new("Tool", "Frame selected", "F", FrameSelected),
            new("Tool", "Rename selected", "F2", OpenRenameSelectedDialog),
            new("Tool", "Duplicate selected", "Ctrl+D", DuplicateSelected),
            new("Tool", "Delete selected", "Del", DeleteSelected),

            new("Tool", "Import object motion…", "Calculated keys from a .json file", ImportObjectMotion),
            new("Sound", "Import sound…", "WAV, MP3, FLAC, sound of a video", ImportSound),

            // Shots
            new("Scene", "Scene states…", "One scene with differences for each scene or shot", OpenStatesDialog),
            new("Scene", "Check the set…", "Ground, meshes, parts in the air, overlaps", OpenSetCheckDialog),
            new("Scene", "Continuity checks…", "What must stay visible for a camera", OpenChecksDialog),
            new("Scene", "Replace the model of the selected object…", "Keeps place, keys, children and part settings", () => ReplaceSelectedModel(false)),
            new("Shots", "Add shot", "Active camera · In/Out range or the rest of the scene", AddShot),
            new("Shots", "Cut the shot at the playhead", "The second part uses the active camera", SplitShotAtPlayhead),
            new("Shots", "Play the cut", "All shots, each through its camera", TogglePlayCut),
            new("Shots", "Export all shots and the cut…", "Video per shot, edited film, EDL", OpenAllShotsExport),
            new("Shots", "Export storyboard PDF…", "A4 pages with notes", ChooseStoryboardFile),
            new("Shots", "Export edit list (EDL)…", "DaVinci Resolve, Premiere, Avid", ChooseEdlFile),

            // Scene & Outliner
            new("Scene", "Open Scene Outliner", "Full-height hierarchy & locks", () => ShowCategory("Outliner")),
            new("Scene", "Select all visible objects", "Ctrl+A", () => { var all = _entries.Where(e => e.Shown && !IsEffectivelyLocked(e)).ToList(); SelectEntries(all); }),
            new("Scene", IsSoloActive ? "Exit Solo / Isolate mode" : "Solo / Isolate selected", "Shift+H", ToggleIsolateSelected),
            new("Scene", "Hide selected", "H", () => { if (_selected != null) ToggleObjectVisibility(_selected); }),
            new("Scene", "Lock environment / static props", "Protect background", LockEnvironmentObjects),
            new("Scene", "Unlock all scene items", "Outliner", UnlockAllSceneItems),
            new("Scene", "Show all hidden objects", "Alt+H", ShowAllHiddenObjects),
            new("Add", "Add Null / Pivot", "Empty 3D axis helper for parenting", () => AddNullHelper()),
            new("Scene", "Group selected under Null", "Ctrl+G · parent selection to shared pivot", GroupSelectedUnderNull),
            new("Pose", "Copy pose at current frame", "Paste on another frame", CopyPoseAtCurrentFrame),
            new("Pose", "Paste copied pose", "At current frame", PastePoseAtCurrentFrame),
            new("Pose", "Reset pose at current frame", "Neutral key only on current frame", ResetPoseAtCurrentFrame),
            new("Pose", "Mirror pose Left ↔ Right", "Humanoids & animals", MirrorSelectedPoseLeftRight),
            new("Path", "Insert path waypoint", "After selected point / Alt+Click in 3D", InsertPathWaypointAfterSelected),
            new("Path", "Remove selected path waypoint", "Keeps at least 2 points", DeleteSelectedPathWaypoint),
            new("Add", "Add Point light", "Scene light", () => AddSceneLight("point_light")),
            new("Add", "Add Directional light", "Scene light", () => AddSceneLight("directional_light")),
            new("Add", "Add Camera from current view", "New camera", () => AddCameraFromView(false)),
            new("Add", "Duplicate active camera", "New camera", () => AddCameraFromView(true)),
            new("Add", "Add Blockout box", "Primitive prop", () => AddFromLibrary("box")),
            new("Add", "Add Dome", "Radius, height, ribs and thickness stay editable", () => AddShape("dome")),

            // Views & Overlays
            new("View", "Perspective view", "3D orbit", () => SetEditorAxisView("Perspective")),
            new("View", "Top orthographic view", "Numpad 7", () => SetEditorAxisView("Top")),
            new("View", "Front orthographic view", "Numpad 1", () => SetEditorAxisView("Front")),
            new("View", "Right orthographic view", "Numpad 3", () => SetEditorAxisView("Right")),
            new("View", "Back orthographic view", "Ctrl+Numpad 1", () => SetEditorAxisView("Back")),
            new("View", "Left orthographic view", "Ctrl+Numpad 3", () => SetEditorAxisView("Left")),
            new("View", "Toggle Perspective / Orthographic", "Numpad 5", TogglePerspectiveOrthographicInPlace),
            new("View", "Working view / through camera", "Numpad 0", TogglePilot),
            new("View", "Toggle Rule of thirds", "Guides", () => ChangeSceneSetting(s => s.ShowRuleOfThirds = !s.ShowRuleOfThirds)),
            new("View", "Toggle Safe frames (90%/80%)", "Guides", () => ChangeSceneSetting(s => s.ShowSafeFrames = !s.ShowSafeFrames)),
            new("View", "Toggle Camera frustums", "View", ToggleCameraFrustums),
            new("View", "Toggle Timecode / Frame counter", "Transport", ToggleTimeDisplayFormat),

            // Workspaces
            new("Workspace", "Set workspace", "Ctrl+1 · build the scene", () => ApplyWorkspacePreset("Set")),
            new("Workspace", "Animate workspace", "Ctrl+2 · motions, keys and curves", () => ApplyWorkspacePreset("Animate")),
            new("Workspace", "Cut workspace", "Ctrl+3 · cameras as pictures, shots, sounds and the film", () => ApplyWorkspacePreset("Cut")),
            new("Workspace", "Open / close the camera or film picture", "M", ToggleCameraMonitor),
            new("Workspace", "Film in the picture", "Each moment through the camera of its shot", () => ShowFilmPicture(true)),
            new("Workspace", "Active camera in the picture", "Camera", () => ShowFilmPicture(false)),
            new("Workspace", "Large camera picture beside the view", "Camera", () => ChooseCameraPicture("Large")),
            new("Workspace", "Small camera picture in the view", "Camera", () => ChooseCameraPicture("Small")),
            new("Workspace", "No camera picture", "Camera", () => ChooseCameraPicture("Off")),

            // Dialogs & File
            new("File", "Export shot…", "Video & AI passes", OpenShotExport),
            new("File", "Export frame…", "Single PNG", ExportFrame),
            new("File", "Save project", "Ctrl+S", SaveProject),
            new("File", "Open project…", "Ctrl+O", OpenProject),
            new("File", "New scene", "Reset", NewScene),
            new("AI", "Open AI Director…", "Generate / edit shot", OpenAiDirector),
            new("File", "Project setup…", "Aspect ratio & FPS", OpenProjectSetup),
            new("Settings", "Mouse & view…", "Navigation: " + NavigationPreset, () => OpenSettings("View")),
            new("Settings", "AI agents (MCP)…", McpState switch { McpAccess.Running => "Now: running", McpAccess.Off => "Now: off", _ => "Now: on, not running" }, () => OpenSettings("Agents")),
            new("Settings", "AI Director: model & connection…", "Provider key, local model", () => OpenSettings("Director")),
            new("Settings", "Blender & Python…", "Programs GoPrevis works with", () => OpenSettings("Programs")),
            new("Help", "Open English PDF User Guide", "Manual", OpenBundledPdfManual)
        });

        // Live scene cameras
        foreach (var cam in _cameras)
        {
            var captured = cam;
            list.Add(new("Camera", captured.Name, captured.Rig == _shot ? "Active · Select" : "Select & activate", () => SelectCamera(captured)));
        }

        // Live scene objects
        foreach (var entry in _entries)
        {
            var captured = entry;
            string flags = (captured.Data.Locked ? "[Locked] " : "") + (!captured.Data.Visible ? "Hidden" : captured.Data.Kind);
            list.Add(new("Object", captured.Data.Name, flags.Trim(), () => { Select(captured); FrameSelected(); }));
        }

        return list;
    }
}
