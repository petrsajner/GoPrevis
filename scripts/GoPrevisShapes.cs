using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace GoPrevis;

/// <summary>Shapes made from numbers: adding one, changing its values in Properties and turning it into an ordinary model.</summary>
public partial class GoPrevisApp
{
    VBoxContainer? _shapeBox, _shapeRows; Label? _shapeNote; string _shapeShown = "";
    readonly Dictionary<string, SpinBox> _shapeFields = new(StringComparer.Ordinal);
    bool _shapeDragging;

    void BuildShapeInspector()
    {
        _shapeBox = new VBoxContainer(); _shapeBox.AddThemeConstantOverride("separation", 4);
        _shapeNote = Text("", 11, true); _shapeNote.AutowrapMode = TextServer.AutowrapMode.WordSmart; _shapeNote.CustomMinimumSize = new Vector2(180, 0); _shapeBox.AddChild(_shapeNote);
        _shapeRows = new VBoxContainer(); _shapeRows.AddThemeConstantOverride("separation", 3); _shapeBox.AddChild(_shapeRows);
        var convert = Button("Convert to ordinary model", ConvertShapeToModel); convert.TooltipText = "The model looks the same and keeps its pivot, keys and links. Its values can no longer be edited."; _shapeBox.AddChild(convert);
        _inspector.AddChild(_shapeBox);
    }

    void UpdateShapeInspector()
    {
        if (_shapeBox == null || _shapeDragging) return;
        var shape = _selectedCamera == null && _multiSelectedIds.Count < 2 ? _selected?.Data.Shape : null; _shapeBox.Visible = shape != null && _inspectorSection == "Object"; if (shape == null) return;
        bool known = ParametricShapes.Known(shape); _shapeRows!.Visible = known;
        _shapeNote!.Text = known ? shape.Type.ToUpperInvariant() : $"This {shape.Type} was made by a newer GoPrevis. It shows as saved; its values cannot be changed here."; if (!known) return;
        bool before = _refreshing; _refreshing = true;
        try
        {
            if (_shapeShown != shape.Type)
            {
                foreach (var row in _shapeRows.GetChildren()) { _shapeRows.RemoveChild(row); row.QueueFree(); }
                _shapeFields.Clear(); _shapeShown = shape.Type;
                foreach (var parameter in ParametricShapes.Parameters(shape.Type))
                {
                    var field = Spin(parameter.Least, parameter.Whole ? 512 : 100, parameter.Step == .01 ? .001 : parameter.Step, parameter.Default, true); field.TooltipText = parameter.Tip; field.Suffix = parameter.Unit;
                    if (field is PrecisionSpinBox precise)
                    {
                        precise.ArrowStep = parameter.Step; precise.DragUnitsPerPixel = parameter.Whole ? .2 : parameter.Step; precise.GestureEnded += () => Callable.From(FinishShapeDrag).CallDeferred();
                    }
                    string key = parameter.Key; field.ValueChanged += value => ChangeShape(key, value); _shapeFields[key] = field;
                    var label = Text(parameter.Label, 11, true); label.CustomMinimumSize = new Vector2(70, 0); label.TooltipText = parameter.Tip; label.MouseFilter = Control.MouseFilterEnum.Pass; _shapeRows.AddChild(Row(label, field));
                }
            }
            foreach (var (key, field) in _shapeFields) field.Value = shape.Values.TryGetValue(key, out double value) ? value : ParametricShapes.Parameters(shape.Type).First(p => p.Key == key).Default;
        }
        finally { _refreshing = before; }
    }

    void ChangeShape(string key, double value)
    {
        if (_refreshing || _selected is not { Data.Shape: { } current } entry) return;
        if (!_numericGesture && OperationRunning()) return;
        try
        {
            var shape = ParametricShapes.With(current.Type, current, ShownShapeValues()); shape.Values[key] = ParametricShapes.With(current.Type, current, new Dictionary<string, double> { [key] = value }).Values[key];
            if (!_numericGesture) { CommitShape(entry, shape); return; }
            // While the mouse drags, only the picture changes; the model is saved and Undo gets its step at the end.
            _shapeDragging = true; if (AgentMeshes(entry).FirstOrDefault() is not { Mesh: ArrayMesh shown } instance) return;
            var mesh = AgentMeshSurface(ParametricShapes.Build(shape)); mesh.SurfaceSetMaterial(0, shown.SurfaceGetMaterial(0)); instance.Mesh = mesh;
            if (_entries.Any(e => e.Data.Follows.Any(f => f.SourceId == entry.Data.Id))) SetTime(_time);
        }
        catch (ArgumentException error) { Status(error.Message); }
    }
    Dictionary<string, double> ShownShapeValues() => _shapeDragging ? _shapeFields.ToDictionary(f => f.Key, f => f.Value.Value) : new();

    void FinishShapeDrag()
    {
        if (!_shapeDragging) return;
        var values = ShownShapeValues(); _shapeDragging = false;
        if (_selected is not { Data.Shape: { } current } entry) return;
        try { CommitShape(entry, ParametricShapes.With(current.Type, current, values)); }
        catch (ArgumentException error) { Status(error.Message); ReplaceDocument(Snapshot()); }
    }

    void CommitShape(Entry entry, ShapeData shape)
    {
        var doc = Snapshot(); var item = doc.Objects.First(o => o.Id == entry.Data.Id); var before = item.Shape!;
        var changed = ParametricShapes.Parameters(shape.Type).Where(p => !before.Values.TryGetValue(p.Key, out double old) || !BuiltPartData.Same(old, shape.Values[p.Key])).ToList(); if (changed.Count == 0) { UpdateShapeInspector(); return; }
        try { SetShape(item, shape); } catch (ArgumentException error) { Status(error.Message); UpdateShapeInspector(); return; }
        ReplaceDocument(doc); Status($"{item.Name}: {string.Join(", ", changed.Select(p => p.Label.ToLowerInvariant() + " " + shape.Values[p.Key].ToString("0.###", CultureInfo.InvariantCulture) + (p.Unit == "" ? "" : " " + p.Unit)))}.");
    }

    void ConvertShapeToModel() => ConvertShapeToModel(false);
    void ConvertShapeToModel(bool confirmed)
    {
        if (OperationRunning() || _selected?.Data.Shape == null) return;
        var ids = new[] { _selected.Data.Id };
        if (!confirmed && FollowersOf(ids).Count > 0)
        {
            AskAboutFollowing("Convert to ordinary model", DescribeFollowers(ids) + "\n\nAn ordinary model has no such point, so converting disconnects that. What followed stays where it is now.", "Convert and disconnect", () => ConvertShapeToModel(true)); return;
        }
        PushUndo(); foreach (var follower in FollowersOf(ids)) KeepWithoutFollowing(follower, f => f.SourceId == ids[0]);
        _selected.Data.Shape = null; SetTime(_time); UpdateFollowInspector(); UpdateShapeInspector(); UpdateBuiltInspector(); RefreshProjectDirtyState(); Status(_selected.Data.Name + " is an ordinary model now. It looks the same.");
    }

    void AddShape(string type)
    {
        if (OperationRunning()) return;
        try
        {
            var doc = Snapshot(); string name = char.ToUpperInvariant(type[0]) + type[1..]; int number = 1; while (doc.Objects.Any(o => o.Name == (number == 1 ? name : name + " " + number))) number++;
            var shape = ParametricShapes.With(type, null, new Dictionary<string, double>()); var item = AgentBuildMesh(Guid.NewGuid().ToString("N"), number == 1 ? name : name + " " + number, ParametricShapes.Build(shape)); item.Shape = shape;
            item.Position = new[] { _orbitTarget.X, SceneGroundHeight, _orbitTarget.Z }; doc.Objects.Add(item); ReplaceDocument(doc); Select(_entries.First(e => e.Data.Id == item.Id));
            Status("Added " + item.Name + ". Its values are in Properties: drag the arrows or type a number.");
        }
        catch (Exception error) { Error(error.Message); }
    }
}
