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
            if (_refreshing || _refreshingParenting || _selected?.Data.Parent == null) return;
            string bone = _parentBoneChoice.GetItemMetadata((int)index).AsString();
            AttachObjectParent(_selected, _selected.Data.Parent.TargetId, bone, keepWorldPose: true);
        };
        _parentingContent.AddChild(_parentBoneChoice);

        _parentInheritRotation = new CheckButton { Text = "Inherit parent rotation", ButtonPressed = true, Visible = false };
        _parentInheritRotation.Toggled += value =>
        {
            if (_refreshing || _refreshingParenting || _selected?.Data.Parent == null) return;
            PushUndo();
            _selected.Data.Parent.InheritRotation = value;
            SetTime(_time);
            RefreshProjectDirtyState();
        };
        _parentingContent.AddChild(_parentInheritRotation);
        _parentingBox.AddChild(_parentingContent);
        _inspector.AddChild(_parentingBox);
    }

    void UpdateParentingHeaderLabel()
    {
        if (_parentingHeader == null) return;
        string summary = "World";
        if (_selected?.Data.Parent is { } parent && !string.IsNullOrEmpty(parent.TargetId))
        {
            var target = _entries.FirstOrDefault(e => e.Data.Id == parent.TargetId);
            summary = target?.Data.Name ?? "Parent";
            if (!string.IsNullOrEmpty(parent.BoneName)) summary += $" ({parent.BoneName})";
        }
        _parentingHeader.Text = (_parentingExpanded ? "▾ " : "▸ ") + "Attach / Parent · " + summary;
        _parentingHeader.ButtonPressed = _parentingExpanded;
    }

    internal bool WouldCreateParentCycle(string childId, string? targetId)
    {
        if (string.IsNullOrEmpty(targetId)) return false;
        if (childId == targetId) return true;
        var seen = new HashSet<string>(StringComparer.Ordinal) { childId };
        string? current = targetId;
        while (!string.IsNullOrEmpty(current))
        {
            if (!seen.Add(current)) return true;
            var entry = _entries.FirstOrDefault(e => e.Data.Id == current);
            current = entry?.Data.Parent?.TargetId;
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
        if (WouldCreateParentCycle(child.Data.Id, targetId))
        {
            Status("Cannot attach an object to itself or one of its own children.");
            UpdateParentingInspector();
            return;
        }
        var target = _entries.FirstOrDefault(e => e.Data.Id == targetId);
        if (target == null) return;
        if (pushUndo) PushUndo();

        var anchor = ParentAnchorTransform(target, boneName);
        Vector3 offsetPos = Vector3.Zero;
        Vector3 offsetRot = Vector3.Zero;
        bool inheritRot = child.Data.Parent?.InheritRotation ?? true;
        if (keepWorldPose)
        {
            var childWorld = new Transform3D(child.Node.GlobalBasis.Orthonormalized(), child.Node.GlobalPosition);
            if (inheritRot)
            {
                var local = anchor.AffineInverse() * childWorld;
                offsetPos = local.Origin;
                offsetRot = local.Basis.Orthonormalized().GetEuler() * 180f / Mathf.Pi;
            }
            else
            {
                offsetPos = childWorld.Origin - anchor.Origin;
                offsetRot = childWorld.Basis.GetEuler() * 180f / Mathf.Pi;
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
        SetTime(_time);
        UpdateParentingInspector();
        RefreshObjects();
        RefreshProjectDirtyState();
        Status($"{child.Data.Name} attached to {target.Data.Name}" + (string.IsNullOrEmpty(boneName) ? "." : $" ({boneName})."));
    }

    void DetachObjectParent(Entry child, bool keepWorldPose = true, bool pushUndo = true)
    {
        if (child.Data.Parent == null) return;
        if (pushUndo) PushUndo();
        if (keepWorldPose)
        {
            child.Data.Position = Array3(child.Node.GlobalPosition);
            child.Data.Rotation = Array3(child.Node.GlobalRotationDegrees);
        }
        child.Data.Parent = null;
        SetTime(_time);
        UpdateParentingInspector();
        RefreshObjects();
        RefreshProjectDirtyState();
        Status($"{child.Data.Name} detached to world space.");
    }

    void DetachChildrenOf(string deletedParentId)
    {
        foreach (var child in _entries.Where(e => e.Data.Parent?.TargetId == deletedParentId))
        {
            child.Data.Position = Array3(child.Node.GlobalPosition);
            child.Data.Rotation = Array3(child.Node.GlobalRotationDegrees);
            child.Data.Parent = null;
        }
    }

    void UpdateObjectParents()
    {
        if (_entries.All(e => e.Data.Parent == null)) return;
        var byId = new Dictionary<string, Entry>(_entries.Count, StringComparer.Ordinal);
        foreach (var e in _entries) byId[e.Data.Id] = e;
        var evaluated = new HashSet<string>(StringComparer.Ordinal);
        var visiting = new HashSet<string>(StringComparer.Ordinal);

        void Resolve(Entry entry)
        {
            if (!evaluated.Add(entry.Data.Id)) return;
            var parentData = entry.Data.Parent;
            if (parentData == null || string.IsNullOrEmpty(parentData.TargetId)) return;
            if (!byId.TryGetValue(parentData.TargetId, out var target) || target == entry) return;
            if (!visiting.Add(entry.Data.Id)) return;
            try
            {
                if (target.Data.Parent != null && !visiting.Contains(target.Data.Id))
                    Resolve(target);
                var anchor = ParentAnchorTransform(target, parentData.BoneName);
                var localPos = Vector(parentData.OffsetPosition);
                var localRot = Basis.FromEuler(Vector(parentData.OffsetRotation) * Mathf.Pi / 180f);
                var scale = entry.Node.Scale;
                // Include any authored manual transform key deltas relative to base pose
                var animPosDelta = AnimatedObjectManual(entry, "Position", _time) - Vector(entry.Data.Position);
                var animRotDelta = AnimatedObjectManual(entry, "Rotation", _time) - Vector(entry.Data.Rotation);
                localPos += animPosDelta;
                localRot = (localRot * Basis.FromEuler(animRotDelta * Mathf.Pi / 180f)).Orthonormalized();

                if (parentData.InheritRotation)
                {
                    var world = anchor * new Transform3D(localRot, localPos);
                    entry.Node.GlobalTransform = new Transform3D(world.Basis.Orthonormalized().Scaled(scale), world.Origin);
                }
                else
                {
                    entry.Node.GlobalTransform = new Transform3D(localRot.Scaled(scale), anchor.Origin + localPos);
                }
            }
            finally { visiting.Remove(entry.Data.Id); }
        }

        foreach (var entry in _entries)
            if (entry.Data.Parent != null) Resolve(entry);
    }

    void UpdateParentingInspector()
    {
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
            string currentTarget = _selected.Data.Parent?.TargetId ?? "";
            foreach (var candidate in _entries)
            {
                if (candidate == _selected || WouldCreateParentCycle(_selected.Data.Id, candidate.Data.Id)) continue;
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
                string currentBone = _selected.Data.Parent?.BoneName ?? "";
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
            _parentInheritRotation.ButtonPressed = _selected.Data.Parent?.InheritRotation ?? true;
            if (parentEntry != null) _parentingExpanded = true;
            if (_parentingContent != null) _parentingContent.Visible = _parentingExpanded;
            UpdateParentingHeaderLabel();
        }
        finally { _refreshingParenting = old; }
    }
}
