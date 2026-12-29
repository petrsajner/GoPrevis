using System;
using System.Collections.Generic;
using System.Linq;

namespace GoPrevis;

/// <summary>One mesh of a model file. Path leaves out the model's root node, whose name follows the file.</summary>
/// <param name="Shape">Hash of the geometry, independent of the order of vertices.</param>
/// <param name="Center">Middle of the mesh in model space, in metres.</param>
public sealed record ModelPart(string Path, ulong Shape, int Surfaces, double[] Center)
{
    public string Leaf => Path[(Path.LastIndexOf('/') + 1)..];
}

/// <param name="How">same, moved (the same geometry under another name or place), changed (new geometry under the same name) or missing.</param>
public sealed record PartMatch(ModelPart From, ModelPart? To, string How);

/// <summary>
/// Finds every part of a model in its newer version. Geometry decides before names, so a renamed or reordered node
/// keeps its settings and the node that took over its name does not get them.
/// </summary>
public static class ModelPartMatcher
{
    public static List<PartMatch> Match(IReadOnlyList<ModelPart> before, IReadOnlyList<ModelPart> after)
    {
        var left = before.ToList(); var right = after.ToList(); var found = new Dictionary<ModelPart, PartMatch>();
        // Pairs what is alike when it is the only candidate on both sides.
        void Pair<T>(Func<ModelPart, T> key, string? how) where T : notnull
        {
            var there = right.ToLookup(key); var here = left.ToLookup(key);
            foreach (var part in left.ToArray())
            {
                var value = key(part); if (there[value].Count() != 1 || here[value].Count() != 1) continue;
                var to = there[value].First();
                found[part] = new(part, to, how ?? (part.Path == to.Path ? "same" : "moved")); left.Remove(part); right.Remove(to);
            }
        }
        (long, long, long) Place(ModelPart p) => (Round(p, 0), Round(p, 1), Round(p, 2));
        static long Round(ModelPart p, int axis) => (long)Math.Round(p.Center[axis] * 1000);
        Pair(p => (p.Shape, p.Path, Place(p)), null);
        Pair(p => (p.Shape, Place(p)), null);
        Pair(p => (p.Shape, p.Path), null);
        Pair(p => (p.Shape, p.Leaf), null);
        Pair(p => p.Shape, null);
        Pair(p => p.Path, "changed");
        Pair(p => p.Leaf, "changed");
        return before.Select(p => found.GetValueOrDefault(p) ?? new(p, null, "missing")).ToList();
    }
}
