using System;
using System.Linq;
using System.Text;
using Godot;
using GoPrevis;

namespace GoPrevis.Tests;

/// <summary>Motion files, the keys made from them, and who holds an object at which time.</summary>
internal static class MotionFileChecks
{
    static MotionFile Read(string json, double fps = 24) => MotionFile.Parse(Encoding.UTF8.GetBytes(json), fps);
    static string Refused(string json) { try { Read(json); return ""; } catch (FormatException error) { return error.Message; } }

    public static void Run(Action<string, Action> run, Action<bool, string> check)
    {
        run("MotionFile", () =>
        {
            var plain = Read("""{"tracks":[{"id":"a","samples":[{"frame":24,"position":[1,2,3]},{"frame":0,"position":[0,0,0]}]}]}""").Tracks[0];
            check(plain.World && plain.Interpolation == "Linear" && plain.Times.SequenceEqual(new[] { 0.0, 1 }) && plain.Positions![1] == new Vector3(1, 2, 3) && plain.Rotations == null, "defaults are metres, Y up, the project's rate and world space, in any order");
            var blender = Read("""{"units":"cm","axes":"z-up","quaternionOrder":"wxyz","fps":12,"firstFrame":1,"startTime":0.5,"space":"local","interpolation":"step","tracks":[{"id":"b","frames":[1,13],"positions":[[100,200,300],[0,0,0]],"rotations":[[0.70710678,0,0,0.70710678],[1,0,0,0]],"scales":[[1,2,3],[1,1,1]]}]}""").Tracks[0];
            check(!blender.World && blender.Interpolation == "Hold" && blender.Times.SequenceEqual(new[] { .5, 1.5 }), "frame 1 is the start and step keys hold");
            check(blender.Positions![0].IsEqualApprox(new Vector3(1, 3, -2)) && blender.Scales![0] == new Vector3(1, 3, 2), "Blender's Z is up here");
            check((blender.Rotations![0] * Vector3.Right).IsEqualApprox(Vector3.Forward), "a quarter turn around Z turns around Y");
            check((blender.LookRotations![1] * Vector3.Forward).IsEqualApprox(Vector3.Down), "a Blender camera without rotation looks down");
            check(Read("""{"units":0.5,"fps":23.976,"tracks":[{"id":"a","samples":[{"frame":24,"position":[2,0,0]}]}]}""") is { MetresPerUnit: .5 } film && Math.Abs(film.Tracks[0].Times[0] - 1.001) < 1e-9, "any unit in metres and exact film rates");
            check(Refused("""{"axes":"x-up","tracks":[]}""").Contains("axes must be") && Refused("""{"tracks":[{"id":"a","samples":[{"frame":0,"position":[1,2]}]}]}""").Contains("Track a, sample 0"), "an error names the place");
            check(Refused("""{"tracks":[{"id":"a","times":[0,1],"positions":[[0,0,0]]}]}""").Contains("1 positions for 2 times") && Refused("""{"tracks":[{"id":"a","samples":[{"time":0,"position":[0,0,0]},{"time":1}]}]}""").Contains("missing in 1 of 2"), "and what is missing");
        });
        run("MotionKeys", () =>
        {
            var euler = Vector3.Zero; for (int i = 1; i <= 40; i++) euler = MotionKeys.EulerNear(new Basis(Vector3.Up, i * .5f), euler);
            check(Math.Abs(euler.Y - Mathf.RadToDeg(20)) < .01 && Math.Abs(euler.X) < .01, "several turns count on without a jump");
            var times = Enumerable.Range(0, 101).Select(i => i / 24.0).ToArray(); var values = times.Select((_, i) => i < 50 ? new Vector3(i, 0, 0) : new Vector3(50, i - 50, 0)).ToArray();
            check(MotionKeys.Needed(times, values, 1e-4).SequenceEqual(new[] { 0, 50, 100 }) && MotionKeys.Needed(times, values, 0).Count == 101, "keys on a straight line are left out, zero keeps all");
            foreach (string mode in new[] { "Linear", "Ease in/out", "Auto", "Hold" })
            {
                var curve = new ScalarAnimationCurve(); foreach (var (t, v) in new[] { (0.0, 1.0), (2, 5), (4, -3), (6, 2) }) PropertyCurveRuntime.Upsert(curve, t, v).Interpolation = mode;
                double[] old = Enumerable.Range(0, 145).Select(i => PropertyCurveRuntime.Evaluate(curve, i / 24.0, 0)).ToArray();
                MotionKeys.Isolate(curve, 2.5, 4.5, 24, 0); curve.Keys.RemoveAll(k => k.Time is >= 2.5 - 1e-6 and <= 4.5 + 1e-6); PropertyCurveRuntime.Upsert(curve, 2.5, 100); PropertyCurveRuntime.Upsert(curve, 4.5, 200);
                check(Enumerable.Range(0, 145).All(i => i is >= 60 and <= 108 || Math.Abs(PropertyCurveRuntime.Evaluate(curve, i / 24.0, 0) - old[i]) < 1e-4), "outside a replaced section every frame stays: " + mode);
            }
        });
        run("Attachments", () =>
        {
            var keys = new[] { new AttachmentKeyData { Time = 1, TargetId = "hand" }, new AttachmentKeyData { Time = 2 } }.ToList();
            check(AttachmentKeyData.At(keys, 0)!.TargetId == "hand" && AttachmentKeyData.At(keys, 1.5)!.TargetId == "hand" && AttachmentKeyData.At(keys, 2)!.TargetId == "" && AttachmentKeyData.At(new(), 0) == null, "a holder counts from its time on, the first also before");
            check(AttachmentKeyData.NextTime(keys, 1) == 2 && double.IsPositiveInfinity(AttachmentKeyData.NextTime(keys, 2)), "until the next one");
        });
    }
}
