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
