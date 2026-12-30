using Godot;
using System;
using System.Collections.Generic;

namespace GoPrevis;

/// <summary>What an arm does so that a point in its hand comes to a place, in actor-local metres.</summary>
public sealed record ArmReach(StaticPoseData Pose, Vector3 Tip, Quaternion Hand, float Missing, float LeanDegrees, Vector3 Shoulder, Vector3 Goal, float Length);

public partial class RiggedActor
{
    const float MostLean = 55;

    /// <summary>The end of the fingers in the space of the hand bone, which starts at the wrist.</summary>
    public Vector3 FingerTip(string hand) => new((hand == "LeftHand" ? LeftX : -LeftX) * .096f, 0, 0);

    /// <summary>
    /// Bends the shoulder, the elbow and the wrist so that a point of the hand comes to the target. The hand goes on in the
    /// direction of the forearm, or keeps a given orientation, so that what it carries stays upright. The elbow hangs down
    /// and points outwards. The torso leans only as far as the arm alone does not get.
    /// </summary>
    public ArmReach SolveReach(StaticPoseData displayed, string hand, Vector3 target, Vector3 tip, Quaternion? orientation, bool lean)
    {
        ValidateEditVector(target, float.MaxValue, "Place to reach"); var pose = CloneStaticPose(displayed);
        int end = EditableBoneIndex(hand), middle = _bones[end].Parent, start = _bones[middle].Parent, spine = EditableBoneIndex("Spine"), chest = EditableBoneIndex("Chest");
        Vector3 goal = orientation is { } kept ? target - kept * tip : target, arm = _bones[end].Offset + (orientation == null ? tip : Vector3.Zero);
        float first = _bones[middle].Offset.Length(), second = arm.Length(), leaned = 0; var fk = EditingTransforms(pose);
        if (lean && fk[start].Origin.DistanceTo(goal) > (first + second) * .985f)
        {
            // Forward over the hips towards the place, and the shoulder of the arm turns to it.
            Vector3 pivot = fk[spine].Origin, towards = goal - pivot, shoulder = fk[start].Origin - pivot, axis; towards.Y = shoulder.Y = 0; axis = Vector3.Up.Cross(towards);
            if (axis.LengthSquared() > 1e-8f)
            {
                axis = axis.Normalized(); float side = shoulder.LengthSquared() > 1e-8f ? Mathf.RadToDeg(shoulder.SignedAngleTo(towards, Vector3.Up)) : 0; var spineTurn = fk[spine].Basis.GetRotationQuaternion(); var chestTurn = fk[chest].Basis.GetRotationQuaternion(); var hips = fk[_bones[spine].Parent].Basis.GetRotationQuaternion();
                StaticPoseData Leaning(float degrees)
                {
                    var bent = CloneStaticPose(pose); float twist = Mathf.DegToRad(Math.Clamp(side, -Math.Min(degrees, 30), Math.Min(degrees, 30)));
                    var lower = (new Quaternion(axis, Mathf.DegToRad(degrees / 2)) * new Quaternion(Vector3.Up, twist / 2) * spineTurn).Normalized(); var upper = (new Quaternion(axis, Mathf.DegToRad(degrees)) * new Quaternion(Vector3.Up, twist) * chestTurn).Normalized();
                    SetEditingRotation(bent, spine, hips.Inverse() * lower); SetEditingRotation(bent, chest, lower.Inverse() * upper); return bent;
                }
                float Far(float degrees) => EditingTransforms(Leaning(degrees))[start].Origin.DistanceTo(goal) - (first + second) * .985f;
                float best = 0, least = Far(0); bool enough = false;
                for (float degrees = 2.5f; degrees <= MostLean + .01f && !enough; degrees += 2.5f) { float far = Far(degrees); if (far < least) { best = degrees; least = far; } enough = far <= 0; }
                if (enough) { float low = best - 2.5f, high = best; for (int i = 0; i < 12; i++) { float half = (low + high) / 2; if (Far(half) <= 0) high = half; else low = half; } best = high; }
                if (best > 0) { leaned = best; pose = Leaning(best); fk = EditingTransforms(pose); }
            }
        }

        Vector3 origin = fk[start].Origin, delta = goal - origin; float wanted = delta.Length();
        Vector3 direction = wanted > 1e-6f ? delta / wanted : Vector3.Down;
        float distance = Math.Clamp(wanted, Math.Abs(first - second) + 1e-5f, first + second - 1e-5f);
        // The elbow of a person hangs down, a little outwards and behind the hand. The more the arm goes across the body, the
        // more it points to the side instead of back, where the torso is.
        var body = fk[chest].Basis.Orthonormalized(); var facing = new Vector3(displayed.Forward[0], 0, displayed.Forward[2]); facing = facing.LengthSquared() > 1e-6f ? facing.Normalized() : Vector3.Forward;
        Vector3 outwards = new(Math.Sign(_bones[end].Offset.X), 0, 0); float across = Math.Clamp(-direction.Dot(body * outwards), 0, 1);
        Vector3 bend = body * (Vector3.Down + outwards * (.45f + .9f * across) - facing * .35f * (1 - Math.Min(1, across * 2))); bend -= direction * bend.Dot(direction);
        if (bend.LengthSquared() < 1e-6f) { bend = body * facing; bend -= direction * bend.Dot(direction); }
        bend = bend.Normalized();
        float along = (first * first - second * second + distance * distance) / (2 * distance), height = Mathf.Sqrt(Math.Max(0, first * first - along * along));
        Vector3 elbow = origin + direction * along + bend * height, reached = origin + direction * distance;

        var upperArm = (EditingAlign(fk[middle].Origin - origin, elbow - origin) * fk[start].Basis.GetRotationQuaternion()).Normalized();
        SetEditingRotation(pose, start, fk[_bones[start].Parent].Basis.GetRotationQuaternion().Inverse() * upperArm);
        var turned = EditingTransforms(pose)[middle].Basis.GetRotationQuaternion();
        var forearm = (EditingAlign(turned * arm, reached - elbow) * turned).Normalized();
        SetEditingRotation(pose, middle, upperArm.Inverse() * forearm);
        SetEditingRotation(pose, end, orientation is { } keep ? forearm.Inverse() * keep : Quaternion.Identity);
        var (at, handTurn) = ReachTip(pose, hand, tip);
        return new ArmReach(pose, at, handTurn, at.DistanceTo(target), leaned, origin, goal, first + second);
    }

    /// <summary>
    /// How much a turn of the hand asks from the body, in degrees: a bent wrist, a lean, and above all an arm through the head
    /// or the torso.
    /// </summary>
    public float ReachEffort(ArmReach reach, string hand)
    {
        var fk = EditingTransforms(reach.Pose); int end = EditableBoneIndex(hand), head = EditableBoneIndex("Head"); Vector3 elbow = fk[_bones[end].Parent].Origin, wrist = fk[end].Origin, fingers = fk[end] * FingerTip(hand), middle = fk[head] * new Vector3(0, .087f, 0);
        float close = Math.Min(Geometry3D.GetClosestPointToSegment(middle, elbow, wrist).DistanceTo(middle), Geometry3D.GetClosestPointToSegment(middle, wrist, fingers).DistanceTo(middle));
        return Mathf.RadToDeg((wrist - elbow).AngleTo(fingers - wrist)) + reach.LeanDegrees + reach.Missing * 2000 + Math.Max(0, .155f - close) * 3000 + InTorso(reach, hand) * 3000;
    }
    /// <summary>How deep the forearm and the hand are in the torso, in metres.</summary>
    public float InTorso(ArmReach reach, string hand)
    {
        var fk = EditingTransforms(reach.Pose); int end = EditableBoneIndex(hand); Vector3 elbow = fk[_bones[end].Parent].Origin, wrist = fk[end].Origin, fingers = fk[end] * FingerTip(hand); float deep = 0;
        foreach (var (low, high, radius) in new[] { ("Spine", "Chest", .13f), ("Chest", "Neck", .148f) })
            foreach (var (from, to) in new[] { (elbow, wrist), (wrist, fingers) })
            {
                var near = Geometry3D.GetClosestPointsBetweenSegments(fk[EditableBoneIndex(low)].Origin, fk[EditableBoneIndex(high)].Origin, from, to);
                deep = Math.Max(deep, radius + .037f - near[0].DistanceTo(near[1]));
            }
        return deep;
    }
    /// <summary>A level hand with the fingers in a direction and the palm to the middle of the body, as it grasps a cup.</summary>
    public Quaternion GraspTurn(string hand, Vector3 direction)
    {
        Vector3 x = direction * Math.Sign(FingerTip(hand).X), outward = PreparedBoneTransform(EditableBoneIndex(hand == "LeftHand" ? "LeftUpperArm" : "RightUpperArm")).Origin - PreparedBoneTransform(EditableBoneIndex(hand == "LeftHand" ? "RightUpperArm" : "LeftUpperArm")).Origin;
        outward.Y = 0; outward -= direction * outward.Dot(direction); if (outward.LengthSquared() < 1e-6f) outward = Vector3.Up; var y = outward.Normalized(); return new Basis(x, y, x.Cross(y)).GetRotationQuaternion().Normalized();
    }

    /// <summary>Where a point of the hand is in a pose, and how the hand is turned.</summary>
    public (Vector3 Tip, Quaternion Hand) ReachTip(StaticPoseData pose, string hand, Vector3 tip)
    { var world = EditingTransforms(pose)[EditableBoneIndex(hand)]; return (world * tip, world.Basis.GetRotationQuaternion().Normalized()); }
}
