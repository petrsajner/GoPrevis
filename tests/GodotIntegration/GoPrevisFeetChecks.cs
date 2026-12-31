using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    /// <summary>A person stands on flat soles and looks ahead when the recorded person did.</summary>
    async Task RunFeetChecksAndQuit()
    {
        int checks = 0; void Check(bool value, string message) { Require(value, "Feet: " + message); checks++; GD.Print("PASS Feet: " + message); }
        string folder = Path.GetFullPath(ProjectSettings.GlobalizePath("res://output/feet-checks/run-" + Guid.NewGuid().ToString("N")[..10])); Directory.CreateDirectory(folder);
        static float Pitch(Quaternion rotation) => Mathf.RadToDeg(Mathf.Asin(Math.Clamp((rotation * Vector3.Forward).Y, -1, 1)));
        static float Median(IEnumerable<float> values) { var sorted = values.OrderBy(v => v).ToArray(); return sorted[sorted.Length / 2]; }
        try
        {
            NewSceneCore(); ClearObjects(); _durationField.Value = 8;
            var item = AddObject("actor", Vector3.Zero, "New"); var old = AddObject("actor", new Vector3(3, 0, 0), "Old", true, false);
            void Play(Entry entry, LibraryMotion motion)
            {
                entry.Data.MotionClips.Clear(); entry.Data.MotionClips.Add(new() { MotionPath = MotionCatalog.MaterializeSource(motion), Name = motion.Name, Duration = Math.Min(8, motion.Duration), SourceOffset = motion.SourceOffset, SourceScale = motion.SourceScale, Loop = motion.Loop, InPlace = true }); RebuildTrack(entry);
            }
            RiggedActor person = (RiggedActor)item.Node, older = (RiggedActor)old.Node;

            // The pitch of a sole is the pitch the recording has, whatever the slope of the foot bone is.
            var human = MotionCatalog.All.Where(m => m.ActorFamily == "human").ToArray(); float most = 0; string worst = ""; var soles = new List<float>(); int measured = 0;
            foreach (var motion in human.Where((m, i) => i % 7 == 0 || m.Id.Contains("ual1")))
            {
                Play(item, motion); Play(old, motion); var file = BvhMotion.FromFile(MotionCatalog.MaterializeSource(motion)); var source = new Quaternion[file.Joints.Count];
                float facing = file.Joints.First(j => j.Name.StartsWith("LeftToe")).Offset.Z < 0 ? -1 : 1; double length = Math.Min(8, motion.Duration); var low = new List<(float Height, float Pitch)>();
                for (int step = 0; step < 24; step++)
                {
                    double time = length * step / 24; SetTime(time); file.Sample(time + motion.SourceOffset, motion.Loop, source);
                    foreach (string foot in new[] { "LeftFoot", "RightFoot" })
                    {
                        int joint = file.Joints.ToList().FindIndex(j => j.Name == foot); var bone = file.Joints[file.Joints.ToList().FindIndex(j => j.Parent == joint)].Offset; bone.Y = 0;
                        float recorded = Mathf.RadToDeg(Mathf.Asin(Math.Clamp((source[joint] * bone.Normalized()).Y, -1, 1)));
                        float mine = Pitch(person.GetPoseJointGlobalRotation(foot)), before = Pitch(older.GetPoseJointGlobalRotation(foot));
                        float off = Math.Max(Math.Abs(mine - recorded), Math.Abs(before - recorded)); if (off > most) { most = off; worst = $"{motion.Name} {foot} {time:0.00} s: {mine:0.0}° / {before:0.0}° instead of {recorded:0.0}°"; }
                        low.Add((person.GetPoseJointPosition(foot).Y, mine));
                    }
                }
                measured++; if (motion.Name.Contains("Walk", StringComparison.OrdinalIgnoreCase) || motion.Name.Contains("Idle") && !motion.Name.Contains("Swim") && !motion.Name.Contains("Sitting")) soles.Add(Median(low.OrderBy(l => l.Height).Take(12).Select(l => l.Pitch)));
            }
            Check(most < .5f, $"{measured} motions keep the pitch their soles were recorded with, {most:0.00}° away at most ({worst})");
            Check(Math.Abs(Median(soles)) < 5, $"the lowest soles of {soles.Count} walking and standing motions lie flat, {Median(soles):0.0}° in the middle");

            Play(item, MotionCatalog.Find("human-ual1-idle-loop")!); SetTime(1);
            float left = Pitch(person.GetPoseJointGlobalRotation("LeftFoot")), right = Pitch(person.GetPoseJointGlobalRotation("RightFoot")), head = Pitch(person.GetPoseJointGlobalRotation("Head"));
            Check(Math.Abs(left) < 2 && Math.Abs(right) < 2 && head > -18, $"Idle stands on both soles ({left:0.0}°, {right:0.0}°) and looks ahead ({head:0.0}°)");
            // The single motion of old projects is read by its own path.
            person.LoadBvh(MotionCatalog.MaterializeSource(MotionCatalog.Find("human-ual1-idle-loop")!), 1); person.ApplyTime(1); left = Pitch(person.GetPoseJointGlobalRotation("LeftFoot"));
            Check(Math.Abs(left) < 2, $"a motion loaded on its own stands flat as well ({left:0.0}°)");

            // A look at the result from the side.
            _entries.Remove(old); _world.RemoveChild(old.Node); old.Node.QueueFree(); var pictures = new[] { ("human-ual1-idle-loop", 1.0), ("human-ual1-walk-loop", .3), ("cmu-07-04", 1.2), ("human-ual1-sitting-idle-loop", .8), ("cmu-02-01", .8), ("human-ual1-sword-idle", .6), ("human-ual1-crouch-idle-loop", 1.0), ("cmu-14-01", 2.0) };
            var view = new SubViewport { Size = new Vector2I(420, 420), World3D = _world.GetWorld3D(), RenderTargetUpdateMode = SubViewport.UpdateMode.Always }; AddChild(view); var camera = new Camera3D { Current = true, CullMask = 1, Fov = 30 }; view.AddChild(camera); camera.GlobalPosition = new Vector3(4, .9f, 0); camera.LookAt(new Vector3(0, .9f, 0));
            using var sheet = Image.CreateEmpty(1680, 840, false, Image.Format.Rgb8); int at = 0;
            foreach (var (id, time) in pictures)
            {
                Play(item, MotionCatalog.Find(id)!); SetTime(time); for (int i = 0; i < 3; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using var image = view.GetTexture().GetImage(); image.Convert(Image.Format.Rgb8); sheet.BlitRect(image, new Rect2I(0, 0, 420, 420), new Vector2I(at % 4 * 420, at / 4 * 420)); at++;
            }
            sheet.SavePng(Path.Combine(folder, "side.png"));
            GD.Print("FEET_OK checks=" + checks + " output=" + folder); GetTree().Quit(0);
        }
        catch (Exception error) { GD.PushError("FEET_FAILED " + error); GetTree().Quit(1); }
    }
}
