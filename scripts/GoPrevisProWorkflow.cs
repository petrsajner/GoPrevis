using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace GoPrevis;

public partial class GoPrevisApp
{
    string _workspacePreset = "Layout";
    MenuButton? _workspaceMenu;
    PopupMenu? _viewportContextMenu;
    Vector2 _rmbPressPosition;
    bool _rmbMoved, _rmbPendingMenu;

    readonly Dictionary<string, Vector3> _multiDragStartWorld = new(StringComparer.Ordinal);
    Vector3 _multiDragPrimaryStart;
    bool _multiDragActive;

    List<Entry> SelectedEntries()
    {
        if (_multiSelectedIds.Count > 1)
            return _entries.Where(e => _multiSelectedIds.Contains(e.Data.Id)).ToList();
        return _selected != null ? new List<Entry> { _selected } : new List<Entry>();
    }

    Control BuildWorkspacePresetMenu()
    {
        _workspaceMenu = new MenuButton
        {
            Text = "Layout ⌄",
            TooltipText = "Switch workspace layout preset (Layout · Animate · Camera Dual View)",
            FocusMode = FocusModeEnum.None
        };
        _workspaceMenu.AddThemeFontSizeOverride("font_size", 11);
        _workspaceMenu.AddThemeStyleboxOverride("normal", CompactStyle(new Color("262430"), 6, 4));
        _workspaceMenu.AddThemeStyleboxOverride("hover", CompactStyle(new Color("353244"), 6, 4));
        var popup = _workspaceMenu.GetPopup();
        popup.AddItem("Layout (Balanced)", 0);
        popup.AddItem("Animate (Tall timeline)", 1);
        popup.AddItem("Camera (Dual view)", 2);
        popup.IdPressed += id =>
        {
            if (IsBusy) return;
            ApplyWorkspacePreset(id switch { 1 => "Animate", 2 => "Camera", _ => "Layout" });
        };
        return _workspaceMenu;
    }

    internal void ApplyWorkspacePreset(string preset)
    {
        if (preset is not ("Layout" or "Animate" or "Camera")) preset = "Layout";
        _workspacePreset = preset;
        if (_workspaceMenu != null)
            _workspaceMenu.Text = preset + " ⌄";
        float width = GetViewportRect().Size.X;
        float height = GetViewportRect().Size.Y;
        if (_layoutRoot != null && width > 100 && height > 100)
        {
            int breakpoint = width < 1450 ? 0 : width < 2150 ? 1 : 2;
            switch (preset)
            {
                case "Layout":
                    _layoutLibraryDock.Visible = true;
                    _layoutInspectorDock.CustomMinimumSize = new Vector2(breakpoint == 0 ? 270 : 286, 0);
                    _layoutTimelinePane.CustomMinimumSize = new Vector2(0, Math.Clamp(height * .30f, 250, 430));
                    if (_layoutWorkSplit != null) _layoutWorkSplit.SplitOffsets = new[] { 0 };
                    if (_layoutInspectorSplit != null) _layoutInspectorSplit.SplitOffsets = new[] { 0 };
                    break;
                case "Animate":
                    _layoutLibraryDock.Visible = width >= 1280;
                    _layoutInspectorDock.CustomMinimumSize = new Vector2(262, 0);
                    _layoutTimelinePane.CustomMinimumSize = new Vector2(0, Math.Clamp(height * .46f, 280, 560));
                    if (_layoutWorkSplit != null) _layoutWorkSplit.SplitOffsets = new[] { 0 };
                    if (_layoutInspectorSplit != null) _layoutInspectorSplit.SplitOffsets = new[] { 0 };
                    break;
                case "Camera":
                    _layoutLibraryDock.Visible = true;
                    if (_previewAspect != null)
                    {
                        _previewAspect.Visible = true;
                        _previewViewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
                    }
                    float dualInspector = Math.Clamp(width * .34f, 320, Math.Max(320, Math.Min(540, width - 660)));
                    _layoutInspectorDock.CustomMinimumSize = new Vector2(dualInspector, 0);
                    _layoutTimelinePane.CustomMinimumSize = new Vector2(0, Math.Clamp(height * .22f, 220, 310));
                    if (_layoutWorkSplit != null) _layoutWorkSplit.SplitOffsets = new[] { 0 };
                    if (_layoutInspectorSplit != null) _layoutInspectorSplit.SplitOffsets = new[] { 0 };
                    break;
            }
            FitCompactPreview();
            UpdateViewportToolbarCompact(width);
        }
        Status($"Workspace: {preset}" + (preset == "Camera" ? " (Dual live preview)" : preset == "Animate" ? " (Expanded timeline)" : ""));
    }

    void BeginMultiTransformCapture()
    {
        _multiDragStartWorld.Clear();
        _multiDragActive = false;
        if (_selected == null || _multiSelectedIds.Count <= 1) return;
        _multiDragPrimaryStart = _selected.Node.GlobalPosition;
        foreach (var entry in SelectedEntries())
        {
            if (entry == _selected || entry.Data.Locked) continue;
            // Skip children whose ancestor is also in the multi-selection so we don't double-translate.
            if (HasSelectedAncestor(entry)) continue;
            _multiDragStartWorld[entry.Data.Id] = entry.Node.GlobalPosition;
        }
        _multiDragActive = _multiDragStartWorld.Count > 0;
    }

    bool HasSelectedAncestor(Entry entry)
    {
        string? pid = entry.Data.Parent?.TargetId;
        var seen = new HashSet<string>(StringComparer.Ordinal) { entry.Data.Id };
        while (!string.IsNullOrEmpty(pid) && seen.Add(pid))
        {
            if (_multiSelectedIds.Contains(pid)) return true;
            pid = _entries.FirstOrDefault(e => e.Data.Id == pid)?.Data.Parent?.TargetId;
        }
        return false;
    }

    void ApplyMultiTransformTranslation()
    {
        if (!_multiDragActive || _selected == null) return;
        var delta = _selected.Node.GlobalPosition - _multiDragPrimaryStart;
        foreach (var pair in _multiDragStartWorld)
        {
            var entry = _entries.FirstOrDefault(e => e.Data.Id == pair.Key);
            if (entry == null || entry.Data.Locked) continue;
            var targetWorld = pair.Value + delta;
            var parent = entry.Node.GetParentNode3D();
            var local = parent == null ? targetWorld : parent.GlobalTransform.AffineInverse() * targetWorld;
            entry.Data.Position = Array3(local);
            if (entry.Data.Path.Enabled)
            {
                var pathEval = ActorPathRuntime.Evaluate(entry.Data.Path, _time);
                entry.Data.PathOffset = Array3(local - pathEval.Position);
            }
            bool hasPropPos = entry.Data.PropertyAnimation.Channels.Keys.Any(k => k.StartsWith("Transform.Position.", StringComparison.Ordinal));
            if (hasPropPos || _autoKey)
            {
                for (int axis = 0; axis < 3; axis++)
                {
                    string path = "Transform.Position." + "XYZ"[axis];
                    if (!entry.Data.PropertyAnimation.Channels.TryGetValue(path, out var curve))
                        entry.Data.PropertyAnimation.Channels[path] = curve = new ScalarAnimationCurve();
                    PropertyCurveRuntime.Upsert(curve, _time, local[axis]);
                }
            }
            else if (entry.Data.TransformAnimation.Position.Count > 0)
            {
                TransformLayerRuntime.Upsert(entry.Data.TransformAnimation.Position, _time, local);
            }
            entry.Node.Position = local;
        }
        if (_multiDragStartWorld.Count > 0) { UpdateObjectParents(); RefreshAllObjectLabels(); }
    }

    void EndMultiTransformCapture()
    {
        _multiDragActive = false;
        _multiDragStartWorld.Clear();
    }

    void HandleViewportRightClickMenu(Vector2 viewportPos)
    {
        if (_poseEditing || _drawingPath || _pilot) return;
        EnsureViewportContextMenuBuilt();
        _viewportContextMenu!.Clear();

        var hitCamera = PickViewportCamera(viewportPos);
        var hitObj = hitCamera == null ? PickArrangeObject(viewportPos) : null;
        if (hitCamera != null && _selectedCamera != hitCamera) SelectCamera(hitCamera);
        else if (hitObj != null && !_multiSelectedIds.Contains(hitObj.Data.Id)) Select(hitObj);

        if (_selected != null || _selectedCamera != null)
        {
            int count = _selected != null ? SelectedEntries().Count : 1;
            string suffix = count > 1 ? $" ({count} items)" : "";
            _viewportContextMenu.AddItem("Frame (F)", 1);
            if (_selected?.Node is RiggedActor || _selected?.NativeTrack != null)
                _viewportContextMenu.AddItem("Edit pose", 2);
            if (_selected != null)
            {
                _viewportContextMenu.AddItem("Draw travel path", 3);
                _viewportContextMenu.AddItem("Place on ground" + suffix, 4);
            }
            if (_selectedCamera != null)
                _viewportContextMenu.AddItem("Enter camera view (Numpad 0)", 11);
            _viewportContextMenu.AddItem("Rename… (F2)", 5);
            _viewportContextMenu.AddItem("Duplicate" + suffix + " (Ctrl+D)", 6);
            _viewportContextMenu.AddSeparator();
            if (_selected != null)
            {
                _viewportContextMenu.AddItem(_selected.Data.Visible ? "Hide" + suffix : "Show" + suffix, 7);
                _viewportContextMenu.AddItem(_selected.Data.Locked ? "Unlock" + suffix : "Lock" + suffix, 8);
                if (_selected.Data.Parent != null && !string.IsNullOrEmpty(_selected.Data.Parent.TargetId))
                    _viewportContextMenu.AddItem("Detach to World", 9);
            }
            else if (_selectedCamera != null)
            {
                _viewportContextMenu.AddItem(_selectedCamera.Locked ? "Unlock camera" : "Lock camera", 8);
            }
            _viewportContextMenu.AddSeparator();
            _viewportContextMenu.AddItem("Delete" + suffix + " (Del)", 10);
        }
        else
        {
            _viewportContextMenu.AddItem("Add Point light", 20);
            _viewportContextMenu.AddItem("Add Directional light", 21);
            _viewportContextMenu.AddItem("Add Camera from current view", 22);
            _viewportContextMenu.AddItem("Add Blockout box", 23);
            _viewportContextMenu.AddSeparator();
            _viewportContextMenu.AddItem("Command Palette… (Ctrl+K)", 24);
            _viewportContextMenu.AddItem("Toggle Camera view (Numpad 0)", 11);
            _viewportContextMenu.AddItem("Reset working view", 25);
        }

        _viewportContextMenu.Position = (Vector2I)(_sceneContainer.GetScreenPosition() + viewportPos);
        _viewportContextMenu.Popup();
    }

    void EnsureViewportContextMenuBuilt()
    {
        if (_viewportContextMenu != null && GodotObject.IsInstanceValid(_viewportContextMenu)) return;
        _viewportContextMenu = new PopupMenu();
        _viewportContextMenu.IdPressed += id =>
        {
            if (IsBusy) return;
            switch (id)
            {
                case 1: FrameSelected(); break;
                case 2: StartPoseEditing(); break;
                case 3: StartDrawingPath(); break;
                case 4:
                    var groundTargets = SelectedEntries().Where(e => !e.Data.Locked).ToList();
                    if (groundTargets.Count <= 1) PlaceSelectedOnGround();
                    else
                    {
                        PushUndo();
                        foreach (var e in groundTargets)
                        {
                            var support = PlacementSupport(e, false);
                            var desired = e.Node.GlobalPosition + Vector3.Up * (SceneGroundHeight - support.Y);
                            var parent = e.Node.GetParentNode3D();
                            e.Data.Position = Array3(parent == null ? desired : parent.GlobalTransform.AffineInverse() * desired);
                            e.Node.Position = Vector(e.Data.Position);
                        }
                        SetTime(_time);
                        Status($"Placed {groundTargets.Count} objects on ground.");
                    }
                    break;
                case 5: OpenRenameSelectedDialog(); break;
                case 6: DuplicateSelected(); break;
                case 7:
                    var hideTargets = SelectedEntries();
                    if (hideTargets.Count <= 1) { if (_selected != null) ToggleObjectVisibility(_selected); }
                    else
                    {
                        bool nextVis = !_selected!.Data.Visible;
                        PushUndo();
                        foreach (var e in hideTargets) { e.Data.Visible = nextVis; e.Node.Visible = nextVis && e.Data.Appearance.Opacity > 1e-6f; }
                        RefreshAllObjectLabels(); RefreshObjects(); RefreshProjectDirtyState();
                        Status((nextVis ? "Shown " : "Hidden ") + hideTargets.Count + " objects.");
                    }
                    break;
                case 8:
                    if (_selectedCamera != null) ToggleCameraLocked(_selectedCamera);
                    else
                    {
                        var lockTargets = SelectedEntries();
                        if (lockTargets.Count <= 1) { if (_selected != null) ToggleObjectLocked(_selected); }
                        else
                        {
                            bool nextLock = !_selected!.Data.Locked;
                            PushUndo();
                            foreach (var e in lockTargets) e.Data.Locked = nextLock;
                            RefreshObjects(); RefreshProjectDirtyState();
                            Status((nextLock ? "Locked " : "Unlocked ") + lockTargets.Count + " objects.");
                        }
                    }
                    break;
                case 9: if (_selected != null) DetachObjectParent(_selected, keepWorldPose: true); break;
                case 10: DeleteSelected(); break;
                case 11: TogglePilot(); break;
                case 20: AddSceneLight("point_light"); break;
                case 21: AddSceneLight("directional_light"); break;
                case 22: AddCameraFromView(false); break;
                case 23: AddFromLibrary("box"); break;
                case 24: OpenCommandPalette(); break;
                case 25: if (_pilot) TogglePilot(); ResetEditorView(); RefreshViewportViewMenu(); break;
            }
        };
        AddChild(_viewportContextMenu);
    }
}
