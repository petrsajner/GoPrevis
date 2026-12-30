using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;

namespace GoPrevis;

/// <summary>
/// Follow a point: one part of the position of an object comes from a named point of another object, for example a finial
/// from the top of a dome. The point is taken into the space the object is placed in and the offset is added there,
/// so moving a shared parent moves both once.
/// </summary>
public partial class GoPrevisApp
{
    // ---- In the shown scene ----

    /// <summary>The shape of an object, with the values shown while one of them is dragged.</summary>
    ShapeData? ShownShape(Entry entry) => _shapeDragging && entry == _selected && entry.Data.Shape is { } shape ? ParametricShapes.With(shape.Type, shape, ShownShapeValues()) : entry.Data.Shape;
    Vector3? PointInWorld(PointFollowData follow)
        => _entries.FirstOrDefault(e => e.Data.Id == follow.SourceId) is { } source && ParametricShapes.Point(ShownShape(source), follow.Point) is { } point ? source.Node.GlobalTransform * new Vector3((float)point[0], (float)point[1], (float)point[2]) : null;

    /// <summary>A world point in the space the object is placed in now.</summary>
    Vector3 InSpaceOf(Entry entry, Vector3 world)
    {
        if (AttachmentAt(entry.Data, _time) is { } held)
        {
            if (_entries.FirstOrDefault(e => e.Data.Id == held.TargetId) is not { } holder) return world;
            var hand = AttachmentAnchor(holder, held); return Divided(held.InheritRotation ? hand.AffineInverse() * world : world - hand.Origin, AttachmentScale(holder, held));
        }
        if (entry.Data.Parent is not { } parent || _entries.FirstOrDefault(e => e.Data.Id == parent.TargetId) is not { } target) return world;
        var anchor = ParentAnchorTransform(target, parent.BoneName);
        return Divided(parent.InheritRotation ? anchor.AffineInverse() * world : world - anchor.Origin, string.IsNullOrEmpty(parent.BoneName) ? target.Node.GlobalBasis.Scale : Vector3.One);
    }

    /// <summary>The place of an object in its space with the followed points in it. Without its point a part keeps the stored value.</summary>
    Vector3 WithFollowed(Entry entry, Vector3 place)
    {
        foreach (var follow in entry.Data.Follows) if (follow.Index >= 0 && PointInWorld(follow) is { } point) place[follow.Index] = (float)(InSpaceOf(entry, point)[follow.Index] + follow.Offset);
        return place;
    }

    static PointFollowData? FollowOn(ObjectData item, int axis) => item.Follows.Count == 0 ? null : item.Follows.FirstOrDefault(f => f.Index == axis);
    static bool Followed(Entry entry, string group, int axis) => group == "Position" && FollowOn(entry.Data, axis) != null;
    PointFollowData? FollowOn(string id, string path) => path.StartsWith("Transform.Position.", StringComparison.Ordinal) && _entries.FirstOrDefault(e => e.Data.Id == id) is { } entry ? FollowOn(entry.Data, "XYZ".IndexOf(path[^1])) : null;

    /// <summary>
    /// Stored transforms and keys of an object with a parent count from its own values, not from its place in the parent.
    /// This is the difference between the two, so Properties can show and take the place in the parent.
    /// </summary>
    static Vector3 FromPlaceInParent(Entry entry, string group)
        => entry.Data.Attachments.Count > 0 || entry.Data.Parent is not { TargetId.Length: > 0 } parent ? Vector3.Zero
            : group == "Position" ? Vector(entry.Data.Position) - Vector(parent.OffsetPosition) : group == "Rotation" ? Vector(entry.Data.Rotation) - Vector(parent.OffsetRotation) : Vector3.Zero;
    /// <summary>What the fields in Properties show: the place in the parent, or in the world without one.</summary>
    Vector3 FieldValue(Entry entry, string group) => ManualValue(entry, group) - FromPlaceInParent(entry, group);
    /// <summary>What a travel path adds; an object with a parent stands in it instead.</summary>
    Vector3 PathPart(Entry entry) => AttachedNow(entry) ? Vector3.Zero : entry.Traveled;
    Vector3 PlaceNow(Entry entry) => FieldValue(entry, "Position") + PathPart(entry);
    /// <summary>A manual position in which the followed parts are what they come to.</summary>
    Vector3 FollowedManual(Entry entry, Vector3 manual)
    {
        if (entry.Data.Follows.Count == 0) return manual;
        var own = FromPlaceInParent(entry, "Position") - PathPart(entry); return WithFollowed(entry, manual - own) + own;
    }

    /// <summary>Moving an object by hand along an axis that follows a point changes the offset; it keeps following.</summary>
    Vector3 MoveFollowed(Entry entry, string group, Vector3 manual)
    {
        if (group != "Position" || entry.Data.Follows.Count == 0) return manual;
        var shown = ManualValue(entry, group);
        foreach (var follow in entry.Data.Follows.Where(f => f.Index >= 0)) AddToOffset(follow, manual[follow.Index] - shown[follow.Index]);
        shown = ManualValue(entry, group); foreach (var follow in entry.Data.Follows.Where(f => f.Index >= 0)) manual[follow.Index] = shown[follow.Index];
        return manual;
    }
    /// <summary>The same for one value given by its property path. False: it follows nothing.</summary>
    bool MoveFollowed(string id, string path, double value)
    {
        if (FollowOn(id, path) is not { } follow || _entries.First(e => e.Data.Id == id) is not { } entry) return false;
        AddToOffset(follow, (float)value - ManualValue(entry, "Position")[follow.Index]); return true;
    }
    // A place read back from the picture differs by a few bits; that is no movement.
    static void AddToOffset(PointFollowData follow, float moved) { if (Math.Abs(moved) > 1e-5f) follow.Offset = Math.Round(follow.Offset + moved, 6); }

    /// <summary>After the object got another parent: the same place, so another offset.</summary>
    void KeepFollowedPlace(Entry entry)
    {
        foreach (var follow in entry.Data.Follows.Where(f => f.Index >= 0)) if (PointInWorld(follow) is { } point) follow.Offset = Math.Round(StoredPosition(entry.Data)[follow.Index] - (double)InSpaceOf(entry, point)[follow.Index], 6);
    }

    /// <summary>Ends following; the object stays where it is at the playhead.</summary>
    void KeepWithoutFollowing(Entry entry, Func<PointFollowData, bool> which)
    {
        var place = FieldValue(entry, "Position");
        foreach (var follow in entry.Data.Follows.Where(which).ToList()) { entry.Data.Follows.Remove(follow); if (follow.Index >= 0) StorePosition(entry.Data, follow.Index, place[follow.Index]); }
    }

    /// <summary>Where an object that follows a point stands at the playhead: in its parent, and in the world for one that loses the parent too.</summary>
    readonly record struct FollowedPlace(string ParentId, Vector3 Own, Vector3 World)
    {
        public float On(ObjectData item, int axis) => ((item.Parent?.TargetId ?? "") == ParentId ? Own : World)[axis];
    }
    Dictionary<string, FollowedPlace> FollowedNow() => _entries.Where(e => e.Data.Follows.Count > 0).ToDictionary(e => e.Data.Id, e => new FollowedPlace(e.Data.Parent?.TargetId ?? "", FieldValue(e, "Position"), e.Node.GlobalPosition), StringComparer.Ordinal);

    // ---- In a document ----

    static void StorePosition(ObjectData item, int axis, float value)
    {
        if (item.Parent != null) { item.Position[axis] += value - item.Parent.OffsetPosition[axis]; item.Parent.OffsetPosition[axis] = value; }
        else if (item.Path.Enabled) item.PathOffset[axis] = value;
        else item.Position[axis] = value;
    }

    /// <summary>Position without the parts that follow a point.</summary>
    static float[] OwnPosition(ObjectData item, float[] position) { var own = position.ToArray(); foreach (var follow in item.Follows) if (follow.Index >= 0) own[follow.Index] = 0; return own; }

    /// <summary>What a followed part of a position is without keys. Null when that depends on the time or the point is gone.</summary>
    float? StoredFollowed(ProjectData doc, ObjectData item, PointFollowData follow, Dictionary<string, (Transform3D Place, Vector3 Scale)>? known = null)
    {
        known ??= new(StringComparer.Ordinal);
        if (follow.Index < 0 || item.Attachments.Count > 0 || item.Parent is { BoneName.Length: > 0 } || item.Parent == null && item.Path.Enabled || doc.Objects.FirstOrDefault(o => o.Id == follow.SourceId) is not { } source || ParametricShapes.Point(source.Shape, follow.Point) is not { } point) return null;
        var (place, scale) = StoredWorld(doc, source, known); var world = place * (new Vector3((float)point[0], (float)point[1], (float)point[2]) * scale);
        if (item.Parent is { } held && doc.Objects.FirstOrDefault(o => o.Id == held.TargetId) is { } parent) { var (anchor, size) = StoredWorld(doc, parent, known); world = Divided(held.InheritRotation ? anchor.AffineInverse() * world : world - anchor.Origin, size); }
        return (float)(world[follow.Index] + follow.Offset);
    }

    void KeepFollowedPlace(ProjectData doc, ObjectData item)
    {
        foreach (var follow in item.Follows) if (StoredFollowed(doc, item, follow) is { } value) follow.Offset = Math.Round(follow.Offset + StoredPosition(item)[follow.Index] - value, 6);
    }

    /// <summary>
    /// Writes the followed places into the stored positions, so the document says where things stand. A point that no longer
    /// exists is followed no more when a list for these is given; the object keeps the place it had at the playhead.
    /// </summary>
    ProjectData SettleFollows(ProjectData doc, List<(ObjectData Item, PointFollowData Follow)>? lost = null, IReadOnlyDictionary<string, FollowedPlace>? places = null)
    {
        if (doc.Objects.All(o => o.Follows.Count == 0)) return doc;
        var known = new Dictionary<string, (Transform3D, Vector3)>(StringComparer.Ordinal);
        foreach (var item in doc.Objects.Where(o => o.Follows.Count > 0))
            foreach (var follow in item.Follows.ToList())
                if (lost != null && doc.Objects.FirstOrDefault(o => o.Id == follow.SourceId)?.Shape == null) { EndFollow(item, follow, places); lost.Add((item, follow)); }
                else if (StoredFollowed(doc, item, follow, known) is { } value) StorePosition(item, follow.Index, value);
        return doc;
    }

    /// <summary>Stored positions know nothing of keys, so the place comes from the shown scene.</summary>
    static void EndFollow(ObjectData item, PointFollowData follow, IReadOnlyDictionary<string, FollowedPlace>? places)
    {
        item.Follows.Remove(follow); if (follow.Index >= 0 && places?.TryGetValue(item.Id, out var place) == true) StorePosition(item, follow.Index, place.On(item, follow.Index));
    }

    /// <summary>Whether an object stands where it does because of another one, through parents, hand-overs and followed points.</summary>
    static bool Depends(IReadOnlyList<ObjectData> all, string id, string on, bool throughPoint = false)
    {
        if (throughPoint && all.All(o => o.Follows.Count == 0)) return false;
        var seen = new HashSet<(string, bool)>(); var next = new Stack<(string Id, bool Point)>(); next.Push((id, false));
        while (next.Count > 0)
        {
            var (current, point) = next.Pop(); if (current == on && (point || !throughPoint)) return true;
            if (!seen.Add((current, point)) || all.FirstOrDefault(o => o.Id == current) is not { } item) continue;
            foreach (string holder in item.Attachments.Count > 0 ? item.Attachments.Select(k => k.TargetId) : new[] { item.Parent?.TargetId ?? "" }) if (holder != "") next.Push((holder, point));
            foreach (var follow in item.Follows) next.Push((follow.SourceId, true));
        }
        return false;
    }

    /// <summary>Axes of the position that have keys, or another value in a state.</summary>
    static List<string> KeyedPositionAxes(ProjectData doc, ObjectData item)
        => Enumerable.Range(0, 3).Where(a => item.PropertyAnimation.Channels.TryGetValue("Transform.Position." + "XYZ"[a], out var curve) && curve.Keys.Count > 0
            || item.TransformAnimation.Position.Any(k => k.Value.Length == 3 && k.Value[a] != 0) || doc.StateChanges.Any(c => c.TargetId == item.Id && c.Values.ContainsKey("Transform.Position." + "XYZ"[a]))).Select(a => "XYZ"[a].ToString()).ToList();

    static string PointName(ProjectData doc, PointFollowData follow)
    {
        var source = doc.Objects.FirstOrDefault(o => o.Id == follow.SourceId);
        return (source?.Name ?? "a missing object") + " · " + (ParametricShapes.Points(source?.Shape).FirstOrDefault(p => p.Key == follow.Point)?.Label ?? follow.Point);
    }

    /// <summary>What following a point would replace. Empty when nothing.</summary>
    static string FollowReplaces(ProjectData doc, ObjectData item, PointFollowData wanted)
    {
        var parts = new List<string>();
        if (FollowOn(item, wanted.Index) is { } other && !other.SamePoint(wanted)) parts.Add("already follows " + PointName(doc, other));
        if (KeyedPositionAxes(doc, item).Contains(wanted.Axis)) parts.Add("has keys or a value in a state");
        return parts.Count == 0 ? "" : $"Position {wanted.Axis} of {item.Name} {string.Join(" and ", parts)}.";
    }

    /// <summary>
    /// Lets an object follow a point. Without an offset it stays where it is at the playhead, or keeps the offset it follows the
    /// same point with. The scene has to show the document then; see <see cref="NeedsShownScene"/>.
    /// </summary>
    void StageFollow(ProjectData doc, ObjectData item, PointFollowData wanted, double? offset, bool overwrite)
    {
        var source = doc.Objects.FirstOrDefault(o => o.Id == wanted.SourceId) ?? throw new ArgumentException("Unknown object to follow: " + wanted.SourceId);
        if (wanted.Index < 0) throw new ArgumentException("The axis is X, Y or Z.");
        if (ParametricShapes.Point(source.Shape, wanted.Point) == null)
            throw new ArgumentException(ParametricShapes.Points(source.Shape) is { Count: > 0 } points ? $"{source.Name} has no point {wanted.Point}. It has: {string.Join(", ", points.Select(p => p.Key))}." : source.Name + " has no named points. Shapes with editable values have them, for example a dome.");
        if (Depends(doc.Objects, source.Id, item.Id)) throw new ArgumentException($"{item.Name} cannot follow {source.Name}: {(item == source ? "it is the same object" : source.Name + " depends on " + item.Name)}, so they would move each other in a circle. Nothing changed.");
        if (!overwrite && FollowReplaces(doc, item, wanted) is { Length: > 0 } conflict) throw new ArgumentException(conflict + " Give overwrite: true to replace that.");
        if (offset is { } number && !double.IsFinite(number)) throw new ArgumentException("The offset must be a number.");
        var before = FollowOn(item, wanted.Index);
        if (offset == null) offset = before?.SamePoint(wanted) == true ? before.Offset
            : _entries.FirstOrDefault(e => e.Data.Id == item.Id) is { } live && PointInWorld(wanted) is { } point ? Math.Round(PlaceNow(live)[wanted.Index] - (double)InSpaceOf(live, point)[wanted.Index], 6) : 0;
        item.Follows.RemoveAll(f => f.Index == wanted.Index);
        if (KeyedPositionAxes(doc, item).Contains(wanted.Axis))
        {
            item.PropertyAnimation.Channels.Remove("Transform.Position." + wanted.Axis); foreach (var key in item.TransformAnimation.Position.Where(k => k.Value.Length == 3)) key.Value[wanted.Index] = 0;
            foreach (var change in doc.StateChanges.Where(c => c.TargetId == item.Id)) change.Values.Remove("Transform.Position." + wanted.Axis);
        }
        wanted.Offset = offset.Value; item.Follows.Add(wanted); item.Follows.Sort((a, b) => a.Index - b.Index);
        SettleFollows(doc);
    }

    // ---- Operations ----

    static string FollowAxis(JsonObject op, bool all) => op["axis"]?.GetValue<string>()?.Trim().ToUpperInvariant() is { Length: > 0 } axis ? "XYZ".Contains(axis) && axis.Length == 1 ? axis : throw new ArgumentException("The axis is X, Y or Z.") : all ? "" : "Y";

    /// <summary>Whether an operation keeps something where it stands now, which only the shown scene can tell: keys, paths, bones and states count.</summary>
    static bool NeedsShownScene(ProjectData doc, string kind, string id, JsonObject op)
    {
        if (kind == "follow_point") return !op.ContainsKey("offset");
        if (kind is not ("unfollow_point" or "remove_item" or "replace_model")) return false;
        bool Changes(string source) => kind == "unfollow_point" || source == id || kind == "replace_model" && (op["scope"]?.GetValue<string>() != "this" || op["alsoIds"] is JsonArray others && others.Any(o => o?.GetValue<string>() == source));
        return doc.Objects.Any(o => o.Follows.Any(f => Changes(f.SourceId)));
    }

    /// <returns>What stopped following, for the answer.</returns>
    JsonObject? StageFollowOperation(ProjectData doc, string kind, string id, JsonObject op, IReadOnlyDictionary<string, FollowedPlace>? places)
    {
        var item = doc.Objects.FirstOrDefault(o => o.Id == id) ?? throw new ArgumentException(doc.Cameras.Any(c => c.Id == id) ? "A camera does not follow points of shapes. Aim it with Look at or Follow of the camera instead." : "Unknown object: " + id);
        string axis = FollowAxis(op, kind == "unfollow_point");
        if (kind == "unfollow_point") { var ended = item.Follows.Where(f => axis == "" || f.Axis == axis).ToList(); foreach (var follow in ended) EndFollow(item, follow, places); return ended.Count == 0 ? null : DescribeLostFollows(kind, id, ended.Select(f => (item, f)).ToList(), places); }
        StageFollow(doc, item, new() { Axis = axis, SourceId = McpText(op, "sourceId"), Point = op["point"]?.GetValue<string>() is { Length: > 0 } point ? point : "top" }, op.ContainsKey("offset") ? McpNumber(op, "offset") : null, op["overwrite"]?.GetValue<bool>() ?? false); return null;
    }

    /// <summary>Follows that ended, for the answer of an operation.</summary>
    static JsonObject DescribeLostFollows(string kind, string id, List<(ObjectData Item, PointFollowData Follow)> lost, IReadOnlyDictionary<string, FollowedPlace>? places) => new()
    {
        ["op"] = kind, ["id"] = id, ["disconnected"] = new JsonArray(lost.Select(l => (JsonNode)new JsonObject { ["id"] = l.Item.Id, ["name"] = l.Item.Name, ["axis"] = l.Follow.Axis, ["sourceId"] = l.Follow.SourceId, ["point"] = l.Follow.Point, ["keeps"] = l.Follow.Index < 0 ? null : places?.TryGetValue(l.Item.Id, out var place) == true ? place.On(l.Item, l.Follow.Index) : StoredPosition(l.Item)[l.Follow.Index] }).ToArray()),
        ["note"] = (kind == "unfollow_point" ? "" : "The point these followed is gone. ") + "They stay where they were at the current time."
    };

    object? DescribeFollows(Entry entry) => entry.Data.Follows.Count == 0 ? null
        : entry.Data.Follows.Select(f => new { axis = f.Axis, sourceId = f.SourceId, point = f.Point, offset = f.Offset, value = f.Index < 0 ? (float?)null : PlaceNow(entry)[f.Index] });

    // ---- In Properties ----

    VBoxContainer? _followBox, _followRows, _followNew; Button? _followHeader, _followConnect; OptionButton? _followAxis, _followSource, _followPoint; CheckButton? _followKeep;
    ConfirmationDialog? _followDialog; Action? _followConfirmed; bool _followExpanded; string _followShown = "";

    void BuildFollowInspector()
    {
        _followBox = new VBoxContainer(); _followBox.AddThemeConstantOverride("separation", 4);
        _followHeader = Button("▸ Follow a point", () => { _followExpanded = !_followExpanded; UpdateFollowInspector(); }, true); _followHeader.Alignment = HorizontalAlignment.Left; _followHeader.ClipText = true;
        _followHeader.AddThemeFontSizeOverride("font_size", 11); _followHeader.AddThemeStyleboxOverride("normal", CompactStyle(new Color("24232b"), 6, 4)); _followHeader.TooltipText = "Takes one part of the position from a point of another object, for example the height of a finial from the top of a dome."; _followBox.AddChild(_followHeader);
        _followRows = new VBoxContainer(); _followRows.AddThemeConstantOverride("separation", 3); _followBox.AddChild(_followRows);
        _followNew = new VBoxContainer(); _followNew.AddThemeConstantOverride("separation", 3); _followBox.AddChild(_followNew);
        OptionButton Choice(string label, string tip) { var choice = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill, FitToLongestItem = false, ClipText = true, TooltipText = tip }; var name = Text(label, 11, true); name.CustomMinimumSize = new Vector2(70, 0); _followNew!.AddChild(Row(name, choice)); return choice; }
        _followAxis = Choice("Value", "The part of the position that follows."); foreach (string axis in new[] { "X", "Y", "Z" }) _followAxis.AddItem("Position " + axis); _followAxis.Select(1);
        _followSource = Choice("Source", "Objects with named points. A dome has its top."); _followSource.ItemSelected += _ => { if (!_refreshing) UpdateFollowPoints(); };
        _followPoint = Choice("Point", "The place on the source. It keeps its meaning when the shape changes.");
        _followKeep = new CheckButton { Text = "Keep the present position", ButtonPressed = true, TooltipText = "On: the offset is worked out so nothing moves. Off: the object goes to the point, with offset 0." }; _followNew.AddChild(_followKeep);
        _followConnect = Button("Follow", () => FollowChosenPoint()); _followNew.AddChild(_followConnect);
        _inspector.AddChild(_followBox);
        // Right under the transform, where the driven value is.
        Node above = _fields["Scale2"]; while (above.GetParent() != _inspector) above = above.GetParent(); _inspector.MoveChild(_followBox, above.GetIndex() + 1);
    }

    void UpdateFollowPoints()
    {
        _followPoint!.Clear(); var source = _followSource!.Selected >= 0 ? _entries.FirstOrDefault(e => e.Data.Id == _followSource.GetItemMetadata(_followSource.Selected).AsString()) : null;
        foreach (var point in ParametricShapes.Points(source?.Data.Shape)) { _followPoint.AddItem(point.Label); _followPoint.SetItemMetadata(_followPoint.ItemCount - 1, point.Key); }
        _followConnect!.Disabled = _followPoint.ItemCount == 0;
    }

    void UpdateFollowInspector()
    {
        if (_followBox == null) return;
        var entry = _selectedCamera == null && _multiSelectedIds.Count < 2 ? _selected : null; var all = _entries.Select(e => e.Data).ToList();
        var sources = entry == null ? new() : all.Where(o => o.Id != entry.Data.Id && ParametricShapes.Points(o.Shape).Count > 0).ToList();
        _followBox.Visible = entry != null && _inspectorSection == "Object" && (entry.Data.Follows.Count > 0 || sources.Count > 0); if (!_followBox.Visible) { _followShown = ""; return; }
        bool before = _refreshing; _refreshing = true;
        try
        {
            var follows = entry!.Data.Follows; var doc = new ProjectData { Objects = all };
            _followHeader!.Text = (_followExpanded ? "▾ " : "▸ ") + "Follow a point" + (follows.Count == 0 ? "" : " · " + string.Join(", ", follows.Select(f => f.Axis + ": " + PointName(doc, f)))); _followNew!.Visible = _followExpanded;
            // The rows stay while an offset is being dragged.
            string shown = entry.Data.Id + string.Join("|", follows.Select(f => f.Axis + PointName(doc, f)));
            if (shown != _followShown)
            {
                _followShown = shown; foreach (var row in _followRows!.GetChildren()) { _followRows.RemoveChild(row); row.QueueFree(); }
                foreach (var follow in follows)
                {
                    string axis = follow.Axis; bool there = ParametricShapes.Point(all.FirstOrDefault(o => o.Id == follow.SourceId)?.Shape, follow.Point) != null;
                    var label = Text($"Position {axis} follows {PointName(doc, follow)}" + (there ? "" : ". The point is not there; the last position stays."), 11, true); label.AutowrapMode = TextServer.AutowrapMode.WordSmart; label.CustomMinimumSize = new Vector2(180, 0); _followRows.AddChild(label);
                    var offset = Spin(-1000, 1000, .001, follow.Offset, true); offset.Suffix = "m"; offset.TooltipText = "Added to the point along " + axis + "."; offset.Name = "Offset" + axis; if (offset is PrecisionSpinBox precise) { precise.ArrowStep = .01; precise.DragUnitsPerPixel = .01; }
                    offset.ValueChanged += value => { if (!_refreshing) ChangeFollowOffset(axis, value); };
                    var off = Button("Disconnect", () => StopFollowing(axis)); off.TooltipText = "The object stays where it is now."; _followRows.AddChild(Row(Text("Offset", 11, true), offset, off));
                }
            }
            RefreshFollowOffsets();
            string chosen = _followSource!.Selected >= 0 ? _followSource.GetItemMetadata(_followSource.Selected).AsString() : ""; _followSource.Clear(); int pick = -1;
            foreach (var source in sources)
            {
                int index = _followSource.ItemCount; bool circle = Depends(all, source.Id, entry.Data.Id); _followSource.AddItem(source.Name + (circle ? " (depends on this object)" : "")); _followSource.SetItemMetadata(index, source.Id); _followSource.SetItemDisabled(index, circle);
                if (!circle && (pick < 0 || source.Id == chosen)) pick = index;
            }
            _followSource.Select(pick); UpdateFollowPoints();
        }
        finally { _refreshing = before; }
    }

    /// <summary>The offsets move along while the object is moved by hand.</summary>
    void RefreshFollowOffsets()
    {
        if (_followShown == "" || _selected == null) return; bool before = _refreshing; _refreshing = true;
        foreach (var follow in _selected.Data.Follows) if (_followRows!.FindChild("Offset" + follow.Axis, true, false) is SpinBox field) field.Value = follow.Offset;
        _refreshing = before;
    }
    /// <summary>A followed value has its own color among the fields of the transform.</summary>
    void ColorFollowedFields()
    {
        var follows = _selectedCamera == null && _multiSelectedIds.Count < 2 ? _selected?.Data.Follows : null;
        for (int axis = 0; axis < 3; axis++)
        {
            var text = _fields["Position" + axis].GetLineEdit(); bool driven = follows?.Any(f => f.Index == axis) == true; if (driven == text.HasThemeColorOverride("font_color")) continue;
            if (driven) text.AddThemeColorOverride("font_color", new Color("7fd0c4")); else text.RemoveThemeColorOverride("font_color");
        }
    }

    void FollowChosenPoint(bool overwrite = false)
    {
        if (OperationRunning() || _selected is not { } entry || _followSource!.Selected < 0 || _followPoint!.Selected < 0) return;
        var wanted = new PointFollowData { Axis = "XYZ"[_followAxis!.Selected].ToString(), SourceId = _followSource.GetItemMetadata(_followSource.Selected).AsString(), Point = _followPoint.GetItemMetadata(_followPoint.Selected).AsString() };
        try
        {
            var doc = Snapshot(); var item = doc.Objects.First(o => o.Id == entry.Data.Id);
            if (!overwrite && FollowReplaces(doc, item, wanted) is { Length: > 0 } conflict)
            {
                AskAboutFollowing("Follow a point", conflict + $"\n\nFollowing {PointName(doc, wanted)} replaces that.", "Replace and follow", () => FollowChosenPoint(true)); return;
            }
            // Measured at the playhead, so nothing jumps there.
            double offset = _followKeep!.ButtonPressed && PointInWorld(wanted) is { } point ? Math.Round(PlaceNow(entry)[wanted.Index] - (double)InSpaceOf(entry, point)[wanted.Index], 6) : 0;
            StageFollow(doc, item, wanted, offset, true); ReplaceDocument(doc); _followExpanded = false; UpdateFollowInspector();
            Status($"Position {wanted.Axis} of {item.Name} follows {PointName(doc, wanted)}, offset {offset.ToString("0.###", CultureInfo.InvariantCulture)} m.");
        }
        catch (ArgumentException error) { Status(error.Message); }
    }

    void ChangeFollowOffset(string axis, double offset)
    {
        if (_selected is not { } entry || entry.Data.Follows.FirstOrDefault(f => f.Axis == axis) is not { } follow || follow.Offset == offset) return;
        PushUndo(); follow.Offset = offset; SetTime(_time); UpdateTransformFields(); UpdateBuiltInspector(); RefreshProjectDirtyState();
    }

    void StopFollowing(string axis)
    {
        if (OperationRunning() || _selected is not { } entry) return;
        PushUndo(); KeepWithoutFollowing(entry, f => f.Axis == axis); SetTime(_time); UpdateTransformFields(); UpdateFollowInspector(); UpdateBuiltInspector(); RefreshProjectDirtyState();
        Status($"Position {axis} of {entry.Data.Name} is its own again. It stays where it was.");
    }

    /// <summary>Objects that follow a point of one of these and are not among them.</summary>
    List<Entry> FollowersOf(IReadOnlyCollection<string> ids) => _entries.Where(e => !ids.Contains(e.Data.Id) && e.Data.Follows.Any(f => ids.Contains(f.SourceId))).ToList();
    string DescribeFollowers(IReadOnlyCollection<string> ids)
    {
        var doc = new ProjectData { Objects = _entries.Select(e => e.Data).ToList() };
        return string.Join("\n", FollowersOf(ids).SelectMany(e => e.Data.Follows.Where(f => ids.Contains(f.SourceId)).Select(f => $"Position {f.Axis} of {e.Data.Name} follows {PointName(doc, f)}.")));
    }
    void AskAboutFollowing(string title, string text, string button, Action confirmed)
    {
        if (_followDialog == null)
        {
            _followDialog = new ConfirmationDialog { Exclusive = true, MinSize = new Vector2I(420, 0) }; _followDialog.DialogAutowrap = true;
            _followDialog.Confirmed += () => { var run = _followConfirmed; _followConfirmed = null; run?.Invoke(); }; _followDialog.Canceled += () => _followConfirmed = null; AddChild(_followDialog);
        }
        _followDialog.Title = title; _followDialog.DialogText = text; _followDialog.OkButtonText = button; _followConfirmed = confirmed; _followDialog.ResetSize(); _followDialog.PopupCentered();
    }
}
