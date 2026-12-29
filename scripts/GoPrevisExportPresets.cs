using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace GoPrevis;

/// <summary>Export settings the user keeps under a name. The last used settings come back with the next start.</summary>
public partial class GoPrevisApp
{
    sealed class ExportPreset
    {
        public string Name { get; set; } = "";
        public string Folder { get; set; } = "";
        public int Format { get; set; }
        public int Resolution { get; set; }
        public bool Color { get; set; } = true;
        public bool Depth { get; set; }
        public bool Pose { get; set; }
        public bool Normal { get; set; }
        public bool Mask { get; set; }
        public bool Depth16 { get; set; }
        public double DepthNear { get; set; } = .05;
        public double DepthFar { get; set; } = 30;
    }
    sealed class ExportPresetFile { public ExportPreset? Last { get; set; } public List<ExportPreset> Presets { get; set; } = new(); }

    ExportPresetFile? _exportPresets;
    MenuButton _exportPresetMenu = null!;
    ExportPresetFile ExportPresets => _exportPresets ??= LoadEditorSettings<ExportPresetFile>("export-presets.json");

    ExportPreset ReadExportPreset(string name) => new()
    {
        Name = name, Folder = _shotExportFolder.Text, Format = _shotExportFormat.Selected, Resolution = _shotExportResolution.Selected, Color = _shotExportColor.ButtonPressed, Depth = _shotExportDepth.ButtonPressed,
        Pose = _shotExportPose.ButtonPressed, Normal = _shotExportNormal.ButtonPressed, Mask = _shotExportSegmentation.ButtonPressed, Depth16 = _shotExportDepth16.ButtonPressed,
        DepthNear = _shotExportDepthNear.Value, DepthFar = _shotExportDepthFar.Value
    };

    void ApplyExportPreset(ExportPreset preset)
    {
        if (preset.Folder != "") _shotExportFolder.Text = preset.Folder;
        _shotExportFormat.Select(Math.Clamp(preset.Format, 0, _shotExportFormat.ItemCount - 1)); _shotExportResolution.Select(Math.Clamp(preset.Resolution, 0, _shotExportResolution.ItemCount - 1));
        _shotExportColor.ButtonPressed = preset.Color; _shotExportDepth.ButtonPressed = preset.Depth; _shotExportPose.ButtonPressed = preset.Pose;
        _shotExportNormal.ButtonPressed = preset.Normal; _shotExportSegmentation.ButtonPressed = preset.Mask; _shotExportDepth16.ButtonPressed = preset.Depth16;
        _shotExportDepthNear.Value = preset.DepthNear; _shotExportDepthFar.Value = preset.DepthFar;
        UpdateShotExportSummary();
    }

    Control BuildExportPresetMenu()
    {
        _exportPresetMenu = new MenuButton { Text = "My presets ⌄", FocusMode = FocusModeEnum.None, SizeFlagsHorizontal = SizeFlags.ExpandFill, TooltipText = "Keep these settings under a name and use them again in any project" };
        _exportPresetMenu.AddThemeFontSizeOverride("font_size", 11);
        _exportPresetMenu.AddThemeStyleboxOverride("normal", CompactStyle(new Color("222228"), 6, 4)); _exportPresetMenu.AddThemeStyleboxOverride("hover", CompactStyle(new Color("303039"), 6, 4));
        var popup = _exportPresetMenu.GetPopup(); popup.AboutToPopup += FillExportPresetMenu;
        popup.IdPressed += id =>
        {
            var presets = ExportPresets.Presets;
            if (id == 1000) AskExportPresetName();
            else if (id >= 2000 && id - 2000 < presets.Count) { string name = presets[(int)id - 2000].Name; presets.RemoveAt((int)id - 2000); SaveEditorSettings("export-presets.json", ExportPresets); Status("Export preset deleted: " + name); }
            else if (id < presets.Count) { ApplyExportPreset(presets[(int)id]); Status("Export preset applied: " + presets[(int)id].Name); }
        };
        return _exportPresetMenu;
    }

    void FillExportPresetMenu()
    {
        var popup = _exportPresetMenu.GetPopup(); popup.Clear(true); var presets = ExportPresets.Presets;
        for (int i = 0; i < presets.Count; i++) popup.AddItem(presets[i].Name, i);
        if (presets.Count > 0) popup.AddSeparator();
        popup.AddItem("Save these settings as…", 1000);
        if (presets.Count == 0) return;
        var delete = new PopupMenu(); for (int i = 0; i < presets.Count; i++) delete.AddItem(presets[i].Name, 2000 + i);
        delete.IdPressed += id => popup.EmitSignal(PopupMenu.SignalName.IdPressed, id);
        popup.AddSubmenuNodeItem("Delete", delete);
    }

    void AskExportPresetName()
    {
        var dialog = new ConfirmationDialog { Title = "Save export preset", Exclusive = true }; dialog.GetOkButton().Text = "Save"; _shotExportDialog!.AddChild(dialog);
        var name = new LineEdit { PlaceholderText = "Preset name", CustomMinimumSize = new Vector2(300, 0) }; dialog.AddChild(name); dialog.RegisterTextEnter(name);
        dialog.Confirmed += () => SaveExportPreset(name.Text.Trim());
        dialog.VisibilityChanged += () => { if (!dialog.Visible) dialog.QueueFree(); };
        dialog.PopupCentered(); name.GrabFocus();
    }

    void SaveExportPreset(string name)
    {
        if (name == "") name = "Preset " + (ExportPresets.Presets.Count + 1);
        var preset = ReadExportPreset(name); int index = ExportPresets.Presets.FindIndex(p => p.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase));
        if (index >= 0) ExportPresets.Presets[index] = preset; else ExportPresets.Presets.Add(preset);
        SaveEditorSettings("export-presets.json", ExportPresets); Status("Export preset saved: " + name);
    }

    void RememberExportSettings() { ExportPresets.Last = ReadExportPreset(""); SaveEditorSettings("export-presets.json", ExportPresets); }
}
