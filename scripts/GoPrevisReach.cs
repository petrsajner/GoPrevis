using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;

namespace GoPrevis;

/// <summary>
/// Reaching: a hand comes to a place or an object at a time, and the shoulder, the elbow and the wrist follow from that.
/// The result is ordinary pose keys, which can be edited, retimed, saved and exported like keys made by hand.
/// </summary>
public partial class GoPrevisApp
{
    sealed class ReachRequest
    {
        /// <summary>LeftHand or RightHand. Empty takes the hand that is closer.</summary>
        public string Hand = "";
        public double Time;
        public string TargetId = "", Bone = "", Part = "";
        /// <summary>World metres, or the space of the target when there is one.</summary>
        public Vector3? Place;
        /// <summary>When the arm starts to move, how long the hand stays, and when the arm is back in its own motion.</summary>
        public double? From, Until, Back;
        public bool Lean = true;
        /// <summary>The place is on a surface, so what the hand carries stands on it instead of having its origin there.</summary>
        public bool OnSurface;
        public string Easing = "Ease in/out";
    }
    sealed record ReachResult(string Hand, double Time, double From, double Until, double? Back, Vector3 Point, float Missing, float Lean, string Carried, Vector3? MoveBy, float Turn, int Keys);
    sealed record ReachSample(double Time, StaticPoseData Source, StaticPoseData Displayed, ArmReach Arm);

    ReachResult ReachWith(Entry entry, ReachRequest ask)
    {
        if (entry.Node is not RiggedActor actor) throw new ArgumentException(entry.Data.Name + " has no hands to reach with. Choose a person; pose the joints of an animal with its pose keys.");
        string hand = ask.Hand switch { "Left" => "LeftHand", "Right" => "RightHand", _ => ask.Hand };
        if (hand is not ("" or "LeftHand" or "RightHand")) throw new ArgumentException("The hand is LeftHand or RightHand, not " + ask.Hand + ".");
        if (!KeyInterpolation.Modes.Contains(ask.Easing)) throw new ArgumentException("Easing must be " + string.Join(", ", KeyInterpolation.Modes) + ".");
        double time = FrameTime(ask.Time), until = Math.Min(FrameTime(ask.Until ?? ask.Time), _duration); double? back = ask.Back is { } b ? FrameTime(b) : null;
        if (!double.IsFinite(time) || time < 0 || time > _duration) throw new ArgumentException($"The shot has no {Seconds(ask.Time)}; it lasts {Seconds(_duration)}.");
        if (until < time) throw new ArgumentException("The hand has to stay until a later time than it arrives (until after time).");
        if (back <= until) throw new ArgumentException("The arm can be back in its own motion only after the hand leaves (back after " + (ask.Until == null ? "time" : "until") + ").");
        if (ask.From is { } given && (given < 0 || FrameTime(given) >= time)) throw new ArgumentException("The arm has to start before the hand arrives (from before time).");
        var target = ask.TargetId == "" ? null : _entries.FirstOrDefault(e => e.Data.Id == ask.TargetId) ?? throw new ArgumentException("Unknown object to reach: " + ask.TargetId);
        if (target == null && ask.Place == null) throw new ArgumentException("Give what the hand reaches: an object in targetId, or a place in position.");
        if (target != null) CheckGrip(target, ask.Bone, ask.Part);

        ReachResult result = null!;
        WithoutRefresh(() =>
        {
            SceneAt(time);
            Vector3 Shoulder(string side) => actor.GlobalTransform * actor.GetPoseJointPosition(side == "LeftHand" ? "LeftUpperArm" : "RightUpperArm");
            Entry? Carried(string side) => _entries.FirstOrDefault(e => e != entry && HeldBy(e, entry.Data.Id, side, time));
            if (hand == "")
            {
                var about = target == null ? ask.Place!.Value : ask.Bone != "" || ask.Part != "" ? AttachmentAnchor(target, new() { BoneName = ask.Bone, PartPath = ask.Part }).Origin : PlacementWorldBounds(target).GetCenter();
                hand = Shoulder("LeftHand").DistanceSquaredTo(about) < Shoulder("RightHand").DistanceSquaredTo(about) ? "LeftHand" : "RightHand";
                string other = hand == "LeftHand" ? "RightHand" : "LeftHand"; if (target != null && Carried(hand) == target && Carried(other) != target) hand = other;
            }
            if (target != null && DependsOnHand(target, entry, hand, ask.Bone, time)) throw new ArgumentException($"{target.Data.Name} is already in this hand at {Seconds(time)}, so the hand cannot reach for it. Let it reach before it takes hold, or give another target or place.");
            var held = Carried(hand); bool own = target != null && DependsOn(target, entry, time);
            string side = hand[..^4]; var arm = new[] { side + "UpperArm", side + "LowerArm", hand };

            // What the hand carries comes to the place instead of the fingers, turned as it was when the hand took it.
            Vector3 tip = RiggedActor.FingerTip(hand); Quaternion? orientation = null;
            float front = 0;
            if (held != null)
            {
                bool puts = ask.OnSurface || target != null && ask.Place == null && ask.Bone == "";
                if (held.Data.Attachments.Count > 0) SceneAt(Math.Max(0, AttachmentAt(held.Data, time)!.Time)); var upright = actor.GetPoseJointGlobalRotation(hand); SceneAt(time);
                // Its size counts as it will arrive, not as it is tilted now.
                var inHand = new Transform3D(new Basis(actor.GetPoseJointGlobalRotation(hand)), actor.GetPoseJointPosition(hand)).AffineInverse() * (actor.GlobalTransform.AffineInverse() * held.Node.GlobalTransform);
                var arrives = new Transform3D(new Basis(upright), Vector3.Zero) * inHand; var box = arrives * PreparedEntryBounds(held); var middle = box.GetCenter(); front = Math.Max(box.Size.X, box.Size.Z) / 2;
                var grip = puts ? new Vector3(middle.X, box.Position.Y, middle.Z) : ToMouth(target, ask) ? middle + Vector3.Up * box.Size.Y * .3f : arrives.Origin;
                tip = upright.Inverse() * grip; orientation = upright;
            }

            // The torso starts from its own motion, not from the lean of an earlier reach.
            bool leaned = Torso.Any(bone => ReachedAlready(entry, bone, time) || ReachedAlready(entry, bone, until)); var samples = new List<ReachSample>(); Func<Vector3> place = null!;
            WithOwnMotion(entry, Torso, () =>
            {
                SceneAt(time); place = ReachPlace(target, ask, Shoulder(hand), held == null ? null : front, out bool grasps); var into = actor.GlobalTransform.AffineInverse(); var shown = actor.CaptureEvaluatedPose(); var first = into * place();
                ArmReach Try(Quaternion? turn) => actor.SolveReach(shown, hand, first, tip, turn, ask.Lean && !own);
                if (held != null)
                {
                    // Turned around the vertical axis a cup stays upright, so the hand comes to it as the arm needs.
                    var upright = orientation!.Value; orientation = Enumerable.Range(-18, 36).Select(i => (Turn: new Quaternion(Vector3.Up, Mathf.DegToRad(i * 10)) * upright, By: Math.Abs(i) * 1.5f)).MinBy(c => actor.ReachEffort(Try(c.Turn), hand) + c.By).Turn;
                }
                else if (grasps)
                {
                    var towards = first - into * Shoulder(hand); towards.Y = 0;
                    if (towards.LengthSquared() > 1e-6f && actor.GraspTurn(hand, towards.Normalized()) is var level && Try(level).Missing <= Try(null).Missing + .005f) orientation = level;
                }
                foreach (double t in FramesBetween(time, until))
                {
                    SceneAt(t); var goal = actor.GlobalTransform.AffineInverse() * place(); var displayed = actor.CaptureEvaluatedPose();
                    samples.Add(new(t, _poseBaseSnapshots[entry.Data.Id], displayed, actor.SolveReach(displayed, hand, goal, tip, orientation, ask.Lean && !own)));
                }
            });
            var bones = arm.ToList(); if (leaned || samples.Any(s => s.Arm.LeanDegrees > 0)) bones.InsertRange(0, Torso);
            double last = bones.SelectMany(bone => PoseKeyTimes(entry, bone)).Where(t => t < time - 1e-6).DefaultIfEmpty(0).Max();
            double from = ask.From is { } start ? FrameTime(start) : Math.Max(last, Math.Max(0, FrameTime(time - .6)));
            var kept = NeededReachKeys(actor, samples, bones, hand, tip, held != null ? 2 : 8, bone => CurvedBone(entry, bone));
            WriteReach(entry, samples, kept, bones, from, back, ask.Easing);

            SceneAt(until); float missing = 0; var wanted = place(); if (until > time) missing = ReachedPoint(actor, hand, tip).DistanceTo(wanted);
            SceneAt(time); wanted = place(); missing = Math.Max(missing, ReachedPoint(actor, hand, tip).DistanceTo(wanted));
            var worst = samples.MaxBy(s => s.Arm.Missing)!.Arm; Vector3? moveBy = null; float scale = actor.GlobalBasis.Y.Length();
            if (missing > .01f)
            {
                // Half way between standing upright and the farthest lean the figure looks natural.
                var stands = actor.SolveReach(samples[0].Displayed, hand, actor.GlobalTransform.AffineInverse() * wanted, tip, orientation, false).Shoulder;
                Vector3 far = actor.GlobalBasis * (worst.Goal - (worst.Shoulder + stands) / 2), flat = new(far.X, 0, far.Z); float length = worst.Length * scale * .97f;
                if (Math.Abs(far.Y) < length && flat.Length() > 1e-4f) moveBy = flat.Normalized() * Math.Max(0, flat.Length() - Mathf.Sqrt(length * length - far.Y * far.Y));
            }
            var facing = actor.GlobalBasis * actor.AnimatedForward; var towards = wanted - actor.GlobalTransform * actor.GetPoseJointPosition("Chest"); facing.Y = towards.Y = 0;
            float turn = own || facing.LengthSquared() < 1e-6f || towards.LengthSquared() < .01f ? 0 : Mathf.RadToDeg(facing.SignedAngleTo(towards, Vector3.Up));
            result = new(hand, time, time > 0 ? from : 0, until, back, wanted, missing, samples.Max(s => s.Arm.LeanDegrees), held?.Data.Name ?? "", moveBy, Math.Abs(turn) > 100 ? turn : 0, kept.Count);
        });
        return result;
    }

    static string Seconds(double time) => time.ToString("0.###", CultureInfo.InvariantCulture) + " s";
    IEnumerable<double> FramesBetween(double from, double to)
    {
        yield return from;
        for (long frame = (long)Math.Floor(from * _fps + 1e-6) + 1; frame / _fps < to - 1e-6; frame++) yield return frame / _fps;
        if (to > from) yield return to;
    }
    static Vector3 ReachedPoint(RiggedActor actor, string hand, Vector3 tip) => actor.GlobalTransform * (actor.GetPoseJointPosition(hand) + actor.GetPoseJointGlobalRotation(hand) * tip);

    static (string Id, string Bone) HolderAt(ObjectData data, double time) => data.Attachments.Count > 0 ? (AttachmentAt(data, time)!.TargetId, AttachmentAt(data, time)!.BoneName) : (data.Parent?.TargetId ?? "", data.Parent?.BoneName ?? "");
    static bool HeldBy(Entry item, string person, string hand, double time) { var holder = HolderAt(item.Data, time); return holder.Id == person && holder.Bone == hand; }
    /// <summary>The chain of what carries an object at a time ends with this person.</summary>
    bool DependsOn(Entry item, Entry person, double time)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var at = item; at != null && seen.Add(at.Data.Id); at = _entries.FirstOrDefault(e => e.Data.Id == HolderAt(at.Data, time).Id)) if (at == person) return true;
        return false;
    }
    bool DependsOnHand(Entry item, Entry person, string hand, string bone, double time)
    {
        string side = hand[..^4]; var arm = new[] { side + "UpperArm", side + "LowerArm", hand }; if (item == person) return arm.Contains(bone);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var at = item; at != null && seen.Add(at.Data.Id);) { var holder = HolderAt(at.Data, time); if (holder.Id == person.Data.Id) return arm.Contains(holder.Bone); at = _entries.FirstOrDefault(e => e.Data.Id == holder.Id); }
        return false;
    }
    void CheckGrip(Entry target, string bone, string part)
    {
        var bones = target.Node is RiggedActor human ? human.PoseBoneNames : target.NativeTrack?.PoseBoneNames;
        if (bone != "" && bones?.Contains(bone) != true) throw new ArgumentException($"{target.Data.Name} has no bone {bone}." + (bones?.Count > 0 ? " Its bones: " + string.Join(", ", bones) : " It has no skeleton; use part or no bone."));
        if (part != "" && target.Node.GetNodeOrNull<Node3D>(part) == null) throw new ArgumentException($"{target.Data.Name} has no part {part}. Use a path returned by inspect_object.");
    }

    // ---- Where the hand goes ----
    /// <summary>The place in the world, read again at every time, because the target can move.</summary>
    static bool ToMouth(Entry? target, ReachRequest ask) => ask.Place == null && ask.Bone == "Head" && target?.Node is RiggedActor;
    Func<Vector3> ReachPlace(Entry? target, ReachRequest ask, Vector3 shoulder, float? held, out bool grasps)
    {
        grasps = false;
        if (target == null) { var world = ask.Place!.Value; return () => world; }
        var grip = new AttachmentKeyData { TargetId = ask.TargetId, BoneName = ask.Bone, PartPath = ask.Part };
        float height = shoulder.Y - .3f; bool click = ask.OnSurface && ask.Place != null && held == null && ask.Bone == "" && ask.Part == "" && Graspable(ReachFaces(target, null));
        if (click) height = (AttachmentAnchor(target, grip) * (ask.Place!.Value * AttachmentScale(target, grip))).Y;
        if (ask.Place is { } offset && !click) return () => AttachmentAnchor(target, grip) * (offset * AttachmentScale(target, grip));
        if (ask.Bone != "")
        {
            // The joint of a head is inside the neck; a hand goes to the mouth, and what it holds stands in front of it.
            if (ToMouth(target, ask))
            {
                var person = (RiggedActor)target.Node; float scale = person.GlobalBasis.Y.Length(), before = (held ?? 0) * scale;
                return () => { var up = (person.GlobalBasis * (person.GetPoseJointGlobalRotation("Head") * Vector3.Up)).Normalized(); var face = person.VisibleFaceDirectionWorld(); face = (face - up * face.Dot(up)).Normalized(); return person.GlobalTransform * person.GetPoseJointPosition("Head") + up * .045f * scale + face * (.105f * scale + before); };
            }
            return () => AttachmentAnchor(target, grip).Origin;
        }
        var node = ask.Part != "" ? PartNode(target, ask.Part) ?? target.Node : target.Node;
        var local = node.GlobalTransform.AffineInverse() * SurfaceToReach(target, ask.Part == "" ? null : node, shoulder, height, held != null, out grasps); return () => node.GlobalTransform * local;
    }

    List<(Transform3D World, Vector3[] Faces)> ReachFaces(Entry target, Node3D? part)
    {
        var found = new List<(Transform3D, Vector3[])>(); var seen = new HashSet<string>(StringComparer.Ordinal);
        void Add(Node node) { foreach (var mesh in Descendants(node).OfType<MeshInstance3D>()) if (mesh.Mesh != null && mesh.IsVisibleInTree() && mesh.Mesh.GetFaces() is { Length: > 2 } faces) found.Add((mesh.GlobalTransform, faces)); }
        // A group has no surface of its own, its members have.
        void Whole(Entry item) { if (!seen.Add(item.Data.Id)) return; if (IsNullHelperKind(item.Data.Kind)) foreach (var member in _entries.Where(e => ParentIdAt(e.Data, _time) == item.Data.Id).ToList()) Whole(member); else Add(item.Node); }
        if (part != null) Add(part); else Whole(target); return found;
    }

    /// <summary>
    /// The place on an object where a hand goes on its own: the side of what can be grasped, otherwise the surface in front of
    /// the shoulder. What the hand puts down goes on top.
    /// </summary>
    Vector3 SurfaceToReach(Entry target, Node3D? part, Vector3 shoulder, float height, bool puts, out bool grasps)
    {
        var faces = ReachFaces(target, part); grasps = false; if (faces.Count == 0) return part?.GlobalPosition ?? target.Node.GlobalPosition;
        var (min, max) = Around(faces);
        Vector3 size = max - min, centre = (min + max) / 2, flat = centre - shoulder; flat.Y = 0; flat = flat.LengthSquared() > 1e-8f ? flat.Normalized() : Vector3.Forward; float around = size.Length() + .1f;
        Vector3? Down(Vector3 at) => FirstHit(faces, new Vector3(at.X, max.Y + .1f, at.Z), Vector3.Down);
        if (!puts && Graspable(faces))
        {
            if (size.Y < .04f) return Down(centre) ?? centre; grasps = true;
            float half = Math.Min(size.Y, .1f) / 2; var at = new Vector3(centre.X, Math.Clamp(height, min.Y + half, max.Y - half), centre.Z);
            return FirstHit(faces, at - flat * around, flat) ?? NearestPoint(faces, at);
        }
        // A hand rests lower than the shoulder and a little in front of it.
        Vector3 rest = shoulder + flat * .25f + Vector3.Down * .25f; var way = rest - shoulder;
        if (!puts && FirstHit(faces, shoulder, way.Normalized()) is { } front && front.DistanceTo(shoulder) <= way.Length()) return front;
        var near = NearestPoint(faces, rest); if (!puts) return near;
        var inward = new Vector3(centre.X - near.X, 0, centre.Z - near.Z); float inside = Math.Min(.1f, inward.Length()); return Down(near + (inside > 1e-4f ? inward.Normalized() * inside : Vector3.Zero)) ?? near;
    }
    static (Vector3 Min, Vector3 Max) Around(List<(Transform3D World, Vector3[] Faces)> faces)
    { Vector3 min = Vector3.One * float.MaxValue, max = -min; foreach (var (world, points) in faces) foreach (var point in points) { var p = world * point; min = min.Min(p); max = max.Max(p); } return (min, max); }
    static bool Graspable(List<(Transform3D World, Vector3[] Faces)> faces) { if (faces.Count == 0) return false; var (min, max) = Around(faces); return max.X - min.X <= .25f && max.Z - min.Z <= .25f; }
    static Vector3? FirstHit(List<(Transform3D World, Vector3[] Faces)> faces, Vector3 from, Vector3 direction)
    {
        float first = float.MaxValue;
        foreach (var (world, points) in faces)
        {
            if (Math.Abs(world.Basis.Determinant()) < 1e-12f) continue; var inverse = world.AffineInverse(); Vector3 o = inverse * from, d = inverse.Basis * direction;
            for (int i = 0; i + 2 < points.Length; i += 3)
            {
                Vector3 a = points[i], ab = points[i + 1] - a, ac = points[i + 2] - a, h = d.Cross(ac); float det = ab.Dot(h); if (det == 0) continue;
                var s = o - a; float u = s.Dot(h) / det; if (!(u >= -1e-5f && u <= 1.00001f)) continue; var q = s.Cross(ab); float v = d.Dot(q) / det; if (!(v >= -1e-5f && u + v <= 1.00001f)) continue;
                float t = ac.Dot(q) / det; if (t >= 0 && t < first) first = t;
            }
        }
        return first == float.MaxValue ? null : from + direction * first;
    }
    static Vector3 NearestPoint(List<(Transform3D World, Vector3[] Faces)> faces, Vector3 to)
    {
        Vector3 best = to; float least = float.MaxValue;
        foreach (var (world, points) in faces)
            for (int i = 0; i + 2 < points.Length; i += 3)
            { var near = NearestOnTriangle(to, world * points[i], world * points[i + 1], world * points[i + 2]); float far = near.DistanceSquaredTo(to); if (far < least) { least = far; best = near; } }
        return best;
    }
    static Vector3 NearestOnTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        Vector3 ab = b - a, ac = c - a, ap = p - a; float d1 = ab.Dot(ap), d2 = ac.Dot(ap); if (d1 <= 0 && d2 <= 0) return a;
        var bp = p - b; float d3 = ab.Dot(bp), d4 = ac.Dot(bp); if (d3 >= 0 && d4 <= d3) return b;
        float vc = d1 * d4 - d3 * d2; if (vc <= 0 && d1 >= 0 && d3 <= 0) return a + ab * (d1 - d3 > 0 ? d1 / (d1 - d3) : 0);
        var cp = p - c; float d5 = ab.Dot(cp), d6 = ac.Dot(cp); if (d6 >= 0 && d5 <= d6) return c;
        float vb = d5 * d2 - d1 * d6; if (vb <= 0 && d2 >= 0 && d6 <= 0) return a + ac * (d2 - d6 > 0 ? d2 / (d2 - d6) : 0);
        float va = d3 * d6 - d5 * d4; if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0) { float w = d4 - d3 + (d5 - d6); return b + (c - b) * (w > 0 ? (d4 - d3) / w : 0); }
        float sum = va + vb + vc; return sum == 0 ? a : a + ab * (vb / sum) + ac * (vc / sum);
    }

    // ---- Keys ----
    /// <summary>
    /// Keys of a reach are told apart from the own motion of the figure by their ID, so that after several reaches in a row
    /// the arm goes back to what the figure does, and not to the reach before.
    /// </summary>
    const string ReachKeyId = "reach:";
    static readonly string[] Torso = { "Spine", "Chest" };
    static bool OfReach(string? id) => id?.StartsWith(ReachKeyId, StringComparison.Ordinal) == true;
    void WithOwnMotion(Entry entry, IEnumerable<string> bones, Action work)
    {
        var back = new List<Action>();
        foreach (string bone in bones)
        {
            if (entry.Data.PoseCorrections.Bones.TryGetValue(bone, out var stored) && stored.Any(k => OfReach(k.Id))) { var all = stored.ToList(); stored.RemoveAll(k => OfReach(k.Id)); back.Add(() => { stored.Clear(); stored.AddRange(all); }); }
            for (int axis = 0; axis < 3; axis++)
                if (entry.Data.PropertyAnimation.Channels.TryGetValue(PoseBonePropertyPath(bone, axis), out var curve) && curve.Keys.Any(k => OfReach(k.Id))) { var all = curve.Keys.ToList(); curve.Keys.RemoveAll(k => OfReach(k.Id)); back.Add(() => { curve.Keys.Clear(); curve.Keys.AddRange(all); }); }
        }
        try { work(); } finally { foreach (var restore in back) restore(); }
    }
    Quaternion PoseTurn(Entry entry, string bone, double time) => EvaluatedPropertyPose(entry, time).Bones.TryGetValue(bone, out var keys) ? PoseCorrectionRuntime.EvaluateRotation(keys, time) : Quaternion.Identity;
    Quaternion OwnTurn(Entry entry, string bone, double time) { var turn = Quaternion.Identity; WithOwnMotion(entry, new[] { bone }, () => turn = PoseTurn(entry, bone, time)); return turn; }
    bool ReachedAlready(Entry entry, string bone, double time) => PoseCorrectionRuntime.RotationDifferenceSquared(PoseTurn(entry, bone, time), OwnTurn(entry, bone, time)) > 1e-9f;

    static bool CurvedBone(Entry entry, string bone) => Enumerable.Range(0, 3).Any(axis => entry.Data.PropertyAnimation.Channels.ContainsKey(PoseBonePropertyPath(bone, axis)));
    static IEnumerable<double> PoseKeyTimes(Entry entry, string bone)
    {
        if (CurvedBone(entry, bone)) return Enumerable.Range(0, 3).SelectMany(axis => entry.Data.PropertyAnimation.Channels.TryGetValue(PoseBonePropertyPath(bone, axis), out var curve) ? curve.Keys.Select(k => k.Time) : Enumerable.Empty<double>());
        return PoseCorrectionRuntime.KeyTimes(entry.Data.PoseCorrections, bone);
    }
    static Quaternion ReachDelta(ReachSample sample, string bone) => (PoseCorrectionRuntime.ReadBone(sample.Source, bone).Inverse() * PoseCorrectionRuntime.ReadBone(sample.Arm.Pose, bone)).Normalized();
    static Vector3 Degrees(Quaternion turn) => turn.GetEuler() * (180f / Mathf.Pi);
    static Vector3 NearDegrees(Vector3 value, Vector3 reference) { for (int i = 0; i < 3; i++) value[i] = reference[i] + (float)WrapPoseDegrees(value[i] - reference[i]); return value; }

    /// <summary>The frames that need a key so that the hand stays in place between them, also when the body moves.</summary>
    static List<int> NeededReachKeys(RiggedActor actor, List<ReachSample> samples, List<string> bones, string hand, Vector3 tip, float degrees, Func<string, bool> curved)
    {
        var needed = new SortedSet<int> { 0, samples.Count - 1 }; var ranges = new Stack<(int, int)>(); ranges.Push((0, samples.Count - 1)); var curves = bones.ToDictionary(bone => bone, curved);
        while (ranges.Count > 0)
        {
            var (from, to) = ranges.Pop(); int worst = -1; float most = 1;
            for (int i = from + 1; i < to; i++)
            {
                float weight = (float)((samples[i].Time - samples[from].Time) / (samples[to].Time - samples[from].Time));
                var pose = new StaticPoseData { RootPosition = samples[i].Displayed.RootPosition, Forward = samples[i].Displayed.Forward, BoneRotations = new(samples[i].Displayed.BoneRotations) };
                foreach (string bone in bones)
                {
                    Quaternion a = ReachDelta(samples[from], bone), b = ReachDelta(samples[to], bone), between;
                    if (curves[bone]) { var first = Degrees(a); between = Quaternion.FromEuler(first.Lerp(NearDegrees(Degrees(b), first), weight) * (Mathf.Pi / 180f)); } else between = a.Slerp(a.Dot(b) < 0 ? -b : b, weight);
                    pose.BoneRotations[bone] = PoseCorrectionRuntime.Values((PoseCorrectionRuntime.ReadBone(samples[i].Source, bone) * between).Normalized());
                }
                var (at, turn) = actor.ReachTip(pose, hand, tip); float off = Math.Max(at.DistanceTo(samples[i].Arm.Tip) / .005f, Mathf.RadToDeg(turn.AngleTo(samples[i].Arm.Hand)) / degrees);
                if (off > most) { most = off; worst = i; }
            }
            if (worst > 0) { needed.Add(worst); ranges.Push((from, worst)); ranges.Push((worst, to)); }
        }
        return needed.ToList();
    }

    void WriteReach(Entry entry, List<ReachSample> samples, List<int> kept, List<string> bones, double from, double? back, string easing)
    {
        double time = samples[0].Time, until = samples[^1].Time, end = back ?? until; bool moves = time > from + 1e-6;
        foreach (string bone in bones)
        {
            var keys = new List<(double Time, Quaternion Turn, string Easing, bool Reach)>(); if (moves) keys.Add((from, PoseTurn(entry, bone, from), easing, ReachedAlready(entry, bone, from)));
            foreach (int i in kept) keys.Add((samples[i].Time, ReachDelta(samples[i], bone), i == samples.Count - 1 ? easing : "Linear", true));
            if (!entry.Data.PoseCorrections.Bones.TryGetValue(bone, out var stored)) entry.Data.PoseCorrections.Bones[bone] = stored = new();
            var after = stored.Where(PoseCorrectionRuntime.ValidRotation).Where(k => k.Time <= end + 1e-6).MaxBy(k => k.Time)?.Interpolation.Copy();
            if (back is { } leaves) keys.Add((leaves, OwnTurn(entry, bone, leaves), "Linear", false));
            if (CurvedBone(entry, bone))
            {
                // Curves of the graph editor count before pose keys, so the arm has to be in them.
                var curves = AnimationBindings(entry.Data.Id).Where(p => p.Path.StartsWith(PropertyPoseBonePrefix + bone + ".Rotation.", StringComparison.Ordinal)).Select(p => p.EnsureCurve()).ToArray();
                var near = CurveValue(curves, keys[0].Time, default); var turns = keys.Select(k => near = NearDegrees(Degrees(k.Turn), near)).ToList();
                for (int axis = 0; axis < 3; axis++)
                {
                    curves[axis].Keys.RemoveAll(k => k.Time > (moves ? from : time) - 1e-6 && k.Time < end + 1e-6); var made = keys.Select((k, i) => PropertyCurveRuntime.Upsert(curves[axis], k.Time, turns[i][axis])).ToList();
                    for (int i = 0; i < made.Count; i++)
                    {
                        made[i].Id = (keys[i].Reach ? ReachKeyId : "") + Guid.NewGuid().ToString("N");
                        PropertyCurveRuntime.ApplyPreset(curves[axis], made[i].Id, keys[i].Easing == "Curved" ? "Bezier" : keys[i].Easing);
                    }
                }
            }
            stored.RemoveAll(k => k.Time > (moves ? from : time) - 1e-6 && k.Time < end + 1e-6);
            foreach (var (at, turn, ease, reach) in keys) { var made = PoseCorrectionRuntime.UpsertRotation(stored, at, turn); made.Interpolation = new() { Mode = ease }; made.Id = (reach ? ReachKeyId : "") + Guid.NewGuid().ToString("N"); }
            if (back is { } returned && after != null) PoseCorrectionRuntime.UpsertRotation(stored, returned, keys[^1].Turn).Interpolation = after;
        }
    }

    // ---- For agents ----
    static string Metres(Vector3 value) => FormattableString.Invariant($"[{value.X:0.###}, {value.Y:0.###}, {value.Z:0.###}]");
    /// <summary>What a person has to know about a reach that did not come out as asked. Empty when it did.</summary>
    static string ReachNote(ReachResult r)
    {
        var notes = new List<string>();
        if (r.Missing > .01f) notes.Add(FormattableString.Invariant($"The place is {r.Missing:0.00} m too far for this arm") + (r.MoveBy is { } by ? ". Move the figure by " + Metres(by) + " and reach again." : r.Point.IsFinite() ? " in height. Change the height of the figure or of the place." : "."));
        if (r.Turn != 0) notes.Add(FormattableString.Invariant($"The place is behind the figure. Turn the figure by about {r.Turn:0} degrees around Y."));
        return string.Join(" ", notes);
    }
    ReachRequest ReachFrom(JsonObject op)
    {
        double? Optional(string key) => op.ContainsKey(key) ? McpNumber(op, key) : null;
        string Said(string key, string otherwise = "") => op[key]?.GetValue<string>() ?? otherwise;
        return new()
        {
            Hand = Said("hand"), Time = McpNumber(op, "time"), TargetId = Said("targetId"), Bone = Said("bone"), Part = Said("part"), Place = GivenVector(op, "position"),
            From = Optional("from"), Until = Optional("until"), Back = Optional("back"), Lean = op["lean"]?.GetValue<bool>() ?? true, Easing = Said("easing", "Ease in/out")
        };
    }
    static Vector3? GivenVector(JsonObject op, string key) => op[key] is JsonArray array ? array.Count == 3 ? new Vector3((float)array[0]!.GetValue<double>(), (float)array[1]!.GetValue<double>(), (float)array[2]!.GetValue<double>()) : throw new ArgumentException(key + " needs three numbers.") : null;
    JsonObject McpReach(string id, JsonObject op)
    {
        var entry = _entries.FirstOrDefault(e => e.Data.Id == id) ?? throw new ArgumentException("Unknown object for reach: " + id);
        var r = ReachWith(entry, ReachFrom(op)); static double Round(double value) => Math.Round(value, 4);
        var result = new JsonObject { ["op"] = "reach", ["id"] = id, ["hand"] = r.Hand, ["reached"] = r.Missing <= .01f, ["point"] = new JsonArray(Round(r.Point.X), Round(r.Point.Y), Round(r.Point.Z)), ["from"] = r.From, ["time"] = r.Time, ["until"] = r.Until };
        if (r.Back is { } back) result["back"] = back; if (r.Lean > 0) result["leanDegrees"] = Math.Round(r.Lean, 1); if (r.Carried != "") result["carries"] = r.Carried;
        if (r.MoveBy is { } by) result["moveBy"] = new JsonArray(Round(by.X), 0, Round(by.Z)); if (ReachNote(r) is { Length: > 0 } note) result["note"] = note;
        return result;
    }
}
