using System;

namespace GoPrevis;

/// <summary>
/// Tracks active editor selection (object, camera, inspector section) and emits change events
/// so UI panels and future multi-selection / parenting features can subscribe cleanly.
/// </summary>
public sealed class EditorSelectionState
{
    public string? SelectedObjectId { get; private set; }
    public string? SelectedCameraId { get; private set; }
    public string ActiveInspectorSection { get; private set; } = "Object";
    public bool HasSelection => SelectedObjectId != null || SelectedCameraId != null;

    public event Action? SelectionChanged;
    public event Action<string>? InspectorSectionChanged;

    public void SelectObject(string? objectId)
    {
        if (SelectedObjectId == objectId && SelectedCameraId == null) return;
        SelectedObjectId = objectId;
        SelectedCameraId = null;
        SelectionChanged?.Invoke();
    }

    public void SelectCamera(string? cameraId)
    {
        if (SelectedCameraId == cameraId && SelectedObjectId == null) return;
        SelectedObjectId = null;
        SelectedCameraId = cameraId;
        SelectionChanged?.Invoke();
    }

    public void Clear()
    {
        if (SelectedObjectId == null && SelectedCameraId == null) return;
        SelectedObjectId = null;
        SelectedCameraId = null;
        SelectionChanged?.Invoke();
    }

    public void SetInspectorSection(string section)
    {
        if (string.IsNullOrWhiteSpace(section) || ActiveInspectorSection == section) return;
        ActiveInspectorSection = section;
        InspectorSectionChanged?.Invoke(section);
    }
}
