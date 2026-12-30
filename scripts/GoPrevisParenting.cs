using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace GoPrevis;

public partial class GoPrevisApp
{
    VBoxContainer? _parentingBox, _parentingContent;
    Button? _parentingHeader;
    OptionButton? _parentTargetChoice, _parentBoneChoice;
    CheckButton? _parentInheritRotation;
    bool _refreshingParenting, _parentingExpanded;

    void BuildParentingInspector()
    {
        _parentingBox = new VBoxContainer();
        _parentingBox.AddThemeConstantOverride("separation", 4);
        _parentingHeader = Button("▸ Attach / Parent · World", () =>
        {
            _parentingExpanded = !_parentingExpanded;
            if (_parentingContent != null) _parentingContent.Visible = _parentingExpanded;
            UpdateParentingHeaderLabel();
        }, true);
        _parentingHeader.Alignment = HorizontalAlignment.Left;
        _parentingHeader.ClipText = true;
        _parentingHeader.AddThemeFontSizeOverride("font_size", 11);
        _parentingHeader.AddThemeStyleboxOverride("normal", CompactStyle(new Color("24232b"), 6, 4));
        _parentingBox.AddChild(_parentingHeader);

        _parentingContent = new VBoxContainer { Visible = false };
        _parentingContent.AddThemeConstantOverride("separation", 4);
        _parentTargetChoice = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill, FitToLongestItem = false, ClipText = true };
        _parentTargetChoice.TooltipText = "Attach this object to another scene object or character bone.";
        _parentTargetChoice.ItemSelected += index =>
        {
            if (_refreshing || _refreshingParenting || _selected == null) return;
            string targetId = _parentTargetChoice.GetItemMetadata((int)index).AsString();
            if (string.IsNullOrEmpty(targetId)) DetachObjectParent(_selected, keepWorldPose: true);
            else AttachObjectParent(_selected, targetId, "", keepWorldPose: true);
        };
        _parentingContent.AddChild(Row(Text("Parent", 11, true), _parentTargetChoice));

        _parentBoneChoice = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill, FitToLongestItem = false, ClipText = true, Visible = false };
        _parentBoneChoice.TooltipText = "Optional skeletal bone on the parent rig (e.g. RightHand, Head).";
        _parentBoneChoice.ItemSelected += index =>
        {
            if (_refreshing || _refreshingParenting || _selected == null || ParentIdAt(_selected.Data, _time) is not { Length: > 0 } holderId) return;
            string bone = _parentBoneChoice.GetItemMetadata((int)index).AsString();
            AttachObjectParent(_selected, holderId, bone, keepWorldPose: true);
        };
        _parentingContent.AddChild(_parentBoneChoice);

        _parentInheritRotation = new CheckButton { Text = "Inherit parent rotation", ButtonPressed = true, Visible = false };
        _parentInheritRotation.Toggled += value =>
        {
            if (_refreshing || _refreshingParenting || _selected == null) return;
            if (AttachmentAt(_selected.Data, _time) is { TargetId.Length: > 0 } held)
            {
                PushUndo(); var changed = held.Copy(); changed.InheritRotation = value; double at = held.Time; HandOver(_selected, at, changed, FollowingKeys.KeepWorldPose);
                HandOversChanged(_selected, _selected.Data.Name + (value ? " turns with what holds it." : " keeps its own rotation while held.")); return;
            }
            if (_selected.Data.Parent == null) return;
            PushUndo();
            _selected.Data.Parent.InheritRotation = value;
            SetTime(_time);
            RefreshProjectDirtyState();
        };
        _parentingContent.AddChild(_parentInheritRotation);
        BuildHandOverInspector(_parentingContent);
        _parentingBox.AddChild(_parentingContent);
        _inspector.AddChild(_parentingBox);
    }

    void UpdateParentingHeaderLabel()
    {
        if (_parentingHeader == null) return;
        string summary = _selected is { Data.Attachments.Count: > 0 } timed ? AttachmentLabel(AttachmentAt(timed.Data, _time)!) + $" · {timed.Data.Attachments.Count(k => k.Time > 0)} hand-over(s)" : "World";
        if (_selected?.Data.Parent is { } parent && !string.IsNullOrEmpty(parent.TargetId))
        {
            var target = _entries.FirstOrDefault(e => e.Data.Id == parent.TargetId);
            summary = target?.Data.Name ?? "Parent";
            if (!string.IsNullOrEmpty(parent.BoneName)) summary += $" ({parent.BoneName})";
        }
        _parentingHeader.Text = (_parentingExpanded ? "▾ " : "▸ ") + "Attach / Parent · " + summary;
        _parentingHeader.ButtonPressed = _parentingExpanded;
    }

    readonly HashSet<string> _isolatedIds = new(StringComparer.Ordinal);
    bool IsSoloActive => _isolatedIds.Count > 0;

    bool IsEffectivelyVisible(Entry entry)
    {
        if (!entry.Data.Visible || _sceneView?.Hidden?.Contains(entry.Data.Id) == true) return false;
        var seen = new HashSet<string>(StringComparer.Ordinal) { entry.Data.Id };
        string? pid = ParentIdAt(entry.Data, _time);
        bool includedInSolo = !IsSoloActive || _isolatedIds.Contains(entry.Data.Id);
        while (!string.IsNullOrEmpty(pid) && seen.Add(pid))
        {
            var parent = _entries.FirstOrDefault(e => e.Data.Id == pid);
            if (parent == null) break;
            if (!parent.Data.Visible || _sceneView?.Hidden?.Contains(parent.Data.Id) == true) return false;
            if (!includedInSolo && _isolatedIds.Contains(parent.Data.Id)) includedInSolo = true;
            pid = ParentIdAt(parent.Data, _time);
        }
        return includedInSolo;
    }

    bool IsEffectivelyLocked(Entry entry)
    {
        if (entry.Data.Locked) return true;
        var seen = new HashSet<string>(StringComparer.Ordinal) { entry.Data.Id };
        string? pid = ParentIdAt(entry.Data, _time);
        while (!string.IsNullOrEmpty(pid) && seen.Add(pid))
        {
            var parent = _entries.FirstOrDefault(e => e.Data.Id == pid);
            if (parent == null) break;
            if (parent.Data.Locked) return true;
            pid = ParentIdAt(parent.Data, _time);
        }
        return false;
    }

    void ApplyEffectiveVisibilityToAllEntries()
    {
        using var values = _propertyEvaluating ? null : EvaluatePropertyState(_time, false);
        foreach (var e in _entries) ShowEntry(e);
    }

    internal void ToggleIsolateSelected()
    {
        var targets = SelectedEntries();
        if (IsSoloActive)
        {
            // If user selected a different set and pressed Shift+H while soloing, switch solo or exit if matching/empty.
            var targetIds = targets.Select(t => t.Data.Id).ToHashSet(StringComparer.Ordinal);
            if (targetIds.Count == 0 || targetIds.SetEquals(_isolatedIds))
            {
                ExitIsolateMode();
                return;
            }
        }
        if (targets.Count == 0) { Status("Select one or more objects to isolate (Solo)."); return; }
        _isolatedIds.Clear();
        foreach (var t in targets) _isolatedIds.Add(t.Data.Id);
        ApplyEffectiveVisibilityToAllEntries();
        RefreshAllObjectLabels();
        RefreshObjects();
        Status($"Solo / Isolate active ({targets.Count} {(targets.Count == 1 ? "item" : "items")}) · Press Shift+H to restore scene.");
    }

    internal void ExitIsolateMode()
    {
        if (!IsSoloActive) return;
        _isolatedIds.Clear();
        ApplyEffectiveVisibilityToAllEntries();
        RefreshAllObjectLabels();
        RefreshObjects();
        Status("Exited Solo / Isolate mode.");
    }

    /// <summary>Whether the target is held by the child, directly or through others, at any time in the range.</summary>
    internal bool WouldCreateParentCycle(string childId, string? targetId, double from = 0, double to = double.PositiveInfinity)
    {
        if (string.IsNullOrEmpty(targetId)) return false;
        if (childId == targetId) return true;
        foreach (double time in _entries.SelectMany(e => e.Data.Attachments).Select(k => k.Time).Where(t => t > from && t < to).Append(from).Distinct())
        {
            var seen = new HashSet<string>(StringComparer.Ordinal) { childId };
            string? current = targetId;
            while (!string.IsNullOrEmpty(current))
            {
                if (!seen.Add(current)) return true;
                current = _entries.FirstOrDefault(e => e.Data.Id == current) is { } entry ? ParentIdAt(entry.Data, time) : null;
            }
        }
        return false;
    }

    Transform3D ParentAnchorTransform(Entry parent, string boneName)
    {
        if (parent.Node is RiggedActor human && !string.IsNullOrEmpty(boneName) && human.PoseBoneNames.Contains(boneName))
        {
            var worldPos = human.GlobalTransform * human.GetPoseJointPosition(boneName);
            var worldRot = human.GlobalTransform.Basis.Orthonormalized() * new Basis(human.GetPoseJointGlobalRotation(boneName));
            return new Transform3D(worldRot.Orthonormalized(), worldPos);
        }
        if (parent.NativeTrack != null && !string.IsNullOrEmpty(boneName) && parent.NativeTrack.PoseBoneNames.Contains(boneName))
        {
            var worldPos = parent.NativeTrack.GetPoseJointWorld(boneName);
            var worldRot = parent.NativeTrack.GetPoseJointWorldBasis(boneName).Orthonormalized();
            return new Transform3D(worldRot, worldPos);
        }
        return new Transform3D(parent.Node.GlobalBasis.Orthonormalized(), parent.Node.GlobalPosition);
    }

    void AttachObjectParent(Entry child, string targetId, string boneName = "", bool keepWorldPose = true, bool pushUndo = true)
    {
        if (ParentChoiceMakesCycle(child.Data.Id, targetId))
        {
            Status("Cannot attach an object to itself, to one of its own children or to what follows it.");
            UpdateParentingInspector();
            return;
        }
        var target = _entries.FirstOrDefault(e => e.Data.Id == targetId);
        if (target == null) return;
        if (pushUndo) PushUndo();
        if (HandsOverAtPlayhead(child))
        {
            AttachAt(child, _time, new AttachmentKeyData { TargetId = targetId, BoneName = boneName, InheritRotation = AttachmentAt(child.Data, _time) is not { TargetId.Length: > 0 } held || held.InheritRotation });
            HandOversChanged(child, FormattableString.Invariant($"{child.Data.Name} is held by {target.Data.Name}{(boneName == "" ? "" : " (" + boneName + ")")} from {_time:0.###} s."));
            return;
        }

        var anchor = ParentAnchorTransform(target, boneName);
        var parentScale = string.IsNullOrEmpty(boneName) ? target.Node.GlobalBasis.Scale : Vector3.One;
        Vector3 offsetPos = Vector3.Zero;
        Vector3 offsetRot = Vector3.Zero;
        bool inheritRot = child.Data.Parent?.InheritRotation ?? true;
        if (keepWorldPose)
        {
            var childWorld = new Transform3D(child.Node.GlobalBasis.Orthonormalized(), child.Node.GlobalPosition);
            if (inheritRot)
            {
                var local = anchor.AffineInverse() * childWorld;
                offsetPos = new Vector3(
                    Math.Abs(parentScale.X) > 1e-5f ? local.Origin.X / parentScale.X : local.Origin.X,
                    Math.Abs(parentScale.Y) > 1e-5f ? local.Origin.Y / parentScale.Y : local.Origin.Y,
                    Math.Abs(parentScale.Z) > 1e-5f ? local.Origin.Z / parentScale.Z : local.Origin.Z);
                offsetRot = local.Basis.Orthonormalized().GetEuler() * 180f / Mathf.Pi;
            }
            else
            {
                var delta = childWorld.Origin - anchor.Origin;
                offsetPos = new Vector3(
                    Math.Abs(parentScale.X) > 1e-5f ? delta.X / parentScale.X : delta.X,
                    Math.Abs(parentScale.Y) > 1e-5f ? delta.Y / parentScale.Y : delta.Y,
                    Math.Abs(parentScale.Z) > 1e-5f ? delta.Z / parentScale.Z : delta.Z);
                offsetRot = childWorld.Basis.GetEuler() * 180f / Mathf.Pi;
            }
            if (string.IsNullOrEmpty(boneName))
            {
                var childWorldScale = child.Node.GlobalBasis.Scale;
                var relScale = new Vector3(
                    Math.Abs(parentScale.X) > 1e-5f ? childWorldScale.X / parentScale.X : childWorldScale.X,
                    Math.Abs(parentScale.Y) > 1e-5f ? childWorldScale.Y / parentScale.Y : childWorldScale.Y,
                    Math.Abs(parentScale.Z) > 1e-5f ? childWorldScale.Z / parentScale.Z : childWorldScale.Z);
                child.Data.Scale = Array3(relScale);
                child.Node.Scale = relScale;
            }
            // Account for any existing animation delta at the current playhead so attaching an already-animated child keeps its world pose.
            var animPosDelta = AnimatedObjectManual(child, "Position", _time) - Vector(child.Data.Position);
            offsetPos -= animPosDelta;
            var animRotDelta = AnimatedObjectManual(child, "Rotation", _time) - Vector(child.Data.Rotation);
            if (animRotDelta.LengthSquared() > 1e-6f)
            {
                var desiredLocalBasis = Basis.FromEuler(offsetRot * Mathf.Pi / 180f).Orthonormalized();
                var animBasis = Basis.FromEuler(animRotDelta * Mathf.Pi / 180f).Orthonormalized();
                offsetRot = (desiredLocalBasis * animBasis.Inverse()).Orthonormalized().GetEuler() * (180f / Mathf.Pi);
            }
        }
        child.Data.Parent = new ObjectParentData
        {
            TargetId = targetId,
            BoneName = boneName,
            OffsetPosition = Array3(offsetPos),
            OffsetRotation = Array3(offsetRot),
            InheritRotation = inheritRot
        };
        if (keepWorldPose) KeepFollowedPlace(child);
        SetTime(_time);
        UpdateParentingInspector();
        RefreshObjects();
        RefreshProjectDirtyState();
        Status($"{child.Data.Name} attached to {target.Data.Name}" + (string.IsNullOrEmpty(boneName) ? "." : $" ({boneName})."));
    }

    void DetachObjectParent(Entry child, bool keepWorldPose = true, bool pushUndo = true)
    {
        if (HandsOverAtPlayhead(child))
        {
            if (!AttachedNow(child)) return;
            if (pushUndo) PushUndo();
            ReleaseAt(child, _time); HandOversChanged(child, FormattableString.Invariant($"{child.Data.Name} is released at {_time:0.###} s."));
            return;
        }
        if (child.Data.Parent == null) return;
        if (pushUndo) PushUndo();
        if (keepWorldPose)
        {
            child.Data.Position = Array3(child.Node.GlobalPosition);
            child.Data.Rotation = Array3(child.Node.GlobalRotationDegrees);
            child.Data.Scale = Array3(child.Node.GlobalBasis.Scale);
        }
        child.Data.Parent = null;
        if (keepWorldPose) KeepFollowedPlace(child);
        SetTime(_time);
        UpdateParentingInspector();
        RefreshObjects();
        RefreshProjectDirtyState();
        Status($"{child.Data.Name} detached to world space.");
    }

    bool TryComputeParentedManualValue(Entry entry, string group, Vector3 desiredWorld, out Vector3 manualValue)
    {
        manualValue = desiredWorld;
        if (AttachmentAt(entry.Data, _time) is { TargetId.Length: > 0 })
        {
            var turned = Basis.FromEuler(entry.Node.GlobalRotationDegrees * Mathf.Pi / 180f); var world = new Transform3D(turned.ScaledLocal(entry.Node.GlobalBasis.Scale), entry.Node.GlobalPosition);
            if (group == "Position") world.Origin = desiredWorld;
            else world.Basis = group == "Rotation" ? Basis.FromEuler(desiredWorld * Mathf.Pi / 180f) : turned.ScaledLocal(desiredWorld);
            manualValue = ManualForWorld(entry, group, world, AnimatedObjectManual(entry, "Rotation", _time));
            return true;
        }
        if (entry.Data.Parent is not { } parentData || string.IsNullOrEmpty(parentData.TargetId)) return false;
        var target = _entries.FirstOrDefault(e => e.Data.Id == parentData.TargetId);
        if (target == null) return false;
        var anchor = ParentAnchorTransform(target, parentData.BoneName);
        var parentScale = string.IsNullOrEmpty(parentData.BoneName) ? target.Node.GlobalBasis.Scale : Vector3.One;
        if (group == "Position")
        {
            Vector3 local = parentData.InheritRotation ? anchor.AffineInverse() * desiredWorld : desiredWorld - anchor.Origin;
            var desiredLocal = new Vector3(
                Math.Abs(parentScale.X) > 1e-5f ? local.X / parentScale.X : local.X,
                Math.Abs(parentScale.Y) > 1e-5f ? local.Y / parentScale.Y : local.Y,
                Math.Abs(parentScale.Z) > 1e-5f ? local.Z / parentScale.Z : local.Z);
            var deltaFromOffset = desiredLocal - Vector(parentData.OffsetPosition);
            manualValue = Vector(entry.Data.Position) + deltaFromOffset;
            return true;
        }
        if (group == "Rotation")
        {
            var worldBasis = Basis.FromEuler(desiredWorld * Mathf.Pi / 180f).Orthonormalized();
            var desiredLocalBasis = parentData.InheritRotation ? (anchor.Basis.Inverse() * worldBasis).Orthonormalized() : worldBasis;
            var baseLocalBasis = Basis.FromEuler(Vector(parentData.OffsetRotation) * Mathf.Pi / 180f).Orthonormalized();
            var deltaLocalBasis = (baseLocalBasis.Inverse() * desiredLocalBasis).Orthonormalized();
            var deltaLocalDeg = deltaLocalBasis.GetEuler() * (180f / Mathf.Pi);
            var prevAnimDelta = AnimatedObjectManual(entry, "Rotation", _time) - Vector(entry.Data.Rotation);
            for (int i = 0; i < 3; i++)
                deltaLocalDeg[i] = prevAnimDelta[i] + Mathf.Wrap(deltaLocalDeg[i] - prevAnimDelta[i], -180f, 180f);
            manualValue = Vector(entry.Data.Rotation) + deltaLocalDeg;
            return true;
        }
        if (group == "Scale")
        {
            manualValue = new Vector3(
                Math.Abs(parentScale.X) > 1e-5f ? desiredWorld.X / parentScale.X : desiredWorld.X,
                Math.Abs(parentScale.Y) > 1e-5f ? desiredWorld.Y / parentScale.Y : desiredWorld.Y,
                Math.Abs(parentScale.Z) > 1e-5f ? desiredWorld.Z / parentScale.Z : desiredWorld.Z);
            return true;
        }
        return false;
    }

    bool TryUpdateParentedChildTransform(Entry entry, string group, Vector3 desiredWorld)
    {
        if (entry.Data.Parent is not { } parentData || string.IsNullOrEmpty(parentData.TargetId)) return false;
        if (group is not ("Position" or "Rotation")) return false;
        var target = _entries.FirstOrDefault(e => e.Data.Id == parentData.TargetId);
        if (target == null) return false;
        var anchor = ParentAnchorTransform(target, parentData.BoneName);
        var parentScale = string.IsNullOrEmpty(parentData.BoneName) ? target.Node.GlobalBasis.Scale : Vector3.One;
        if (group == "Position")
        {
            Vector3 local = parentData.InheritRotation ? anchor.AffineInverse() * desiredWorld : desiredWorld - anchor.Origin;
            var place = Divided(local, parentScale);
            foreach (var follow in entry.Data.Follows) if (follow.Index >= 0) AddToOffset(follow, place[follow.Index] - WithFollowed(entry, place)[follow.Index]);
            parentData.OffsetPosition = Array3(place);
            return true;
        }
        var worldBasis = Basis.FromEuler(desiredWorld * Mathf.Pi / 180f).Orthonormalized();
        var localBasis = parentData.InheritRotation ? (anchor.Basis.Inverse() * worldBasis).Orthonormalized() : worldBasis;
        parentData.OffsetRotation = Array3(localBasis.GetEuler() * 180f / Mathf.Pi);
        return true;
    }

    void DetachChildrenOf(string deletedParentId)
    {
        ReleaseFromDeleted(deletedParentId);
        foreach (var child in _entries.Where(e => e.Data.Parent?.TargetId == deletedParentId)) { StandFree(child.Data, _stateChanges, FreePlaceNow(child)); KeepFollowedPlace(child); }
    }

    /// <summary>From what an object comes to on its own, without its parent, to where it stands in the world at the playhead.</summary>
    readonly record struct FreePlace(Vector3 Move, Vector3 Turn, Vector3 Grow);
    FreePlace FreePlaceNow(Entry entry)
    {
        var shown = entry.Node.Transform; var place = entry.Node.GlobalPosition; var turned = entry.Node.GlobalBasis.Orthonormalized(); var size = entry.Node.GlobalBasis.Scale;
        ApplyEntryPath(entry); var own = entry.Node.RotationDegrees;
        var free = new FreePlace(place - entry.Node.Position, MotionKeys.EulerNear(turned, own) - own, Divided(size, entry.Node.Scale)); entry.Node.Transform = shown; return free;
    }
    /// <summary>Takes an object out of its parent. Its own keys and values in states move along, so its motion goes on from where it stands.</summary>
    static void StandFree(ObjectData item, IEnumerable<StateChangeData> changes, FreePlace free)
    {
        item.Parent = null; var held = changes.Where(c => c.TargetId == item.Id && c.Part == "").ToList();
        void Shift(string group, float[] stored, Vector3 by, bool scale)
        {
            for (int a = 0; a < 3; a++)
            {
                float with = by[a]; stored[a] = scale ? stored[a] * with : stored[a] + with; string path = "Transform." + group + "." + "XYZ"[a];
                if (item.PropertyAnimation.Channels.TryGetValue(path, out var curve)) foreach (var key in curve.Keys) if (scale) { key.Value *= with; key.InSlope *= with; key.OutSlope *= with; } else key.Value += with;
                foreach (var change in held) if (change.Values.TryGetValue(path, out double value)) change.Values[path] = scale ? value * with : value + with;
            }
        }
        Shift("Position", item.Path.Enabled ? item.PathOffset : item.Position, free.Move, false); Shift("Rotation", item.Rotation, free.Turn, false); Shift("Scale", item.Scale, free.Grow, true);
    }

    void UpdateObjectParents()
    {
        if (_entries.All(e => e.Data.Parent == null && e.Data.Attachments.Count == 0 && e.Data.Follows.Count == 0)) return;
        var byId = new Dictionary<string, Entry>(_entries.Count, StringComparer.Ordinal);
        foreach (var e in _entries) byId[e.Data.Id] = e;
        var evaluated = new HashSet<string>(StringComparer.Ordinal);
        var visiting = new HashSet<string>(StringComparer.Ordinal);

        void Resolve(Entry entry)
        {
            if (!evaluated.Add(entry.Data.Id)) return;
            // What an object follows stands first, then what holds it.
            foreach (var follow in entry.Data.Follows) if (byId.TryGetValue(follow.SourceId, out var source)) Resolve(source);
            if (AttachmentAt(entry.Data, _time) is { } held)
            {
                if (held.TargetId == "") entry.Node.GlobalPosition = WithFollowed(entry, entry.Node.GlobalPosition);
                if (held.TargetId == "" || !byId.TryGetValue(held.TargetId, out var holder) || holder == entry || !visiting.Add(entry.Data.Id)) return;
                try { if (!visiting.Contains(holder.Data.Id)) Resolve(holder); PlaceAttached(entry, holder, held); }
                finally { visiting.Remove(entry.Data.Id); }
                return;
            }
            var parentData = entry.Data.Parent;
            if (parentData == null || string.IsNullOrEmpty(parentData.TargetId)) { if (entry.Data.Follows.Count > 0) entry.Node.GlobalPosition = WithFollowed(entry, entry.Node.GlobalPosition); return; }
            if (!byId.TryGetValue(parentData.TargetId, out var target) || target == entry) return;
            if (!visiting.Add(entry.Data.Id)) return;
            try
            {
                if (!visiting.Contains(target.Data.Id))
                    Resolve(target);
                var anchor = ParentAnchorTransform(target, parentData.BoneName);
                var parentScale = string.IsNullOrEmpty(parentData.BoneName) ? target.Node.GlobalBasis.Scale : Vector3.One;
                var localPos = Vector(parentData.OffsetPosition);
                var localRot = Basis.FromEuler(Vector(parentData.OffsetRotation) * Mathf.Pi / 180f);
                var scale = entry.Node.Scale;
                // Include any authored manual transform key deltas relative to base pose
                var animPosDelta = AnimatedObjectManual(entry, "Position", _time) - Vector(entry.Data.Position);
                var animRotDelta = AnimatedObjectManual(entry, "Rotation", _time) - Vector(entry.Data.Rotation);
                localPos = WithFollowed(entry, localPos + animPosDelta);
                localRot = (localRot * Basis.FromEuler(animRotDelta * Mathf.Pi / 180f)).Orthonormalized();
                var scaledOffset = new Vector3(localPos.X * parentScale.X, localPos.Y * parentScale.Y, localPos.Z * parentScale.Z);
                var combinedScale = new Vector3(scale.X * parentScale.X, scale.Y * parentScale.Y, scale.Z * parentScale.Z);

                if (parentData.InheritRotation)
                {
                    var world = anchor * new Transform3D(localRot, scaledOffset);
                    entry.Node.GlobalTransform = new Transform3D(world.Basis.Orthonormalized().ScaledLocal(combinedScale), world.Origin);
                }
                else
                {
                    entry.Node.GlobalTransform = new Transform3D(localRot.ScaledLocal(combinedScale), anchor.Origin + scaledOffset);
                }
            }
            finally { visiting.Remove(entry.Data.Id); }
        }

        foreach (var entry in _entries)
            if (!string.IsNullOrEmpty(ParentIdAt(entry.Data, _time)) || entry.Data.Follows.Count > 0) Resolve(entry);
        ApplyEffectiveVisibilityToAllEntries();
    }

    string _parentingShown = "";
    /// <summary>While the time moves, the inspector follows who holds the selected object.</summary>
    void RefreshParentingAtTime()
    {
        if (_selected is { Data.Attachments.Count: > 0 } entry && _parentingShown != entry.Data.Id + AttachmentAt(entry.Data, _time)?.Id) UpdateParentingInspector();
    }

    void UpdateParentingInspector()
    {
        _parentingShown = _selected == null ? "" : _selected.Data.Id + AttachmentAt(_selected.Data, _time)?.Id;
        if (_parentingBox == null || _parentTargetChoice == null || _parentBoneChoice == null || _parentInheritRotation == null) return;
        bool visible = _selected != null && _selectedCamera == null && _inspectorSection == "Object";
        _parentingBox.Visible = visible;
        if (!visible || _selected == null) return;

        bool old = _refreshingParenting;
        _refreshingParenting = true;
        try
        {
            _parentTargetChoice.Clear();
            _parentTargetChoice.AddItem("None (world)");
            _parentTargetChoice.SetItemMetadata(0, "");
            int selectedTarget = 0;
            var held = AttachmentAt(_selected.Data, _time); string currentTarget = ParentIdAt(_selected.Data, _time) ?? "";
            foreach (var candidate in _entries)
            {
                if (candidate == _selected || ParentChoiceMakesCycle(_selected.Data.Id, candidate.Data.Id)) continue;
                int idx = _parentTargetChoice.ItemCount;
                _parentTargetChoice.AddItem(candidate.Data.Name);
                _parentTargetChoice.SetItemMetadata(idx, candidate.Data.Id);
                if (candidate.Data.Id == currentTarget) selectedTarget = idx;
            }
            _parentTargetChoice.Select(selectedTarget);

            var parentEntry = string.IsNullOrEmpty(currentTarget) ? null : _entries.FirstOrDefault(e => e.Data.Id == currentTarget);
            IReadOnlyList<string>? bones = parentEntry?.Node is RiggedActor human ? human.PoseBoneNames
                : parentEntry?.NativeTrack?.PoseBoneNames;
            bool showBones = parentEntry != null && bones != null && bones.Count > 0;
            _parentBoneChoice.Visible = showBones;
            if (showBones && bones != null)
            {
                _parentBoneChoice.Clear();
                _parentBoneChoice.AddItem("Object root");
                _parentBoneChoice.SetItemMetadata(0, "");
                int selectedBone = 0;
                string currentBone = held?.BoneName ?? _selected.Data.Parent?.BoneName ?? "";
                foreach (string bone in bones)
                {
                    int idx = _parentBoneChoice.ItemCount;
                    _parentBoneChoice.AddItem(bone);
                    _parentBoneChoice.SetItemMetadata(idx, bone);
                    if (bone == currentBone) selectedBone = idx;
                }
                _parentBoneChoice.Select(selectedBone);
            }
            _parentInheritRotation.Visible = parentEntry != null;
            _parentInheritRotation.ButtonPressed = held?.InheritRotation ?? _selected.Data.Parent?.InheritRotation ?? true;
            RefreshHandOverInspector(_selected);
            if (parentEntry != null) _parentingExpanded = true;
            if (_parentingContent != null) _parentingContent.Visible = _parentingExpanded;
            UpdateParentingHeaderLabel();
        }
        finally { _refreshingParenting = old; }
    }
}
