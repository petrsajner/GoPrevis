using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace GoPrevis;

/// <summary>Sensor, aperture and focus of a camera: inspector, live picture and evaluation.</summary>
public partial class GoPrevisApp
{
    VBoxContainer? _opticsPanel;
    VBoxContainer _opticsContent = null!;
    Button _opticsHeader = null!;
    OptionButton _opticsSensor = null!, _opticsTarget = null!;
    SpinBox _opticsWidth = null!, _opticsShiftX = null!, _opticsShiftY = null!, _opticsAperture = null!, _opticsFocus = null!;
    CheckButton _opticsDof = null!;
    Label _opticsNote = null!;
    bool _opticsExpanded, _refreshingOptics;
    LensFocusEffect? _previewFocus, _pilotFocus;

    void BuildCameraOpticsInspector()
    {
        _opticsPanel = new VBoxContainer(); _opticsPanel.AddThemeConstantOverride("separation", 4); _inspector.AddChild(_opticsPanel);
        _opticsHeader = Button("▸ Lens & focus", () => { _opticsExpanded = !_opticsExpanded; RefreshCameraOpticsInspector(); }, true); _opticsHeader.Alignment = HorizontalAlignment.Left; _opticsHeader.ClipText = true; _opticsPanel.AddChild(_opticsHeader);
        _opticsContent = new VBoxContainer(); _opticsContent.AddThemeConstantOverride("separation", 5); _opticsPanel.AddChild(_opticsContent);
        _opticsSensor = new OptionButton { FitToLongestItem = false, ClipText = true, SizeFlagsHorizontal = SizeFlags.ExpandFill, TooltipText = "The sensor of the camera you will shoot with. The same lens sees a narrower picture on a smaller sensor." };
        foreach (var (name, width) in CameraOpticsData.Sensors) _opticsSensor.AddItem(FormattableString.Invariant($"{name} · {width:0.##} mm"));
        _opticsSensor.AddItem("Custom width"); _opticsContent.AddChild(Row(Text("Sensor", 11, true), _opticsSensor));
        _opticsWidth = Spin(.1, 80, .01, 36, true); _opticsContent.AddChild(Row(Text("Sensor width (mm)", 11, true), _opticsWidth));
        // The step is that of Blender, so its numbers can be typed over as they are.
        _opticsShiftX = Spin(-1, 1, .001, 0, true); _opticsShiftY = Spin(-1, 1, .001, 0, true);
        foreach (var (label, spin, name, tip) in new[] { ("Shift  ↔", _opticsShiftX, "ShiftX", "Moves the picture sideways without turning the camera. 1 = one picture width, as in Blender."), ("Shift  ↕", _opticsShiftY, "ShiftY", "Moves the picture up or down without tilting the camera, so walls stay vertical. 1 = one picture width, as in Blender.") })
        {
            spin.AllowLesser = true; spin.TooltipText = tip; _opticsContent.AddChild(Row(Text(label, 11, true), spin, AnimatedParameterKey("Optics." + name)));
        }
        _opticsShiftX.ValueChanged += value => EditCameraOptics(data => data.ShiftX = (float)value); _opticsShiftY.ValueChanged += value => EditCameraOptics(data => data.ShiftY = (float)value);
        _opticsDof = new CheckButton { Text = "Depth of field" }; _opticsContent.AddChild(_opticsDof);
        _opticsAperture = Spin(.05, 22, .1, 2.8, true); _opticsContent.AddChild(Row(Text("Aperture  f/", 11, true), _opticsAperture, AnimatedParameterKey("Optics.Aperture")));
        _opticsTarget = new OptionButton { FitToLongestItem = false, ClipText = true, SizeFlagsHorizontal = SizeFlags.ExpandFill, TooltipText = "Keep the focus on an object, or set the distance yourself and key it for a focus pull." }; _opticsContent.AddChild(Row(Text("Focus on", 11, true), _opticsTarget));
        _opticsFocus = Spin(.01, 100, .01, 5, true); _opticsContent.AddChild(Row(Text("Distance (m)", 11, true), _opticsFocus, AnimatedParameterKey("Optics.FocusDistance")));
        _opticsNote = Text("", 10, true); _opticsNote.AutowrapMode = TextServer.AutowrapMode.WordSmart; _opticsContent.AddChild(_opticsNote);
        _opticsSensor.ItemSelected += index => { if (index < CameraOpticsData.Sensors.Length) EditCameraOptics(data => data.SensorWidth = CameraOpticsData.Sensors[(int)index].Width); };
        _opticsWidth.ValueChanged += value => EditCameraOptics(data => data.SensorWidth = (float)value);
        _opticsDof.Toggled += value => EditCameraOptics(data => data.DepthOfField = value);
        _opticsAperture.ValueChanged += value => EditCameraOptics(data => data.Aperture = (float)value);
        _opticsFocus.ValueChanged += value => EditCameraOptics(data => { data.FocusDistance = (float)value; data.FocusTargetId = ""; });
        _opticsTarget.ItemSelected += index =>
        {
            // Leaving an object keeps the focus where it was.
            float distance = _selectedCamera?.Rig.FocusDistance ?? 5;
            EditCameraOptics(data => { data.FocusTargetId = _opticsTarget.GetItemMetadata((int)index).AsString(); if (data.FocusTargetId == "") data.FocusDistance = distance; });
        };
        RefreshCameraOpticsInspector();
    }

    void EditCameraOptics(Action<CameraOpticsData> edit)
    {
        if (_refreshing || _refreshingOptics || _selectedCamera is not { } camera || IsBusy) return;
        PushUndo(); var next = camera.Optics.ValidatedCopy(); edit(next); camera.Optics = next.ValidatedCopy();
        SetTime(_time); RefreshCameraOpticsInspector(); Status(camera.Name + " lens and focus updated.");
    }

    void RefreshCameraOpticsInspector()
    {
        if (_opticsPanel == null) return; var camera = _selectedCamera; _opticsPanel.Visible = camera != null && _inspectorSection == "Object"; if (camera == null) return;
        bool before = _refreshingOptics; _refreshingOptics = true;
        var data = camera.Optics; var rig = camera.Rig;
        int preset = Array.FindIndex(CameraOpticsData.Sensors, s => Math.Abs(s.Width - rig.SensorWidthMm) < .005f);
        _opticsHeader.Text = (_opticsExpanded ? "▾ " : "▸ ") + "Lens & focus · " + (preset >= 0 ? CameraOpticsData.Sensors[preset].Name : FormattableString.Invariant($"{rig.SensorWidthMm:0.##} mm")) + (rig.DepthOfField ? FormattableString.Invariant($" · f/{rig.Aperture:0.##}") : "");
        _opticsHeader.ButtonPressed = _opticsExpanded; _opticsContent.Visible = _opticsExpanded;
        if (_opticsExpanded)
        {
            _opticsSensor.Select(preset >= 0 ? preset : CameraOpticsData.Sensors.Length); _opticsWidth.Value = rig.SensorWidthMm; _opticsShiftX.Value = rig.Shift.X; _opticsShiftY.Value = rig.Shift.Y;
            _opticsDof.ButtonPressed = rig.DepthOfField; _opticsAperture.Value = rig.Aperture; _opticsFocus.Value = rig.FocusDistance;
            bool missing = data.FocusTargetId != "" && _entries.All(e => e.Data.Id != data.FocusTargetId);
            var targets = new List<(string Id, string Name)> { ("", "A set distance") }; targets.AddRange(_entries.Select(e => (e.Data.Id, e.Data.Name))); if (missing) targets.Add((data.FocusTargetId, "Missing object"));
            bool same = _opticsTarget.ItemCount == targets.Count;
            for (int i = 0; same && i < targets.Count; i++) same = _opticsTarget.GetItemMetadata(i).AsString() == targets[i].Id && _opticsTarget.GetItemText(i) == targets[i].Name;
            if (!same) { _opticsTarget.Clear(); for (int i = 0; i < targets.Count; i++) { _opticsTarget.AddItem(targets[i].Name); _opticsTarget.SetItemMetadata(i, targets[i].Id); } }
            _opticsTarget.Select(targets.FindIndex(t => t.Id == data.FocusTargetId));
            var (near, far) = CameraOpticsData.SharpRange(rig.FocalLengthMm, rig.Aperture, rig.FocusDistance, rig.SensorWidthMm);
            _opticsNote.Text = rig.DepthOfField ? FormattableString.Invariant($"Sharp from {near:0.##} m to {(double.IsInfinity(far) ? "infinity" : far.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " m")}. Shown in the camera view and in the colour pass.") : "Turn on to see the blur in the camera view and in the colour pass.";
        }
        _refreshingOptics = before;
    }

    /// <summary>Distance of the focal plane, measured along the view like on a lens.</summary>
    float CameraFocusDistance(CameraEntry camera)
    {
        if (camera.Optics.FocusTargetId == "" || _entries.FirstOrDefault(e => e.Data.Id == camera.Optics.FocusTargetId) is not { } target) return camera.Optics.FocusDistance;
        var point = target.Node is RiggedActor actor ? actor.GlobalTransform * actor.GetPoseJointPosition("Head") : PlacementWorldBounds(target).GetCenter();
        float distance = (point - camera.Rig.GlobalPosition).Dot(-camera.Rig.GlobalBasis.Z.Normalized());
        return Math.Max(.01f, distance);
    }

    void UpdateLensFocus()
    {
        _previewFocus ??= new(_sceneViewport.FindWorld3D(), LensFocusEffect.PreviewLayer, 96); _pilotFocus ??= new(_sceneViewport.FindWorld3D(), LensFocusEffect.PilotLayer, 128);
        _previewFocus.Update(PictureRig); _pilotFocus.Update(_shot, _pilot);
    }

    /// <summary>The focus of a camera for a picture taken outside the shared renderer.</summary>
    static LensFocusEffect CaptureFocus(SubViewport view, Camera3D camera, StudioCameraRig rig)
    {
        camera.CullMask |= LensFocusEffect.CaptureLayer;
        var focus = new LensFocusEffect(view.FindWorld3D(), LensFocusEffect.CaptureLayer, 256); focus.Update(rig); return focus;
    }
}
