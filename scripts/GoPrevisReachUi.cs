using Godot;
using System;
using System.Linq;

namespace GoPrevis;

/// <summary>Reach in the Pose panel: choose a hand, click the place in the viewport, and the arm gets its keys at the playhead.</summary>
public partial class GoPrevisApp
{
    Button _poseReachButton = null!;
    CheckButton _poseReachBack = null!;
    SpinBox _poseReachStay = null!;
    HBoxContainer _poseReachRow = null!;
    bool _reachPicking;

    void BuildReachInspector()
    {
        _poseReachButton = Button("Reach for…", () => { if (_reachPicking) CancelReach(); else BeginReach(); }, true);
        _poseReachButton.TooltipText = "Click an object or a place in the viewport. The hand is there at the playhead; the shoulder and the elbow follow on their own. What the hand holds is put there.";
        _poseReachStay = Spin(0, 100000, .1, 0); _poseReachStay.Suffix = "s"; _poseReachStay.TooltipText = "How long the hand stays there, also when the body or the object moves.";
        _poseReachRow = Row(_poseReachButton, Text("Stay", 11, true), _poseReachStay); _posePanel.AddChild(_poseReachRow);
        _poseReachBack = new CheckButton { Text = "Then back to its motion", TooltipText = "After that the arm returns to what it did before. Off: it stays in the new pose." }; _posePanel.AddChild(_poseReachBack);
    }
    void UpdateReachInspector()
    {
        bool human = _selected?.Node is RiggedActor; _poseReachRow.Visible = _poseReachBack.Visible = human; _poseReachButton.Disabled = !human || !_poseEditing;
        if (_reachPicking && !(human && _poseEditing)) CancelReach(); _poseReachButton.SetPressedNoSignal(_reachPicking);
    }
    string ReachingHand => _poseBone.StartsWith("Left", StringComparison.Ordinal) ? "LeftHand" : _poseBone.StartsWith("Right", StringComparison.Ordinal) ? "RightHand" : "";
    void BeginReach()
    {
        ReleasePoseViewportDrag(); EndPoseGesture(); _reachPicking = true; _sceneContainer.MouseDefaultCursorShape = CursorShape.Cross; _poseReachButton.SetPressedNoSignal(true);
        Status((ReachingHand == "" ? "Reach · click an object or a place for the closer hand." : "Reach · click an object or a place for the " + (ReachingHand == "LeftHand" ? "left" : "right") + " hand.") + " Esc cancels.");
    }
    void CancelReach() { _reachPicking = false; _poseReachButton.SetPressedNoSignal(false); if (_sceneContainer != null && !_placeOnObject) _sceneContainer.MouseDefaultCursorShape = CursorShape.Arrow; }

    bool HandleReachInput(InputEvent input)
    {
        if (!_reachPicking) return false; if (!_poseEditing || _selected?.Node is not RiggedActor) { CancelReach(); return false; }
        if (input is not InputEventMouseButton { ButtonIndex: MouseButton.Left } button) return false; if (!button.Pressed) return true;
        if (ReachClick(button.Position) is not { } ask) { Status("Click an object or the ground. Esc cancels."); return true; }
        CancelReach(); ReachFromPanel(ask); return true;
    }
    /// <summary>The clicked surface, in the space of the object or of the limb, so that the hand stays on it when it moves.</summary>
    ReachRequest? ReachClick(Vector2 input)
    {
        var screen = ObjectGizmoToViewport(input); Vector3 from = _editorCamera.PickRayOrigin(screen), direction = _editorCamera.PickRayNormal(screen);
        if (Pick(screen) is not { } target)
        {
            float down = Math.Abs(direction.Y) < 1e-6f ? -1 : (SceneGroundHeight - from.Y) / direction.Y;
            return down > 0 && down < _editorCamera.Far ? new() { Place = from + direction * down, OnSurface = true } : null;
        }
        var world = FirstHit(ReachFaces(target, null), from, direction) ?? PlacementWorldBounds(target).GetCenter(); string bone = target.Node is RiggedActor person ? PoseViewportHitBody(person, input) ?? "" : "";
        var grip = new AttachmentKeyData { TargetId = target.Data.Id, BoneName = bone };
        return new() { TargetId = target.Data.Id, Bone = bone, Place = Divided(AttachmentAnchor(target, grip).AffineInverse() * world, AttachmentScale(target, grip)), OnSurface = true };
    }
    void ReachFromPanel(ReachRequest ask)
    {
        ask.Hand = ReachingHand; ask.Time = _time; if (_poseReachStay.Value > 0) ask.Until = _time + _poseReachStay.Value; if (_poseReachBack.ButtonPressed) ask.Back = (ask.Until ?? ask.Time) + .6;
        SetPlaying(false); var before = Snapshot();
        try
        {
            var result = ReachWith(_selected!, ask); PushUndoSnapshot(before); SelectPoseBone(result.Hand); SceneAt(_time); RefreshAnimatedProperties(); RefreshTimelineSize(); UpdatePoseInspector(); RefreshProjectDirtyState();
            string note = ReachNote(result); Status(note != "" ? note : PoseBoneLabel(result.Hand) + " reaches the place at " + Seconds(result.Time) + (result.Carried != "" ? " with " + result.Carried : "") + ".");
        }
        catch (ArgumentException error) { SceneAt(_time); Status(error.Message); }
    }
}
