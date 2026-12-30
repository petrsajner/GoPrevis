using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace GoPrevis;

/// <summary>Groups, copies and editable shapes written into a document, and what a script wrote as opposed to what a person changed.</summary>
public partial class GoPrevisApp
{
    // ---- Place inside a group ----

    static float[] StoredPosition(ObjectData item) => item.Parent?.OffsetPosition ?? item.Position;
    static float[] StoredRotation(ObjectData item) => item.Parent?.OffsetRotation ?? item.Rotation;

    /// <summary>Position and rotation in the parent, or in the world without one. Empty leaves the stored value.</summary>
    static void PlaceStored(ObjectData item, float[] position, float[] rotation)
    {
        // The keys of an object in a group are differences from its stored values, so only the place in the group moves.
        bool keyed = item.Parent != null && (item.TransformAnimation.Position.Count + item.TransformAnimation.Rotation.Count > 0 || item.PropertyAnimation.Channels.Keys.Any(k => k.StartsWith("Transform.", StringComparison.Ordinal)));
        if (position.Length == 3) { if (item.Parent != null) item.Parent.OffsetPosition = position.ToArray(); if (!keyed) item.Position = position.ToArray(); }
        if (rotation.Length == 3) { if (item.Parent != null) item.Parent.OffsetRotation = rotation.ToArray(); if (!keyed) item.Rotation = rotation.ToArray(); }
    }

    /// <summary>Where stored values put an object, without keys. A part of a rig stands where it is now.</summary>
    (Transform3D Place, Vector3 Scale) StoredWorld(ProjectData doc, ObjectData item, Dictionary<string, (Transform3D Place, Vector3 Scale)>? known = null)
    {
        known ??= new(StringComparer.Ordinal); if (known.TryGetValue(item.Id, out var found)) return found;
        var own = new Transform3D(Basis.FromEuler(Vector(StoredRotation(item)) * Mathf.Pi / 180f), Vector(StoredPosition(item))); known[item.Id] = (own, Vector(item.Scale));
        foreach (var follow in item.Follows) if (StoredFollowed(doc, item, follow, known) is { } value) own.Origin[follow.Index] = value;
        return known[item.Id] = StoredWorld(doc, item, own, known);
    }
    (Transform3D Place, Vector3 Scale) StoredWorld(ProjectData doc, ObjectData item, Transform3D own, Dictionary<string, (Transform3D Place, Vector3 Scale)> known)
    {
        var scale = Vector(item.Scale); if (item.Parent == null) return (own, scale);
        if (item.Parent.BoneName != "") return _entries.FirstOrDefault(e => e.Data.Id == item.Id) is { } live ? (new Transform3D(live.Node.GlobalBasis.Orthonormalized(), live.Node.GlobalPosition), live.Node.GlobalBasis.Scale) : (own, scale);
        if (doc.Objects.FirstOrDefault(o => o.Id == item.Parent.TargetId) is not { } parent) return (own, scale);
        var (place, size) = StoredWorld(doc, parent, known);
        return (item.Parent.InheritRotation ? place * new Transform3D(own.Basis, own.Origin * size) : new Transform3D(own.Basis, place.Origin + own.Origin * size), scale * size);
    }

    /// <summary>Whether keys, a path, a hand-over, a bone or a state take part in where an object stands. Stored values do not tell that place.</summary>
    static bool MovesInTime(ProjectData doc, string id)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal); var next = new Stack<string>(); next.Push(id);
        while (next.Count > 0)
        {
            string current = next.Pop(); if (!seen.Add(current) || doc.Objects.FirstOrDefault(o => o.Id == current) is not { } item) continue;
            if (item.Path.Enabled || item.Attachments.Count > 0 || item.Parent is { BoneName.Length: > 0 } || item.TransformAnimation.Position.Count + item.TransformAnimation.Rotation.Count + item.TransformAnimation.Scale.Count > 0
                || item.PropertyAnimation.Channels.Any(c => c.Key.StartsWith("Transform.", StringComparison.Ordinal) && c.Value.Keys.Count > 0)
                || doc.StateChanges.Any(c => c.TargetId == item.Id && c.Values.Keys.Any(k => k.StartsWith("Transform.", StringComparison.Ordinal)))) return true;
            if (item.Parent != null) next.Push(item.Parent.TargetId); foreach (var follow in item.Follows) next.Push(follow.SourceId);
        }
        return false;
    }

    /// <summary>The object whose shown place counts when an operation puts one under another parent and something moves in time. Null: stored values say it.</summary>
    static string? StandsLike(ProjectData doc, string kind, string id, JsonObject op)
    {
        if (op["parent"]?.GetValue<string>() is not { } parent || kind is not ("set_item" or "copy_object") || kind == "copy_object" && op.ContainsKey("position")) return null;
        string like = kind == "copy_object" ? op["sourceId"]?.GetValue<string>() ?? "" : id;
        if (doc.Objects.FirstOrDefault(o => o.Id == like) is not { Attachments.Count: 0 } item || parent == (item.Parent?.TargetId ?? "") && item.Parent?.BoneName is null or "") return null;
        return MovesInTime(doc, like) || MovesInTime(doc, parent) ? like : null;
    }

    /// <summary>Puts an object under a parent, or into the world, where the shown one stands at the playhead. Its own motion goes on from there.</summary>
    void StandIn(ProjectData doc, ObjectData item, string parentId, Entry shown)
    {
        var place = shown.Node.GlobalPosition; var points = item.Follows.Where(f => f.Index >= 0 && PointInWorld(f) != null).Select(f => (Follow: f, World: PointInWorld(f)!.Value)).ToList();
        if (parentId == "") { StandFree(item, doc.StateChanges, FreePlaceNow(shown)); foreach (var (follow, world) in points) follow.Offset = Math.Round(place[follow.Index] - (double)world[follow.Index], 6); return; }
        var target = _entries.First(e => e.Data.Id == parentId); var anchor = ParentAnchorTransform(target, ""); var size = target.Node.GlobalBasis.Scale; var into = anchor.AffineInverse();
        var local = into * new Transform3D(shown.Node.GlobalBasis.Orthonormalized(), place); var stands = Divided(local.Origin, size);
        // Keys and states of an object with a parent are differences from its stored values.
        Vector3 moved = AnimatedObjectManual(shown, "Position", _time) - Vector(shown.Data.Position), turned = AnimatedObjectManual(shown, "Rotation", _time) - Vector(shown.Data.Rotation);
        var turn = (local.Basis.Orthonormalized() * Basis.FromEuler(turned * Mathf.Pi / 180f).Inverse()).Orthonormalized().GetEuler() * 180f / Mathf.Pi;
        item.Parent = new() { TargetId = parentId };
        if (moved == Vector3.Zero && turned == Vector3.Zero) PlaceStored(item, Array3(stands), Array3(turn));
        else { item.Parent.OffsetPosition = Array3(stands - moved); item.Parent.OffsetRotation = Array3(turn); }
        ShiftOwn(item, doc.StateChanges.Where(c => c.TargetId == item.Id && c.Part == "").ToList(), "Scale", item.Scale, Divided(Divided(shown.Node.GlobalBasis.Scale, size), AnimatedObjectManual(shown, "Scale", _time)));
        foreach (var (follow, world) in points) follow.Offset = Math.Round(stands[follow.Index] - (double)Divided(into * world, size)[follow.Index], 6);
    }

    /// <summary>Puts an object under a parent, or into the world, where it stands now.</summary>
    /// <param name="shown">The object in the shown scene when something moves in time; see <see cref="StandsLike"/>.</param>
    void StageParent(ProjectData doc, ObjectData item, string parentId, bool stay = true, Entry? shown = null)
    {
        if (parentId == (item.Parent?.TargetId ?? "") && item.Parent?.BoneName is null or "") return;
        if (parentId == "" && shown != null) { StandIn(doc, item, "", shown); return; }
        var (place, scale) = StoredWorld(doc, item);
        if (parentId == "") { item.Parent = null; item.Position = Array3(place.Origin); item.Rotation = Array3(place.Basis.GetEuler() * 180f / Mathf.Pi); item.Scale = Array3(scale); KeepFollowedPlace(doc, item); return; }
        var parent = doc.Objects.FirstOrDefault(o => o.Id == parentId) ?? throw new ArgumentException(doc.Cameras.Any(c => c.Id == parentId) ? "A camera cannot be a parent: " + parentId : "Unknown parent: " + parentId + ". Create it first.");
        for (var above = parent; above != null; above = above.Parent == null ? null : doc.Objects.FirstOrDefault(o => o.Id == above.Parent.TargetId))
            if (above == item) throw new ArgumentException($"{item.Name} cannot belong to {parent.Name}, which belongs to it.");
        if (Depends(doc.Objects, parentId, item.Id, throughPoint: true)) throw new ArgumentException($"{item.Name} cannot belong to {parent.Name}, which follows it.");
        if (!stay) { item.Parent = new() { TargetId = parentId, OffsetPosition = item.Position.ToArray(), OffsetRotation = item.Rotation.ToArray() }; return; }
        if (shown != null) { StandIn(doc, item, parentId, shown); return; }
        var (anchor, size) = StoredWorld(doc, parent); var local = anchor.AffineInverse() * place;
        item.Parent = new() { TargetId = parentId }; PlaceStored(item, Array3(Divided(local.Origin, size)), Array3(local.Basis.Orthonormalized().GetEuler() * 180f / Mathf.Pi)); item.Scale = Array3(Divided(scale, size)); KeepFollowedPlace(doc, item);
    }

    // ---- Operations ----

    void StageGroupOperation(ProjectData doc, string kind, string id, JsonObject op)
    {
        float[] VectorOf(string key, float[] otherwise) { var given = op[key]?.Deserialize<float[]>() ?? Array.Empty<float>(); AiVector(given, char.ToUpperInvariant(key[0]) + key[1..], scale: key == "scale"); return given.Length == 3 ? given : otherwise; }
        string name = op["name"]?.GetValue<string>() ?? "";
        if (kind == "copy_object") { StageCopy(doc, id, op, VectorOf); return; }
        ObjectData item;
        if (kind == "create_group") item = new ObjectData { Id = id, Kind = "null" };
        else
        {
            var shape = ParametricShapes.With(McpText(op, "type"), null, ShapeValues(op)); item = AgentBuildMesh(id, name, ParametricShapes.Build(shape)); item.Shape = shape;
        }
        item.Name = name != "" ? name : id; item.Position = VectorOf("position", new float[3]); item.Rotation = VectorOf("rotation", new float[3]); item.Scale = VectorOf("scale", new[] { 1f, 1f, 1f });
        if (VectorOf("color", Array.Empty<float>()) is { Length: 3 } color) item.Appearance = new() { ColorOverride = color };
        doc.Objects.Add(item);
    }

    void StageCopy(ProjectData doc, string id, JsonObject op, Func<string, float[], float[]> vector)
    {
        var source = doc.Objects.FirstOrDefault(o => o.Id == McpText(op, "sourceId")) ?? throw new ArgumentException("Unknown object to copy: " + McpText(op, "sourceId"));
        var copies = CopyWithContents(doc.Objects, source, (old, root) =>
        {
            if (root) return id;
            string wanted = id + "." + (old.StartsWith(source.Id + ".", StringComparison.Ordinal) ? old[(source.Id.Length + 1)..] : old);
            return wanted.Length > 96 || doc.Objects.Any(o => o.Id == wanted) || doc.Cameras.Any(c => c.Id == wanted) ? Guid.NewGuid().ToString("N") : wanted;
        });
        var copy = copies[0]; if (op["name"]?.GetValue<string>() is { Length: > 0 } name) copy.Name = name;
        PlaceStored(copy, vector("position", Array.Empty<float>()), vector("rotation", Array.Empty<float>())); copy.Scale = vector("scale", copy.Scale);
        if (vector("color", Array.Empty<float>()) is { Length: 3 } color) { copy.Appearance ??= new(); copy.Appearance.ColorOverride = color; }
        if (op["linked"]?.GetValue<bool>() == false) foreach (var item in copies) item.OwnModel = true;
        doc.Objects.AddRange(copies);
    }

    /// <summary>An object, and for a group everything in it. What refers to a copied object refers to its copy.</summary>
    static List<ObjectData> CopyWithContents(IReadOnlyList<ObjectData> all, ObjectData source, Func<string, bool, string> newId)
    {
        var originals = new List<ObjectData> { source };
        if (IsNullHelperKind(source.Kind)) originals.AddRange(GroupContents(all, source.Id).Select(id => all.First(o => o.Id == id)));
        var ids = originals.ToDictionary(o => o.Id, o => newId(o.Id, o == source), StringComparer.Ordinal); string Copied(string id) => ids.GetValueOrDefault(id, id);
        return originals.Select(original =>
        {
            var copy = JsonSerializer.Deserialize<ObjectData>(JsonSerializer.Serialize(original))!; copy.Id = ids[original.Id]; copy.Built = null;
            if (copy.Parent != null) copy.Parent.TargetId = Copied(copy.Parent.TargetId);
            foreach (var held in copy.Attachments) held.TargetId = Copied(held.TargetId);
            if (copy.Link != null) { copy.Link.StartTargetId = Copied(copy.Link.StartTargetId); copy.Link.EndTargetId = Copied(copy.Link.EndTargetId); }
            foreach (var follow in copy.Follows) follow.SourceId = Copied(follow.SourceId);
            return copy;
        }).ToList();
    }

    /// <summary>IDs of everything under a group, at any depth.</summary>
    static List<string> GroupContents(IReadOnlyList<ObjectData> all, string id)
    {
        var found = new List<string> { id }; for (int i = 0; i < found.Count; i++) found.AddRange(all.Where(o => o.Parent?.TargetId == found[i] && !found.Contains(o.Id)).Select(o => o.Id));
        found.RemoveAt(0); return found;
    }

    static Dictionary<string, double> ShapeValues(JsonObject op)
    {
        try { return op["shape"]?.Deserialize<Dictionary<string, double>>() ?? new(); }
        catch (JsonException) { throw new ArgumentException("shape holds numbers, for example {\"height\": 2}."); }
    }

    void StageShape(ObjectData item, JsonObject op)
    {
        string type = op["type"]?.GetValue<string>() ?? item.Shape?.Type ?? throw new ArgumentException(item.Name + " is an ordinary model without values. Give a type as well to make it a shape.");
        if (item.Kind != "imported") throw new ArgumentException(item.Name + " cannot become a shape. Make a new object with create_shape.");
        SetShape(item, ParametricShapes.With(type, item.Shape?.Type == type ? item.Shape : null, ShapeValues(op)));
    }
    void SetShape(ObjectData item, ShapeData shape)
    {
        item.ModelPath = AgentBuildMesh(item.Id, item.Name, ParametricShapes.Build(shape)).ModelPath; item.ModelSource = null; item.Shape = shape;
    }

    /// <summary>The parent of a new item, the marks of a script and what the caller should know about the shape.</summary>
    JsonObject? StageGrouping(ProjectData doc, string kind, string id, JsonObject op, Entry? shown = null)
    {
        if (kind != "set_item" && op["parent"]?.GetValue<string>() is { } parent && doc.Objects.FirstOrDefault(o => o.Id == id) is { } item)
        {
            if (kind == "copy_object" && !op.ContainsKey("position")) StageParent(doc, item, parent, true, shown);
            else { item.Parent = null; StageParent(doc, item, parent, false); }
        }
        MarkBuilt(doc, id, op);
        if (kind == "copy_object" && doc.Objects.Where(o => o.Parent?.TargetId == id).Select(o => o.Id).ToArray() is { Length: > 0 } inside)
            return new() { ["op"] = kind, ["id"] = id, ["contains"] = new JsonArray(inside.Select(i => (JsonNode?)i).ToArray()) };
        if (kind == "set_item" && op["position"]?.Deserialize<float[]>() is { Length: 3 } place && doc.Objects.FirstOrDefault(o => o.Id == id) is { Follows.Count: > 0 } following
            && following.Follows.Where(f => StoredFollowed(doc, following, f) is { } value && !BuiltPartData.Same(value, place[f.Index])).ToList() is { Count: > 0 } held)
            return new() { ["op"] = kind, ["id"] = id, ["note"] = string.Join(" ", held.Select(f => $"Position {f.Axis} follows {PointName(doc, f)} and stays with it; follow_point changes the offset.")) };
        if (kind != "create_mesh" || op["geometry"]?.Deserialize<AiMeshGeometry>(AiDirectorClient.Json) is not { } geometry || MeshChecks.Problems(geometry) is not { Count: > 0 } problems) return null;
        return new() { ["op"] = kind, ["id"] = id, ["warnings"] = new JsonArray(problems.Select(p => (JsonNode?)p).ToArray()) };
    }

    static void ForgetBuilt(ProjectData doc, string id, JsonObject op)
    {
        if (op["build"] is JsonObject mark && RootOf(doc.Objects, McpText(mark, "name")) is { Built.Parts: { } parts }) parts.Remove(mark["key"]?.GetValue<string>() ?? "");
    }

    // ---- What a script wrote ----

    static ObjectData? RootOf(IEnumerable<ObjectData> objects, string build) => objects.FirstOrDefault(o => o.Built is { Key: "" } built && built.Build == build && built.ItemId == o.Id);
    static string? ModelContent(ObjectData item) => item.Kind == "imported" && AssetLocator.Exists(item.ModelPath) ? AssetRuntimeCache.ContentKey(item.ModelPath!) : null;

    /// <param name="modelOnly">Only the model is new; the mark holds the values of another object.</param>
    static void MarkBuilt(ProjectData doc, string id, JsonObject op, bool modelOnly = false)
    {
        if (op["build"] is not JsonObject mark) return;
        var item = doc.Objects.FirstOrDefault(o => o.Id == id); var camera = doc.Cameras.FirstOrDefault(c => c.Id == id); if (item == null && camera == null) return;
        string build = mark["name"]!.GetValue<string>(), key = mark["key"]!.GetValue<string>(), kind = op["op"]!.GetValue<string>(); var written = item?.Built ?? camera?.Built;
        if (modelOnly) { if (written == null || written.ItemId != id) return; }
        else if (written == null || written.ItemId != id || written.Build != build || written.Key != key) written = new() { ItemId = id, Build = build, Key = key };
        if (!modelOnly)
        {
            if (op.ContainsKey("name")) written.Name = item?.Name ?? camera!.Name;
            if (op.ContainsKey("position")) written.Position = (item == null ? camera!.Position : StoredPosition(item)).ToArray();
            if (op.ContainsKey("rotation")) written.Rotation = (item == null ? camera!.Rotation : StoredRotation(item)).ToArray();
            if (op.ContainsKey("focalLength")) written.FocalLength = camera?.FocalLength;
            if (item != null)
            {
                if (op.ContainsKey("parent")) written.Parent = item.Parent?.TargetId ?? "";
                if (kind is "follow_point" or "unfollow_point")
                {
                    written.Follows ??= new(); string axis = FollowAxis(op, kind == "unfollow_point"); written.Follows.RemoveAll(f => axis == "" || f.Axis == axis);
                    if (kind == "follow_point") written.Follows.AddRange(item.Follows.Where(f => f.Axis == axis).Select(f => f.Copy()));
                }
                if (op.ContainsKey("scale")) written.Scale = item.Scale.ToArray();
                if (op.ContainsKey("color")) written.Color = item.Appearance?.ColorOverride?.ToArray();
                if (op.ContainsKey("shape") || kind == "create_shape")
                {
                    if (kind == "create_shape" || op.ContainsKey("type")) { written.Shape = new(item.Shape!.Values); written.Model = null; written.Mesh = null; }
                    else foreach (string value in ShapeValues(op).Keys) (written.Shape ??= new())[value] = item.Shape!.Values[value];
                }
            }
        }
        if (item != null && kind is "create_mesh" or "replace_model" or "import_glb" or "add_object" or "extrude_profile" or "copy_geometry" or "copy_object" or "create_image_plane")
        {
            written.Model = ModelContent(item!); written.Mesh = mark["mesh"]?.GetValue<string>(); written.Shape = item!.Shape == null ? null : new(item.Shape.Values); if (item.Shape != null) written.Model = null;
        }
        if (key == "") written.Parts ??= new();
        else if (RootOf(doc.Objects, build)?.Built is { } root) { root.Parts ??= new(); if (!root.Parts.Contains(key)) root.Parts.Add(key); }
        if (item != null) item.Built = written; else camera!.Built = written;
    }

    void MarkSceneBuilt(JsonObject mark, string path, double value)
    {
        if (RootOf(_entries.Select(e => e.Data), McpText(mark, "name"))?.Built is { } root) (root.Scene ??= new())[path] = value;
    }

    /// <summary>Names of the values a person changed since a script wrote them.</summary>
    static List<string> ChangedByHand(ObjectData item)
    {
        var changed = new List<string>(); if (item.Built is not { } built || built.ItemId != item.Id) return changed;
        if (built.Name != null && built.Name != item.Name) changed.Add("name");
        if (built.Parent != null && built.Parent != (item.Parent?.TargetId ?? "")) changed.Add("parent");
        if (built.Position != null && !BuiltPartData.Same(OwnPosition(item, StoredPosition(item)), OwnPosition(item, built.Position))) changed.Add("position");
        changed.AddRange((built.Follows ?? new()).Where(f => item.Follows.FirstOrDefault(n => n.Axis == f.Axis) is not { } now || !now.SamePoint(f) || !BuiltPartData.Same(now.Offset, f.Offset)).Select(f => "follow" + f.Axis));
        if (built.Rotation != null && !BuiltPartData.SameTurn(StoredRotation(item), built.Rotation)) changed.Add("rotation");
        if (built.Scale != null && !BuiltPartData.Same(item.Scale, built.Scale)) changed.Add("scale");
        if (built.Color != null && !BuiltPartData.Same(item.Appearance?.ColorOverride?.Take(3).ToArray(), built.Color)) changed.Add("color");
        if (built.Model != null && built.Model != ModelContent(item) || built.Shape != null && item.Shape == null) changed.Add("shape");
        if (built.Shape != null && item.Shape != null) changed.AddRange(built.Shape.Where(v => !item.Shape.Values.TryGetValue(v.Key, out double now) || !BuiltPartData.Same(now, v.Value)).Select(v => v.Key));
        return changed;
    }
    static List<string> ChangedByHand(CameraTrackData camera)
    {
        var changed = new List<string>(); if (camera.Built is not { } built || built.ItemId != camera.Id) return changed;
        if (built.Name != null && built.Name != camera.Name) changed.Add("name");
        if (built.Position != null && !BuiltPartData.Same(camera.Position, built.Position)) changed.Add("position");
        if (built.Rotation != null && !BuiltPartData.SameTurn(camera.Rotation, built.Rotation)) changed.Add("rotation");
        if (built.FocalLength is { } lens && !BuiltPartData.Same(camera.FocalLength, lens)) changed.Add("focalLength");
        return changed;
    }

    static object? DescribeBuilt(BuiltPartData? built, string id, Func<List<string>> changed) => built == null || built.ItemId != id ? null : new
    {
        build = built.Build, key = built.Key, changed = changed(), name = built.Name, parent = built.Parent, position = built.Position, rotation = built.Rotation, scale = built.Scale, color = built.Color,
        focalLength = built.FocalLength, mesh = built.Mesh, shape = built.Shape, follows = built.Follows is { Count: > 0 } points ? points.Select(f => new { axis = f.Axis, sourceId = f.SourceId, point = f.Point, offset = f.Offset }) : null, parts = built.Parts, scene = built.Scene
    };

    // ---- By hand ----

    VBoxContainer? _builtBox; Label? _builtNote; Button? _builtReset;

    void BuildBuiltInspector()
    {
        _builtBox = new VBoxContainer(); _builtBox.AddThemeConstantOverride("separation", 4);
        _builtNote = Text("", 11, true); _builtNote.AutowrapMode = TextServer.AutowrapMode.WordSmart; _builtNote.CustomMinimumSize = new Vector2(180, 0); _builtBox.AddChild(_builtNote);
        _builtReset = Button("Take the values of the script", TakeBuiltValues); _builtReset.TooltipText = "Puts back what the script wrote. Otherwise your changes stay when the script runs again."; _builtBox.AddChild(_builtReset);
        _inspector.AddChild(_builtBox);
    }

    void UpdateBuiltInspector()
    {
        if (_builtBox == null) return;
        var (built, id, changed) = _selectedCamera is { } camera ? (camera.Built, camera.Id, ChangedByHand(SnapshotCamera(camera))) : _selected is { } entry && _multiSelectedIds.Count < 2 ? (entry.Data.Built, entry.Data.Id, ChangedByHand(entry.Data)) : (null, "", new());
        _builtBox.Visible = _inspectorSection == "Object" && built != null && built.ItemId == id; if (!_builtBox.Visible) return;
        _builtNote!.Text = $"Made by a script: {built!.Build}{(built.Key == "" ? "" : " · " + built.Key)}" + (changed.Count == 0 ? "" : $"\nChanged by hand, stays: {string.Join(", ", changed.Select(c => ValueLabel(c, _selected?.Data)))}"); _builtReset!.Visible = changed.Count > 0;
    }
    static string ValueLabel(string key, ObjectData? item) => key switch
    {
        "focalLength" => "lens", "color" => "colour", "parent" => "group", "followX" or "followY" or "followZ" => "followed point " + key[^1],
        _ => item?.Shape is { } shape && ParametricShapes.Known(shape) && ParametricShapes.Parameters(shape.Type).FirstOrDefault(p => p.Key == key) is { } parameter ? parameter.Label.ToLowerInvariant() : key
    };

    void TakeBuiltValues()
    {
        if (OperationRunning()) return;
        var doc = Snapshot(); string note = "";
        if (_selectedCamera is { Built: { } wanted } && doc.Cameras.FirstOrDefault(c => c.Id == _selectedCamera.Id) is { } camera)
        {
            camera.Name = wanted.Name ?? camera.Name; camera.Position = wanted.Position ?? camera.Position; camera.Rotation = wanted.Rotation ?? camera.Rotation; camera.FocalLength = wanted.FocalLength ?? camera.FocalLength; note = camera.Name;
        }
        else if (_selected is { Data.Built: { } built } && doc.Objects.FirstOrDefault(o => o.Id == _selected.Data.Id) is { } item)
        {
            var changed = ChangedByHand(item); note = item.Name = built.Name ?? item.Name;
            if (built.Parent != null && (built.Parent == "" || doc.Objects.Any(o => o.Id == built.Parent))) StageParent(doc, item, built.Parent);
            PlaceStored(item, built.Position ?? Array.Empty<float>(), built.Rotation ?? Array.Empty<float>()); item.Scale = built.Scale ?? item.Scale;
            foreach (var follow in built.Follows ?? new()) if (doc.Objects.Any(o => o.Id == follow.SourceId && ParametricShapes.Point(o.Shape, follow.Point) != null) && !Depends(doc.Objects, follow.SourceId, item.Id)) { item.Follows.RemoveAll(f => f.Axis == follow.Axis); item.Follows.Add(follow.Copy()); }
            if (built.Color != null) { item.Appearance ??= new(); item.Appearance.ColorOverride = built.Color.ToArray(); }
            if (built.Shape != null && ParametricShapes.Known(item.Shape)) { try { SetShape(item, ParametricShapes.With(item.Shape!.Type, item.Shape, built.Shape)); } catch (ArgumentException error) { Status(error.Message); return; } }
            // The script holds its own mesh; the next run writes it again.
            else if (changed.Contains("shape")) { item.Built!.Model = ModelContent(item); item.Built.Mesh = null; item.Built.Shape = null; note += " has the values of the script; its shape comes with the next run"; }
        }
        else return;
        ReplaceDocument(doc); Status(note + (note.Contains(" has ", StringComparison.Ordinal) ? "." : " has the values of the script again."));
    }

    int SharedModelCount(Entry entry) => ModelContent(entry.Data) is { } content ? _entries.Count(e => ModelContent(e.Data) == content) : 0;
    void ToggleOwnModel()
    {
        if (OperationRunning() || _selected == null) return;
        bool own = !_selected.Data.OwnModel; PushUndo(); foreach (var entry in SelectedEntries().Where(e => e.Data.Kind == "imported")) entry.Data.OwnModel = own;
        RefreshProjectDirtyState(); Status(_selected.Data.Name + (own ? " keeps its own model when the others get a new one." : " shares its model again."));
    }
}
