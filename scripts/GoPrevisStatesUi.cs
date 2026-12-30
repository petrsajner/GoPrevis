using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace GoPrevis;

/// <summary>Choosing and editing scene states by hand.</summary>
public partial class GoPrevisApp
{
    HBoxContainer? _stateRow; OptionButton? _stateChoice, _scopeChoice;
    AcceptDialog? _statesDialog; Tree? _stateTree; OptionButton? _compareFirst, _compareSecond; Label? _compareText; bool _refreshingStates;
    const string EditStatesItem = "Edit states…";

    // ---- Under the camera ----

    Control BuildStateRow()
    {
        _stateChoice = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill, FitToLongestItem = false, ClipText = true, TooltipText = "The state of the scene that is shown, measured and rendered. The shared scene and its keys stay as they are." };
        _scopeChoice = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill, FitToLongestItem = false, ClipText = true, TooltipText = "Where the next changes go: into the scene all states share, or only into this state or this camera. A value that a state already holds is always changed there." };
        _stateChoice.ItemSelected += i =>
        {
            if (_refreshingStates) return; if (_stateChoice.GetItemText((int)i) == EditStatesItem) { RefreshStateControls(); OpenStatesDialog(); return; }
            if (OperationRunning()) { RefreshStateControls(); return; }
            string id = _stateChoice.GetItemMetadata((int)i).AsString(); SetPlaying(false); SetWorkingState(id); Status(id == "" ? "The shared scene is shown, without a state." : "State " + StateName(id) + " is shown.");
        };
        _scopeChoice.ItemSelected += i => { if (!_refreshingStates) { _stateEditScope = (int)i; RefreshStateControls(); Status(i == 0 ? "Changes go into the shared scene." : "Changes go only into " + ScopeName((int)i) + "."); } };
        _stateRow = Row(_stateChoice, _scopeChoice); RefreshStateControls(); return _stateRow;
    }
    string ScopeName(int scope) => scope == 1 ? StateName(_workingStateId) : scope == 2 ? ActiveCameraName : "all states";

    void RefreshStateControls()
    {
        if (_stateRow == null || _stateChoice == null || _scopeChoice == null || _cameras.Count == 0 || _shot == null) return;
        bool before = _refreshingStates; _refreshingStates = true;
        try
        {
            if (_workingStateId == "" && _stateEditScope == 1) _stateEditScope = 0;
            _stateRow.Visible = _states.Count > 0 || _stateChanges.Count > 0 || _stateEditScope != 0;
            _stateChoice.Clear();
            foreach (string id in _states.Select(s => s.Id).Prepend("")) { _stateChoice.AddItem(StateName(id)); _stateChoice.SetItemMetadata(_stateChoice.ItemCount - 1, id); if (id == _workingStateId) _stateChoice.Select(_stateChoice.ItemCount - 1); }
            _stateChoice.AddSeparator(); _stateChoice.AddItem(EditStatesItem);
            _scopeChoice.Clear(); _scopeChoice.AddItem("Edit in all states"); _scopeChoice.AddItem("Only in " + (_workingStateId == "" ? "a state" : ScopeName(1))); _scopeChoice.AddItem("Only for " + ActiveCameraName);
            _scopeChoice.SetItemDisabled(1, _workingStateId == ""); _scopeChoice.Select(_stateEditScope);
            _scopeChoice.AddThemeColorOverride("font_color", _stateEditScope == 0 ? new Color("c9c6d4") : new Color("ffd479"));
        }
        finally { _refreshingStates = before; }
        if (_statesDialog?.Visible == true) RefreshStatesDialog();
    }

    // ---- Context menus ----

    const int MenuHideInState = 200, MenuHideForCamera = 201, MenuStateModel = 202, MenuReplaceModel = 203, MenuReloadModel = 204, MenuCheck = 205, MenuOwnModel = 206, MenuKeepModel = 207;

    void AddStateMenuItems(PopupMenu menu)
    {
        if (_selected is not { } entry) return;
        string many = SelectedEntries().Count > 1 ? $" ({SelectedEntries().Count})" : "";
        menu.AddSeparator();
        if (_workingStateId != "") menu.AddItem((HiddenHere(entry, _workingStateId, "") ? "Show again in " : "Hide only in ") + StateName(_workingStateId) + many, MenuHideInState);
        menu.AddItem((HiddenHere(entry, "", ActiveCameraId) ? "Show again for " : "Hide only for ") + ActiveCameraName + many, MenuHideForCamera);
        if (entry.Data.Light != null || IsNullHelperKind(entry.Data.Kind)) return;
        menu.AddItem("Must stay visible for " + ActiveCameraName + "…", MenuCheck);
        if (entry.Node is RiggedActor || entry.Data.Link != null) return;
        menu.AddItem("Replace model…", MenuReplaceModel);
        if (entry.Data.OwnModel) menu.AddItem("Share the model with the other copies again", MenuKeepModel);
        else if (SharedModelCount(entry) is > 1 and var shared) menu.AddItem($"Make independent of the other {shared - 1} with this model", MenuKeepModel);
        if (FindModelSource(entry.Data.ModelSource) is { } source) menu.AddItem("Read " + System.IO.Path.GetFileName(source) + " again", MenuReloadModel);
        if (_workingStateId == "") return;
        menu.AddItem("Other model in " + StateName(_workingStateId) + "…", MenuStateModel);
        if (_stateChanges.Any(c => c.StateId == _workingStateId && c.CameraId == "" && c.TargetId == entry.Data.Id && !string.IsNullOrEmpty(c.ModelPath))) menu.AddItem("Own model again in " + StateName(_workingStateId), MenuOwnModel);
    }

    bool HandleStateMenu(long id)
    {
        if (id is < MenuHideInState or > MenuKeepModel || _selected is not { } entry) return false;
        switch (id)
        {
            case MenuHideInState: ToggleHiddenHere(_workingStateId, ""); break;
            case MenuHideForCamera: ToggleHiddenHere("", ActiveCameraId); break;
            case MenuReplaceModel: ReplaceSelectedModel(false); break;
            case MenuReloadModel: ReplaceSelectedModel(true); break;
            case MenuCheck: AddCheckForSelection(); break;
            case MenuKeepModel: ToggleOwnModel(); break;
            case MenuOwnModel:
                EditStates(entry.Data.Name + " has its own model again in " + StateName(_workingStateId) + ".", () => { foreach (var change in _stateChanges.Where(c => c.StateId == _workingStateId && c.CameraId == "" && c.TargetId == entry.Data.Id)) { change.ModelPath = null; change.ModelSource = null; } }); break;
            case MenuStateModel:
                string target = entry.Data.Id, state = _workingStateId;
                ChooseFile($"Model of {entry.Data.Name} in {StateName(state)}", FileDialog.FileModeEnum.OpenFile, new[] { "*.glb,*.gltf,*.fbx ; 3D models" }, path =>
                {
                    string stored = StoreModel(path); PartsOfModel(stored); var source = ModelSourceOf(path);
                    EditStates($"{TargetName(target)} is {System.IO.Path.GetFileName(path)} in {StateName(state)}.", () => { var change = ChangeFor(state, "", target); change.ModelPath = stored; change.ModelSource = source; });
                }, purpose: "model"); break;
        }
        return true;
    }

    bool HiddenHere(Entry entry, string state, string camera) => _stateChanges.Any(c => c.Enabled && c.StateId == state && c.CameraId == camera && c.TargetId == entry.Data.Id && c.Part == "" && c.Values.TryGetValue("Visible", out double shown) && shown < .5);
    void ToggleHiddenHere(string state, string camera)
    {
        var targets = SelectedEntries(); if (targets.Count == 0 || _selected == null) return; bool hide = !HiddenHere(_selected, state, camera); string where = camera == "" ? StateName(state) : ActiveCameraName, what = targets.Count == 1 ? targets[0].Data.Name : targets.Count + " objects";
        EditStates(hide ? $"{what} hidden only in {where}." : $"{what}: as in the shared scene again in {where}.", () =>
        {
            foreach (var entry in targets)
                if (hide) ChangeFor(state, camera, entry.Data.Id).Values["Visible"] = 0;
                else foreach (var change in _stateChanges.Where(c => c.StateId == state && c.CameraId == camera && c.TargetId == entry.Data.Id && c.Part == "")) change.Values.Remove("Visible");
        });
    }

    /// <summary>One change of states with one Undo step.</summary>
    void EditStates(string status, Action edit)
    {
        if (OperationRunning()) return;
        SetPlaying(false); PushUndo(); edit(); PruneStates(); if (_workingStateId != "" && _states.All(s => s.Id != _workingStateId)) _workingStateId = "";
        SetTime(_time); RefreshStateControls(); RefreshObjects(); RefreshAnimatedProperties(); RefreshShotStrip(); RefreshProjectDirtyState(); Status(status);
    }

    // ---- The dialog ----

    void OpenStatesDialog()
    {
        if (_statesDialog == null)
        {
            _statesDialog = new AcceptDialog { Title = "Scene states", Exclusive = false, OkButtonText = "Close", MinSize = new Vector2I(680, 480) }; AddChild(_statesDialog);
            var box = new VBoxContainer(); box.AddThemeConstantOverride("separation", 7); _statesDialog.AddChild(box);
            var note = Text("A state is the one shared scene with a few differences: what is hidden, moved, lit or replaced. Double-click a state to show it. Switch a change off to see the shared scene again; nothing is lost.", 11, true);
            note.AutowrapMode = TextServer.AutowrapMode.WordSmart; note.CustomMinimumSize = new Vector2(650, 0); box.AddChild(note);
            _stateTree = new Tree { Columns = 3, HideRoot = true, SizeFlagsVertical = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 250) }; _stateTree.SetColumnExpandRatio(0, 3); _stateTree.SetColumnExpandRatio(1, 3); _stateTree.SetColumnExpand(2, false); _stateTree.SetColumnCustomMinimumWidth(2, 60); box.AddChild(_stateTree);
            _stateTree.ItemEdited += StateTreeEdited; _stateTree.ItemActivated += () => { if (SelectedState() is { } id) SetWorkingState(id); };
            box.AddChild(Row(Button("+ State", AddState), Button("Duplicate", DuplicateState), Button("Rename", () => _stateTree.EditSelected(true)), Button("Remove", RemoveStateOrChange), Space(), Button("Select object", SelectChangeTarget)));
            _compareFirst = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill, FitToLongestItem = false, ClipText = true }; _compareSecond = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill, FitToLongestItem = false, ClipText = true };
            _compareFirst.ItemSelected += _ => RefreshComparison(); _compareSecond.ItemSelected += _ => RefreshComparison(); box.AddChild(Row(Text("Differences between", 11, true), _compareFirst, Text("and", 11, true), _compareSecond));
            _compareText = Text("", 11); _compareText.AutowrapMode = TextServer.AutowrapMode.WordSmart; _compareText.CustomMinimumSize = new Vector2(630, 0); _compareText.SizeFlagsHorizontal = SizeFlags.ExpandFill; box.AddChild(new ScrollContainer { CustomMinimumSize = new Vector2(0, 90), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled }); ((ScrollContainer)box.GetChild(-1)).AddChild(_compareText);
        }
        RefreshStatesDialog(); _statesDialog.PopupCentered();
    }

    void RefreshStatesDialog()
    {
        if (_stateTree == null) return; bool before = _refreshingStates; _refreshingStates = true;
        try
        {
            string selected = _stateTree.GetSelected()?.GetMetadata(0).AsString() ?? ""; _stateTree.Clear(); var root = _stateTree.CreateItem();
            foreach (string id in _states.Select(s => s.Id).Prepend(""))
            {
                var changes = _stateChanges.Where(c => c.StateId == id).OrderBy(c => c.CameraId != "").ThenBy(ChangeTargetName).ToList(); if (id == "" && changes.Count == 0 && _states.Count > 0) continue;
                var row = _stateTree.CreateItem(root); row.SetText(0, id == "" ? "In every state" : StateName(id)); row.SetEditable(0, id != ""); row.SetMetadata(0, "state:" + id); row.SetText(1, id == _workingStateId ? "shown now" : id == "" ? "camera exceptions" : ""); row.SetCustomColor(1, new Color("8fd694")); if ("state:" + id == selected) row.Select(0);
                foreach (var change in changes)
                {
                    var child = _stateTree.CreateItem(row); child.SetText(0, ChangeTargetName(change)); child.SetMetadata(0, "change:" + change.Id);
                    string camera = change.CameraId == "" ? "" : "  ·  only " + (_cameras.FirstOrDefault(c => c.Id == change.CameraId)?.Name ?? "missing camera"); child.SetText(1, SceneStates.Describe(change) + camera); child.SetTooltipText(1, string.Join("\n", change.Values.Select(v => v.Key + " = " + SceneStates.Text(v.Key, v.Value)).Concat(string.IsNullOrEmpty(change.ModelPath) ? Array.Empty<string>() : new[] { "Model " + ModelLabel(change.ModelPath, change.ModelSource) })));
                    child.SetCellMode(2, TreeItem.TreeCellMode.Check); child.SetText(2, "On"); child.SetEditable(2, true); child.SetChecked(2, change.Enabled); if (!change.Enabled) { child.SetCustomColor(0, _muted); child.SetCustomColor(1, _muted); }
                    if ("change:" + change.Id == selected) child.Select(0);
                }
            }
            foreach (var choice in new[] { _compareFirst!, _compareSecond! })
            {
                string chosen = choice.Selected >= 0 ? choice.GetItemMetadata(choice.Selected).AsString() : choice == _compareFirst ? "|" : _workingStateId + "|"; choice.Clear();
                foreach (var (state, camera) in ComparableViews())
                {
                    choice.AddItem(StateName(state) + (camera == "" ? "" : " · " + _cameras.First(c => c.Id == camera).Name)); choice.SetItemMetadata(choice.ItemCount - 1, state + "|" + camera); if (state + "|" + camera == chosen) choice.Select(choice.ItemCount - 1);
                }
            }
        }
        finally { _refreshingStates = before; }
        RefreshComparison();
    }
    IEnumerable<(string State, string Camera)> ComparableViews()
    {
        var cameras = _stateChanges.Select(c => c.CameraId).Where(id => _cameras.Any(c => c.Id == id)).Distinct().Prepend("").ToList();
        return _states.Select(s => s.Id).Prepend("").SelectMany(_ => cameras, (state, camera) => (state, camera));
    }
    void RefreshComparison()
    {
        if (_compareText == null || _compareFirst!.Selected < 0 || _compareSecond!.Selected < 0) return;
        (string, string) View(OptionButton choice) { var parts = choice.GetItemMetadata(choice.Selected).AsString().Split('|'); return (parts[0], parts[1]); }
        var differences = SceneStates.Compare(_stateChanges, View(_compareFirst), View(_compareSecond));
        _compareText.Text = differences.Count == 0 ? "No differences." : string.Join("\n", differences.Select(d => $"{TargetName(d.TargetId)}{(d.Part == "" ? "" : " · " + d.Part.Split('/')[^1])}  {d.Property}:  {d.First ?? "shared"}  /  {d.Second ?? "shared"}"));
    }

    string? SelectedState() => _stateTree?.GetSelected()?.GetMetadata(0).AsString() is { } key ? key.StartsWith("state:", StringComparison.Ordinal) ? key[6..] : _stateChanges.FirstOrDefault(c => "change:" + c.Id == key)?.StateId : null;
    StateChangeData? SelectedChange() => _stateTree?.GetSelected()?.GetMetadata(0).AsString() is { } key ? _stateChanges.FirstOrDefault(c => "change:" + c.Id == key) : null;

    void StateTreeEdited()
    {
        if (_refreshingStates || _stateTree?.GetEdited() is not { } row) return; string key = row.GetMetadata(0).AsString(); int column = _stateTree.GetEditedColumn();
        if (column == 0 && key.StartsWith("state:", StringComparison.Ordinal) && _states.FirstOrDefault(s => "state:" + s.Id == key) is { } state)
        { string name = row.GetText(0).Trim(); Callable.From(() => { if (name != "" && name != state.Name) EditStates("State renamed to " + name + ".", () => state.Name = name); else RefreshStatesDialog(); }).CallDeferred(); }
        if (column == 2 && _stateChanges.FirstOrDefault(c => "change:" + c.Id == key) is { } change)
        { bool on = row.IsChecked(2); Callable.From(() => EditStates(ChangeTargetName(change) + (on ? ": change on." : ": change off, the shared scene shows."), () => change.Enabled = on)).CallDeferred(); }
    }
    string FreeStateName(string wanted) { string name = wanted; for (int n = 2; _states.Any(s => s.Name == name); n++) name = wanted + " " + n; return name; }
    void AddState()
    {
        var state = new SceneStateData { Name = FreeStateName("State " + (_states.Count + 1)) };
        EditStates(state.Name + " added and shown. Choose “Only in " + state.Name + "” under the camera to change just this state.", () => { _states.Add(state); _workingStateId = state.Id; });
    }
    void DuplicateState()
    {
        if (_states.FirstOrDefault(s => s.Id == SelectedState()) is not { } from) { Status("Select a state to duplicate."); return; }
        var copy = from.Copy(); copy.Id = Guid.NewGuid().ToString("N"); copy.Name = FreeStateName(from.Name + " copy");
        EditStates(copy.Name + " added and shown.", () => { _states.Insert(_states.IndexOf(from) + 1, copy); foreach (var change in _stateChanges.Where(c => c.StateId == from.Id).ToList()) { var next = change.Copy(); next.Id = Guid.NewGuid().ToString("N"); next.StateId = copy.Id; _stateChanges.Add(next); } _workingStateId = copy.Id; });
    }
    void RemoveStateOrChange()
    {
        if (SelectedChange() is { } change) { EditStates(ChangeTargetName(change) + ": change removed.", () => _stateChanges.Remove(change)); return; }
        if (_states.FirstOrDefault(s => s.Id == SelectedState()) is not { } state) { Status("Select a state or a change to remove."); return; }
        EditStates(state.Name + " removed. Ctrl+Z brings it back.", () => { _states.Remove(state); foreach (var shot in _shots.Where(s => s.StateId == state.Id)) shot.StateId = ""; foreach (var check in _checks.Where(c => c.StateId == state.Id)) check.StateId = ""; });
    }
    void SelectChangeTarget() { if (SelectedChange() is { } change && _entries.FirstOrDefault(e => e.Data.Id == change.TargetId) is { } entry) Select(entry); }
}
