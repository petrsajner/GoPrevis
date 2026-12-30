using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace GoPrevis;

public partial class GoPrevisApp
{
    CheckButton? _handOverSwitch;
    VBoxContainer? _handOverRows;
    string _handOverRowsShown = "";

    /// <summary>With hand-overs, choosing a parent applies from the playhead on; without them it applies to the whole shot.</summary>
    bool HandsOverAtPlayhead(Entry entry) => entry.Data.Attachments.Count > 0 || _selected == entry && _handOverSwitch?.ButtonPressed == true;

    /// <summary>Only the time a new choice of parent applies to counts, so two objects can hold each other one after the other.</summary>
    internal bool ParentChoiceMakesCycle(string childId, string? targetId)
        => (_entries.FirstOrDefault(e => e.Data.Id == childId) is { } child && HandsOverAtPlayhead(child)
            ? WouldCreateParentCycle(childId, targetId, FrameTime(_time), AttachmentKeyData.NextTime(child.Data.Attachments, FrameTime(_time))) : WouldCreateParentCycle(childId, targetId))
            || !string.IsNullOrEmpty(targetId) && Depends(_entries.Select(e => e.Data).ToList(), targetId, childId, throughPoint: true);

    void BuildHandOverInspector(VBoxContainer content)
    {
        _handOverSwitch = new CheckButton { Text = "Change from the playhead on", TooltipText = "The next parent you choose takes the object at the current time, without a jump. Before it, nothing changes. Choose None (world) to let the object go." };
        content.AddChild(_handOverSwitch);
        _handOverRows = new VBoxContainer(); _handOverRows.AddThemeConstantOverride("separation", 3); content.AddChild(_handOverRows);
    }

    void RefreshHandOverInspector(Entry entry)
    {
        if (_handOverSwitch == null || _handOverRows == null) return;
        _handOverSwitch.Visible = entry.Data.Attachments.Count == 0; if (entry.Data.Attachments.Count > 0) _handOverSwitch.SetPressedNoSignal(false);
        string shown = entry.Data.Id + string.Join("|", entry.Data.Attachments.Select(k => k.Id + k.Time.ToString("R") + AttachmentLabel(k))); if (shown == _handOverRowsShown) return;
        _handOverRowsShown = shown; foreach (var child in _handOverRows.GetChildren()) { _handOverRows.RemoveChild(child); child.QueueFree(); }
        foreach (var key in entry.Data.Attachments)
        {
            string id = key.Id; var label = Text(AttachmentLabel(key), 11, true); label.ClipText = true; label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            if (key.Time <= 0) { _handOverRows.AddChild(Row(Text("Start", 11, true), label)); continue; }
            var time = Spin(0, _duration, 1 / _fps, key.Time, true); time.TooltipText = "Time of the hand-over in seconds. The object still changes hands without a jump."; time.SizeFlagsHorizontal = SizeFlags.Fill; time.CustomMinimumSize = new Vector2(86, 0);
            time.ValueChanged += value => { if (entry.Data.Attachments.FirstOrDefault(k => k.Id == id) is { } moved) RetimeHandOver(entry, moved, value); };
            var remove = Button("✕", () => { if (entry.Data.Attachments.FirstOrDefault(k => k.Id == id) is { } gone) DeleteHandOver(entry, gone); }, true); remove.TooltipText = "Remove this hand-over; what held the object before it keeps holding it.";
            _handOverRows.AddChild(Row(time, label, remove));
        }
    }

    void RetimeHandOver(Entry entry, AttachmentKeyData key, double time)
    {
        if (_refreshing || _refreshingParenting || IsBusy || Math.Abs(time - key.Time) < .25 / _fps) return;
        PushUndo(); MoveHandOver(entry, key, time); HandOversChanged(entry, FormattableString.Invariant($"{entry.Data.Name} · {AttachmentLabel(key)} from {key.Time:0.###} s."));
    }
    void DeleteHandOver(Entry entry, AttachmentKeyData key)
    { if (IsBusy) return; PushUndo(); RemoveHandOver(entry, key); HandOversChanged(entry, entry.Data.Name + " · hand-over removed."); }
    void HandOversChanged(Entry entry, string status)
    {
        SceneAt(_time); UpdateParentingInspector(); RefreshObjects(); RefreshAnimatedProperties(); RefreshAnimationWorkspace(); RefreshTimelineSize(); RefreshProjectDirtyState(); Status(status);
    }

    partial class TimelineView
    {
        Entry? _handOverEntry; AttachmentKeyData? _handOverDrag; double _handOverTime;

        /// <summary>Who holds the object, from hand-over to hand-over.</summary>
        void DrawHandOverRow(Entry entry, float y)
        {
            var keys = entry.Data.Attachments; var font = ThemeDB.FallbackFont;
            for (int i = 0; i < keys.Count; i++)
            {
                double from = keys[i] == _handOverDrag ? _handOverTime : keys[i].Time, to = i + 1 < keys.Count ? keys[i + 1] == _handOverDrag ? _handOverTime : keys[i + 1].Time : App._duration;
                if (to <= ViewStart || from >= ViewEnd) continue;
                float left = X(Math.Max(ViewStart, from)), right = X(Math.Min(ViewEnd, to)); bool held = keys[i].TargetId != "";
                DrawRect(new Rect2(left, y + 2, Math.Max(2, right - left), 19), held ? new Color("5c4a2c") : new Color("26262c"));
                DrawString(font, new Vector2(left + 9, y + 16), Fit(App.AttachmentLabel(keys[i]), right - left - 16), fontSize: 11, modulate: held ? new Color("f0d9ac") : App._muted);
                if (from > ViewStart && keys[i].Time > 0) DrawLine(new Vector2(left, y + 2), new Vector2(left, y + 21), keys[i] == _handOverDrag ? new Color("ffffff") : new Color("e7c787"), 2);
            }
        }
        void HandOverInput(Entry entry, InputEventMouseButton button)
        {
            if (App._selected != entry) App.Select(entry);
            App.ShowInspectorSection("Object"); if (button.Position.X < Left) return;
            var hit = entry.Data.Attachments.Where(k => k.Time > 0 && Math.Abs(X(k.Time) - button.Position.X) < 7).MinBy(k => Math.Abs(X(k.Time) - button.Position.X));
            App.SetPlaying(false);
            if (hit == null || button.ButtonIndex != MouseButton.Left) { App.SetTime(Snap(Seconds(button.Position.X))); return; }
            App.SetTime(hit.Time); _handOverEntry = entry; _handOverDrag = hit; _handOverTime = hit.Time; QueueRedraw();
        }
        bool DragHandOver(InputEvent input)
        {
            if (_handOverDrag == null || _handOverEntry == null) return false;
            if (input is InputEventMouseMotion)
            {
                var keys = _handOverEntry.Data.Attachments; int at = keys.IndexOf(_handOverDrag); double low = (at > 0 ? keys[at - 1].Time : 0) + 1 / App._fps, high = (at + 1 < keys.Count ? keys[at + 1].Time : App._duration + 1 / App._fps) - 1 / App._fps;
                _handOverTime = Math.Max(low, Math.Min(high, Snap(Seconds(GetLocalMousePosition().X)))); App.Status(FormattableString.Invariant($"Hand-over at {_handOverTime:0.###} s · frame {_handOverTime * App._fps:0}")); QueueRedraw(); return true;
            }
            if (input is not InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false }) return false;
            var (entry, key, time) = (_handOverEntry, _handOverDrag, _handOverTime); _handOverEntry = null; _handOverDrag = null;
            try { App.RetimeHandOver(entry, key, time); App.SetTime(key.Time); } catch (Exception error) { App.Status(error.Message); }
            QueueRedraw(); return true;
        }
    }
}
