using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis;

/// <summary>Continuity checks by hand.</summary>
public partial class GoPrevisApp
{
    AcceptDialog? _checksDialog; Tree? _checkTree; Label? _checkNote; Button? _checkRunAll, _checkRunOne;
    readonly Dictionary<string, (List<CheckInterval> Failures, bool Changed)> _checkFailures = new(StringComparer.Ordinal);
    static readonly string[] ExpectLabels = { "Visible and not covered", "In the picture, may be covered", "Never visible" };

    void OpenChecksDialog()
    {
        if (_checksDialog == null)
        {
            _checksDialog = new AcceptDialog { Title = "Continuity checks", Exclusive = false, OkButtonText = "Close", MinSize = new Vector2I(760, 430) }; AddChild(_checksDialog);
            var box = new VBoxContainer(); box.AddThemeConstantOverride("separation", 7); _checksDialog.AddChild(box);
            _checkTree = new Tree { Columns = 3, HideRoot = true, ColumnTitlesVisible = true, SizeFlagsVertical = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 270) };
            foreach (var (i, title, ratio) in new[] { (0, "Check", 2), (1, "Camera · state · time", 3), (2, "Result", 5) }) { _checkTree.SetColumnTitle(i, title); _checkTree.SetColumnTitleAlignment(i, HorizontalAlignment.Left); _checkTree.SetColumnExpandRatio(i, ratio); _checkTree.SetColumnClipContent(i, true); }
            box.AddChild(_checkTree); _checkTree.ItemActivated += ShowCheckFailure;
            _checkNote = Text("", 11, true); _checkNote.AutowrapMode = TextServer.AutowrapMode.WordSmart; _checkNote.CustomMinimumSize = new Vector2(730, 0); box.AddChild(_checkNote);
            _checkRunAll = Button("Check all", () => RunSafeAsync(() => RunChecksByHand(_checks.ToList()), "Continuity check")); _checkRunOne = Button("Check selected", () => RunSafeAsync(() => RunChecksByHand(_checks.Where(c => c.Id == SelectedCheck()?.Id).ToList()), "Continuity check"));
            var allow = Button("Allow this cover", AllowCheckBlocker); allow.TooltipText = "The object that covers the point here does so on purpose. The check looks past it from now on.";
            box.AddChild(Row(_checkRunAll, _checkRunOne, Space(), Button("Go to the frame", ShowCheckFailure), allow, Button("Edit…", () => { if (SelectedCheck() is { } check) EditCheckDetails(check, false); }), Button("Remove", RemoveSelectedCheck)));
        }
        RefreshChecksDialog(); _checksDialog.PopupCentered();
    }

    void RefreshChecksDialog()
    {
        if (_checkTree == null || _checksDialog == null) return; string selected = _checkTree.GetSelected()?.GetMetadata(0).AsString() ?? ""; _checkTree.Clear(); var root = _checkTree.CreateItem(); Color good = new("8fd694"), bad = new("ff8f80");
        foreach (var check in _checks)
        {
            var row = _checkTree.CreateItem(root); row.SetMetadata(0, check.Id); row.SetText(0, check.Name); row.SetTooltipText(0, string.Join("\n", check.Points.Select(PointLabel)));
            row.SetText(1, $"{_cameras.FirstOrDefault(c => c.Id == check.CameraId)?.Name ?? "Missing camera"}{(_states.Count == 0 ? "" : " · " + StateName(check.StateId))} · {check.Start:0.##}–{check.End:0.##} s");
            var known = _checkFailures.GetValueOrDefault(check.Id); string changed = known.Changed ? "  ·  the picture changed since the last check" : "";
            row.SetText(2, check.Result == null ? "Not checked yet" : check.Result.Passed ? $"Fine in {check.Result.Frames} frame(s)" + changed : FailureText(check.Result.First!) + $"  ·  {check.Result.FailedFrames} of {check.Result.Frames} frames"); row.SetTooltipText(2, row.GetText(2)); if (check.Result != null) row.SetCustomColor(2, check.Result.Passed ? good : bad);
            if (check.Id == selected) row.Select(0);
            if (check.Result?.Passed == false && known.Failures != null)
                foreach (var (failure, i) in known.Failures.Select((f, i) => (f, i)))
                {
                    var child = _checkTree.CreateItem(row); child.SetMetadata(0, check.Id + "|" + i); child.SetText(0, failure.Point); child.SetText(1, FormattableString.Invariant($"{failure.From:0.##}–{failure.To:0.##} s · frame {failure.FromFrame}–{failure.ToFrame}"));
                    child.SetText(2, failure.Reason == "covered" ? "covered by " + failure.BlockerName + (failure.BlockerPart.Contains('/') ? " · " + failure.BlockerPart.Split('/')[^1] : "") : failure.Reason.Replace('_', ' ')); if (check.Id + "|" + i == selected) child.Select(0);
                }
        }
        _checkNote!.Text = _checks.Count == 0 ? "No checks yet. Right-click an object and choose “Must stay visible for " + ActiveCameraName + "…”." : "Double-click a row to go to the first bad frame.";
        _checkRunAll!.Disabled = _checkRunOne!.Disabled = _checks.Count == 0;
    }

    ContinuityCheckData? SelectedCheck() => _checkTree?.GetSelected()?.GetMetadata(0).AsString() is { } key ? _checks.FirstOrDefault(c => c.Id == key.Split('|')[0]) : null;
    CheckInterval? SelectedInterval()
    {
        if (SelectedCheck() is not { } check || !_checkFailures.TryGetValue(check.Id, out var known) || known.Failures.Count == 0) return null;
        string[] key = _checkTree!.GetSelected().GetMetadata(0).AsString().Split('|'); return key.Length > 1 && int.TryParse(key[1], out int i) && i < known.Failures.Count ? known.Failures[i] : known.Failures[0];
    }

    async Task RunChecksByHand(List<ContinuityCheckData> checks)
    {
        if (checks.Count == 0) { Status("Select a check first."); return; }
        if (OperationRunning()) return;
        await FinishShotPicturesAsync();
        var reports = await RunChecksAsync(checks, CancellationToken.None, (done, name) => Status($"Checking {name} · {done * 100:0} %"));
        foreach (var report in reports) _checkFailures[report.Check.Id] = (report.Failures, report.SceneChanged);
        int failed = reports.Count(r => !r.Result.Passed); RefreshChecksDialog(); RefreshProjectDirtyState();
        Status(failed == 0 ? $"{reports.Count} check(s) fine." : $"{failed} of {reports.Count} checks failed. {reports.First(r => !r.Result.Passed).Check.Name}: {FailureText(reports.First(r => !r.Result.Passed).Result.First!)}.");
    }

    void ShowCheckFailure()
    {
        if (SelectedCheck() is not { } check || OperationRunning()) return;
        SetPlaying(false); if (_cameras.FirstOrDefault(c => c.Id == check.CameraId) is { } camera && camera.Id != ActiveCameraId) SelectCamera(camera);
        SetWorkingState(check.StateId); SetTime(SelectedInterval()?.From ?? check.Result?.First?.Time ?? check.Start);
        string blocker = SelectedInterval()?.BlockerId ?? check.Result?.First?.BlockerId ?? ""; if (_entries.FirstOrDefault(e => e.Data.Id == blocker) is { } entry) Select(entry);
    }

    void AllowCheckBlocker()
    {
        if (SelectedCheck() is not { } check) return; string id = SelectedInterval()?.BlockerId is { Length: > 0 } open ? open : check.Result?.First?.BlockerId ?? ""; if (id == "") { Status("Nothing covers the point here."); return; }
        EditChecks(TargetName(id) + " may cover the points of " + check.Name + ". Check again.", () => { if (!check.AllowedBlockers.Contains(id)) check.AllowedBlockers.Add(id); check.Result = null; });
    }
    void RemoveSelectedCheck() { if (SelectedCheck() is { } check) EditChecks(check.Name + " removed.", () => _checks.Remove(check)); }
    void EditChecks(string status, Action edit) { if (OperationRunning()) return; PushUndo(); edit(); RefreshChecksDialog(); RefreshProjectDirtyState(); Status(status); }

    void AddCheckForSelection()
    {
        var targets = SelectedEntries().Where(e => e.Data.Light == null).ToList(); if (targets.Count == 0) return;
        var shot = _shots.FirstOrDefault(s => s.CameraId == ActiveCameraId && _time >= s.Start - 1e-6 && _time <= s.End + 1e-6);
        var (start, end) = _workArea.Enabled ? (_workArea.Start, _workArea.End) : shot != null ? (shot.Start, shot.End - 1 / _fps) : (_time, _time);
        EditCheckDetails(new ContinuityCheckData { Name = (targets.Count == 1 ? targets[0].Data.Name : targets.Count + " objects") + " in " + ActiveCameraName, CameraId = ActiveCameraId, StateId = _workingStateId, Start = start, End = Math.Max(start, end), Points = targets.Select(e => new CheckPointData { ObjectId = e.Data.Id }).ToList() }, true);
    }

    void EditCheckDetails(ContinuityCheckData check, bool created)
    {
        if (OperationRunning()) return;
        var dialog = new ConfirmationDialog { Title = created ? "New continuity check" : "Continuity check", Exclusive = true }; dialog.GetOkButton().Text = created ? "Add and check" : "Apply"; AddChild(dialog);
        var name = new LineEdit { Text = check.Name, SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(330, 0) }; var camera = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill }; foreach (var item in _cameras) camera.AddItem(item.Name); camera.Select(Math.Max(0, _cameras.FindIndex(c => c.Id == check.CameraId)));
        var state = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill }; foreach (string id in _states.Select(s => s.Id).Prepend("")) state.AddItem(StateName(id)); state.Select(_states.FindIndex(s => s.Id == check.StateId) + 1);
        var start = Spin(0, _duration, 1 / _fps, check.Start); var end = Spin(0, _duration, 1 / _fps, check.End); var expect = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill }; foreach (string label in ExpectLabels) expect.AddItem(label); expect.Select(Array.IndexOf(ContinuityCheckData.Expectations, check.Expect));
        var points = Text(string.Join(", ", check.Points.Select(PointLabel)), 12); points.AutowrapMode = TextServer.AutowrapMode.WordSmart; points.CustomMinimumSize = new Vector2(330, 0);
        var grid = new GridContainer { Columns = 2 }; grid.AddThemeConstantOverride("h_separation", 10); grid.AddThemeConstantOverride("v_separation", 7); dialog.AddChild(grid);
        foreach (var (label, field) in new (string, Control)[] { ("Name", name), ("Points", points), ("Must be", expect), ("Camera", camera), ("State", state), ("Range (s)", Row(start, Text("–", 12), end)) }) { grid.AddChild(Text(label, 12, true)); grid.AddChild(field); }
        if (check.AllowedBlockers.Count > 0) { var allowed = new CheckButton { Text = string.Join(", ", check.AllowedBlockers.Select(TargetName)), ButtonPressed = true, ClipText = true }; grid.AddChild(Text("May cover", 12, true)); grid.AddChild(allowed); dialog.Confirmed += () => { if (!allowed.ButtonPressed) check.AllowedBlockers.Clear(); }; }
        dialog.RegisterTextEnter(name);
        dialog.Confirmed += () =>
        {
            foreach (var spin in new[] { start, end }) spin.Apply();
            EditChecks(name.Text + (created ? " added." : " updated."), () =>
            {
                check.Name = name.Text; check.CameraId = _cameras[camera.Selected].Id; check.StateId = state.Selected > 0 ? _states[state.Selected - 1].Id : ""; check.Expect = ContinuityCheckData.Expectations[expect.Selected];
                check.Start = Math.Min(start.Value, end.Value); check.End = Math.Max(start.Value, end.Value); check.Result = null; if (created) _checks.Add(check);
            });
            if (created) { OpenChecksDialog(); RunSafeAsync(() => RunChecksByHand(new() { check }), "Continuity check"); }
        };
        dialog.VisibilityChanged += () => { if (!dialog.Visible) dialog.QueueFree(); };
        dialog.PopupCentered(); name.GrabFocus(); name.SelectAll();
    }
}
