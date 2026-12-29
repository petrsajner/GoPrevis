using Godot;
using System;

namespace GoPrevis;

public partial class GoPrevisApp
{
    WorkAreaData _workArea = new();
    Button? _workAreaToggle;

    internal WorkAreaData ActiveWorkArea => _workArea;

    WorkAreaData SnapshotWorkArea() => _workArea.ValidatedCopy(_duration, _fps);

    void ApplyWorkArea(WorkAreaData? area, bool redraw = true)
    {
        _workArea = (area ?? new WorkAreaData { Enabled = false, Start = 0, End = _duration }).ValidatedCopy(_duration, _fps);
        if (_workAreaToggle != null)
        {
            _workAreaToggle.ButtonPressed = _workArea.Enabled;
            _workAreaToggle.Text = _workArea.Enabled ? "Loop" : "In/Out";
            _workAreaToggle.TooltipText = _workArea.Enabled
                ? $"Work area active ({_workArea.Start:0.##}–{_workArea.End:0.##} s). Playback loops inside this range and Export defaults to it. B: set In · N: set Out · click to disable."
                : "Enable Work Area In/Out range for looped playback and trimmed exports (B: set In, N: set Out).";
        }
        if (redraw)
        {
            _animationNavigator?.QueueRedraw();
            _timeline?.QueueRedraw();
            _animationDope?.QueueRedraw();
            _animationGraph?.QueueRedraw();
        }
    }

    internal void SetWorkAreaIn(double time)
    {
        if(OperationRunning())return;
        PushUndo();
        double minStep = 1.0 / Math.Max(1, _fps);
        double snapped = Math.Clamp(Math.Round(time * _fps) / _fps, 0, Math.Max(0, _duration - minStep));
        double end = _workArea.Enabled && _workArea.End > snapped + minStep * 0.5 ? _workArea.End : _duration;
        ApplyWorkArea(new WorkAreaData { Enabled = true, Start = snapped, End = Math.Max(snapped + minStep, end) });
        RefreshProjectDirtyState();
        Status($"Work area In set to {_workArea.Start:0.##} s ({_workArea.Start:0.##}–{_workArea.End:0.##} s).");
    }

    internal void SetWorkAreaOut(double time)
    {
        if(OperationRunning())return;
        PushUndo();
        double minStep = 1.0 / Math.Max(1, _fps);
        double snapped = Math.Clamp(Math.Round(time * _fps) / _fps, minStep, _duration);
        double start = _workArea.Enabled && _workArea.Start < snapped - minStep * 0.5 ? _workArea.Start : 0;
        ApplyWorkArea(new WorkAreaData { Enabled = true, Start = Math.Min(start, snapped - minStep), End = snapped });
        RefreshProjectDirtyState();
        Status($"Work area Out set to {_workArea.End:0.##} s ({_workArea.Start:0.##}–{_workArea.End:0.##} s).");
    }

    internal void ToggleWorkArea()
    {
        if(OperationRunning())return;
        PushUndo();
        if (_workArea.Enabled)
        {
            ApplyWorkArea(new WorkAreaData { Enabled = false, Start = _workArea.Start, End = _workArea.End });
            Status("Work area disabled · full shot active.");
        }
        else
        {
            double start = _workArea.Start >= 0 && _workArea.Start < _workArea.End && _workArea.End <= _duration ? _workArea.Start : 0;
            double end = _workArea.End > start && _workArea.End <= _duration ? _workArea.End : _duration;
            ApplyWorkArea(new WorkAreaData { Enabled = true, Start = start, End = end });
            Status($"Work area enabled ({_workArea.Start:0.##}–{_workArea.End:0.##} s). Press B / N to set In / Out.");
        }
        RefreshProjectDirtyState();
    }

    void UpdateWorkAreaFromNavigator(double start, double end)
    {
        double minStep = 1.0 / Math.Max(1, _fps);
        double s = Math.Clamp(Math.Round(start * _fps) / _fps, 0, Math.Max(0, _duration - minStep));
        double e = Math.Clamp(Math.Round(end * _fps) / _fps, s + minStep, _duration);
        ApplyWorkArea(new WorkAreaData { Enabled = true, Start = s, End = e });
        RefreshProjectDirtyState();
    }
}
