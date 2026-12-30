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

    readonly record struct MultiTransformSnapshot(string Id, Transform3D StartWorld, Vector3 StartLocalScale);
    readonly List<MultiTransformSnapshot> _multiDragSnapshots = new();
    Vector3 _multiPivotStartWorld, _multiPivotCurrentWorld;
    bool _multiDragActive;

    bool _viewportMarqueePending, _viewportMarqueeActive, _viewportMarqueeAdditive, _viewportMarqueeToggle;
    Vector2 _viewportMarqueeStart, _viewportMarqueeCurrent;

    List<Entry> SelectedEntries()
    {
        if (_multiSelectedIds.Count > 1)
            return _entries.Where(e => _multiSelectedIds.Contains(e.Data.Id)).ToList();
        return _selected != null ? new List<Entry> { _selected } : new List<Entry>();
    }

    bool HasMultiObjectSelection => _selectedCamera == null && _selected != null && _multiSelectedIds.Count > 1 && SelectedEntries().Count > 1;

    List<Entry> MultiTransformTargets()
    {
        var result = new List<Entry>();
        foreach (var entry in SelectedEntries())
        {
            if (IsEffectivelyLocked(entry)) continue;
            // Skip children whose ancestor is also in the multi-selection so we never double-transform hierarchies.
            if (HasSelectedAncestor(entry)) continue;
            result.Add(entry);
        }
        return result;
    }

    bool SelectedGroupHasUnlocked => HasMultiObjectSelection ? MultiTransformTargets().Count > 0 : !SelectedTargetLocked;

    Vector3 GroupSelectionPivotWorld()
    {
        var entries = SelectedEntries();
        if (entries.Count == 0) return _selected?.Node.GlobalPosition ?? Vector3.Zero;
        if (entries.Count == 1) return entries[0].Node.GlobalPosition;
        Vector3 sum = Vector3.Zero;
        foreach (var entry in entries)
        {
            var bounds = PreparedEntryBounds(entry);
            sum += entry.Node.GlobalTransform * bounds.GetCenter();
        }
        return sum / entries.Count;
    }

    Vector3 ObjectGizmoPivotWorld()
    {
        if (_multiDragActive) return _multiPivotCurrentWorld;
        if (HasMultiObjectSelection) return GroupSelectionPivotWorld();
        return ObjectGizmoTarget?.GlobalPosition ?? Vector3.Zero;
    }

    void SelectEntries(IReadOnlyList<Entry> entries, string? statusMessage = null)
    {
        if (entries.Count == 0)
        {
            Select(null);
            if (!string.IsNullOrEmpty(statusMessage)) Status(statusMessage);
            return;
        }
        if (entries.Count == 1)
        {
            Select(entries[0]);
            if (!string.IsNullOrEmpty(statusMessage)) Status(statusMessage);
            return;
        }
        _multiSelectedIds.Clear();
        foreach (var e in entries) _multiSelectedIds.Add(e.Data.Id);
        Select(entries[0], keepMultiSelection: true);
        Status(statusMessage ?? $"{entries.Count} objects selected · shared group pivot active.");
    }

    Rect2 ViewportMarqueeRect()
    {
        var min = _viewportMarqueeStart.Min(_viewportMarqueeCurrent);
        var max = _viewportMarqueeStart.Max(_viewportMarqueeCurrent);
        return new Rect2(min, max - min);
    }

    List<Entry> FindEntriesInViewportMarquee(Rect2 marqueeInputRect)
    {
        var matches = new List<Entry>();
        if (_editorCamera == null || marqueeInputRect.Size.X < 2f && marqueeInputRect.Size.Y < 2f) return matches;
        var vpMin = ObjectGizmoToViewport(marqueeInputRect.Position);
        var vpMax = ObjectGizmoToViewport(marqueeInputRect.End);
        var vpRect = new Rect2(vpMin.Min(vpMax), (vpMax - vpMin).Abs());
        Span<Vector3> corners = stackalloc Vector3[8];
        foreach (var entry in _entries)
        {
            if (!entry.Shown || IsEffectivelyLocked(entry) || !entry.Node.IsVisibleInTree()) continue;
            var bounds = PreparedEntryBounds(entry);
            var xf = entry.Node.GlobalTransform;
            var worldCenter = xf * bounds.GetCenter();
            bool centerInFront = !_editorCamera.IsPositionBehind(worldCenter);
            if (centerInFront)
            {
                var center2D = _editorCamera.ScreenPoint(worldCenter);
                if (center2D.IsFinite() && vpRect.HasPoint(center2D))
                {
                    matches.Add(entry);
                    continue;
                }
            }
            bool anyInFront = false;
            Vector2 min2D = Vector2.Zero, max2D = Vector2.Zero;
            int cornersInside = 0;
            for (int i = 0; i < 8; i++)
            {
                corners[i] = xf * (bounds.Position + new Vector3(
                    (i & 1) != 0 ? bounds.Size.X : 0,
                    (i & 2) != 0 ? bounds.Size.Y : 0,
                    (i & 4) != 0 ? bounds.Size.Z : 0));
                if (_editorCamera.IsPositionBehind(corners[i])) continue;
                var p = _editorCamera.ScreenPoint(corners[i]);
                if (!p.IsFinite()) continue;
                if (vpRect.HasPoint(p)) cornersInside++;
                if (!anyInFront) { min2D = max2D = p; anyInFront = true; }
                else { min2D = min2D.Min(p); max2D = max2D.Max(p); }
            }
            if (!anyInFront) continue;
            var objRect = new Rect2(min2D, max2D - min2D);
            // Match if enclosed by marquee, has corners inside, or intersects without completely swallowing the marquee (avoids grabbing giant background walls).
            if (cornersInside > 0 || vpRect.Encloses(objRect) || (objRect.Intersects(vpRect) && !objRect.Encloses(vpRect)))
                matches.Add(entry);
        }
        return matches;
    }

    void BeginViewportMarquee(Vector2 pos, bool shift, bool ctrl)
    {
        _viewportMarqueePending = true;
        _viewportMarqueeActive = false;
        _viewportMarqueeAdditive = shift;
        _viewportMarqueeToggle = ctrl;
        _viewportMarqueeStart = pos;
        _viewportMarqueeCurrent = pos;
    }

    void CancelViewportMarquee()
    {
        if (!_viewportMarqueePending && !_viewportMarqueeActive) return;
        _viewportMarqueePending = false;
        _viewportMarqueeActive = false;
        _objectGizmoOverlay?.QueueRedraw();
    }

    bool HandleViewportMarqueeInput(InputEvent input)
    {
        if (!_viewportMarqueePending) return false;
        if (input is InputEventMouseButton { ButtonIndex: MouseButton.Right or MouseButton.Middle, Pressed: true })
        {
            CancelViewportMarquee();
            return false;
        }
        if (input is InputEventMouseMotion motion)
        {
            _viewportMarqueeCurrent = motion.Position;
            if (!_viewportMarqueeActive && _viewportMarqueeCurrent.DistanceTo(_viewportMarqueeStart) >= 5f)
                _viewportMarqueeActive = true;
            if (_viewportMarqueeActive) _objectGizmoOverlay?.QueueRedraw();
            return _viewportMarqueeActive;
        }
        if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false } release)
        {
            _viewportMarqueeCurrent = release.Position;
            bool wasActive = _viewportMarqueeActive;
            bool additive = _viewportMarqueeAdditive;
            bool toggle = _viewportMarqueeToggle;
            var rect = ViewportMarqueeRect();
            _viewportMarqueePending = false;
            _viewportMarqueeActive = false;
            _objectGizmoOverlay?.QueueRedraw();

            if (!wasActive)
            {
                if (!additive && !toggle) Select(null);
                return true;
            }

            var matched = FindEntriesInViewportMarquee(rect);
            if (additive)
            {
                var combined = new HashSet<string>(_multiSelectedIds, StringComparer.Ordinal);
                if (_selected != null) combined.Add(_selected.Data.Id);
                foreach (var e in matched) combined.Add(e.Data.Id);
                var ordered = _entries.Where(e => combined.Contains(e.Data.Id)).ToList();
                SelectEntries(ordered);
            }
            else if (toggle)
            {
                var combined = new HashSet<string>(_multiSelectedIds, StringComparer.Ordinal);
                if (_selected != null) combined.Add(_selected.Data.Id);
                foreach (var e in matched)
                {
                    if (!combined.Remove(e.Data.Id)) combined.Add(e.Data.Id);
                }
                var ordered = _entries.Where(e => combined.Contains(e.Data.Id)).ToList();
                SelectEntries(ordered);
            }
            else if (matched.Count > 0)
            {
                SelectEntries(matched);
            }
            else
            {
                // If no scene object was enclosed, check if a visible unlocked camera sits inside the box.
                var vpMin = ObjectGizmoToViewport(rect.Position);
                var vpMax = ObjectGizmoToViewport(rect.End);
                var vpRect = new Rect2(vpMin.Min(vpMax), (vpMax - vpMin).Abs());
                var cam = _cameras.FirstOrDefault(c => c.Rig.IsVisibleInTree() && !CameraLocked(c)
                    && !_editorCamera.IsPositionBehind(c.Rig.GlobalPosition)
                    && vpRect.HasPoint(_editorCamera.ScreenPoint(c.Rig.GlobalPosition)));
                if (cam != null) SelectCamera(cam);
                else Select(null);
            }
            return true;
        }
        return false;
    }

    void DrawViewportMarquee(Control canvas)
    {
        if (!_viewportMarqueeActive) return;
        var rect = ViewportMarqueeRect();
        if (rect.Size.X < 1f && rect.Size.Y < 1f) return;
        canvas.DrawRect(rect, new Color(0.62f, 0.50f, 0.96f, 0.16f), true);
        canvas.DrawRect(rect, new Color(0.78f, 0.69f, 1.00f, 0.94f), false, 1.5f);
        // Subtle corner brackets
        float tick = Math.Min(8f, Math.Min(rect.Size.X, rect.Size.Y) * 0.35f);
        if (tick >= 3f)
        {
            var c = new Color("eee6ff");
            var tl = rect.Position; var br = rect.End;
            var tr = new Vector2(br.X, tl.Y); var bl = new Vector2(tl.X, br.Y);
            canvas.DrawLine(tl, tl + new Vector2(tick, 0), c, 2f); canvas.DrawLine(tl, tl + new Vector2(0, tick), c, 2f);
            canvas.DrawLine(tr, tr + new Vector2(-tick, 0), c, 2f); canvas.DrawLine(tr, tr + new Vector2(0, tick), c, 2f);
            canvas.DrawLine(bl, bl + new Vector2(tick, 0), c, 2f); canvas.DrawLine(bl, bl + new Vector2(0, -tick), c, 2f);
            canvas.DrawLine(br, br + new Vector2(-tick, 0), c, 2f); canvas.DrawLine(br, br + new Vector2(0, -tick), c, 2f);
        }
        int count = FindEntriesInViewportMarquee(rect).Count;
        string prefix = _viewportMarqueeAdditive ? "+" : _viewportMarqueeToggle ? "±" : "";
        string badge = $"{prefix}{count} {(count == 1 ? "object" : "objects")}";
        var badgePos = new Vector2(Math.Clamp(rect.End.X - 78, 8, Math.Max(8, canvas.Size.X - 94)), Math.Clamp(rect.End.Y + 4, 16, Math.Max(16, canvas.Size.Y - 22)));
        canvas.DrawRect(new Rect2(badgePos, new Vector2(84, 18)), new Color(0.11f, 0.11f, 0.15f, 0.88f), true);
        canvas.DrawRect(new Rect2(badgePos, new Vector2(84, 18)), new Color(0.56f, 0.48f, 0.84f, 0.85f), false, 1f);
        canvas.DrawString(ThemeDB.FallbackFont, badgePos + new Vector2(7, 13), badge, fontSize: 10, modulate: new Color("f0ecfa"));
    }

    void DrawViewportDropOverlay(Control canvas)
    {
        if (!_viewportDropHovering) return;
        var borderColor = _viewportDropAccepted ? new Color(0.62f, 0.52f, 0.96f, 0.85f) : new Color(0.90f, 0.42f, 0.46f, 0.85f);
        canvas.DrawRect(new Rect2(new Vector2(2, 2), canvas.Size - new Vector2(4, 4)), borderColor, false, 2.5f);
        if (_viewportDropPos.IsFinite() && _viewportDropPos.X >= 0 && _viewportDropPos.Y >= 0 && _viewportDropPos.X <= canvas.Size.X && _viewportDropPos.Y <= canvas.Size.Y)
        {
            canvas.DrawArc(_viewportDropPos, 11f, 0, Mathf.Tau, 24, borderColor, 1.8f, true);
            canvas.DrawCircle(_viewportDropPos, 2.5f, borderColor);
            if (!string.IsNullOrEmpty(_viewportDropLabel))
            {
                var pillW = Math.Clamp(_viewportDropLabel.Length * 6.5f + 18f, 80f, 240f);
                var pillPos = new Vector2(Math.Clamp(_viewportDropPos.X + 14, 8, Math.Max(8, canvas.Size.X - pillW - 8)), Math.Clamp(_viewportDropPos.Y - 24, 8, Math.Max(8, canvas.Size.Y - 26)));
                canvas.DrawRect(new Rect2(pillPos, new Vector2(pillW, 20)), new Color(0.11f, 0.11f, 0.15f, 0.92f), true);
                canvas.DrawRect(new Rect2(pillPos, new Vector2(pillW, 20)), borderColor, false, 1f);
                canvas.DrawString(ThemeDB.FallbackFont, pillPos + new Vector2(8, 14), _viewportDropLabel, fontSize: 11, modulate: new Color("f2eefc"));
            }
        }
    }

    Control BuildWorkspacePresetMenu()
    {
        _workspaceMenu = new MenuButton
        {
            Text = "Layout ⌄",
            TooltipText = "Switch workspace layout preset (Layout · Animate · Camera Dual View · Cut)",
            FocusMode = FocusModeEnum.None
        };
        _workspaceMenu.AddThemeFontSizeOverride("font_size", 11);
        _workspaceMenu.AddThemeStyleboxOverride("normal", CompactStyle(new Color("262430"), 6, 4));
        _workspaceMenu.AddThemeStyleboxOverride("hover", CompactStyle(new Color("353244"), 6, 4));
        var popup = _workspaceMenu.GetPopup();
        popup.AddItem("Layout (Balanced)", 0);
        popup.AddItem("Animate (Tall timeline)", 1);
        popup.AddItem("Camera (Dual view)", 2);
        popup.AddItem("Cut (Shots and the film)", 3);
        popup.IdPressed += id =>
        {
            if(OperationRunning())return;
            ApplyWorkspacePreset(id switch { 1 => "Animate", 2 => "Camera", 3 => "Cut", _ => "Layout" });
        };
        return _workspaceMenu;
    }

    internal void ApplyWorkspacePreset(string preset)
    {
        if (preset is not ("Layout" or "Animate" or "Camera" or "Cut")) preset = "Layout";
        bool wasCut = CutMode; _workspacePreset = preset;
        if (_workspaceMenu != null)
            _workspaceMenu.Text = preset + " ⌄";
        float width = GetViewportRect().Size.X;
        float height = GetViewportRect().Size.Y;
        if (_layoutRoot != null && width > 100 && height > 100)
        {
            int breakpoint = width < 1450 ? 0 : width < 2150 ? 1 : 2;
            if (wasCut != CutMode)
            {
                if (CutMode) EnterCut(); else LeaveCut();
            }
            switch (preset)
            {
                case "Cut":
                    if (_layoutWorkSplit != null) _layoutWorkSplit.SplitOffsets = new[] { 0 };
                    if (_layoutInspectorSplit != null) _layoutInspectorSplit.SplitOffsets = new[] { 0 };
                    break;
                case "Layout":
                    _layoutInspectorDock.CustomMinimumSize = new Vector2(breakpoint == 0 ? 270 : 286, 0);
                    _layoutTimelinePane.CustomMinimumSize = new Vector2(0, Math.Clamp(height * .30f, 250, 430));
                    if (_layoutWorkSplit != null) _layoutWorkSplit.SplitOffsets = new[] { 0 };
                    if (_layoutInspectorSplit != null) _layoutInspectorSplit.SplitOffsets = new[] { 0 };
                    break;
                case "Animate":
                    _layoutInspectorDock.CustomMinimumSize = new Vector2(262, 0);
                    _layoutTimelinePane.CustomMinimumSize = new Vector2(0, Math.Clamp(height * .46f, 280, 560));
                    if (_layoutWorkSplit != null) _layoutWorkSplit.SplitOffsets = new[] { 0 };
                    if (_layoutInspectorSplit != null) _layoutInspectorSplit.SplitOffsets = new[] { 0 };
                    break;
                case "Camera":
                    if (_previewAspect != null)
                    {
                        _previewAspect.Visible = true;
                        RefreshPreviewRendering();
                    }
                    float dualInspector = Math.Clamp(width * .34f, 320, Math.Max(320, Math.Min(540, width - 660)));
                    _layoutInspectorDock.CustomMinimumSize = new Vector2(dualInspector, 0);
                    _layoutTimelinePane.CustomMinimumSize = new Vector2(0, Math.Clamp(height * .22f, 220, 310));
                    if (_layoutWorkSplit != null) _layoutWorkSplit.SplitOffsets = new[] { 0 };
                    if (_layoutInspectorSplit != null) _layoutInspectorSplit.SplitOffsets = new[] { 0 };
                    break;
            }
            if (wasCut || CutMode) ApplyResponsiveLayout();
            ShowLeftDocks();
            FitCompactPreview();
            UpdateViewportToolbarCompact(width);
        }
        Status($"Workspace: {preset}" + (preset == "Camera" ? " (Dual live preview)" : preset == "Animate" ? " (Expanded timeline)" : CutMode ? " · choose a camera, C cuts to it at the playhead" : ""));
    }

    void BeginMultiTransformCapture()
    {
        _multiDragSnapshots.Clear();
        _multiDragActive = false;
        if (!HasMultiObjectSelection) return;
        _multiPivotStartWorld = GroupSelectionPivotWorld();
        _multiPivotCurrentWorld = _multiPivotStartWorld;
        foreach (var entry in MultiTransformTargets())
        {
            _multiDragSnapshots.Add(new MultiTransformSnapshot(
                entry.Data.Id,
                entry.Node.GlobalTransform,
                entry.Node.Scale));
        }
        _multiDragActive = _multiDragSnapshots.Count > 0;
    }

    bool HasSelectedAncestor(Entry entry)
    {
        string? pid = ParentIdAt(entry.Data, _time);
        var seen = new HashSet<string>(StringComparer.Ordinal) { entry.Data.Id };
        while (!string.IsNullOrEmpty(pid) && seen.Add(pid))
        {
            if (_multiSelectedIds.Contains(pid)) return true;
            pid = _entries.FirstOrDefault(e => e.Data.Id == pid) is { } above ? ParentIdAt(above.Data, _time) : null;
        }
        return false;
    }

    void WriteEntryLocalTransformNoRefresh(Entry entry, string group, Vector3 finalLocal)
    {
        if (!finalLocal.IsFinite()) return;
        if (group == "Scale")
        {
            finalLocal = finalLocal.Max(1e-4f);
        }
        bool hasProp = entry.Data.PropertyAnimation.Channels.Keys.Any(k => k.StartsWith("Transform." + group + ".", StringComparison.Ordinal));
        var list = TransformLayerRuntime.Channel(entry.Data.TransformAnimation, group);
        Vector3 manual;
        if (AttachedNow(entry))
        {
            bool animated = _autoKey || StateTakes(entry.Data.Id, "Transform." + group + ".X") || entry.Data.Attachments.Count > 0 || hasProp || list.Count > 0;
            if (!animated && group is "Position" or "Rotation")
            {
                if (TryUpdateParentedChildTransform(entry, group, finalLocal)) return;
            }
            if (!TryComputeParentedManualValue(entry, group, finalLocal, out manual))
                manual = finalLocal;
        }
        else
        {
            Vector3 current = group == "Position" ? entry.Node.Position : group == "Rotation" ? entry.Node.RotationDegrees : entry.Node.Scale;
            manual = ManualValue(entry, group);
            if (group == "Scale") manual = finalLocal;
            else
            {
                var delta = finalLocal - current;
                if (group == "Rotation")
                    for (int i = 0; i < 3; i++) delta[i] = Mathf.Wrap(delta[i], -180f, 180f);
                manual += delta;
            }
        }
        manual = MoveFollowed(entry, group, manual);
        if (WriteStateTransform(entry, group, manual)) return;
        if (_autoKey || hasProp)
        {
            var channels = AnimationBindings(entry.Data.Id)
                .Where(b => b.Path.StartsWith("Transform." + group + ".", StringComparison.Ordinal))
                .ToList();
            if (channels.Count == 3)
            {
                for (int axis = 0; axis < 3; axis++)
                {
                    if (Followed(entry, group, axis)) continue;
                    var binding = channels.First(b => b.Label == "XYZ"[axis].ToString());
                    if (Math.Abs(binding.Read() - manual[axis]) < 0.0000001) continue;
                    SetAnimationBindingValue(binding, manual[axis]);
                }
                return;
            }
        }
        var baseline = group == "Position" ? (entry.Data.Path.Enabled ? Vector(entry.Data.PathOffset) : Vector(entry.Data.Position))
                     : group == "Rotation" ? Vector(entry.Data.Rotation)
                     : Vector(entry.Data.Scale, Vector3.One);
        if (_autoKey || list.Count > 0)
        {
            var correction = group == "Scale"
                ? new Vector3(
                    manual.X / Math.Max(1e-5f, baseline.X),
                    manual.Y / Math.Max(1e-5f, baseline.Y),
                    manual.Z / Math.Max(1e-5f, baseline.Z))
                : manual - baseline;
            TransformLayerRuntime.Upsert(list, _time, correction);
        }
        else if (group == "Position")
        {
            if (entry.Data.Path.Enabled) entry.Data.PathOffset = Array3(manual);
            else entry.Data.Position = Array3(manual);
        }
        else if (group == "Rotation") entry.Data.Rotation = Array3(manual);
        else entry.Data.Scale = Array3(manual);
    }

    void ApplyMultiGroupTranslation(Vector3 worldDelta)
    {
        if (!_multiDragActive || _multiDragSnapshots.Count == 0) return;
        _multiPivotCurrentWorld = _multiPivotStartWorld + worldDelta;
        foreach (var snap in _multiDragSnapshots)
        {
            var entry = _entries.FirstOrDefault(e => e.Data.Id == snap.Id);
            if (entry == null || IsEffectivelyLocked(entry)) continue;
            var newWorldPos = snap.StartWorld.Origin + worldDelta;
            var parent = entry.Node.GetParentNode3D();
            var localPos = parent == null ? newWorldPos : parent.GlobalTransform.AffineInverse() * newWorldPos;
            WriteEntryLocalTransformNoRefresh(entry, "Position", localPos);
        }
        SetTime(_time);
    }

    void ApplyMultiGroupRotation(Vector3 worldAxis, float angleRad)
    {
        if (!_multiDragActive || _multiDragSnapshots.Count == 0) return;
        _multiPivotCurrentWorld = _multiPivotStartWorld;
        var axisNorm = worldAxis.Normalized();
        if (!axisNorm.IsFinite() || axisNorm.LengthSquared() < 1e-6f) return;
        var rotWorld = new Basis(axisNorm, angleRad);
        foreach (var snap in _multiDragSnapshots)
        {
            var entry = _entries.FirstOrDefault(e => e.Data.Id == snap.Id);
            if (entry == null || IsEffectivelyLocked(entry)) continue;
            var newWorldPos = _multiPivotStartWorld + rotWorld * (snap.StartWorld.Origin - _multiPivotStartWorld);
            var newWorldRot = (rotWorld * snap.StartWorld.Basis.Orthonormalized()).Orthonormalized();
            var parent = entry.Node.GetParentNode3D();
            var localPos = parent == null ? newWorldPos : parent.GlobalTransform.AffineInverse() * newWorldPos;
            var localRotBasis = (parent == null ? newWorldRot : parent.GlobalBasis.Orthonormalized().Inverse() * newWorldRot).Orthonormalized();
            var localRotDeg = localRotBasis.GetEuler() * (180f / Mathf.Pi);
            WriteEntryLocalTransformNoRefresh(entry, "Position", localPos);
            WriteEntryLocalTransformNoRefresh(entry, "Rotation", localRotDeg);
        }
        SetTime(_time);
    }

    void ApplyMultiGroupScale(Vector3 worldAxis, float factor, bool uniform)
    {
        if (!_multiDragActive || _multiDragSnapshots.Count == 0) return;
        _multiPivotCurrentWorld = _multiPivotStartWorld;
        factor = Math.Clamp(factor, 0.05f, 100f);
        var u = worldAxis.Normalized();
        if (!u.IsFinite() || u.LengthSquared() < 1e-6f) u = Vector3.Right;
        foreach (var snap in _multiDragSnapshots)
        {
            var entry = _entries.FirstOrDefault(e => e.Data.Id == snap.Id);
            if (entry == null || IsEffectivelyLocked(entry)) continue;
            var offset = snap.StartWorld.Origin - _multiPivotStartWorld;
            Vector3 newWorldPos;
            Vector3 newLocalScale;
            if (uniform)
            {
                newWorldPos = _multiPivotStartWorld + offset * factor;
                newLocalScale = ObjectGizmoScaled(snap.StartLocalScale, 0, factor, uniform: true);
            }
            else
            {
                var along = u * offset.Dot(u);
                newWorldPos = _multiPivotStartWorld + (offset - along) + along * factor;
                var rotW = snap.StartWorld.Basis.Orthonormalized();
                float wx = u.Dot(rotW.X); wx *= wx;
                float wy = u.Dot(rotW.Y); wy *= wy;
                float wz = u.Dot(rotW.Z); wz *= wz;
                newLocalScale = new Vector3(
                    Math.Clamp(snap.StartLocalScale.X * (1f + (factor - 1f) * wx), 0.05f, 1000f),
                    Math.Clamp(snap.StartLocalScale.Y * (1f + (factor - 1f) * wy), 0.05f, 1000f),
                    Math.Clamp(snap.StartLocalScale.Z * (1f + (factor - 1f) * wz), 0.05f, 1000f));
            }
            var parent = entry.Node.GetParentNode3D();
            var localPos = parent == null ? newWorldPos : parent.GlobalTransform.AffineInverse() * newWorldPos;
            WriteEntryLocalTransformNoRefresh(entry, "Position", localPos);
            WriteEntryLocalTransformNoRefresh(entry, "Scale", newLocalScale);
        }
        SetTime(_time);
    }

    void EndMultiTransformCapture()
    {
        _multiDragActive = false;
        _multiDragSnapshots.Clear();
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
            if (_selected != null)
                _viewportContextMenu.AddItem("Group under Null" + suffix + " (Ctrl+G)", 12);
            _viewportContextMenu.AddSeparator();
            if (_selected != null)
            {
                _viewportContextMenu.AddItem(OwnVisible(_selected) ? "Hide" + suffix : "Show" + suffix, 7);
                _viewportContextMenu.AddItem(_selected.Data.Locked ? "Unlock" + suffix : "Lock" + suffix, 8);
                if (AttachedNow(_selected))
                    _viewportContextMenu.AddItem("Detach to World", 9);
                AddStateMenuItems(_viewportContextMenu);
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
            _viewportContextMenu.AddItem("Add Null / Pivot", 26);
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
            if(OperationRunning()||HandleStateMenu(id))return;
            switch (id)
            {
                case 1: FrameSelected(); break;
                case 2: StartPoseEditing(); break;
                case 3: StartDrawingPath(); break;
                case 4:
                    var groundTargets = SelectedEntries().Where(e => !e.Data.Locked && !InLockedFolder(e)).ToList();
                    if (groundTargets.Count <= 1) PlaceSelectedOnGround();
                    else
                    {
                        PushUndo();
                        foreach (var e in groundTargets)
                        {
                            var support = PlacementSupport(e, false);
                            var desired = e.Node.GlobalPosition + Vector3.Up * (SceneGroundHeight - support.Y);
                            WriteEntryLocalTransformNoRefresh(e, "Position", desired);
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
                        bool nextVis = !OwnVisible(_selected!);
                        PushUndo();
                        foreach (var e in hideTargets) SetOwnVisible(e, nextVis);
                        ApplyEffectiveVisibilityToAllEntries(); RefreshAllObjectLabels(); RefreshObjects(); RefreshProjectDirtyState();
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
                case 12: GroupSelectedUnderNull(); break;
                case 20: AddSceneLight("point_light"); break;
                case 21: AddSceneLight("directional_light"); break;
                case 22: AddCameraFromView(false); break;
                case 23: AddFromLibrary("box"); break;
                case 24: OpenCommandPalette(); break;
                case 25: if (_pilot) TogglePilot(); ResetEditorView(); RefreshViewportViewMenu(); break;
                case 26: AddNullHelper(); break;
            }
        };
        AddChild(_viewportContextMenu);
    }
}
