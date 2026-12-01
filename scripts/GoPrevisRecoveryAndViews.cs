using Godot;
using System;
using System.IO;

namespace GoPrevis;

public partial class GoPrevisApp
{
    RecoveryService? _recovery;
    MenuButton? _viewportViewMenu;
    string _editorViewPreset = "Perspective";

    void InitializeRecovery()
    {
        if (DiagnosticRun) return;
        _recovery = new RecoveryService(ProjectSettings.GlobalizePath("user://recovery"));
    }

    void PollAutoSave(double delta)
    {
        if (DiagnosticRun || _recovery == null || IsBusy || _playing || _dirtyTrackingSuspended > 0) return;
        if (!_recovery.Tick(delta, _projectDirty, _documentStore.Revision)) return;
        try
        {
            _recovery.SaveRecovery(Snapshot(), _projectPath, _documentStore.Revision);
        }
        catch (Exception ex)
        {
            GD.PushWarning("Auto-save skipped: " + ex.Message);
        }
    }

    void ClearRecoverySnapshot() => _recovery?.ClearRecovery();

    void OfferCrashRecoveryIfPresent()
    {
        if (DiagnosticRun || _recovery == null || !_recovery.HasRecovery) return;
        var loaded = _recovery.LoadRecovery();
        if (loaded == null) { _recovery.ClearRecovery(); return; }
        var (document, metadata) = loaded.Value;
        var dialog = new ConfirmationDialog
        {
            Title = "Recover unsaved work",
            Exclusive = true,
            Transient = true,
            WrapControls = false,
            DialogText = $"GoPrevis found an unsaved recovery snapshot from {metadata.SavedUtc.ToLocalTime():g}"
                + (string.IsNullOrEmpty(metadata.OriginalProjectPath) ? " (Untitled)." : $" ({Path.GetFileName(metadata.OriginalProjectPath)}).")
                + "\n\nWould you like to recover it?"
        };
        dialog.GetOkButton().Text = "Recover";
        dialog.GetCancelButton().Text = "Discard";
        dialog.Confirmed += () =>
        {
            try
            {
                string baseDir = string.IsNullOrEmpty(metadata.OriginalProjectPath) ? "" : Path.GetDirectoryName(Path.GetFullPath(metadata.OriginalProjectPath)) ?? "";
                Restore(document, baseDir);
                _projectPath = metadata.OriginalProjectPath;
                SetProjectDirty(true);
                Status("Recovered unsaved work from auto-save snapshot. Save project to keep your changes.");
            }
            catch (Exception ex) { Error("Could not recover snapshot: " + ex.Message); }
            finally { _recovery.ClearRecovery(); dialog.QueueFree(); }
        };
        dialog.Canceled += () => { _recovery.ClearRecovery(); dialog.QueueFree(); };
        AddChild(dialog);
        dialog.PopupCentered(new Vector2I(490, 175));
    }

    internal string EditorViewPreset => _editorViewPreset;

    internal void SetEditorAxisView(string preset)
    {
        if (_editorCamera == null) return;
        if (preset == "Camera")
        {
            TogglePilot();
            return;
        }
        if (_pilot) TogglePilot();
        _editorViewPreset = preset;
        switch (preset)
        {
            case "Top":
                _yaw = 0; _pitch = 1.56f;
                _editorCamera.Projection = Camera3D.ProjectionType.Orthogonal;
                _editorCamera.Size = Math.Clamp(_distance * 0.95f, 1.5f, 140f);
                UpdateOrbit();
                break;
            case "Bottom":
                _yaw = 0; _pitch = -1.56f;
                _editorCamera.Projection = Camera3D.ProjectionType.Orthogonal;
                _editorCamera.Size = Math.Clamp(_distance * 0.95f, 1.5f, 140f);
                UpdateOrbit();
                break;
            case "Front":
                _yaw = 0; _pitch = 0;
                _editorCamera.Projection = Camera3D.ProjectionType.Orthogonal;
                _editorCamera.Size = Math.Clamp(_distance * 0.95f, 1.5f, 140f);
                UpdateOrbit();
                break;
            case "Back":
                _yaw = Mathf.Pi; _pitch = 0;
                _editorCamera.Projection = Camera3D.ProjectionType.Orthogonal;
                _editorCamera.Size = Math.Clamp(_distance * 0.95f, 1.5f, 140f);
                UpdateOrbit();
                break;
            case "Right":
                _yaw = Mathf.Pi * 0.5f; _pitch = 0;
                _editorCamera.Projection = Camera3D.ProjectionType.Orthogonal;
                _editorCamera.Size = Math.Clamp(_distance * 0.95f, 1.5f, 140f);
                UpdateOrbit();
                break;
            case "Left":
                _yaw = -Mathf.Pi * 0.5f; _pitch = 0;
                _editorCamera.Projection = Camera3D.ProjectionType.Orthogonal;
                _editorCamera.Size = Math.Clamp(_distance * 0.95f, 1.5f, 140f);
                UpdateOrbit();
                break;
            default:
                _editorViewPreset = "Perspective";
                _editorCamera.Projection = Camera3D.ProjectionType.Perspective;
                _editorCamera.Fov = 50;
                ResetEditorView();
                break;
        }
        RefreshViewportViewMenu();
        Status($"Viewport view: {_editorViewPreset}" + (_editorCamera.Projection == Camera3D.ProjectionType.Orthogonal ? " (orthographic)" : "") + ".");
    }

    bool HandleQuickViewShortcut(InputEventKey key)
    {
        if (key.AltPressed || key.MetaPressed) return false;
        switch (key.Keycode)
        {
            case Key.Kp7: SetEditorAxisView(key.CtrlPressed ? "Bottom" : "Top"); return true;
            case Key.Kp1: SetEditorAxisView(key.CtrlPressed ? "Back" : "Front"); return true;
            case Key.Kp3: SetEditorAxisView(key.CtrlPressed ? "Left" : "Right"); return true;
            case Key.Kp0: TogglePilot(); return true;
            case Key.Kp5: TogglePerspectiveOrthographicInPlace(); return true;
            default: return false;
        }
    }

    Control BuildViewportViewMenu()
    {
        _viewportViewMenu = new MenuButton { Text = "Perspective", FocusMode = FocusModeEnum.None, TooltipText = "Switch working view (Numpad 7/1/3/5), reset view, or enter active camera (Numpad 0)." };
        _viewportViewMenu.AddThemeFontSizeOverride("font_size", 11);
        var popup = _viewportViewMenu.GetPopup();
        popup.AddItem("Perspective", 0);
        popup.AddItem("Top (Numpad 7)", 1);
        popup.AddItem("Bottom (Ctrl+Numpad 7)", 6);
        popup.AddItem("Front (Numpad 1)", 2);
        popup.AddItem("Back (Ctrl+Numpad 1)", 4);
        popup.AddItem("Right (Numpad 3)", 3);
        popup.AddItem("Left (Ctrl+Numpad 3)", 5);
        popup.AddSeparator();
        popup.AddItem("Reset working view", 7);
        popup.AddSeparator();
        popup.AddCheckItem("Rule of thirds", 10);
        popup.AddCheckItem("Safe frames (90% / 80%)", 11);
        popup.IdPressed += id =>
        {
            switch (id)
            {
                case 0: SetEditorAxisView("Perspective"); break;
                case 1: SetEditorAxisView("Top"); break;
                case 2: SetEditorAxisView("Front"); break;
                case 3: SetEditorAxisView("Right"); break;
                case 4: SetEditorAxisView("Back"); break;
                case 5: SetEditorAxisView("Left"); break;
                case 6: SetEditorAxisView("Bottom"); break;
                case 7: if (_pilot) TogglePilot(); ResetEditorView(); RefreshViewportViewMenu(); Status("Working view reset."); break;
                case 10: ChangeSceneSetting(s => s.ShowRuleOfThirds = !s.ShowRuleOfThirds); break;
                case 11: ChangeSceneSetting(s => s.ShowSafeFrames = !s.ShowSafeFrames); break;
            }
        };
        RefreshViewportViewMenu();
        return _viewportViewMenu;
    }

    void RefreshViewportViewMenu()
    {
        if (_viewportViewMenu != null)
        {
            string label = _pilot ? "Cam" : _editorViewPreset;
            if (_viewportToolbarCompact && label == "Perspective") label = "Persp";
            _viewportViewMenu.Text = label;
            var popup = _viewportViewMenu.GetPopup();
            int thirds = popup.GetItemIndex(10);
            if (thirds >= 0) popup.SetItemChecked(thirds, _sceneSettings.ShowRuleOfThirds);
            int safe = popup.GetItemIndex(11);
            if (safe >= 0) popup.SetItemChecked(safe, _sceneSettings.ShowSafeFrames);
        }
        RefreshViewportOverlaysMenu();
        RefreshUnifiedWorkflow();
    }

    static void DrawCompositionGuides(Control canvas, Rect2 gate, bool thirds, bool safeFrames, bool showLabels)
    {
        if (gate.Size.X <= 4 || gate.Size.Y <= 4) return;
        if (thirds)
        {
            var thirdColor = new Color(1, 1, 1, .28f);
            for (int i = 1; i <= 2; i++)
            {
                float x = gate.Position.X + gate.Size.X * (i / 3f);
                float y = gate.Position.Y + gate.Size.Y * (i / 3f);
                canvas.DrawLine(new Vector2(x, gate.Position.Y), new Vector2(x, gate.End.Y), thirdColor, 1);
                canvas.DrawLine(new Vector2(gate.Position.X, y), new Vector2(gate.End.X, y), thirdColor, 1);
            }
            var c = gate.GetCenter();
            var cross = new Color(1, 1, 1, .38f);
            float arm = Math.Clamp(Math.Min(gate.Size.X, gate.Size.Y) * .025f, 5, 12);
            canvas.DrawLine(c - new Vector2(arm, 0), c + new Vector2(arm, 0), cross, 1);
            canvas.DrawLine(c - new Vector2(0, arm), c + new Vector2(0, arm), cross, 1);
        }
        if (safeFrames)
        {
            var actionSize = gate.Size * .9f;
            var actionRect = new Rect2(gate.Position + (gate.Size - actionSize) * .5f, actionSize);
            var titleSize = gate.Size * .8f;
            var titleRect = new Rect2(gate.Position + (gate.Size - titleSize) * .5f, titleSize);
            canvas.DrawRect(actionRect, new Color(.92f, .83f, .52f, .48f), false, 1);
            canvas.DrawRect(titleRect, new Color(.68f, .85f, 1f, .48f), false, 1);
            if (showLabels && gate.Size.X >= 360)
            {
                var font = ThemeDB.FallbackFont;
                canvas.DrawString(font, actionRect.Position + new Vector2(5, 11), "ACTION 90%", fontSize: 9, modulate: new Color(.92f, .83f, .52f, .72f));
                canvas.DrawString(font, titleRect.Position + new Vector2(5, 11), "TITLE 80%", fontSize: 9, modulate: new Color(.68f, .85f, 1f, .72f));
            }
        }
    }

    partial class PreviewGuideOverlay : Control
    {
        public GoPrevisApp App = null!;
        public override void _Draw()
        {
            if (App == null) return;
            DrawCompositionGuides(this, new Rect2(Vector2.Zero, Size), App._sceneSettings.ShowRuleOfThirds, App._sceneSettings.ShowSafeFrames, false);
        }
    }
    PreviewGuideOverlay? _previewGuides;
}
