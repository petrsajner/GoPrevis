using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis;

/// <summary>Checks of a set before it is handed over: the ground, meshes, overlaps, parts in the air and the width of a way. Nothing is changed.</summary>
public partial class GoPrevisApp
{
    static readonly string[] SetChecks = { "ground", "meshes", "intersections", "support", "clearance" };
    const float GroundTouch = .005f;

    sealed record SetProblem(string Check, string Kind, string Text, string[] Ids, string[] Names, Vector3? At)
    {
        public Dictionary<string, object?> Values { get; } = new();
    }
    sealed class SetReport
    {
        public List<SetProblem> Problems { get; } = new(); public List<string> Checked { get; } = new(); public int Objects, Contacts;
        public List<object> Distances { get; } = new(); public object? Clearance;
    }
    sealed class SetCheckRequest
    {
        public List<string> Checks = new(); public HashSet<string>? Ids, Against; public HashSet<string> Ignore = new(StringComparer.Ordinal); public List<(HashSet<string> A, HashSet<string> B)> Allowed = new();
        public float Tolerance = .01f; public List<Vector3> Route = new(); public double Height = 2, Step = .2; public double? MinWidth;
    }

    /// <summary>An object, or everything in a group.</summary>
    IEnumerable<string> WithContents(string id)
    {
        if (id == "selected") id = _selected?.Data.Id ?? "";
        if (_entries.All(e => e.Data.Id != id)) throw new ArgumentException("Unknown object: " + id);
        return GroupContents(_entries.Select(e => e.Data).ToList(), id).Prepend(id);
    }

    async Task<SetReport> CheckSetAsync(SetCheckRequest request, CancellationToken cancellation)
    {
        var report = new SetReport(); report.Checked.AddRange(request.Checks);
        bool ground = _sceneSettings.GroundVisible && _sceneSettings.GroundOpacity > 0; float height = _sceneSettings.GroundHeight;
        var made = _entries.Where(e => e.Data.Kind == "imported" && e.Data.LibraryModelId == null).Select(e => e.Data.Id).ToHashSet(StringComparer.Ordinal);
        var surfaces = new List<RaycastSurfaceData>(); using (var snapshot = BuildRaycastSceneSnapshot(true, e => !request.Ignore.Contains(e.Data.Id))) surfaces.AddRange(snapshot.Surfaces);
        await Task.Run(() =>
        {
            bool Wanted(string id) => request.Ids == null || request.Ids.Contains(id);
            var objects = surfaces.GroupBy(s => s.ObjectId).ToList(); report.Objects = objects.Count(o => Wanted(o.Key));
            if (request.Checks.Contains("ground") && ground)
            {
                foreach (var item in objects.Where(o => Wanted(o.Key))) { cancellation.ThrowIfCancellationRequested(); if (GroundProblem(item.ToList(), height) is { } problem) report.Problems.Add(problem); }
                // One height helps all of them: where the lowest thing that reaches the ground ends.
                float under = objects.Select(o => o.Min(s => s.WorldBounds.Position.Y)).Where(y => y <= height + GroundTouch).DefaultIfEmpty(height).Min(); if (under > height - GroundTouch * 2) under = height - .02f;
                for (int i = 0; i < report.Problems.Count; i++) { report.Problems[i] = report.Problems[i] with { Text = report.Problems[i].Text + $" Put the ground lower (Scene.GroundHeight), for example to {MeshChecks.Number(under)} m, or hide it." }; report.Problems[i].Values["suggestedGroundHeight"] = Math.Round(under, 4); }
            }
            if (request.Checks.Contains("meshes"))
                foreach (var surface in surfaces.Where(s => request.Ids != null ? Wanted(s.ObjectId) : made.Contains(s.ObjectId)))
                {
                    cancellation.ThrowIfCancellationRequested();
                    foreach (var found in MeshChecks.Problems(surface.Vertices, OutwardIndices(surface)))
                        report.Problems.Add(new("meshes", found.Kind, $"{surface.ObjectName}: {found.Text}", new[] { surface.ObjectId }, new[] { surface.ObjectName }, found.At) { Values = { ["part"] = surface.PartPath, ["count"] = found.Count } });
                }
            if (!request.Checks.Any(c => c is "intersections" or "support" or "clearance")) return;
            var shells = objects.SelectMany(o => Shell.Split(o.Key, o.First().ObjectName, o.SelectMany(s => OutwardIndices(s).Select(i => s.Vertices[i])).ToArray())).OrderBy(s => s.Min.X).ToList(); cancellation.ThrowIfCancellationRequested();
            if (request.Checks.Contains("intersections")) CheckIntersections(shells, request, report, cancellation);
            if (request.Checks.Contains("support")) CheckSupport(shells, request, report, ground ? height : null, cancellation);
            if (request.Checks.Contains("clearance")) CheckClearance(shells, request, report, cancellation);
        }, cancellation);
        return report;
    }

    /// <summary>Counterclockwise from outside. Godot's front faces run clockwise; a mirrored object turns them once more.</summary>
    static int[] OutwardIndices(RaycastSurfaceData surface)
    {
        var turned = new int[surface.Indices.Length / 3 * 3]; bool flip = surface.Mirrored == surface.CullFront;
        for (int i = 0; i < turned.Length; i += 3) { turned[i] = surface.Indices[i]; turned[i + 1] = surface.Indices[flip ? i + 2 : i + 1]; turned[i + 2] = surface.Indices[flip ? i + 1 : i + 2]; }
        return turned;
    }

    /// <summary>A floor in the plane of the ground flickers with it. A foot only stands there: its lower side looks down.</summary>
    static SetProblem? GroundProblem(List<RaycastSurfaceData> surfaces, float ground)
    {
        double area = 0, sum = 0; Vector3 min = Vector3.One * float.PositiveInfinity, max = -min; float bottom = surfaces.Min(s => s.WorldBounds.Position.Y);
        foreach (var surface in surfaces)
        {
            if (surface.WorldBounds.Position.Y > ground + GroundTouch || surface.WorldBounds.End.Y < ground - GroundTouch) continue;
            var indices = OutwardIndices(surface);
            for (int i = 0; i < indices.Length; i += 3)
            {
                Vector3 a = surface.Vertices[indices[i]], b = surface.Vertices[indices[i + 1]], c = surface.Vertices[indices[i + 2]];
                if (Math.Abs(a.Y - ground) > GroundTouch || Math.Abs(b.Y - ground) > GroundTouch || Math.Abs(c.Y - ground) > GroundTouch) continue;
                var cross = (b - a).Cross(c - a); double size = cross.Length() / 2; if (cross.Y <= 0 || cross.Y < cross.Length() * .9f) continue;
                area += size; sum += size * (a.Y + b.Y + c.Y) / 3; min = min.Min(a).Min(b).Min(c); max = max.Max(a).Max(b).Max(c);
            }
        }
        if (area < .001) return null;
        var first = surfaces[0]; double height = sum / area;
        return new("ground", "in_ground_plane", $"{first.ObjectName}: {MeshChecks.Number(area)} m² of its upper side lie at {MeshChecks.Number(height)} m, in the plane of the ground at {MeshChecks.Number(ground)} m, and will flicker with it.",
            new[] { first.ObjectId }, new[] { first.ObjectName }, (min + max) / 2) { Values = { ["surfaceHeight"] = Math.Round(height, 4) + 0.0, ["groundHeight"] = ground, ["area"] = Math.Round(area, 3), ["objectBottom"] = bottom } };
    }

    static IEnumerable<(Shell, Shell)> NearShells(List<Shell> ordered, float margin)
    {
        for (int i = 0; i < ordered.Count; i++)
            for (int j = i + 1; j < ordered.Count && ordered[j].Min.X <= ordered[i].Max.X + margin; j++)
                if (ordered[i].Near(ordered[j], margin)) yield return (ordered[i], ordered[j]);
    }

    static void CheckIntersections(List<Shell> shells, SetCheckRequest request, SetReport report, CancellationToken cancellation)
    {
        bool Chosen(Shell a, Shell b) => a.ObjectId != b.ObjectId && (request.Ids == null || (request.Ids.Contains(a.ObjectId) && request.Against?.Contains(b.ObjectId) != false) || (request.Ids.Contains(b.ObjectId) && request.Against?.Contains(a.ObjectId) != false))
            && !request.Allowed.Any(p => p.A.Contains(a.ObjectId) && p.B.Contains(b.ObjectId) || p.A.Contains(b.ObjectId) && p.B.Contains(a.ObjectId));
        var met = new Dictionary<(string, string), (Shell A, Shell B, double Depth, Vector3 At, bool Crossing, int Places)>(); var touching = new HashSet<(string, string)>();
        foreach (var (x, y) in NearShells(shells, 0))
        {
            if (!Chosen(x, y)) continue;
            cancellation.ThrowIfCancellationRequested(); var (a, b) = string.CompareOrdinal(x.ObjectId, y.ObjectId) < 0 ? (x, y) : (y, x);
            if (SolidGeometry.Meet(a, b, cancellation) is not { } found) continue;
            bool sheets = !a.Closed && !b.Closed; if (found.Depth <= request.Tolerance && !sheets) { touching.Add((a.ObjectId, b.ObjectId)); continue; }
            var known = met.GetValueOrDefault((a.ObjectId, b.ObjectId)); met[(a.ObjectId, b.ObjectId)] = known.A == null || found.Depth > known.Depth ? (a, b, found.Depth, found.At, sheets, known.Places + 1) : known with { Places = known.Places + 1 };
        }
        report.Contacts = touching.Count(t => !met.ContainsKey(t));
        foreach (var ((first, second), m) in met.OrderByDescending(m => m.Value.Depth))
            report.Problems.Add(new("intersections", m.Crossing ? "crossing" : "overlap", $"{m.A.ObjectName} and {m.B.ObjectName} " + (m.Crossing ? "cross" : FormattableString.Invariant($"overlap by {m.Depth:0.###} m")) + $" at {MeshChecks.Place(m.At)}{(m.Places > 1 ? $", in {m.Places} places" : "")}.", new[] { first, second }, new[] { m.A.ObjectName, m.B.ObjectName }, m.At) { Values = { ["depth"] = m.Crossing ? null : Math.Round(m.Depth, 4), ["places"] = m.Places } });
        if (request.Ids == null || request.Against == null) return;
        // A chosen pair also says how far apart it is.
        var byObject = shells.ToLookup(s => s.ObjectId);
        foreach (string id in request.Ids) foreach (string other in request.Against)
        {
            if (id == other || met.Keys.Any(k => k == (id, other) || k == (other, id)) || !byObject[id].Any() || !byObject[other].Any()) continue;
            (float Distance, Vector3 From, Vector3 To)? best = null; foreach (var a in byObject[id]) foreach (var b in byObject[other]) if (SolidGeometry.Distance(a, b, best?.Distance ?? 1e6f, 0, cancellation) is { } d && (best == null || d.Distance < best.Value.Distance)) best = d;
            if (best is { } near) report.Distances.Add(new { ids = new[] { id, other }, names = new[] { byObject[id].First().ObjectName, byObject[other].First().ObjectName }, distance = Math.Round(near.Distance, 4), touching = near.Distance <= request.Tolerance, from = Array3(near.From), to = Array3(near.To) });
        }
    }

    /// <summary>Follows contacts up from the ground. What they do not reach hangs in the air.</summary>
    static void CheckSupport(List<Shell> shells, SetCheckRequest request, SetReport report, float? ground, CancellationToken cancellation)
    {
        if (shells.Count == 0) return;
        float tolerance = Math.Max(request.Tolerance, 1e-4f), floor = ground ?? shells.Min(s => s.Min.Y); var index = shells.Select((s, i) => (s, i)).ToDictionary(p => p.s, p => p.i); var group = Enumerable.Range(0, shells.Count + 1).ToArray(); int rests = shells.Count;
        int Root(int i) { while (group[i] != i) i = group[i] = group[group[i]]; return i; }
        for (int i = 0; i < shells.Count; i++) if (shells[i].Min.Y <= floor + tolerance) group[Root(i)] = Root(rests);
        foreach (var (a, b) in NearShells(shells, tolerance))
        {
            int first = Root(index[a]), second = Root(index[b]); if (first == second) continue; cancellation.ThrowIfCancellationRequested();
            if (SolidGeometry.Distance(a, b, tolerance, tolerance, cancellation) != null || a.Closed && a.Contains(b.Corners[0]) || b.Closed && b.Contains(a.Corners[0])) group[first] = second;
        }
        foreach (var loose in shells.Where(s => Root(index[s]) != Root(rests)).GroupBy(s => Root(index[s])).OrderBy(g => g.Min(s => s.Min.Y)))
        {
            if (request.Ids != null && !loose.Any(s => request.Ids.Contains(s.ObjectId))) continue;
            var lowest = loose.MinBy(s => s.Min.Y)!; var feet = lowest.Corners.Where(v => v.Y <= lowest.Min.Y + .002f).Distinct().ToList(); feet = feet.Where((_, i) => i % (feet.Count / 24 + 1) == 0).Append(feet.Aggregate((a, b) => a + b) / feet.Count).ToList();
            float gap = float.PositiveInfinity; string? below = null, belowId = null; var at = feet[0];
            foreach (var foot in feet)
            {
                if (ground is { } level && foot.Y - level < gap && foot.Y >= level) { gap = foot.Y - level; below = "the ground"; belowId = null; at = foot; }
                foreach (var other in shells) if (Root(index[other]) != Root(index[lowest]) && other.Min.X <= foot.X && other.Max.X >= foot.X && other.Min.Z <= foot.Z && other.Max.Z >= foot.Z && other.Min.Y <= foot.Y && other.Tree.Below(foot) is { } y && foot.Y - y < gap) { gap = foot.Y - y; below = other.ObjectName; belowId = other.ObjectId; at = foot; }
            }
            var names = loose.GroupBy(s => s.ObjectId).Select(g => (Id: g.Key, Name: g.First().ObjectName, Pieces: g.Count(), All: shells.Count(s => s.ObjectId == g.Key))).OrderByDescending(n => n.Id == lowest.ObjectId).ToList(); var main = names[0];
            string what = main.Name + (main.Pieces < main.All ? $" ({main.Pieces} of its {main.All} pieces)" : "") + (names.Count > 1 ? $" and {names.Count - 1} more connected to it" : "");
            report.Problems.Add(new("support", "in_the_air", what + (below == null ? $" touches nothing and has nothing below" : FormattableString.Invariant($" hangs {gap:0.###} m above {below}")) + $" at {MeshChecks.Place(at)}.", names.Select(n => n.Id).ToArray(), names.Select(n => n.Name).ToArray(), at) { Values = { ["gap"] = below == null ? null : Math.Round(gap, 4), ["belowId"] = belowId, ["pieces"] = main.Pieces } });
        }
    }

    static void CheckClearance(List<Shell> shells, SetCheckRequest request, SetReport report, CancellationToken cancellation)
    {
        var slices = SolidGeometry.Way(shells, request.Route, request.Height, request.Step, .05, cancellation); if (slices.Count == 0) return;
        object? Named(Shell? s, double distance) => s == null ? null : new { id = s.ObjectId, name = s.ObjectName, distance = Math.Round(distance, 4) };
        foreach (var block in slices.Where(s => s.Blocker != null).GroupBy(s => s.Blocker!.ObjectId))
        {
            var first = block.First(); report.Problems.Add(new("clearance", "blocked", FormattableString.Invariant($"{first.Blocker!.ObjectName} stands in the way at {MeshChecks.Place(first.At)}, from {block.Min(s => s.BlockedFrom):0.##} to {block.Max(s => s.BlockedTo):0.##} m above the floor."), new[] { block.Key }, new[] { first.Blocker.ObjectName }, first.At));
        }
        var free = slices.Where(s => s.Blocker == null && s.Width != null).ToList(); var narrow = free.Count == 0 ? null : free.MinBy(s => s.Width); var low = slices.Where(s => s.Headroom != null).MinBy(s => s.Headroom);
        if (narrow != null && request.MinWidth is { } wanted && narrow.Width < wanted)
            report.Problems.Add(new("clearance", "narrow", FormattableString.Invariant($"The way is only {narrow.Width:0.###} m wide at {MeshChecks.Place(narrow.At)}, between {narrow.Left!.What.ObjectName} and {narrow.Right!.What.ObjectName}; {wanted:0.##} m were asked for."), new[] { narrow.Left.What.ObjectId, narrow.Right.What.ObjectId }, new[] { narrow.Left.What.ObjectName, narrow.Right.What.ObjectName }, narrow.At) { Values = { ["width"] = Math.Round(narrow.Width!.Value, 4) } });
        report.Clearance = new
        {
            blocked = slices.Any(s => s.Blocker != null), width = narrow == null ? (double?)null : Math.Round(narrow.Width!.Value, 4), at = narrow == null ? null : Array3(narrow.At), left = Named(narrow?.Left?.What, narrow?.Left?.Distance ?? 0), right = Named(narrow?.Right?.What, narrow?.Right?.Distance ?? 0),
            openSides = narrow == null ? "Nothing stands on both sides of the way." : null, headroom = low?.Headroom is { } room ? Math.Round(room, 4) : (double?)null, headroomAt = low == null ? null : Array3(low.At), headroomUnder = low?.Above == null ? null : new { id = low.Above.ObjectId, name = low.Above.ObjectName }
        };
    }

    async Task<JsonObject> McpCheckScene(JsonObject args, CancellationToken cancellation)
    {
        var request = new SetCheckRequest(); HashSet<string>? Set(string key) => args[key] is JsonArray list && list.Count > 0 ? list.SelectMany(n => WithContents(n!.GetValue<string>())).ToHashSet(StringComparer.Ordinal) : null;
        request.Ids = Set("ids"); request.Against = Set("against"); request.Ignore = Set("ignore") ?? request.Ignore; if (request.Against != null && request.Ids == null) throw new ArgumentException("against needs ids: the objects to compare with it.");
        foreach (var pair in args["allowed"] as JsonArray ?? new()) { if (pair is not JsonArray { Count: 2 } two) throw new ArgumentException("allowed holds pairs of IDs, e.g. [[\"carpet\", \"border\"]]."); request.Allowed.Add((WithContents(two[0]!.GetValue<string>()).ToHashSet(), WithContents(two[1]!.GetValue<string>()).ToHashSet())); }
        foreach (var point in args["route"] as JsonArray ?? new()) { var p = Array.Empty<float>(); try { p = System.Text.Json.JsonSerializer.Deserialize<float[]>(point) ?? p; } catch (System.Text.Json.JsonException) { } AiVector(p, "Route point"); if (p.Length != 3) throw new ArgumentException("route holds points on the floor as [x, y, z]."); request.Route.Add(Vector(p)); }
        if (request.Route.Count == 1) throw new ArgumentException("A route needs at least two points.");
        if (args.ContainsKey("tolerance")) request.Tolerance = (float)McpNumber(args, "tolerance"); if (args.ContainsKey("height")) request.Height = McpNumber(args, "height"); if (args.ContainsKey("step")) request.Step = McpNumber(args, "step"); if (args.ContainsKey("minWidth")) request.MinWidth = McpNumber(args, "minWidth");
        request.Checks = args["checks"] is JsonArray { Count: > 0 } chosen ? chosen.Select(c => c!.GetValue<string>()).Distinct().ToList() : request.Route.Count > 0 && request.Ids == null ? new() { "clearance" } : SetChecks.Where(c => c switch { "clearance" => request.Route.Count > 0, "intersections" => request.Ids != null, _ => true }).ToList();
        if (request.Checks.FirstOrDefault(c => !SetChecks.Contains(c)) is { } unknown) throw new ArgumentException($"Unknown check {unknown}. Checks: {string.Join(", ", SetChecks)}.");
        if (request.Checks.Contains("clearance") && request.Route.Count == 0) throw new ArgumentException("clearance needs a route: points on the floor, e.g. [[0,0,6],[0,0,1]].");
        string revision = McpDocumentRevision(); int limit = args["limit"]?.GetValue<int>() ?? 100; var report = await CheckSetAsync(request, cancellation);
        return McpResult(new
        {
            ok = report.Problems.Count == 0, revision, time = _time, checks = report.Checked, objects = report.Objects, ground = new { visible = _sceneSettings.GroundVisible && _sceneSettings.GroundOpacity > 0, height = _sceneSettings.GroundHeight },
            totalProblems = report.Problems.Count, problems = report.Problems.Take(limit).Select(p => { var row = new Dictionary<string, object?> { ["check"] = p.Check, ["kind"] = p.Kind, ["text"] = p.Text, ["ids"] = p.Ids, ["names"] = p.Names, ["at"] = p.At is { } at ? Array3(at) : null }; foreach (var (key, value) in p.Values) row[key] = value; return row; }),
            contacts = request.Checks.Contains("intersections") ? report.Contacts : (int?)null, distances = report.Distances.Count > 0 ? report.Distances : null, clearance = report.Clearance
        });
    }

    // ---- By hand ----

    AcceptDialog? _setDialog; Tree? _setTree; Label? _setNote; Button? _setGround; CheckButton? _setOverlaps; SetReport? _setReport;

    void OpenSetCheckDialog()
    {
        if (_setDialog == null)
        {
            _setDialog = new AcceptDialog { Title = "Check the set", Exclusive = false, OkButtonText = "Close", MinSize = new Vector2I(720, 420) }; AddChild(_setDialog);
            var box = new VBoxContainer(); box.AddThemeConstantOverride("separation", 7); _setDialog.AddChild(box);
            _setNote = Text("", 11, true); _setNote.AutowrapMode = TextServer.AutowrapMode.WordSmart; _setNote.CustomMinimumSize = new Vector2(690, 0); box.AddChild(_setNote);
            _setTree = new Tree { Columns = 2, HideRoot = true, SizeFlagsVertical = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 260) }; _setTree.SetColumnExpandRatio(0, 1); _setTree.SetColumnExpandRatio(1, 6); _setTree.ItemActivated += ShowSetProblem; box.AddChild(_setTree);
            _setOverlaps = new CheckButton { Text = "Overlaps of objects as well", TooltipText = "Parts of a set often overlap on purpose, so this is off at first." }; _setOverlaps.Toggled += _ => RunSetCheck();
            _setGround = Button("Lower the ground", LowerGroundUnderSet); _setGround.TooltipText = "Puts the ground under the objects listed above. Undo brings it back.";
            box.AddChild(Row(Button("Check again", RunSetCheck), _setOverlaps, Space(), _setGround, Button("Show the object", ShowSetProblem)));
        }
        _setDialog.PopupCentered(); RunSetCheck();
    }

    void RunSetCheck() => RunSafeAsync(async () =>
    {
        _setNote!.Text = "Checking…"; _setReport = await CheckSetAsync(new() { Checks = SetChecks.Where(c => c != "clearance" && (c != "intersections" || _setOverlaps!.ButtonPressed)).ToList() }, CancellationToken.None);
        _setTree!.Clear(); var root = _setTree.CreateItem();
        foreach (var (problem, i) in _setReport.Problems.Select((p, i) => (p, i)))
        {
            var row = _setTree.CreateItem(root); row.SetMetadata(0, i); row.SetText(0, problem.Check switch { "ground" => "Ground", "meshes" => "Mesh", "support" => "In the air", _ => "Overlap" }); row.SetText(1, problem.Text); row.SetTooltipText(1, problem.Text); row.SetAutowrapMode(1, TextServer.AutowrapMode.WordSmart);
        }
        _setGround!.Visible = _setReport.Problems.Any(p => p.Check == "ground"); int count = _setReport.Problems.Count;
        _setNote.Text = count == 0 ? $"{_setReport.Objects} objects are fine." : $"{count} {(count == 1 ? "thing" : "things")} to look at. Double-click a row to go to the object.";
    }, "Check of the set");

    void ShowSetProblem()
    {
        if (_setTree?.GetSelected() is not { } row || _setReport?.Problems[row.GetMetadata(0).AsInt32()] is not { } problem || OperationRunning()) return;
        SelectEntries(_entries.Where(e => problem.Ids.Contains(e.Data.Id)).ToList()); FrameSelected();
    }

    void LowerGroundUnderSet()
    {
        if (OperationRunning() || _setReport?.Problems.FirstOrDefault(p => p.Check == "ground")?.Values["suggestedGroundHeight"] is not double suggested) return;
        float height = (float)suggested;
        ChangeSceneSetting(data => data.GroundHeight = height); Status(FormattableString.Invariant($"The ground is at {height:0.###} m now.")); RunSetCheck();
    }
}
