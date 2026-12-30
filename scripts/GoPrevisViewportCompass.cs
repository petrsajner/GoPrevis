using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace GoPrevis;

public partial class GoPrevisApp
{
    sealed class EditorUiPreferences
    {
        public string NavigationPreset { get; set; } = "GoPrevis";
        public bool ShowCameraFrustums { get; set; } = true;
        /// <summary>The size of the camera or film picture: Small in the corner of the view, or Large beside it.</summary>
        public string CameraPicture { get; set; } = "Small";
        public bool MonitorOpen { get; set; }
        /// <summary>The picture shows the film where there are shots, otherwise the active camera.</summary>
        public bool MonitorFilm { get; set; } = true;
    }

    EditorUiPreferences? _uiPreferences;
    ViewportCompassOverlay? _viewportCompass;
    Button? _viewportCameraButton;
    bool _showCameraFrustums = true;
    string _compassHoverId = "";

    string UiPreferencesPath => ProjectSettings.GlobalizePath(
        DiagnosticRun ? "res://output/test-settings/editor-preferences.json" : "user://settings/editor-preferences.json");

    EditorUiPreferences UiPrefs
    {
        get
        {
            if (_uiPreferences != null) return _uiPreferences;
            try
            {
                // A diagnostic run starts from the default preferences, whatever an earlier run saved.
                if (!DiagnosticRun && File.Exists(UiPreferencesPath))
                    _uiPreferences = JsonSerializer.Deserialize<EditorUiPreferences>(File.ReadAllText(UiPreferencesPath));
            }
            catch { }
            _uiPreferences ??= new EditorUiPreferences();
            if (_uiPreferences.NavigationPreset is not ("GoPrevis" or "Blender" or "Maya"))
                _uiPreferences.NavigationPreset = "GoPrevis";
            _showCameraFrustums = _uiPreferences.ShowCameraFrustums;
            return _uiPreferences;
        }
    }

    string NavigationPreset => UiPrefs.NavigationPreset;

    void SaveUiPreferences()
    {
        try
        {
            var dir = Path.GetDirectoryName(UiPreferencesPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(UiPreferencesPath, JsonSerializer.Serialize(UiPrefs, _json));
        }
        catch (IOException ex) { Status("Could not save preferences: " + ex.Message); }
    }

    void SetNavigationPreset(string preset)
    {
        if (preset is not ("GoPrevis" or "Blender" or "Maya")) return;
        UiPrefs.NavigationPreset = preset;
        SaveUiPreferences();
        RefreshNavigationStatusTooltip();
        Status($"Navigation preset: {NavigationPresetLabel(preset)} ({NavigationPresetHint(preset)})");
    }

    static string NavigationPresetLabel(string preset) => preset switch
    {
        "Blender" => "Blender",
        "Maya" => "Maya / Industry Standard",
        _ => "GoPrevis / Unreal (Default)"
    };

    static string NavigationPresetHint(string preset) => preset switch
    {
        "Blender" => "MMB orbit · Shift+MMB pan · Wheel / Ctrl+MMB zoom · RMB+WASD fly",
        "Maya" => "Alt+LMB orbit · Alt+MMB pan · Alt+RMB / Wheel zoom · RMB+WASD fly",
        _ => "RMB orbit & WASD fly · MMB pan · Wheel / Alt+MMB zoom"
    };

    void RefreshNavigationStatusTooltip()
    {
        if (_status != null)
            _status.TooltipText = NavigationPresetHint(NavigationPreset) + " · Q Arrange · W Move · E Rotate · R Scale · F Frame";
    }

    void OpenPreferencesDialog()
    {
        var dialog = new AcceptDialog { Title = "Preferences & Navigation", Exclusive = true, Transient = true, WrapControls = false, MinSize = new Vector2I(500, 260) };
        var box = new VBoxContainer { CustomMinimumSize = new Vector2(468, 210) };
        box.AddThemeConstantOverride("separation", 10);

        box.AddChild(Text("VIEWPORT MOUSE NAVIGATION", 11, true));
        var navChoice = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        string[] presets = { "GoPrevis", "Blender", "Maya" };
        for (int i = 0; i < presets.Length; i++)
        {
            navChoice.AddItem(NavigationPresetLabel(presets[i]), i);
            if (presets[i] == NavigationPreset) navChoice.Select(i);
        }
        var hintLabel = Text(NavigationPresetHint(NavigationPreset), 11, true);
        hintLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        navChoice.ItemSelected += idx =>
        {
            string selected = presets[(int)idx];
            SetNavigationPreset(selected);
            hintLabel.Text = NavigationPresetHint(selected);
        };
        box.AddChild(navChoice);
        box.AddChild(hintLabel);

        box.AddChild(new HSeparator());
        box.AddChild(Text("VIEWPORT OVERLAYS", 11, true));
        var frustumToggle = new CheckButton { Text = "Show camera frustums in working view", ButtonPressed = _showCameraFrustums };
        frustumToggle.Toggled += v =>
        {
            _showCameraFrustums = v;
            UiPrefs.ShowCameraFrustums = v;
            SaveUiPreferences();
            RefreshViewportViewMenu();
            UpdatePreview();
        };
        box.AddChild(frustumToggle);

        var tip = Text("Tip: Arrange (Q) lets you drag any object across the floor directly. Use Move (W), Rotate (E), or Scale (R) for persistent 3D handles.", 11, true);
        tip.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(tip);

        dialog.AddChild(box);
        dialog.Confirmed += () => dialog.QueueFree();
        dialog.Canceled += () => dialog.QueueFree();
        AddChild(dialog);
        dialog.PopupCentered(new Vector2I(500, 275));
    }

    void BuildViewportCompassOverlay()
    {
        _viewportCompass = new ViewportCompassOverlay { App = this, MouseFilter = MouseFilterEnum.Ignore };
        _viewportCompass.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _sceneContainer.AddChild(_viewportCompass);
    }

    partial class ViewportCompassOverlay : Control
    {
        public GoPrevisApp App = null!;
        public override void _Process(double delta)
        {
            Visible = App != null && App._editorCamera != null && !App._pilot && Size.X >= 220 && Size.Y >= 160;
            if (Visible) QueueRedraw();
        }
        public override void _Draw() => App.DrawViewportCompass(this);
    }

    Vector2 CompassCenter(Vector2 viewportSize) => new(viewportSize.X - 54f - CameraMonitorRoom, 54f);

    readonly record struct CompassAxisPoint(string Id, string Label, string ViewPreset, Vector2 Screen, float Depth, Color Color, bool Positive);

    List<CompassAxisPoint> ComputeCompassAxes(Vector2 viewportSize)
    {
        var center = CompassCenter(viewportSize);
        const float radius = 31f;
        var invBasis = _editorCamera.GlobalBasis.Orthonormalized().Inverse();
        var specs = new (string Id, string Label, string Preset, Vector3 Dir, Color Color, bool Positive)[]
        {
            ("+X", "X", "Right", Vector3.Right, ObjectGizmoColors[0], true),
            ("-X", "-X", "Left", Vector3.Left, ObjectGizmoColors[0], false),
            ("+Y", "Y", "Top", Vector3.Up, ObjectGizmoColors[1], true),
            ("-Y", "-Y", "Bottom", Vector3.Down, ObjectGizmoColors[1], false),
            ("+Z", "Z", "Front", Vector3.Back, ObjectGizmoColors[2], true),
            ("-Z", "-Z", "Back", Vector3.Forward, ObjectGizmoColors[2], false),
        };
        var result = new List<CompassAxisPoint>(6);
        foreach (var s in specs)
        {
            var local = invBasis * s.Dir;
            var screen = center + new Vector2(local.X, -local.Y) * radius;
            result.Add(new CompassAxisPoint(s.Id, s.Label, s.Preset, screen, local.Z, s.Color, s.Positive));
        }
        // Camera looks along -Z, so smaller local.Z is further away -> draw back-to-front (ascending Z).
        result.Sort((a, b) => a.Depth.CompareTo(b.Depth));
        return result;
    }

    void DrawViewportCompass(Control canvas)
    {
        var size = canvas.Size;
        var center = CompassCenter(size);
        // Subtle circular backing disc for instant legibility over bright or dark scenes
        canvas.DrawCircle(center, 41f, new Color(0.08f, 0.08f, 0.11f, 0.52f));
        canvas.DrawArc(center, 41f, 0, Mathf.Tau, 32, new Color(0.55f, 0.55f, 0.65f, 0.25f), 1f, true);

        var axes = ComputeCompassAxes(size);
        var font = ThemeDB.FallbackFont;
        foreach (var a in axes)
        {
            bool hovered = _compassHoverId == a.Id;
            if (a.Positive)
            {
                var lineColor = new Color(a.Color.R, a.Color.G, a.Color.B, hovered ? 1f : 0.78f);
                canvas.DrawLine(center, a.Screen, lineColor, hovered ? 2.4f : 1.7f, true);
            }
            float r = a.Positive ? (hovered ? 10.5f : 9f) : (hovered ? 8f : 6.5f);
            if (a.Positive)
            {
                canvas.DrawCircle(a.Screen, r, hovered ? a.Color.Lightened(0.18f) : a.Color);
                canvas.DrawString(font, a.Screen + new Vector2(-3.5f, 4f), a.Label, fontSize: 10, modulate: new Color("101015"));
            }
            else
            {
                canvas.DrawCircle(a.Screen, r, new Color(0.11f, 0.11f, 0.15f, hovered ? 0.95f : 0.78f));
                canvas.DrawArc(a.Screen, r, 0, Mathf.Tau, 20, hovered ? a.Color.Lightened(0.2f) : a.Color, hovered ? 1.8f : 1.2f, true);
                if (hovered)
                    canvas.DrawString(font, a.Screen + new Vector2(-6f, 3.5f), a.Label, fontSize: 9, modulate: Colors.White);
            }
        }

        // Hover caption directly left of compass
        var hoveredAxis = axes.FirstOrDefault(a => a.Id == _compassHoverId);
        if (!string.IsNullOrEmpty(hoveredAxis.Id))
        {
            string tip = hoveredAxis.ViewPreset;
            var rect = new Rect2(center.X - 98f, center.Y - 10f, 52f, 20f);
            canvas.DrawRect(rect, new Color(0.09f, 0.09f, 0.13f, 0.85f));
            canvas.DrawString(font, rect.Position + new Vector2(6f, 14f), tip, fontSize: 10, modulate: new Color("f0e8ff"));
        }
    }

    string HitViewportCompass(Vector2 pos)
    {
        if (_viewportCompass == null || !_viewportCompass.Visible) return "";
        var size = _sceneContainer.Size;
        var center = CompassCenter(size);
        if (pos.DistanceTo(center) > 46f) return "";
        var axes = ComputeCompassAxes(size);
        // Hit-test front-to-back (descending depth)
        for (int i = axes.Count - 1; i >= 0; i--)
        {
            float hitR = axes[i].Positive ? 12f : 9.5f;
            if (pos.DistanceTo(axes[i].Screen) <= hitR) return axes[i].Id;
        }
        return "";
    }

    bool HandleViewportCompassInput(InputEvent input)
    {
        if (_viewportCompass == null || !_viewportCompass.Visible) { _compassHoverId = ""; return false; }
        if (input is InputEventMouseMotion motion)
        {
            _compassHoverId = HitViewportCompass(motion.Position);
            return false;
        }
        if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } button)
        {
            string hit = HitViewportCompass(button.Position);
            if (string.IsNullOrEmpty(hit)) return false;
            var axis = ComputeCompassAxes(_sceneContainer.Size).FirstOrDefault(a => a.Id == hit);
            if (!string.IsNullOrEmpty(axis.ViewPreset))
            {
                SetEditorAxisView(axis.ViewPreset);
                return true;
            }
        }
        return false;
    }

    void TogglePerspectiveOrthographicInPlace()
    {
        if (_pilot) TogglePilot();
        if (_editorCamera.Projection == Camera3D.ProjectionType.Orthogonal)
        {
            _editorCamera.Projection = Camera3D.ProjectionType.Perspective;
            _editorCamera.Fov = 50;
            _editorViewPreset = "Perspective";
        }
        else
        {
            _editorCamera.Projection = Camera3D.ProjectionType.Orthogonal;
            _editorCamera.Size = Math.Clamp(_distance * 0.95f, 1.5f, 140f);
            if (_editorViewPreset == "Perspective") _editorViewPreset = "Ortho";
        }
        UpdateOrbit();
        RefreshViewportViewMenu();
        Status($"Viewport projection: {(_editorCamera.Projection == Camera3D.ProjectionType.Orthogonal ? "Orthographic" : "Perspective")}.");
    }

    void OpenBundledPdfManual()
    {
        string[] candidates =
        {
            Path.Combine(Path.GetDirectoryName(OS.GetExecutablePath()) ?? "", "GoPrevis-User-Guide-EN.pdf"),
            Path.Combine(Path.GetDirectoryName(OS.GetExecutablePath()) ?? "", "docs", "GoPrevis-User-Guide-EN.pdf"),
            ProjectSettings.GlobalizePath("res://docs/GoPrevis-User-Guide-EN.pdf")
        };
        string? found = candidates.FirstOrDefault(File.Exists);
        if (found == null) { Status("PDF manual not found in the application directory."); return; }
        OS.ShellOpen(found);
        Status("Opened GoPrevis User Guide (PDF).");
    }

    void ShowAboutDialog()
    {
        var dialog = new AcceptDialog
        {
            Title = "About GoPrevis",
            DialogText = $"GoPrevis {AppVersion}\n3D Previs & Control Clips for AI Video\n\n{AppCopyright}\n\n• Direct floor Arrange (Q) + persistent Move (W) / Rotate (E) / Scale (R)\n• Interactive 3D Compass & Numpad 7/1/3/5/0 quick views\n• Dope Sheet, Value/Speed Graph, Work Area & My Animations\n• Color, 16-bit Depth, Normal, Instance Mask, Pose & Blender/glTF export\n• Local MCP Server & Optional AI Director"
        };
        dialog.Confirmed += () => dialog.QueueFree();
        dialog.Canceled += () => dialog.QueueFree();
        AddChild(dialog);
        dialog.PopupCentered(new Vector2I(490, 260));
    }
}
