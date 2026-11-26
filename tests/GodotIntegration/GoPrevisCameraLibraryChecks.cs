using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    public async Task<int> RunCameraMovementChecks()
    {
        int checks = 0; void Check(bool value, string label) { Require(value, "Camera movement: " + label); checks++; }
        var rig = new StudioCameraRig { Visible = false }; _world.AddChild(rig);
        try
        {
            Check(CameraMoveCatalog.All.Count == 24 && CameraMoveCatalog.All.Select(p => p.Id).Distinct().Count() == 24, "24 distinct illustrated movement presets are available");
            var target = new Vector3(12, 1, -4); rig.SetPose(new Vector3(14, 5, -9), target); rig.GlobalBasis *= new Basis(Vector3.Forward, .15f); var start = rig.GlobalTransform; const float lens = 48;
            foreach (var preset in CameraMoveCatalog.All)
            {
                rig.GlobalTransform = start; rig.FocalLengthMm = lens; CameraMoveCatalog.Apply(rig, preset.Id, 8, target);
                Check(rig.GlobalTransform.IsEqualApprox(start) && Math.Abs(rig.FocalLengthMm - lens) < .001f, preset.Name + " preserves the current position, angle, roll and lens at frame zero");
                Check(rig.Keys.Count >= 2 && Math.Abs(rig.Keys[0].TimeSeconds) < .000001 && Math.Abs(rig.Keys[^1].TimeSeconds - 8) < .000001, preset.Name + " fills the requested shot duration");
                Check(rig.Keys.All(k => k.Position.IsFinite() && float.IsFinite(k.Rotation.LengthSquared()) && Math.Abs(k.Rotation.LengthSquared() - 1) < .0001f && k.FocalLengthMm >= 8 && k.FocalLengthMm <= 300) && rig.Keys.Zip(rig.Keys.Skip(1)).All(p => p.First.TimeSeconds < p.Second.TimeSeconds), preset.Name + " keys are finite, normalized, ordered and within the lens range");
                rig.Evaluate(3.25); var middle = rig.GlobalTransform; float middleLens = rig.FocalLengthMm; rig.Evaluate(7); rig.Evaluate(.1); rig.Evaluate(3.25);
                Check(rig.GlobalTransform.IsEqualApprox(middle) && Math.Abs(rig.FocalLengthMm - middleLens) < .001f, preset.Name + " seeks deterministically in either direction");
                rig.Evaluate(8);
                if (preset.Id is "zoom-in" or "zoom-out" or "crash-zoom") Check(rig.GlobalTransform.IsEqualApprox(start) && Math.Abs(rig.FocalLengthMm - lens) > .5f, preset.Name + " changes focal length without translating or rotating the camera");
                else if (preset.Id is "tilt-up" or "tilt-down" or "pan-left" or "pan-right" or "whip-pan") Check(rig.GlobalPosition.IsEqualApprox(start.Origin) && Math.Abs(rig.GlobalBasis.GetRotationQuaternion().Dot(start.Basis.GetRotationQuaternion())) < .999f, preset.Name + " turns the camera without moving its origin");
                else if (preset.Id == "static") Check(rig.GlobalTransform.IsEqualApprox(start) && Math.Abs(rig.FocalLengthMm - lens) < .001f, "Static shot holds the original composition for the entire shot");
                else Check(rig.GlobalPosition.DistanceTo(start.Origin) > .005f, preset.Name + " contains an actual positional camera move");
            }
            rig.GlobalTransform = start; rig.FocalLengthMm = lens; CameraMoveCatalog.Apply(rig, "handheld", 8, target); var first = rig.Keys.Select(k => k.Position).ToArray(); rig.GlobalTransform = start; rig.FocalLengthMm = lens; CameraMoveCatalog.Apply(rig, "handheld", 8, target);
            Check(first.SequenceEqual(rig.Keys.Select(k => k.Position)), "Handheld recreates exactly the same motion for repeatable exports");
            int count = rig.Keys.Count; bool invalid = false; try { CameraMoveCatalog.Apply(rig, "missing-preset", 8, target); } catch (System.IO.InvalidDataException) { invalid = true; }
            Check(invalid && rig.Keys.Count == count, "an unknown preset fails without deleting the existing camera animation");
            CameraMoveCatalog.Apply(rig, "Orbit", 2, rig.GlobalPosition); Check(rig.Keys.All(k => k.Position.IsFinite()), "an orbit target coinciding with the camera gets a safe forward target");
            GD.Print("CAMERA_MOVEMENTS_OK presets=" + CameraMoveCatalog.All.Count + " checks=" + checks); return checks;
        }
        finally { _world.RemoveChild(rig); rig.QueueFree(); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    }

    public async Task<int> RunCameraFramingChecks()
    {
        int checks = 0; void Check(bool value, string text) { Require(value, "Camera framing: " + text); checks++; }
        var rig = new StudioCameraRig { Visible = false }; _world.AddChild(rig);
        var viewport = new SubViewport { Size = new Vector2I(960, 540), OwnWorld3D = true }; AddChild(viewport); var projection = new Camera3D { Current = true, KeepAspect = Camera3D.KeepAspectEnum.Width, Near = .01f, Far = 500 }; viewport.AddChild(projection);
        try
        {
            var forward = new Vector3(.6f, 0, -.8f); var right = Vector3.Up.Cross(forward); var center = new Vector3(8, .95f, -5); var subject = new FramingSubject(new Aabb(center - new Vector3(.4f, .95f, .25f), new Vector3(.8f, 1.9f, .5f)), forward, center + Vector3.Up * .78f, forward, center + Vector3.Up * .5f - right * .195f, center + Vector3.Up * .5f + right * .195f, true) { Pelvis = center - Vector3.Up * .01f };
            var view = new Transform3D(Basis.Identity, new Vector3(12, 3, -9)).LookingAt(center, Vector3.Up);
            Check(CameraFramingCatalog.All.Count == 15 && CameraFramingCatalog.All.Select(p => p.Id).Distinct().Count() == 15, "all fifteen reference framing types are available");
            foreach (var preset in CameraFramingCatalog.All)
            {
                rig.GlobalTransform = view; rig.FocalLengthMm = 35; rig.CaptureKey(0); rig.CaptureKey(8); CameraFramingCatalog.Apply(rig, preset.Id, subject, view, 62);
                Check(rig.GlobalPosition.IsFinite() && rig.GlobalBasis.IsFinite() && rig.FocalLengthMm >= 8 && rig.FocalLengthMm <= 300, preset.Name + " has a finite camera pose and practical lens");
                Check(rig.Keys.Count == 0, preset.Name + " replaces movement with a static composition");
                if (preset.Id == "current-view")
                {
                    Check(rig.GlobalTransform.IsEqualApprox(view) && Math.Abs(rig.ShotCamera.Fov - 62) < .001f, "Current view retains the working pose and horizontal field of view"); continue;
                }
                if (preset.Id.StartsWith("over-shoulder", StringComparison.Ordinal))
                {
                    var shoulder = preset.Id.EndsWith("left", StringComparison.Ordinal) ? subject.LeftShoulder : subject.RightShoulder;
                    Check((rig.GlobalPosition - shoulder).Dot(forward) < -.2f && (-rig.GlobalBasis.Z).Dot(forward) > .95f, preset.Name + " looks forward from behind the matching shoulder"); continue;
                }
                projection.GlobalTransform = rig.GlobalTransform; projection.Fov = rig.ShotCamera.Fov; var region = CameraFramingCatalog.FramingRegion(subject, preset.Id);
                bool fits = true; for (int i = 0; i < 8; i++) { var point = region.GetEndpoint(i); var pixel = projection.UnprojectPosition(point); fits &= !projection.IsPositionBehind(point) && pixel.X >= -1 && pixel.X <= 961 && pixel.Y >= -1 && pixel.Y <= 541; }
                Check(fits, preset.Name + " fits its intended subject region in the 16:9 camera");
                var aim = (region.GetCenter() - rig.GlobalPosition).Normalized(); Check((-rig.GlobalBasis.Z).Dot(aim) > .98f, preset.Name + " points at its chosen subject instead of the world origin");
            }
            CameraFramingCatalog.Apply(rig, "front-wide", subject, view); var front = rig.GlobalTransform; float distance = rig.GlobalPosition.DistanceTo(center);
            Check((rig.GlobalPosition - center).Normalized().Dot(forward) > .99f, "Front wide is in front of the rotated subject");
            CameraFramingCatalog.Apply(rig, "back-medium", subject, view); Check((rig.GlobalPosition - center).Dot(forward) < 0, "Back medium is behind the same subject");
            CameraFramingCatalog.Apply(rig, "side-follow", subject, view); Check(Math.Abs((rig.GlobalPosition - center).Normalized().Dot(forward)) < .01f, "Side follow uses the subject's side rather than a global axis");
            CameraFramingCatalog.Apply(rig, "front-close-up", subject, view); float close = rig.GlobalPosition.DistanceTo(subject.Head); Check(close < distance && rig.FocalLengthMm > 35, "Close-up uses a tighter portrait composition than Front wide");
            CameraFramingCatalog.Apply(rig, "dutch-angle", subject, view); Check(Math.Abs(rig.GlobalBasis.X.Y) > .15f, "Dutch angle adds a visible camera roll");
            CameraFramingCatalog.Apply(rig, "low-wide", subject, view); Check(rig.GlobalPosition.Y >= subject.WorldBounds.Position.Y + .03f && rig.GlobalPosition.Y < center.Y, "Low wide remains above the support surface and below the subject's center");
            CameraFramingCatalog.Apply(rig, "top-wide", subject, view); Check((-rig.GlobalBasis.Z).Dot(Vector3.Down) > .999f, "Top wide looks vertically downward");
            var childCenter = new Vector3(-8, .95f * .65f, 11); const float childScale = .65f;
            Vector3 Child(Vector3 value) => childCenter + (value - center) * childScale;
            var child = subject with { WorldBounds = new Aabb(Child(subject.WorldBounds.Position), subject.WorldBounds.Size * childScale), Head = Child(subject.Head), LeftShoulder = Child(subject.LeftShoulder), RightShoulder = Child(subject.RightShoulder), Pelvis = Child(subject.Pelvis) };
            CameraFramingCatalog.Apply(rig, "front-wide", child, view); Check(Math.Abs(rig.GlobalPosition.DistanceTo(childCenter) / distance - childScale) < .005f, "small figures get proportionally fitted camera distance");
            var yaw = new Basis(Vector3.Up, Mathf.Pi * .5f); Vector3 Turn(Vector3 value) => center + yaw * (value - center); var rotated = subject with { WorldBounds = new Aabb(new Vector3(center.X - .25f, 0, center.Z - .4f), new Vector3(.5f, 1.9f, .8f)), Forward = yaw * subject.Forward, Head = Turn(subject.Head), HeadForward = yaw * subject.HeadForward, LeftShoulder = Turn(subject.LeftShoulder), RightShoulder = Turn(subject.RightShoulder), Pelvis = Turn(subject.Pelvis) };
            CameraFramingCatalog.Apply(rig, "front-wide", rotated, view); Check(rig.GlobalPosition.DistanceTo(Turn(front.Origin)) < .005f, "rotating a subject rotates the front composition around it");
            var animal = new FramingSubject(new Aabb(new Vector3(18, 0, 9), new Vector3(1, 1, 1.8f)), Vector3.Back, new Vector3(18.5f, .8f, 10.5f), Vector3.Back, new Vector3(18.7f, .6f, 9.8f), new Vector3(18.3f, .6f, 9.8f));
            CameraFramingCatalog.Apply(rig, "front-wide", animal, view); projection.GlobalTransform = rig.GlobalTransform; projection.Fov = rig.ShotCamera.Fov; Check(Enumerable.Range(0, 8).All(i => { var pixel = projection.UnprojectPosition(animal.WorldBounds.GetEndpoint(i)); return pixel.X >= 0 && pixel.X <= 960 && pixel.Y >= 0 && pixel.Y <= 540; }), "wide framing also fits a quadruped-sized subject");
            var before = rig.GlobalTransform; rig.CaptureKey(0); int count = rig.Keys.Count; bool rejected = false; try { CameraFramingCatalog.Apply(rig, "unknown-framing", subject, view); } catch (System.IO.InvalidDataException) { rejected = true; }
            Check(rejected && rig.GlobalTransform.IsEqualApprox(before) && rig.Keys.Count == count, "an invalid preset leaves camera pose and animation intact");
            var original = Snapshot(); string selectedId = _selected?.Data.Id ?? "", active = ActiveCameraId;
            try
            {
                var figure = _entries.First(e => e.Node is RiggedActor); Select(figure); string clips = System.Text.Json.JsonSerializer.Serialize(figure.Data.MotionClips); ApplyCameraFraming("front-wide");
                Check(_selectedCamera != null && _selectedCamera.Rig == _shot && _selectedCamera.Animation.Position.Count == 0 && _selectedCamera.Rig.Keys.Count == 0, "the framing card opens its camera with a static editable base pose");
                Check(clips == System.Text.Json.JsonSerializer.Serialize(figure.Data.MotionClips), "camera framing preserves the subject's mocap and timing");
                var framedSubject = CameraFramingSubject(); Check(framedSubject.WorldBounds.GetCenter().DistanceTo((figure.Node.GlobalTransform * ((RiggedActor)figure.Node).GetPreparedPoseBounds().GetCenter())) < .001f, "switching camera cards retains the chosen subject");
            }
            finally { Restore(original, ""); SetActiveCamera(active); if (selectedId != "") Select(_entries.FirstOrDefault(e => e.Data.Id == selectedId)); }
            GD.Print("CAMERA_FRAMING_OK presets=15 checks=" + checks); return checks;
        }
        finally { viewport.QueueFree(); _world.RemoveChild(rig); rig.QueueFree(); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    }
}
