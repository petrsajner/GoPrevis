using System;
using System.Collections.Generic;
using System.Linq;
using GoPrevis;

namespace GoPrevis.Tests;

/// <summary>Recognising model parts in a newer file, and which state decides a value.</summary>
internal static class ContinuityDataChecks
{
    public static void Run(Action<string, Action> run, Action<bool, string> check)
    {
        run("HeldFrames", () =>
        {
            foreach (double fps in new[] { 12, 24, 24000 / 1001.0 })
            {
                var curve = new ScalarAnimationCurve(); var place = new List<TransformKeyData>(); var holders = new List<AttachmentKeyData>();
                for (int i = 0; i < 400; i++)
                {
                    double time = i / fps; PropertyCurveRuntime.Upsert(curve, time, i).Interpolation = "Hold"; TransformLayerRuntime.Upsert(place, time, new Godot.Vector3(i, 0, 0)).Interpolation = new() { Mode = "Hold" };
                    holders.Add(new() { Time = time, TargetId = i.ToString() });
                }
                bool Is(double time, int frame) => PropertyCurveRuntime.Evaluate(curve, time, 0) == frame && TransformLayerRuntime.EvaluateVector(place, time, default).X == frame && AttachmentKeyData.At(holders, time)!.TargetId == frame.ToString();
                check(Enumerable.Range(1, 398).All(i => Is(i / fps, i) && Is(Math.Round(i / fps, 9), i) && Is(Math.Round(i / fps, 6), i) && Is(4 / fps + (i - 4) / fps, i)), $"{fps:0.###} fps: one frame is one key however its time is written");
                check(Enumerable.Range(1, 398).All(i => Is((i - .01) / fps, i - 1)), $"{fps:0.###} fps: a key does not count before its frame");
            }
        });
        run("ModelPartMatcher", () =>
        {
            static ModelPart Part(string path, ulong shape, double x = 0) => new(path, shape, 1, new[] { x, 0, 0 });
            string To(List<PartMatch> found, string path) { var match = found.Single(m => m.From.Path == path); return match.How + ":" + match.To?.Path; }
            var swapped = ModelPartMatcher.Match(new[] { Part("Curtain", 1, 1), Part("Pole", 2, 2) }, new[] { Part("Pole", 1, 1), Part("Curtain", 2, 2) });
            check(To(swapped, "Curtain") == "moved:Pole" && To(swapped, "Pole") == "moved:Curtain", "geometry decides before a swapped name");
            var edited = ModelPartMatcher.Match(new[] { Part("A/Gate", 1), Part("Wall", 2) }, new[] { Part("B/Gate", 9), Part("Wall", 8, 3) });
            check(To(edited, "A/Gate") == "changed:B/Gate" && To(edited, "Wall") == "changed:Wall", "new geometry keeps its name, also in another group");
            var twins = ModelPartMatcher.Match(new[] { Part("L", 5, -1), Part("R", 5, 1) }, new[] { Part("X", 5, 1), Part("Y", 5, -1) });
            check(To(twins, "L") == "moved:Y" && To(twins, "R") == "moved:X", "equal parts are told apart by their place");
            var unsure = ModelPartMatcher.Match(new[] { Part("A", 5, 1) }, new[] { Part("X", 5, 2), Part("Y", 5, 3) });
            check(To(unsure, "A") == "missing:", "two possible counterparts are no counterpart");
        });
        run("SceneStates", () =>
        {
            StateChangeData Change(string state, string camera, double visible, bool enabled = true) => new() { StateId = state, CameraId = camera, TargetId = "gate", Enabled = enabled, Values = { ["Visible"] = visible } };
            var both = Change("s", "c", 1); var changes = new List<StateChangeData> { both, Change("", "c", 0), Change("s", "", 1), Change("", "", 0) };
            double Last(string state, string camera) => SceneStates.InForce(changes, state, camera)["gate"].Last().Values["Visible"];
            check(Last("", "") == 0 && Last("s", "") == 1 && Last("s", "x") == 1 && Last("", "c") == 0 && Last("s", "c") == 1, "camera wins over state and both together over either");
            both.Enabled = false; check(Last("s", "c") == 0, "a change switched off does not count");
            var differences = SceneStates.Compare(changes, ("", ""), ("s", "")); check(differences.Single() is { TargetId: "gate", Property: "Visible", First: "hidden", Second: "shown" }, "a comparison names what differs");
            var copy = both.Copy(); copy.Values["Visible"] = .2; check(both.Values["Visible"] == 1, "a copy stands on its own");
        });
    }
}
