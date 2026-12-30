using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace GoPrevis;

/// <summary>A connected piece of surface in the world: its triangles, three corners each, counterclockwise from outside.</summary>
public sealed class Shell
{
    public required string ObjectId { get; init; }
    public required string ObjectName { get; init; }
    public required Vector3[] Corners { get; init; }
    /// <summary>A closed surface has an inside. A sheet of cloth has none.</summary>
    public required bool Closed { get; init; }
    public required Vector3 Min { get; init; }
    public required Vector3 Max { get; init; }
    TriangleTree? _tree;
    public TriangleTree Tree => _tree ??= new TriangleTree(Corners);
    public int Count => Corners.Length / 3;
    public bool Near(Shell other, float margin) => Near(other.Min, other.Max, margin);
    public bool Near(Vector3 min, Vector3 max, float margin) => Min.X <= max.X + margin && Max.X >= min.X - margin && Min.Y <= max.Y + margin && Max.Y >= min.Y - margin && Min.Z <= max.Z + margin && Max.Z >= min.Z - margin;

    /// <summary>Splits triangles into connected pieces. Corners in the same place are one.</summary>
    public static List<Shell> Split(string id, string name, Vector3[] corners)
    {
        if (corners.Length < 3) return new();
        var places = MeshSmoothing.Places(corners); var group = Enumerable.Range(0, corners.Length).ToArray();
        int Root(int i) { while (group[i] != i) i = group[i] = group[group[i]]; return i; }
        for (int i = 0; i + 2 < corners.Length; i += 3) { group[Root(places[i + 1])] = Root(places[i]); group[Root(places[i + 2])] = Root(places[i]); }
        return Enumerable.Range(0, corners.Length / 3).GroupBy(t => Root(places[t * 3])).Select(piece =>
        {
            var own = new Vector3[piece.Count() * 3]; var edges = new Dictionary<(int, int), int>(); int n = 0;
            foreach (int t in piece)
            {
                for (int i = 0; i < 3; i++)
                {
                    own[n++] = corners[t * 3 + i]; int from = places[t * 3 + i], to = places[t * 3 + (i + 1) % 3]; if (from == to) continue;
                    var edge = from < to ? (from, to) : (to, from); edges[edge] = edges.GetValueOrDefault(edge) + (from < to ? 1 : -1);
                }
            }
            return new Shell { ObjectId = id, ObjectName = name, Corners = own, Closed = edges.Values.All(v => v == 0), Min = own.Aggregate((a, b) => a.Min(b)), Max = own.Aggregate((a, b) => a.Max(b)) };
        }).ToList();
    }

    /// <summary>Inside a closed surface: more of it above the point looks up than down.</summary>
    public bool Contains(Vector3 point)
    {
        if (!Closed || point.X < Min.X || point.Y < Min.Y || point.Z < Min.Z || point.X > Max.X || point.Y > Max.Y || point.Z > Max.Z) return false;
        // Slightly beside the point, because corners of built shapes stand exactly above each other.
        var size = Max - Min; return Tree.Above(point + new Vector3(size.X * 3.1e-5f, 0, size.Z * 1.7e-5f)) > 0;
    }
}

/// <summary>Finds triangles near a place without looking at all of them.</summary>
public sealed class TriangleTree
{
    readonly Vector3[] _corners; readonly int[] _order; readonly List<(Vector3 Min, Vector3 Max, int First, int Count, int Left, int Right)> _nodes = new();
    public TriangleTree(Vector3[] corners)
    {
        _corners = corners; _order = Enumerable.Range(0, corners.Length / 3).ToArray(); var centers = _order.Select(t => (corners[t * 3] + corners[t * 3 + 1] + corners[t * 3 + 2]) / 3).ToArray(); Build(0, _order.Length, centers);
    }
    int Build(int first, int count, Vector3[] centers)
    {
        Vector3 min = Vector3.One * float.PositiveInfinity, max = -min;
        for (int i = first; i < first + count; i++) for (int c = 0; c < 3; c++) { var v = _corners[_order[i] * 3 + c]; min = min.Min(v); max = max.Max(v); }
        int index = _nodes.Count; _nodes.Add((min, max, first, count, -1, -1)); if (count <= 4) return index;
        var size = max - min; int axis = size.X >= size.Y && size.X >= size.Z ? 0 : size.Y >= size.Z ? 1 : 2; Array.Sort(_order, first, count, Comparer<int>.Create((a, b) => centers[a][axis].CompareTo(centers[b][axis])));
        int half = count / 2, left = Build(first, half, centers), right = Build(first + half, count - half, centers); _nodes[index] = (min, max, first, count, left, right); return index;
    }
    static float Gap((Vector3 Min, Vector3 Max, int, int, int, int) a, (Vector3 Min, Vector3 Max, int, int, int, int) b)
    {
        var apart = (a.Min - b.Max).Max(b.Min - a.Max).Max(Vector3.Zero); return apart.Length();
    }

    /// <summary>Calls back for pairs of triangles whose bounds are no further apart than the margin. False stops.</summary>
    public void Pairs(TriangleTree other, Func<float> margin, Func<int, int, bool> visit)
    {
        var open = new Stack<(int A, int B)>(); open.Push((0, 0));
        while (open.Count > 0)
        {
            var (a, b) = open.Pop(); var first = _nodes[a]; var second = other._nodes[b]; if (Gap(first, second) > margin()) continue;
            if (first.Left < 0 && second.Left < 0)
            {
                for (int i = first.First; i < first.First + first.Count; i++) for (int j = second.First; j < second.First + second.Count; j++) if (!visit(_order[i], other._order[j])) return;
                continue;
            }
            // The nearer branch comes last onto the stack, so it is looked at first and the margin shrinks sooner.
            bool splitFirst = second.Left < 0 || first.Left >= 0 && first.Count >= second.Count; var (x, y) = splitFirst ? ((first.Left, b), (first.Right, b)) : ((a, second.Left), (a, second.Right));
            if (Gap(_nodes[x.Item1], other._nodes[x.Item2]) < Gap(_nodes[y.Item1], other._nodes[y.Item2])) (x, y) = (y, x);
            open.Push(x); open.Push(y);
        }
    }

    /// <summary>Faces straight above a point that look up, less those that look down.</summary>
    public int Above(Vector3 from)
    {
        int count = 0; var open = new Stack<int>(); open.Push(0);
        while (open.Count > 0)
        {
            var node = _nodes[open.Pop()]; if (from.X < node.Min.X || from.X > node.Max.X || from.Z < node.Min.Z || from.Z > node.Max.Z || node.Max.Y < from.Y) continue;
            if (node.Left >= 0) { open.Push(node.Left); open.Push(node.Right); continue; }
            for (int i = node.First; i < node.First + node.Count; i++)
            {
                Vector3 a = _corners[_order[i] * 3], b = _corners[_order[i] * 3 + 1], c = _corners[_order[i] * 3 + 2]; double area = (double)(b.X - a.X) * (c.Z - a.Z) - (double)(c.X - a.X) * (b.Z - a.Z); if (area == 0) continue;
                double u = ((double)(from.X - a.X) * (c.Z - a.Z) - (double)(c.X - a.X) * (from.Z - a.Z)) / area, v = ((double)(b.X - a.X) * (from.Z - a.Z) - (double)(from.X - a.X) * (b.Z - a.Z)) / area;
                if (u >= 0 && v >= 0 && u + v < 1 && a.Y + u * (b.Y - a.Y) + v * (c.Y - a.Y) > from.Y) count += area < 0 ? 1 : -1;
            }
        }
        return count;
    }

    /// <summary>Distance from a point to the nearest triangle.</summary>
    public float Nearest(Vector3 point)
    {
        float best = float.PositiveInfinity; var open = new Stack<int>(); open.Push(0); float To(int n) => (_nodes[n].Min - point).Max(point - _nodes[n].Max).Max(Vector3.Zero).Length();
        while (open.Count > 0)
        {
            int index = open.Pop(); if (To(index) >= best) continue; var node = _nodes[index];
            if (node.Left < 0) { for (int i = node.First; i < node.First + node.Count; i++) best = Math.Min(best, (SolidGeometry.Closest(point, _corners[_order[i] * 3], _corners[_order[i] * 3 + 1], _corners[_order[i] * 3 + 2]) - point).Length()); continue; }
            bool leftFirst = To(node.Left) <= To(node.Right); open.Push(leftFirst ? node.Right : node.Left); open.Push(leftFirst ? node.Left : node.Right);
        }
        return best;
    }

    /// <summary>The first surface straight below a point.</summary>
    public float? Below(Vector3 from)
    {
        float? found = null; var open = new Stack<int>(); open.Push(0);
        while (open.Count > 0)
        {
            var node = _nodes[open.Pop()]; if (from.X < node.Min.X || from.X > node.Max.X || from.Z < node.Min.Z || from.Z > node.Max.Z || node.Min.Y > from.Y || node.Max.Y < (found ?? float.NegativeInfinity)) continue;
            if (node.Left >= 0) { open.Push(node.Left); open.Push(node.Right); continue; }
            for (int i = node.First; i < node.First + node.Count; i++)
            {
                Vector3 a = _corners[_order[i] * 3], b = _corners[_order[i] * 3 + 1], c = _corners[_order[i] * 3 + 2]; double area = (double)(b.X - a.X) * (c.Z - a.Z) - (double)(c.X - a.X) * (b.Z - a.Z); if (Math.Abs(area) < 1e-14) continue;
                double u = ((double)(from.X - a.X) * (c.Z - a.Z) - (double)(c.X - a.X) * (from.Z - a.Z)) / area, v = ((double)(b.X - a.X) * (from.Z - a.Z) - (double)(from.X - a.X) * (b.Z - a.Z)) / area;
                if (u < -1e-6 || v < -1e-6 || u + v > 1 + 1e-6) continue;
                float y = (float)(a.Y + u * (b.Y - a.Y) + v * (c.Y - a.Y)); if (y <= from.Y && (found == null || y > found)) found = y;
            }
        }
        return found;
    }
}

/// <summary>Distances, overlaps and free space between surfaces.</summary>
public static class SolidGeometry
{
    public readonly record struct Meeting(double Depth, Vector3 At, bool Crossing);

    /// <summary>The shortest distance, up to a limit. Null is further.</summary>
    public static (float Distance, Vector3 From, Vector3 To)? Distance(Shell first, Shell second, float limit, float enough = 0, CancellationToken cancellation = default)
    {
        if (!first.Near(second, limit)) return null;
        float best = limit; (Vector3, Vector3)? points = null; int looked = 0;
        first.Tree.Pairs(second.Tree, () => best, (i, j) =>
        {
            if ((++looked & 4095) == 0) cancellation.ThrowIfCancellationRequested();
            var (distance, from, to) = Triangles(first.Corners.AsSpan(i * 3, 3), second.Corners.AsSpan(j * 3, 3)); if (distance < best || points == null && distance <= best) { best = distance; points = (from, to); }
            return points == null || best > enough;
        });
        return points is { } p ? (best, p.Item1, p.Item2) : null;
    }

    /// <summary>
    /// What two surfaces share. The depth of two bodies is the thinnest extent of the space they share; the depth of a sheet is how far it goes
    /// into the body. Two sheets only cross. Null without a common point.
    /// </summary>
    public static Meeting? Meet(Shell first, Shell second, CancellationToken cancellation = default)
    {
        if (!first.Near(second, 0)) return null;
        var points = new List<Vector3>(); var normals = new List<Vector3> { Vector3.Right, Vector3.Up, Vector3.Back }; int looked = 0;
        first.Tree.Pairs(second.Tree, () => 1e-6f, (i, j) =>
        {
            if ((++looked & 4095) == 0) cancellation.ThrowIfCancellationRequested();
            var a = first.Corners.AsSpan(i * 3, 3); var b = second.Corners.AsSpan(j * 3, 3); int before = points.Count;
            for (int e = 0; e < 3; e++) { if (Hit(a[e], a[(e + 1) % 3], b) is { } p) points.Add(p); if (Hit(b[e], b[(e + 1) % 3], a) is { } q) points.Add(q); }
            if (points.Count > before) foreach (var normal in new[] { (a[1] - a[0]).Cross(a[2] - a[0]).Normalized(), (b[1] - b[0]).Cross(b[2] - b[0]).Normalized() }) if (normals.Count < 40 && normal.IsFinite() && normals.All(n => Math.Abs(n.Dot(normal)) < .9995f)) normals.Add(normal);
            return true;
        });
        bool crossing = points.Count > 0; var onFirst = Inside(first, second); var onSecond = Inside(second, first); if (!crossing && onFirst.Count == 0 && onSecond.Count == 0) return null;
        if (first.Closed && second.Closed)
        {
            points.AddRange(onFirst); points.AddRange(onSecond); double depth = double.PositiveInfinity;
            foreach (var normal in normals) { double low = double.PositiveInfinity, high = double.NegativeInfinity; foreach (var p in points) { double along = p.Dot(normal); low = Math.Min(low, along); high = Math.Max(high, along); } depth = Math.Min(depth, high - low); }
            return new(depth, Center(points), crossing);
        }
        if (!first.Closed && !second.Closed) return new(0, Center(points), true);
        var (sheet, body, within) = first.Closed ? (second, first, onSecond) : (first, second, onFirst);
        // Where only the edges of large faces cross, points between the crossings lie on or near the sheet.
        var tries = within.Concat(points.Count < 2 ? Array.Empty<Vector3>() : Enumerable.Range(0, Math.Min(points.Count, 40)).Select(i => (points[i * points.Count / Math.Min(points.Count, 40)] + points[(i * points.Count / Math.Min(points.Count, 40) + points.Count / 2) % points.Count]) / 2)).Where(body.Contains).ToList();
        double deepest = 0; var at = Center(points.Count > 0 ? points : within);
        foreach (var point in tries) if (body.Tree.Nearest(point) is var d && d > deepest) { deepest = d; at = point; }
        return new(deepest, at, crossing);
    }

    static List<Vector3> Inside(Shell what, Shell where)
    {
        if (!where.Closed) return new();
        var near = what.Corners.Where(v => v.X >= where.Min.X && v.Y >= where.Min.Y && v.Z >= where.Min.Z && v.X <= where.Max.X && v.Y <= where.Max.Y && v.Z <= where.Max.Z).Distinct().ToList(); int step = near.Count / 200 + 1;
        return near.Where((_, i) => i % step == 0).Where(where.Contains).ToList();
    }
    static Vector3 Center(List<Vector3> points) => (points.Aggregate((a, b) => a.Min(b)) + points.Aggregate((a, b) => a.Max(b))) / 2;

    // ---- Triangles ----

    static Vector3? Hit(Vector3 from, Vector3 to, ReadOnlySpan<Vector3> t)
    {
        Vector3 along = to - from, e1 = t[1] - t[0], e2 = t[2] - t[0], h = along.Cross(e2); double det = e1.Dot(h); if (Math.Abs(det) < 1e-9 * along.Length() * e1.Length() * e2.Length() || det == 0) return null;
        Vector3 s = from - t[0], q = s.Cross(e1); double u = s.Dot(h) / det, v = along.Dot(q) / det, w = e2.Dot(q) / det; const double e = 1e-6;
        return u < -e || v < -e || u + v > 1 + e || w < -e || w > 1 + e ? null : from + along * (float)w;
    }
    static (float, Vector3, Vector3) Triangles(ReadOnlySpan<Vector3> a, ReadOnlySpan<Vector3> b)
    {
        float best = float.PositiveInfinity; Vector3 from = default, to = default;
        for (int i = 0; i < 3; i++)
        {
            if (Hit(a[i], a[(i + 1) % 3], b) is { } p) return (0, p, p); if (Hit(b[i], b[(i + 1) % 3], a) is { } q) return (0, q, q);
            Take(a[i], Closest(a[i], b[0], b[1], b[2]), ref best, ref from, ref to); Take(Closest(b[i], a[0], a[1], a[2]), b[i], ref best, ref from, ref to);
            for (int j = 0; j < 3; j++) { var (x, y) = Segments(a[i], a[(i + 1) % 3], b[j], b[(j + 1) % 3]); Take(x, y, ref best, ref from, ref to); }
        }
        return (best, from, to);
        static void Take(Vector3 x, Vector3 y, ref float best, ref Vector3 from, ref Vector3 to) { float d = (y - x).Length(); if (d < best) { best = d; from = x; to = y; } }
    }
    internal static Vector3 Closest(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        Vector3 ab = b - a, ac = c - a, ap = p - a; float d1 = ab.Dot(ap), d2 = ac.Dot(ap); if (d1 <= 0 && d2 <= 0) return a;
        var bp = p - b; float d3 = ab.Dot(bp), d4 = ac.Dot(bp); if (d3 >= 0 && d4 <= d3) return b;
        float vc = d1 * d4 - d3 * d2; if (vc <= 0 && d1 >= 0 && d3 <= 0) return a + ab * (d1 - d3 == 0 ? 0 : d1 / (d1 - d3));
        var cp = p - c; float d5 = ab.Dot(cp), d6 = ac.Dot(cp); if (d6 >= 0 && d5 <= d6) return c;
        float vb = d5 * d2 - d1 * d6; if (vb <= 0 && d2 >= 0 && d6 <= 0) return a + ac * (d2 - d6 == 0 ? 0 : d2 / (d2 - d6));
        float va = d3 * d6 - d5 * d4; if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0) return b + (c - b) * (d4 - d3 + d5 - d6 == 0 ? 0 : (d4 - d3) / (d4 - d3 + d5 - d6));
        float sum = va + vb + vc; return sum == 0 ? a : a + ab * (vb / sum) + ac * (vc / sum);
    }
    static (Vector3, Vector3) Segments(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2)
    {
        Vector3 d1 = q1 - p1, d2 = q2 - p2, r = p1 - p2; float a = d1.LengthSquared(), e = d2.LengthSquared(), f = d2.Dot(r), s, t; if (a <= 1e-14f && e <= 1e-14f) return (p1, p2);
        if (a <= 1e-14f) { s = 0; t = Math.Clamp(f / e, 0, 1); }
        else
        {
            float c = d1.Dot(r); if (e <= 1e-14f) { t = 0; s = Math.Clamp(-c / a, 0, 1); }
            else { float b = d1.Dot(d2), denom = a * e - b * b; s = denom > 1e-14f ? Math.Clamp((b * f - c * e) / denom, 0, 1) : 0; t = (b * s + f) / e; if (t < 0) { t = 0; s = Math.Clamp(-c / a, 0, 1); } else if (t > 1) { t = 1; s = Math.Clamp((b - c) / a, 0, 1); } }
        }
        return (p1 + d1 * s, p2 + d2 * t);
    }

    // ---- A way through ----

    public sealed record Side(Shell What, double Distance);
    public sealed record Slice(Vector3 At, Side? Left, Side? Right, Shell? Blocker, double BlockedFrom, double BlockedTo, Shell? Above, double? Headroom)
    {
        public double? Width => Blocker != null ? 0 : Left != null && Right != null ? Left.Distance + Right.Distance : null;
    }

    /// <summary>
    /// Free width around a line of points on the floor, every few centimetres. What is lower than a step or higher than the walker is no obstacle.
    /// </summary>
    public static List<Slice> Way(IReadOnlyList<Shell> shells, IReadOnlyList<Vector3> route, double height, double step, double stride = .05, CancellationToken cancellation = default)
    {
        var slices = new List<Slice>();
        for (int leg = 0; leg + 1 < route.Count; leg++)
        {
            Vector3 from = route[leg], to = route[leg + 1], flat = new(to.X - from.X, 0, to.Z - from.Z); double length = flat.Length(); if (length < 1e-6) continue;
            var ahead = flat / (float)length; var right = new Vector3(-ahead.Z, 0, ahead.X); int bins = Math.Max(1, (int)Math.Ceiling(length / stride)); double size = length / bins, rise = (to.Y - from.Y) / length;
            var left = new Side?[bins]; var rights = new Side?[bins]; var blocked = new (Shell What, double Low, double High)?[bins]; var above = new (Shell What, double Low)?[bins];
            foreach (var shell in shells)
            {
                cancellation.ThrowIfCancellationRequested();
                for (int i = 0; i < shell.Corners.Length; i += 3)
                {
                    // Along the way, to the right of it, above its floor.
                    var corners = new List<(double F, double L, double Y)>(3); for (int c = 0; c < 3; c++) { var d = shell.Corners[i + c] - from; double f = d.Dot(ahead); corners.Add((f, d.Dot(right), d.Y - f * rise)); }
                    if (corners.Max(c => c.F) < 0 || corners.Min(c => c.F) > length || corners.Max(c => c.Y) < step) continue;
                    var high = Cut(corners, c => c.Y - step); if (high.Count == 0) continue;
                    int first = Math.Clamp((int)(high.Min(c => c.F) / size), 0, bins - 1), last = Math.Clamp((int)(high.Max(c => c.F) / size), 0, bins - 1);
                    for (int bin = first; bin <= last; bin++)
                    {
                        var part = Cut(Cut(high, c => c.F - bin * size), c => (bin + 1) * size - c.F); if (part.Count == 0) continue;
                        var over = Cut(Cut(part, c => c.L + .25), c => .25 - c.L); if (over.Count > 0 && over.Min(c => c.Y) is var low && (above[bin] is not { } known || low < known.Low)) above[bin] = (shell, low);
                        part = Cut(part, c => height - c.Y); if (part.Count == 0) continue;
                        double a = part.Min(c => c.L), b = part.Max(c => c.L);
                        if (a <= 1e-9 && b >= -1e-9) { double bottom = part.Min(c => c.Y), top = part.Max(c => c.Y); blocked[bin] = blocked[bin] is { } was && was.What == shell ? (shell, Math.Min(was.Low, bottom), Math.Max(was.High, top)) : blocked[bin] ?? (shell, bottom, top); }
                        else if (a > 0) { if (rights[bin] == null || a < rights[bin]!.Distance) rights[bin] = new(shell, a); }
                        else if (left[bin] == null || -b < left[bin]!.Distance) left[bin] = new(shell, -b);
                    }
                }
            }
            for (int bin = 0; bin < bins; bin++) { double f = (bin + .5) * size; slices.Add(new(from + ahead * (float)f + Vector3.Up * (float)(f * rise), left[bin], rights[bin], blocked[bin]?.What, blocked[bin]?.Low ?? 0, blocked[bin]?.High ?? 0, above[bin]?.What, above[bin]?.Low)); }
        }
        return slices;
    }
    static List<(double F, double L, double Y)> Cut(List<(double F, double L, double Y)> polygon, Func<(double F, double L, double Y), double> inside)
    {
        var kept = new List<(double, double, double)>(polygon.Count + 1);
        for (int i = 0; i < polygon.Count; i++)
        {
            var a = polygon[i]; var b = polygon[(i + 1) % polygon.Count]; double x = inside(a), y = inside(b); if (x >= 0) kept.Add(a);
            if (x < 0 != y < 0) { double t = x / (x - y); kept.Add((a.F + (b.F - a.F) * t, a.L + (b.L - a.L) * t, a.Y + (b.Y - a.Y) * t)); }
        }
        return kept;
    }
}
