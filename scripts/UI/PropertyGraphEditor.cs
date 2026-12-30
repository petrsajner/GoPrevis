using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace GoPrevis;

/// <summary>One in-app key clipboard shared by dope sheet and both graph modes.</summary>
public static class PropertyKeyClipboard
{
    public sealed record Key(string Channel, string Path, double Offset, ScalarKeyData Data);
    public static readonly List<Key> Items = new();
}

/// <summary>
/// Property value and signed-velocity graph. Keys and handles edit the same
/// serialized curves used by playback; the speed display is their derivative.
/// </summary>
public partial class PropertyGraphEditor : Control
{
    public List<AnimationChannelBinding> Channels { get; set; } = new();
    public double Duration { get; set; } = 8;
    public double Time { get; set; }
    public double Fps { get; set; } = 24;
    public bool SpeedMode { get; set; }
    public Action? BeginEdit;
    public Action? CancelEdit;
    /// <summary>A drag, or an edit in one step, is complete.</summary>
    public Action? EditEnded;
    public Action? Changed;
    public Action<double>? Scrub;
    public Action? SelectionChanged;
    public Func<bool>? SpaceHeld;
    public Action? PanStarted;
    public Action<string>? StatusMessage;
    /// <summary>Times of the vertical lines when a ruler above the graph already labels them.</summary>
    public Func<float, IEnumerable<double>>? TimeGrid;
    TimelineNavigationRange? _navigation;
    public TimelineNavigationRange? Navigation
    {
        get => _navigation;
        set { if (_navigation == value) return; if (_navigation != null) _navigation.Changed -= SyncNavigation; _navigation = value; if (_navigation != null) _navigation.Changed += SyncNavigation; SyncNavigation(); }
    }
    void SyncNavigation() { if (_navigation != null) { _timeFrom = _navigation.Start; _timeTo = _navigation.End; } InvalidateCurveCache(); QueueRedraw(); }
    public override void _ExitTree() { if (_navigation != null) _navigation.Changed -= SyncNavigation; }

    readonly HashSet<string> _selected = new(StringComparer.Ordinal);
    readonly Dictionary<string, KeySnapshot> _original = new(StringComparer.Ordinal);
    readonly Dictionary<string, (double In, double Out, bool Last)> _originalSpeeds = new(StringComparer.Ordinal);
    readonly List<string> _lastChannelIds = new();
    readonly Dictionary<string, CachedCurveGeometry> _curveCache = new(StringComparer.Ordinal);
    readonly record struct CurveCacheKey(bool SpeedMode, double From, double To, double Low, double High, float PlotX, float PlotY, float PlotW, float PlotH, int KeyCount, int CurveHash, int CurveHash2);
    sealed record CachedCurveGeometry(CurveCacheKey Key, List<Vector2[]> Segments);
    void InvalidateCurveCache() => _curveCache.Clear();

    double _timeFrom, _timeTo = 8, _low = -1, _high = 1;
    Vector2 _down, _last, _hoverPos = new(-1000, -1000);
    bool _gesture, _mouseInside, _altHeld, _zoomValuesOnly;
    enum DragMode { None, Keys, InHandle, OutHandle, BoxScale, Marquee, Pan, Zoom, Scrub }
    enum BoxHandle { None, Left, Right, Top, Bottom, TopLeft, TopRight, BottomLeft, BottomRight }
    enum AxisLock { None, Time, Value }
    DragMode _drag;
    BoxHandle _activeBoxHandle, _hoverBoxHandle;
    AxisLock _axisLock;
    double _boxMinT, _boxMaxT, _boxMinV, _boxMaxV;
    double _boxScaleReadoutT = 1, _boxScaleReadoutV = 1;
    string _activeIdentity = "", _activeKeyId = "";
    string _hoverChannelId = "";
    Rect2 _marquee;
    PopupMenu? _menu;
    Vector2 _menuPoint;
    bool _speedPreviously;
    double _lastTime = double.NaN;

    readonly Color _background = new("17181f"), _grid = new("2b2d37"),
        _muted = new("8f96a8"), _foreground = new("dfe3ed"), _highlight = new("f0c67c");
    static readonly Color[] DistinctCurvePalette =
    {
        new("ef7373"), new("71cf91"), new("77aaff"), new("e6b85c"),
        new("d48cf0"), new("56d4d4"), new("f2936b"), new("a8d96c")
    };
    static readonly string[] Presets = { "Linear", "Bezier", "Ease in/out", "Ease in", "Ease out", "Stop", "Hold", "Auto", "Flat" };
    static List<PropertyKeyClipboard.Key> Clipboard => PropertyKeyClipboard.Items;

    sealed record KeySnapshot(double Time, double Value, string Interpolation,
        double InSlope, double OutSlope, double InWeight, double OutWeight, bool BrokenTangents);
    sealed record KeyRef(AnimationChannelBinding Binding, ScalarAnimationCurve Curve, ScalarKeyData Key)
    {
        public string Identity => Binding.Identity + "/" + Key.Id;
    }

    public int SelectedKeyCount => SelectedKeys().Count();
    public double? SelectedTime => SelectedKeys().FirstOrDefault()?.Key.Time;
    public double? SelectedValue => SelectedKeys().FirstOrDefault()?.Key.Value;
    public double? SelectedSpeed => SelectedKeys().FirstOrDefault() is { } key ? KeySpeed(key) : null;
    internal double[] SelectedKeyTimes() => SelectedKeys().Select(k => k.Key.Time).ToArray();
    internal (double From, double To, double Low, double High) ViewBounds => (_timeFrom, _timeTo, _low, _high);
    internal Rect2 PlotRect => Plot;
    internal Vector2 KeyScreenPoint(string channelIdentity, string keyId)
    {
        var key = AllKeys().FirstOrDefault(k => k.Binding.Identity == channelIdentity && k.Key.Id == keyId);
        return key == null ? new Vector2(float.NaN, float.NaN) : Point(key.Key.Time, SpeedMode ? KeySpeed(key) : key.Key.Value);
    }
    internal Vector2 TangentScreenPoint(string channelIdentity, string keyId, bool incoming)
    {
        var key = AllKeys().FirstOrDefault(k => k.Binding.Identity == channelIdentity && k.Key.Id == keyId);
        return key == null ? new Vector2(float.NaN, float.NaN) : HandlePoint(key, incoming);
    }
    internal Rect2 GroupBoxRect() => ComputeGroupBoxRect(out _, out _, out _, out _) ? _cachedGroupRect : new Rect2();
    internal Vector2 GroupBoxHandleScreenPoint(string handleName)
    {
        if (!ComputeGroupBoxRect(out _, out _, out _, out _)) return new Vector2(float.NaN, float.NaN);
        var h = handleName switch
        {
            "Left" => BoxHandle.Left,
            "Right" => BoxHandle.Right,
            "Top" => BoxHandle.Top,
            "Bottom" => BoxHandle.Bottom,
            "TopLeft" => BoxHandle.TopLeft,
            "TopRight" => BoxHandle.TopRight,
            "BottomLeft" => BoxHandle.BottomLeft,
            "BottomRight" => BoxHandle.BottomRight,
            _ => BoxHandle.None
        };
        return h == BoxHandle.None ? new Vector2(float.NaN, float.NaN) : BoxHandleCenter(_cachedGroupRect, h);
    }
    Rect2 _cachedGroupRect;
    Rect2 Plot => new(new Vector2(68, 28), new Vector2(Math.Max(30, Size.X - 84), Math.Max(30, Size.Y - (TimeGrid == null ? 58 : 46))));

    public override void _Ready()
    {
        FocusMode = FocusModeEnum.All;
        MouseFilter = MouseFilterEnum.Stop;
        CustomMinimumSize = new Vector2(280, 146);
        TooltipText = "Property curve graph · Alt+Click curve to add key · Drag selection box handles to scale group · Ctrl+C/V to copy/paste keys · Wheel zooms time and values at the mouse, Alt+wheel only time, Ctrl+wheel only values · Middle button or Space+drag pans · Alt+middle button zooms each way by dragging · Drag the numbers on the left to stretch values · F frames the selected keys or the curves, Shift+F the whole shot";
        MouseEntered += () => { _mouseInside = true; QueueRedraw(); };
        MouseExited += () => { _mouseInside = false; _hoverChannelId = ""; _hoverBoxHandle = BoxHandle.None; MouseDefaultCursorShape = CursorShape.Arrow; QueueRedraw(); };
    }

    public override void _Process(double delta)
    {
        bool channelsChanged = Channels.Count != _lastChannelIds.Count;
        if (!channelsChanged)
            for (int i = 0; i < Channels.Count; i++)
                if (!string.Equals(Channels[i].Identity, _lastChannelIds[i], StringComparison.Ordinal))
                { channelsChanged = true; break; }
        if (channelsChanged || _speedPreviously != SpeedMode)
        {
            _lastChannelIds.Clear();
            for (int i = 0; i < Channels.Count; i++) _lastChannelIds.Add(Channels[i].Identity);
            _speedPreviously = SpeedMode;
            _selected.RemoveWhere(id => !AllKeys().Any(k => k.Identity == id));
            InvalidateCurveCache();
            if (_navigation == null) FitCurves(); else FitValues();
        }
        bool altNow = Input.IsKeyPressed(Key.Alt);
        if (altNow != _altHeld) { _altHeld = altNow; if (_mouseInside) QueueRedraw(); }
        if (_lastTime != Time) { _lastTime = Time; QueueRedraw(); }
    }

    Color ChannelColor(int index)
    {
        if (index < 0 || index >= Channels.Count) return _highlight;
        var baseColor = Channels[index].Color;
        // Keep standard X/Y/Z axis colors when unambiguous; assign distinct palette colors if two visible curves share a color.
        bool duplicate = false;
        for (int i = 0; i < index; i++)
            if (Channels[i].Color.IsEqualApprox(baseColor)) { duplicate = true; break; }
        return duplicate ? DistinctCurvePalette[index % DistinctCurvePalette.Length] : baseColor;
    }
    Color ChannelColor(AnimationChannelBinding binding)
    {
        int idx = Channels.IndexOf(binding);
        return idx >= 0 ? ChannelColor(idx) : binding.Color;
    }

    static string ChannelDisplayName(AnimationChannelBinding c)
    {
        string group = c.Group.Replace("/", " · ");
        string suffix = string.IsNullOrEmpty(c.Unit) ? "" : $" ({c.Unit})";
        return $"{c.TargetName} · {group} · {c.Label}{suffix}";
    }

    IEnumerable<KeyRef> AllKeys()
    {
        foreach (var channel in Channels)
        {
            var curve = channel.Curve();
            if (curve == null) continue;
            foreach (var key in curve.Keys)
                if (double.IsFinite(key.Time) && double.IsFinite(key.Value))
                    yield return new KeyRef(channel, curve, key);
        }
    }
    IEnumerable<KeyRef> SelectedKeys() => AllKeys().Where(k => _selected.Contains(k.Identity));
    KeyRef? ActiveKey() => AllKeys().FirstOrDefault(k => k.Binding.Identity == _activeIdentity && k.Key.Id == _activeKeyId);
    static ScalarKeyData[] Ordered(ScalarAnimationCurve curve) => curve.Keys.Where(k => double.IsFinite(k.Time) && double.IsFinite(k.Value)).OrderBy(k => k.Time).ToArray();
    static double IntervalBefore(KeyRef key)
    { var previous = Ordered(key.Curve).LastOrDefault(k => k.Time < key.Key.Time - 1e-8); return previous == null ? 0 : key.Key.Time - previous.Time; }
    static double IntervalAfter(KeyRef key)
    { var next = Ordered(key.Curve).FirstOrDefault(k => k.Time > key.Key.Time + 1e-8); return next == null ? 0 : next.Time - key.Key.Time; }
    static double KeySpeed(KeyRef key)
    {
        double after = IntervalAfter(key);
        return PropertyCurveRuntime.Velocity(key.Curve,
            after > 0 ? key.Key.Time + Math.Min(after * .0001, .00001) : key.Key.Time - .00001);
    }
    static double HandleSlope(KeyRef key, bool incoming)
    {
        if (incoming)
        {
            var previous = Ordered(key.Curve).LastOrDefault(k => k.Time < key.Key.Time - 1e-8);
            if (previous == null) return 0;
            if (previous.Interpolation == "Bezier") return key.Key.InSlope;
            return PropertyCurveRuntime.Velocity(key.Curve, key.Key.Time - Math.Min((key.Key.Time - previous.Time) * .0001, .00001));
        }
        double duration = IntervalAfter(key);
        if (duration <= 0) return 0;
        if (key.Key.Interpolation == "Bezier") return key.Key.OutSlope;
        return PropertyCurveRuntime.Velocity(key.Curve, key.Key.Time + Math.Min(duration * .0001, .00001));
    }
    Vector2 Point(double time, double value)
    {
        var p = Plot;
        return p.Position + new Vector2((float)((time - _timeFrom) / Math.Max(1e-9, _timeTo - _timeFrom)),
            (float)(1 - (value - _low) / Math.Max(1e-9, _high - _low))) * p.Size;
    }
    double Seconds(float x) => _timeFrom + (x - Plot.Position.X) / Plot.Size.X * (_timeTo - _timeFrom);
    double Value(float y) => _high - (y - Plot.Position.Y) / Plot.Size.Y * (_high - _low);
    double Snap(double time) => Math.Clamp(Math.Round(time * Math.Max(1, Fps)) / Math.Max(1, Fps), 0, Math.Max(0, Duration));
    static string Number(double value)
    {
        if (Math.Abs(value) < 1e-10) return "0";
        if (Math.Abs(value) is > 99999 or > 0 and < .001) return value.ToString("0.##e+0", CultureInfo.InvariantCulture);
        return value.ToString("0.###", CultureInfo.InvariantCulture);
    }
    static double NiceStep(double range, int targetTicks)
    {
        if (!double.IsFinite(range) || range <= 1e-12) return 1;
        double raw = range / Math.Max(2, targetTicks);
        double mag = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        double norm = raw / mag;
        double step = norm <= 1.2 ? 1 : norm <= 2.5 ? 2 : norm <= 5.5 ? 5 : 10;
        return step * mag;
    }
    static double ClampValue(AnimationChannelBinding binding, double value)
    {
        if (!double.IsFinite(value)) return binding.Read();
        double next = double.IsFinite(binding.Minimum) && double.IsFinite(binding.Maximum) && binding.Maximum > binding.Minimum
            ? Math.Clamp(value, binding.Minimum, binding.Maximum) : value;
        return binding.Discrete ? Math.Round(next) : next;
    }

    public void RefreshView(bool fit = false)
    {
        if (fit) FitCurves();
        QueueRedraw();
    }
    public void FitCurves()
    {
        if (_navigation != null) _navigation.FitShot();
        else { _timeFrom = 0; _timeTo = Math.Max(.1, Duration); }
        FitValues();
    }
    public void FitValues() => FitValues(Channels, _timeFrom, _timeTo);
    void FitValues(IReadOnlyCollection<AnimationChannelBinding> channels, double from, double to)
    {
        double min = double.PositiveInfinity, max = double.NegativeInfinity;
        foreach (var channel in channels)
        {
            var curve = channel.Curve();
            for (int i = 0; i <= 192; i++)
            {
                double t = from + (to - from) * i / 192.0;
                double v = SpeedMode ? PropertyCurveRuntime.Velocity(curve, t)
                    : PropertyCurveRuntime.Evaluate(curve, t, channel.Read());
                if (!double.IsFinite(v)) continue;
                min = Math.Min(min, v); max = Math.Max(max, v);
            }
            if (!SpeedMode && curve != null)
                foreach (var key in curve.Keys.Where(k => k.Time >= from && k.Time <= to)) { min = Math.Min(min, key.Value); max = Math.Max(max, key.Value); }
        }
        if (!double.IsFinite(min) || !double.IsFinite(max)) { min = -1; max = 1; }
        if (SpeedMode && channels == Channels) { min = Math.Min(0, min); max = Math.Max(0, max); }
        double span = max - min;
        if (span < .000001) span = Math.Max(1, Math.Abs(max) * .2);
        _low = min - span * .18;
        _high = max + span * .18;
        InvalidateCurveCache();
        QueueRedraw();
    }
    /// <summary>Fills the graph, in time and in value, with the selected keys, or with all keys of the shown curves.</summary>
    /// <returns>False when the curves have no keys.</returns>
    public bool FrameSelection()
    {
        var keys = SelectedKeys().ToArray(); if (keys.Length == 0) keys = AllKeys().ToArray();
        if (keys.Length == 0) return false;
        double from = keys.Min(k => k.Key.Time), to = keys.Max(k => k.Key.Time);
        if (_navigation != null) { if (!_navigation.FitKeys(new[] { from, to })) return false; }
        else { double around = Math.Max(.25, (to - from) * .12); _timeFrom = from - around; _timeTo = to + around; }
        // One moment has no height of its own, so the curve around it decides.
        if (to - from < 1e-6) (from, to) = (_timeFrom, _timeTo);
        FitValues(keys.Select(k => k.Binding).Distinct().ToArray(), from, to); return true;
    }

    CurveCacheKey BuildCurveCacheKey(AnimationChannelBinding channel, ScalarAnimationCurve? curve, Rect2 plot)
    {
        var h1 = new HashCode();
        var h2 = new HashCode();
        int count = curve?.Keys.Count ?? 0;
        if (count == 0)
        {
            double constant = SpeedMode ? 0 : channel.Read();
            h1.Add(constant);
            h2.Add(BitConverter.DoubleToInt64Bits(constant));
        }
        else
        {
            h1.Add(curve!.Discrete);
            h2.Add(count);
            for (int i = 0; i < count; i++)
            {
                var k = curve.Keys[i];
                h1.Add(k.Time); h1.Add(k.Value); h1.Add(k.Interpolation);
                h1.Add(k.InSlope); h1.Add(k.OutSlope); h1.Add(k.InWeight); h1.Add(k.OutWeight); h1.Add(k.BrokenTangents);
                h2.Add(i); h2.Add(BitConverter.DoubleToInt64Bits(k.Time)); h2.Add(BitConverter.DoubleToInt64Bits(k.Value));
                h2.Add(BitConverter.DoubleToInt64Bits(k.InSlope)); h2.Add(BitConverter.DoubleToInt64Bits(k.OutSlope));
            }
        }
        return new CurveCacheKey(SpeedMode, _timeFrom, _timeTo, _low, _high,
            plot.Position.X, plot.Position.Y, plot.Size.X, plot.Size.Y, count, h1.ToHashCode(), h2.ToHashCode());
    }

    List<Vector2[]> SampleCurveSegments(AnimationChannelBinding channel, ScalarAnimationCurve? curve, Rect2 plot)
    {
        var segments = new List<Vector2[]>();
        bool hasKeys = curve != null && curve.Keys.Count > 0;
        if (!hasKeys)
        {
            double value = SpeedMode ? 0 : channel.Read();
            if (double.IsFinite(value))
            {
                var a = Point(_timeFrom, value);
                if (a.Y >= plot.Position.Y - 1 && a.Y <= plot.End.Y + 1)
                    segments.Add(new[] { a, Point(_timeTo, value) });
            }
            return segments;
        }
        int samples = Math.Clamp((int)plot.Size.X, 96, 1400);
        var current = new List<Vector2>(Math.Min(samples + 1, 256));
        double fallback = channel.Read();
        for (int i = 0; i <= samples; i++)
        {
            double t = _timeFrom + (_timeTo - _timeFrom) * i / samples;
            double value = SpeedMode ? PropertyCurveRuntime.Velocity(curve, t)
                : PropertyCurveRuntime.Evaluate(curve, t, fallback);
            var at = Point(t, value);
            if (double.IsFinite(value) && at.Y >= plot.Position.Y - 1 && at.Y <= plot.End.Y + 1)
                current.Add(at);
            else if (current.Count > 0)
            {
                if (current.Count >= 2) segments.Add(current.ToArray());
                current.Clear();
            }
        }
        if (current.Count >= 2) segments.Add(current.ToArray());
        return segments;
    }

    static float SegmentDistance(Vector2 p, Vector2 a, Vector2 b)
    {
        var d = b - a;
        float lenSq = d.LengthSquared();
        if (lenSq < 1e-6f) return p.DistanceTo(a);
        float t = Math.Clamp((p - a).Dot(d) / lenSq, 0f, 1f);
        return p.DistanceTo(a + d * t);
    }

    AnimationChannelBinding? HitCurve(Vector2 at, float maxPixels = 16f)
    {
        var plot = Plot;
        if (!plot.Grow(8).HasPoint(at) || Channels.Count == 0) return null;
        double tAt = Seconds(at.X);
        AnimationChannelBinding? best = null;
        float bestDist = maxPixels;
        for (int ci = 0; ci < Channels.Count; ci++)
        {
            var channel = Channels[ci];
            var curve = channel.Curve();
            float dist = float.PositiveInfinity;
            // Direct vertical sample at cursor X
            double valAt = SpeedMode ? PropertyCurveRuntime.Velocity(curve, tAt)
                : PropertyCurveRuntime.Evaluate(curve, tAt, channel.Read());
            if (double.IsFinite(valAt))
                dist = MathF.Abs(Point(tAt, valAt).Y - at.Y);
            // Also check nearby polyline segments for steep curves
            var cacheKey = BuildCurveCacheKey(channel, curve, plot);
            if (!_curveCache.TryGetValue(channel.Identity, out var cached) || cached.Key != cacheKey)
                _curveCache[channel.Identity] = cached = new CachedCurveGeometry(cacheKey, SampleCurveSegments(channel, curve, plot));
            foreach (var seg in cached.Segments)
            {
                for (int i = 1; i < seg.Length; i++)
                {
                    if ((seg[i - 1].X < at.X - maxPixels && seg[i].X < at.X - maxPixels) ||
                        (seg[i - 1].X > at.X + maxPixels && seg[i].X > at.X + maxPixels)) continue;
                    float d = SegmentDistance(at, seg[i - 1], seg[i]);
                    if (d < dist) dist = d;
                }
            }
            // Overlap tie-breaker: preserve channel order (X -> Y -> Z) when curves overlap within 1.5 px.
            if (dist <= maxPixels && (best == null || dist < bestDist - 1.5f))
            {
                best = channel;
                bestDist = dist;
            }
        }
        return best;
    }

    bool ComputeGroupBoxRect(out double minT, out double maxT, out double minV, out double maxV)
    {
        minT = double.PositiveInfinity; maxT = double.NegativeInfinity;
        minV = double.PositiveInfinity; maxV = double.NegativeInfinity;
        int count = 0;
        foreach (var key in SelectedKeys())
        {
            double v = SpeedMode ? KeySpeed(key) : key.Key.Value;
            if (!double.IsFinite(key.Key.Time) || !double.IsFinite(v)) continue;
            minT = Math.Min(minT, key.Key.Time); maxT = Math.Max(maxT, key.Key.Time);
            minV = Math.Min(minV, v); maxV = Math.Max(maxV, v);
            count++;
        }
        if (count < 2) { _cachedGroupRect = new Rect2(); return false; }
        var pTL = Point(minT, maxV);
        var pBR = Point(maxT, minV);
        const float pad = 12f;
        float x0 = Math.Min(pTL.X, pBR.X) - pad;
        float x1 = Math.Max(pTL.X, pBR.X) + pad;
        float y0 = Math.Min(pTL.Y, pBR.Y) - pad;
        float y1 = Math.Max(pTL.Y, pBR.Y) + pad;
        if (x1 - x0 < 32f) { float mid = (x0 + x1) * .5f; x0 = mid - 16f; x1 = mid + 16f; }
        if (y1 - y0 < 26f) { float mid = (y0 + y1) * .5f; y0 = mid - 13f; y1 = mid + 13f; }
        _cachedGroupRect = new Rect2(new Vector2(x0, y0), new Vector2(x1 - x0, y1 - y0));
        return true;
    }

    static Vector2 BoxHandleCenter(Rect2 rect, BoxHandle h) => h switch
    {
        BoxHandle.Left => new Vector2(rect.Position.X, rect.Position.Y + rect.Size.Y * .5f),
        BoxHandle.Right => new Vector2(rect.End.X, rect.Position.Y + rect.Size.Y * .5f),
        BoxHandle.Top => new Vector2(rect.Position.X + rect.Size.X * .5f, rect.Position.Y),
        BoxHandle.Bottom => new Vector2(rect.Position.X + rect.Size.X * .5f, rect.End.Y),
        BoxHandle.TopLeft => rect.Position,
        BoxHandle.TopRight => new Vector2(rect.End.X, rect.Position.Y),
        BoxHandle.BottomLeft => new Vector2(rect.Position.X, rect.End.Y),
        BoxHandle.BottomRight => rect.End,
        _ => rect.GetCenter()
    };

    BoxHandle HitBoxHandle(Vector2 at)
    {
        if (!ComputeGroupBoxRect(out _, out _, out _, out _)) return BoxHandle.None;
        var rect = _cachedGroupRect;
        BoxHandle[] handles = SpeedMode
            ? new[] { BoxHandle.Left, BoxHandle.Right }
            : new[] { BoxHandle.TopLeft, BoxHandle.TopRight, BoxHandle.BottomLeft, BoxHandle.BottomRight, BoxHandle.Left, BoxHandle.Right, BoxHandle.Top, BoxHandle.Bottom };
        BoxHandle best = BoxHandle.None;
        float bestDist = 9f;
        foreach (var h in handles)
        {
            float d = at.DistanceTo(BoxHandleCenter(rect, h));
            if (d < bestDist) { bestDist = d; best = h; }
        }
        return best;
    }

    static CursorShape CursorForBoxHandle(BoxHandle h) => h switch
    {
        BoxHandle.Left or BoxHandle.Right => CursorShape.Hsize,
        BoxHandle.Top or BoxHandle.Bottom => CursorShape.Vsize,
        BoxHandle.TopLeft or BoxHandle.BottomRight => CursorShape.Fdiagsize,
        BoxHandle.TopRight or BoxHandle.BottomLeft => CursorShape.Bdiagsize,
        _ => CursorShape.Arrow
    };

    public override void _Draw()
    {
        var font = ThemeDB.FallbackFont;
        DrawRect(new Rect2(Vector2.Zero, Size), _background);
        var plot = Plot;
        DrawRect(plot, new Color("1c1e26"));

        // Before the beginning and after the end of the shot there is nothing to edit.
        foreach (var (from, to) in new[] { (_timeFrom, 0.0), (Duration, _timeTo) })
            if (to > from && _navigation?.Minimum >= 0) { float a = Math.Max(plot.Position.X, Point(from, 0).X), b = Math.Min(plot.End.X, Point(to, 0).X); if (b > a) DrawRect(new Rect2(a, plot.Position.Y, b - a, plot.Size.Y), new Color(0, 0, 0, .28f)); }

        // Nice-step value gridlines
        double vRange = Math.Max(1e-9, _high - _low);
        double vStep = NiceStep(vRange, Math.Clamp((int)(plot.Size.Y / 38f), 3, 8));
        double vFirst = Math.Ceiling(_low / vStep) * vStep;
        for (double v = vFirst; v <= _high + vStep * 0.001; v += vStep)
        {
            float y = Point(_timeFrom, v).Y;
            if (y < plot.Position.Y - 1 || y > plot.End.Y + 1) continue;
            bool isZero = Math.Abs(v) < vStep * 1e-4;
            DrawLine(new Vector2(plot.Position.X, y), new Vector2(plot.End.X, y), isZero ? new Color("5a6278") : _grid, isZero ? 1.2f : 1f);
            DrawString(font, new Vector2(4, y + 4), Number(v), fontSize: 10, modulate: isZero ? _foreground : _muted);
        }
        // Nice-step time gridlines
        double tRange = Math.Max(1e-9, _timeTo - _timeFrom);
        double tStep = NiceStep(tRange, Math.Clamp((int)(plot.Size.X / 95f), 4, 12));
        double tFirst = Math.Ceiling(_timeFrom / tStep) * tStep;
        if (TimeGrid != null)
            foreach (double t in TimeGrid(plot.Size.X)) DrawLine(new Vector2(Point(t, 0).X, plot.Position.Y), new Vector2(Point(t, 0).X, plot.End.Y), _grid);
        else for (double t = tFirst; t <= _timeTo + tStep * 0.001; t += tStep)
        {
            float x = Point(t, 0).X;
            if (x < plot.Position.X - 1 || x > plot.End.X + 1) continue;
            DrawLine(new Vector2(x, plot.Position.Y), new Vector2(x, plot.End.Y), _grid);
            DrawString(font, new Vector2(Math.Min(x - 10, Size.X - 64), plot.End.Y + 17), TimelineTimeText.Label(t, tRange), fontSize: 10, modulate: _muted);
        }
        DrawRect(plot, new Color("353744"), false, 1f);

        // Header title
        DrawString(font, new Vector2(8, 18), SpeedMode ? "SPEED  ·  units / s" : "VALUE GRAPH", fontSize: 11, modulate: _foreground);

        if (Channels.Count == 0)
        {
            // Clean empty state when no parameter channel is selected
            var center = plot.GetCenter();
            var cardW = Math.Min(420f, plot.Size.X - 24f);
            var cardRect = new Rect2(center - new Vector2(cardW * .5f, 28f), new Vector2(cardW, 56f));
            DrawRect(cardRect, new Color(0.11f, 0.12f, 0.16f, 0.90f), true);
            DrawRect(cardRect, new Color("3f4152"), false, 1f);
            DrawString(font, cardRect.Position + new Vector2(14, 22), "Select a parameter in the property tree on the left", fontSize: 12, modulate: _foreground);
            DrawString(font, cardRect.Position + new Vector2(14, 41), "Click one parameter to edit its curve · Shift+click to compare multiple", fontSize: 10, modulate: _muted);
        }
        else
        {
            if (_curveCache.Count > Math.Max(32, Channels.Count * 2)) _curveCache.Clear();
            for (int ci = 0; ci < Channels.Count; ci++)
            {
                var channel = Channels[ci];
                var curve = channel.Curve();
                Color color = ChannelColor(ci);
                bool hasKeys = curve != null && curve.Keys.Count > 0;
                bool hovered = channel.Identity == _hoverChannelId;
                if (!hasKeys) color.A = hovered ? .75f : .42f;
                var cacheKey = BuildCurveCacheKey(channel, curve, plot);
                if (!_curveCache.TryGetValue(channel.Identity, out var cached) || cached.Key != cacheKey)
                    _curveCache[channel.Identity] = cached = new CachedCurveGeometry(cacheKey, SampleCurveSegments(channel, curve, plot));
                float width = hovered ? 2.8f : 1.9f;
                foreach (var segment in cached.Segments)
                    DrawPolyline(segment, hovered ? color.Lightened(.12f) : color, width, true);
            }

            // Draw Group Transform Bounding Box behind keys so keys remain crystal-clear and clickable
            if (ComputeGroupBoxRect(out _, out _, out _, out _))
                DrawGroupTransformBox(font, _cachedGroupRect);

            // Draw all keyframes & Bezier tangent handles
            foreach (var key in AllKeys())
            {
                var at = Point(key.Key.Time, SpeedMode ? KeySpeed(key) : key.Key.Value);
                if (!plot.Grow(7).HasPoint(at)) continue;
                bool selected = _selected.Contains(key.Identity);
                var keyColor = ChannelColor(key.Binding);
                if (selected) DrawHandles(key);
                DrawDiamond(at, new Color("14151b"), selected ? 6.8f : 5.4f);
                DrawDiamond(at, selected ? _highlight : keyColor, selected ? 5.2f : 4.0f);
            }

            // Live Alt+Click key-insertion preview directly on the hovered curve!
            if (_mouseInside && _altHeld && _drag == DragMode.None && plot.HasPoint(_hoverPos))
            {
                var targetCh = HitCurve(_hoverPos, 18f) ?? (Channels.Count == 1 ? Channels[0] : null);
                if (targetCh != null)
                {
                    double tSnap = Snap(Seconds(_hoverPos.X));
                    double vPreview = SpeedMode
                        ? PropertyCurveRuntime.Velocity(targetCh.Curve(), tSnap)
                        : HitCurve(_hoverPos, 18f) != null
                            ? PropertyCurveRuntime.Evaluate(targetCh.Curve(), tSnap, targetCh.Read())
                            : ClampValue(targetCh, Value(_hoverPos.Y));
                    var pt = Point(tSnap, vPreview);
                    if (plot.Grow(4).HasPoint(pt))
                    {
                        var c = ChannelColor(targetCh).Lightened(.2f);
                        DrawCircle(pt, 7.5f, new Color(c.R, c.G, c.B, 0.25f));
                        DrawDiamond(pt, c, 5f);
                        DrawLine(pt + new Vector2(-3, 0), pt + new Vector2(3, 0), new Color("15151b"), 1.5f);
                        DrawLine(pt + new Vector2(0, -3), pt + new Vector2(0, 3), new Color("15151b"), 1.5f);
                        string tag = $"+ Key: {targetCh.Group.Split('/').Last()} · {targetCh.Label} @ {tSnap:0.##}s";
                        float w = Math.Clamp(tag.Length * 6.2f + 14f, 110f, 260f);
                        var tagPos = new Vector2(Math.Clamp(pt.X + 10, plot.Position.X + 4, plot.End.X - w - 4), Math.Clamp(pt.Y - 24, plot.Position.Y + 4, plot.End.Y - 22));
                        DrawRect(new Rect2(tagPos, new Vector2(w, 19)), new Color(0.10f, 0.11f, 0.15f, 0.94f), true);
                        DrawRect(new Rect2(tagPos, new Vector2(w, 19)), c, false, 1f);
                        DrawString(font, tagPos + new Vector2(6, 13), tag, fontSize: 10, modulate: new Color("f4f1fc"));
                    }
                }
            }

            // Color-coded Curve Legend Card (top-left inside plot)
            DrawLegendCard(font, plot);

            // Hover curve / key coordinate pill (top-right inside plot)
            if (_mouseInside && _drag == DragMode.None && plot.HasPoint(_hoverPos))
            {
                var hoverCh = Channels.FirstOrDefault(c => c.Identity == _hoverChannelId);
                double tCur = Seconds(_hoverPos.X);
                string readout = hoverCh != null
                    ? $"{hoverCh.Group.Split('/').Last()} · {hoverCh.Label}   {tCur:0.##} s   {Number(SpeedMode ? PropertyCurveRuntime.Velocity(hoverCh.Curve(), tCur) : PropertyCurveRuntime.Evaluate(hoverCh.Curve(), tCur, hoverCh.Read()))}{(string.IsNullOrEmpty(hoverCh.Unit) ? "" : " " + hoverCh.Unit)}"
                    : $"{tCur:0.##} s   {Number(Value(_hoverPos.Y))}";
                float rw = Math.Clamp(readout.Length * 6.1f + 14f, 90f, 300f);
                var rPos = new Vector2(plot.End.X - rw - 6, plot.Position.Y + 6);
                DrawRect(new Rect2(rPos, new Vector2(rw, 19)), new Color(0.10f, 0.11f, 0.15f, 0.86f), true);
                DrawRect(new Rect2(rPos, new Vector2(rw, 19)), hoverCh != null ? ChannelColor(hoverCh) : new Color("3d4050"), false, 1f);
                DrawString(font, rPos + new Vector2(7, 13), readout, fontSize: 10, modulate: _foreground);
            }
        }

        // Playhead
        float playhead = Point(Time, 0).X;
        if (playhead >= plot.Position.X && playhead <= plot.End.X)
        {
            DrawLine(new Vector2(playhead, plot.Position.Y - 6), new Vector2(playhead, plot.End.Y), new Color("d9c8ff"), 1.5f);
            DrawColoredPolygon(new[] { new Vector2(playhead - 4, plot.Position.Y - 7), new Vector2(playhead + 4, plot.Position.Y - 7), new Vector2(playhead, plot.Position.Y) }, new Color("d9c8ff"));
        }

        if (_drag == DragMode.Keys && _axisLock != AxisLock.None && ActiveKey() is { } lockedKey)
        {
            var pt = Point(lockedKey.Key.Time, SpeedMode ? KeySpeed(lockedKey) : lockedKey.Key.Value);
            var guideColor = _axisLock == AxisLock.Time ? new Color("77aaff") : new Color("71cf91");
            if (_axisLock == AxisLock.Time)
                DrawLine(new Vector2(plot.Position.X, pt.Y), new Vector2(plot.End.X, pt.Y), new Color(guideColor.R, guideColor.G, guideColor.B, 0.55f), 1.3f);
            else
                DrawLine(new Vector2(pt.X, plot.Position.Y), new Vector2(pt.X, plot.End.Y), new Color(guideColor.R, guideColor.G, guideColor.B, 0.55f), 1.3f);
            string badge = _axisLock == AxisLock.Time ? "LOCK TIME (Shift)" : "LOCK VALUE (Shift)";
            var bPos = new Vector2(Math.Clamp(pt.X + 12, plot.Position.X + 6, plot.End.X - 130), Math.Clamp(pt.Y - 26, plot.Position.Y + 6, plot.End.Y - 22));
            DrawRect(new Rect2(bPos, new Vector2(124, 19)), new Color(0.10f, 0.11f, 0.15f, 0.94f), true);
            DrawRect(new Rect2(bPos, new Vector2(124, 19)), guideColor, false, 1.2f);
            DrawString(font, bPos + new Vector2(6, 13), badge, fontSize: 10, modulate: guideColor.Lightened(0.25f));
        }

        if (_drag == DragMode.Marquee)
        {
            DrawRect(_marquee, new Color(.55f, .45f, .92f, .15f));
            DrawRect(_marquee, new Color("b69cf4"), false, 1.3f);
        }

        string hint = SelectedKeyCount >= 2
            ? $"{SelectedKeyCount} keys · Box handles: scale (Alt=center) · Shift+drag: lock axis · F9: Easy Ease · Ctrl+X/C/V · Del"
            : SelectedKeyCount == 1
                ? "1 key · Shift+drag: lock Time/Value · Alt+Click curve: add key · F9: Easy Ease · Ctrl+X/C/V · RMB: easing"
                : "Alt+Click curve: add key · Shift+scrub: snap to key · Shift+click tree: multi-curve · Ctrl+A · F: frame";
        DrawString(font, new Vector2(8, Size.Y - 4), hint, fontSize: 10, modulate: _muted);
    }

    void DrawLegendCard(Font font, Rect2 plot)
    {
        if (Channels.Count == 0) return;
        // Draw color-coded parameter chips in the header bar above the plot (never obscures curves or keyframes!).
        float x = SpeedMode ? 148f : 112f;
        float maxRight = Size.X - 10f;
        float chipY = 4f, chipH = 19f;
        int drawn = 0;
        for (int i = 0; i < Channels.Count; i++)
        {
            var c = Channels[i];
            var col = ChannelColor(i);
            bool hovered = c.Identity == _hoverChannelId;
            double curVal = SpeedMode ? PropertyCurveRuntime.Velocity(c.Curve(), Time) : c.Read();
            string unit = SpeedMode ? (string.IsNullOrEmpty(c.Unit) ? "/s" : c.Unit + "/s") : c.Unit;
            string shortGroup = c.Group.Split('/').Last();
            string label = $"{c.TargetName} · {shortGroup} · {c.Label} = {Number(curVal)}{(string.IsNullOrEmpty(unit) ? "" : " " + unit)}";
            float chipW = Math.Clamp(label.Length * 6.0f + 24f, 92f, 260f);
            bool hasMoreAfter = i < Channels.Count - 1;
            float reserve = hasMoreAfter ? 52f : 0f;
            if (x + chipW + reserve > maxRight)
            {
                int remaining = Channels.Count - drawn;
                if (remaining > 0 && x + 46f <= maxRight)
                {
                    string more = $"+{remaining} more";
                    float mw = more.Length * 6.0f + 12f;
                    var mr = new Rect2(x, chipY, mw, chipH);
                    DrawRect(mr, new Color(0.14f, 0.15f, 0.20f, 0.92f), true);
                    DrawRect(mr, new Color("3f4254"), false, 1f);
                    DrawString(font, new Vector2(x + 6, chipY + 13), more, fontSize: 10, modulate: _muted);
                }
                break;
            }
            var chipRect = new Rect2(x, chipY, chipW, chipH);
            DrawRect(chipRect, hovered ? new Color(col.R, col.G, col.B, 0.22f) : new Color(0.13f, 0.14f, 0.19f, 0.94f), true);
            DrawRect(chipRect, hovered ? col : new Color(col.R, col.G, col.B, 0.55f), false, hovered ? 1.4f : 1f);
            DrawRect(new Rect2(x + 6, chipY + 5, 8, 8), col, true);
            int maxChars = Math.Max(8, (int)((chipW - 22f) / 5.9f));
            string txt = label.Length <= maxChars ? label : label[..Math.Max(1, maxChars - 1)] + "…";
            DrawString(font, new Vector2(x + 18, chipY + 13), txt, fontSize: 10, modulate: hovered ? Colors.White : _foreground);
            x += chipW + 6f;
            drawn++;
        }
    }

    void DrawGroupTransformBox(Font font, Rect2 rect)
    {
        var border = _drag == DragMode.BoxScale ? new Color("ffdc62") : new Color(0.94f, 0.78f, 0.49f, 0.82f);
        DrawRect(rect, new Color(0.94f, 0.78f, 0.49f, _drag == DragMode.BoxScale ? 0.10f : 0.05f), true);
        DrawRect(rect, border, false, _drag == DragMode.BoxScale ? 1.6f : 1.2f);
        BoxHandle[] handles = SpeedMode
            ? new[] { BoxHandle.Left, BoxHandle.Right }
            : new[] { BoxHandle.TopLeft, BoxHandle.TopRight, BoxHandle.BottomLeft, BoxHandle.BottomRight, BoxHandle.Left, BoxHandle.Right, BoxHandle.Top, BoxHandle.Bottom };
        foreach (var h in handles)
        {
            var c = BoxHandleCenter(rect, h);
            bool active = (_drag == DragMode.BoxScale && _activeBoxHandle == h) || (_drag == DragMode.None && _hoverBoxHandle == h);
            float r = active ? 4.8f : 3.8f;
            DrawRect(new Rect2(c - Vector2.One * r, Vector2.One * (r * 2f)), active ? new Color("ffdc62") : new Color("1b1c24"), true);
            DrawRect(new Rect2(c - Vector2.One * r, Vector2.One * (r * 2f)), border, false, 1.3f);
        }
        if (_drag == DragMode.BoxScale)
        {
            string info = SpeedMode ? $"Time ×{_boxScaleReadoutT:0.##}" : $"Time ×{_boxScaleReadoutT:0.##} · Val ×{_boxScaleReadoutV:0.##}";
            var pos = new Vector2(Math.Clamp(rect.Position.X, Plot.Position.X + 4, Plot.End.X - 150), Math.Max(Plot.Position.Y + 4, rect.Position.Y - 22));
            DrawRect(new Rect2(pos, new Vector2(142, 19)), new Color(0.10f, 0.11f, 0.15f, 0.92f), true);
            DrawRect(new Rect2(pos, new Vector2(142, 19)), new Color("ffdc62"), false, 1f);
            DrawString(font, pos + new Vector2(7, 13), info, fontSize: 10, modulate: new Color("ffdc62"));
        }
    }

    void DrawDiamond(Vector2 p, Color color, float radius)
        => DrawColoredPolygon(new[] { p + new Vector2(0, -radius), p + new Vector2(radius, 0), p + new Vector2(0, radius), p + new Vector2(-radius, 0) }, color);

    Vector2 HandlePoint(KeyRef key, bool incoming)
    {
        double interval = incoming ? IntervalBefore(key) : IntervalAfter(key);
        double weight = incoming ? key.Key.InWeight : key.Key.OutWeight;
        double slope = SpeedMode ? HandleSlope(key, incoming) : incoming ? key.Key.InSlope : key.Key.OutSlope;
        if (SpeedMode)
        {
            return Point(key.Key.Time, slope) + new Vector2(incoming ? -10 : 10, 0);
        }
        double distance = interval * Math.Clamp(weight, .001, .999);
        return Point(key.Key.Time + (incoming ? -distance : distance), key.Key.Value + (incoming ? -1 : 1) * slope * distance);
    }
    bool HasHandle(KeyRef key, bool incoming)
    {
        if (key.Binding.Discrete || key.Curve.Discrete) return false;
        if (incoming)
        {
            var previous = Ordered(key.Curve).LastOrDefault(k => k.Time < key.Key.Time - 1e-8);
            return previous != null && (previous.Interpolation == "Bezier" || SpeedMode);
        }
        return IntervalAfter(key) > 0 && (key.Key.Interpolation == "Bezier" || SpeedMode);
    }
    void DrawHandles(KeyRef key)
    {
        foreach (bool incoming in new[] { true, false })
        {
            if (!HasHandle(key, incoming)) continue;
            var point = HandlePoint(key, incoming);
            if (!Plot.Grow(8).HasPoint(point)) continue;
            var anchor = Point(key.Key.Time, SpeedMode ? HandleSlope(key, incoming) : key.Key.Value);
            DrawLine(anchor, point, new Color("a58a61"), 1.1f, true);
            DrawCircle(point, 4.2f, _highlight);
            DrawCircle(point, 2.0f, _background);
        }
    }

    KeyRef? HitKey(Vector2 at) => AllKeys().OrderBy(k => at.DistanceSquaredTo(Point(k.Key.Time, SpeedMode ? KeySpeed(k) : k.Key.Value)))
        .FirstOrDefault(k => at.DistanceTo(Point(k.Key.Time, SpeedMode ? KeySpeed(k) : k.Key.Value)) < 9);
    (KeyRef Key, bool Incoming)? HitHandle(Vector2 at)
    {
        foreach (var key in SelectedKeys())
            foreach (bool incoming in new[] { true, false })
                if (HasHandle(key, incoming) && at.DistanceTo(HandlePoint(key, incoming)) < 8) return (key, incoming);
        return null;
    }
    void RememberKeys()
    {
        _original.Clear();
        _originalSpeeds.Clear();
        foreach (var key in AllKeys())
        {
            _original[key.Identity] = new(key.Key.Time, key.Key.Value, key.Key.Interpolation,
                key.Key.InSlope, key.Key.OutSlope, key.Key.InWeight, key.Key.OutWeight, key.Key.BrokenTangents);
            _originalSpeeds[key.Identity] = (HandleSlope(key, true), HandleSlope(key, false), IntervalAfter(key) <= 0);
        }
    }
    void StartMutation()
    {
        if (_gesture) return;
        BeginEdit?.Invoke(); MaterializeSelectedCurves(); _gesture = true;
    }
    void MaterializeSelectedCurves()
    {
        foreach (var channel in Channels)
            if (_selected.Any(id => id.StartsWith(channel.Identity + "/", StringComparison.Ordinal))) channel.EnsureCurve();
    }
    void NotifyChanged()
    { InvalidateCurveCache(); Changed?.Invoke(); SelectionChanged?.Invoke(); QueueRedraw(); }

    bool TryInsertKeyOnCurve(Vector2 at, bool allowSingleChannelOffCurve)
    {
        if (!Plot.HasPoint(at) || Channels.Count == 0) return false;
        var hit = HitCurve(at, 18f);
        var binding = hit ?? (allowSingleChannelOffCurve && Channels.Count == 1 ? Channels[0] : null);
        if (binding == null) return false;
        double time = Snap(Seconds(at.X));
        var existingCurve = binding.Curve();
        double evaluated = PropertyCurveRuntime.Evaluate(existingCurve, time, binding.Read());
        double value = SpeedMode
            ? evaluated
            : hit != null
                ? ClampValue(binding, evaluated)
                : ClampValue(binding, Value(at.Y));
        // Detect if inserting inside an existing Bezier segment so we preserve smooth slope!
        double prevSlope = PropertyCurveRuntime.Velocity(existingCurve, time);
        var prevKey = existingCurve != null ? Ordered(existingCurve).LastOrDefault(k => k.Time < time - 1e-6) : null;
        var nextKey = existingCurve != null ? Ordered(existingCurve).FirstOrDefault(k => k.Time > time + 1e-6) : null;
        bool insideBezier = !binding.Discrete && prevKey != null && nextKey != null && prevKey.Interpolation == "Bezier";

        BeginEdit?.Invoke();
        var curve = binding.EnsureCurve();
        var created = PropertyCurveRuntime.Upsert(curve, time, value);
        if (SpeedMode && !binding.Discrete)
        {
            created.Interpolation = "Bezier";
            created.InSlope = created.OutSlope = Value(at.Y);
        }
        else if (insideBezier && double.IsFinite(prevSlope))
        {
            created.Interpolation = "Bezier";
            created.InSlope = created.OutSlope = prevSlope;
        }
        _selected.Clear();
        _selected.Add(binding.Identity + "/" + created.Id);
        NotifyChanged();
        StatusMessage?.Invoke($"Added key on {binding.TargetName} · {binding.Group} / {binding.Label} at {time:0.##} s.");
        return true;
    }

    public override void _GuiInput(InputEvent input)
    {
        if (input is InputEventMouseMotion hoverMotion && _drag == DragMode.None)
        {
            _mouseInside = true;
            _hoverPos = hoverMotion.Position;
            _altHeld = hoverMotion.AltPressed;
            _hoverBoxHandle = HitKey(_hoverPos) == null && HitHandle(_hoverPos) == null ? HitBoxHandle(_hoverPos) : BoxHandle.None;
            _hoverChannelId = _hoverBoxHandle == BoxHandle.None ? (HitCurve(_hoverPos, 15f)?.Identity ?? "") : "";
            MouseDefaultCursorShape = _hoverBoxHandle != BoxHandle.None ? CursorForBoxHandle(_hoverBoxHandle) : _hoverPos.X < Plot.Position.X && _hoverPos.Y >= Plot.Position.Y ? CursorShape.Vsize : CursorShape.Arrow;
            QueueRedraw();
            return;
        }
        if (input is InputEventKey { Pressed: true, Echo: false } key)
        {
            if (key.CtrlPressed && key.Keycode == Key.C) { CopySelectedKeys(); AcceptEvent(); }
            else if (key.CtrlPressed && key.Keycode == Key.X) { CutSelectedKeys(); AcceptEvent(); }
            else if (key.CtrlPressed && key.Keycode == Key.V) { PasteKeys(); AcceptEvent(); }
            else if (key.CtrlPressed && key.Keycode == Key.D) { DuplicateSelectedKeys(); AcceptEvent(); }
            else if (key.CtrlPressed && key.Keycode == Key.A) { SelectAllKeys(); AcceptEvent(); }
            else if (key.Keycode == Key.F9)
            {
                string preset = key.ShiftPressed && key.CtrlPressed ? "Ease out" : key.ShiftPressed ? "Ease in" : "Ease in/out";
                SetPreset(preset);
                StatusMessage?.Invoke($"Applied {preset} ({(preset == "Ease in/out" ? "F9" : preset == "Ease in" ? "Shift+F9" : "Ctrl+Shift+F9")}).");
                AcceptEvent();
            }
            else if (key.Keycode == Key.Delete) { DeleteSelectedKeys(); AcceptEvent(); }
            else if (key.Keycode == Key.F) { if (key.ShiftPressed || !FrameSelection()) FitCurves(); AcceptEvent(); }
            else if (key.Keycode == Key.Escape)
            {
                if (_drag is DragMode.Keys or DragMode.InHandle or DragMode.OutHandle or DragMode.BoxScale && _original.Count > 0)
                {
                    bool hadGesture = _gesture;
                    foreach (var item in AllKeys())
                    {
                        if (!_original.TryGetValue(item.Identity, out var saved)) continue;
                        item.Key.Time = saved.Time; item.Key.Value = saved.Value; item.Key.Interpolation = saved.Interpolation;
                        item.Key.InSlope = saved.InSlope; item.Key.OutSlope = saved.OutSlope;
                        item.Key.InWeight = saved.InWeight; item.Key.OutWeight = saved.OutWeight; item.Key.BrokenTangents = saved.BrokenTangents;
                    }
                    foreach (var curve in Channels.Select(c => c.Curve()).Where(c => c != null).Distinct())
                        curve!.Keys.Sort((a, b) => a.Time.CompareTo(b.Time));
                    _drag = DragMode.None; _activeBoxHandle = BoxHandle.None; _axisLock = AxisLock.None; _gesture = false;
                    if (hadGesture) CancelEdit?.Invoke();
                    NotifyChanged();
                }
                else { _drag = DragMode.None; _activeBoxHandle = BoxHandle.None; _axisLock = AxisLock.None; _gesture = false; QueueRedraw(); }
                AcceptEvent();
            }
            return;
        }
        if (input is not InputEventMouseButton { Pressed: true } mouse) return;
        GrabFocus();
        if (mouse.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown)
        {
            if (mouse.ShiftPressed && !mouse.CtrlPressed)
            {
                double change = (_timeTo - _timeFrom) * (mouse.ButtonIndex == MouseButton.WheelUp ? -.12 : .12);
                PanTime(change);
            }
            else
            {
                // Over the numbers on the left only values are meant, above and below the curves only time.
                bool values = mouse.CtrlPressed || mouse.Position.X < Plot.Position.X, time = !values && (mouse.AltPressed || mouse.Position.Y < Plot.Position.Y || mouse.Position.Y > Plot.End.Y);
                Zoom(mouse.Position, mouse.ButtonIndex == MouseButton.WheelUp ? .8 : 1.25, !values, !time);
            }
            AcceptEvent(); return;
        }
        if (mouse.ButtonIndex == MouseButton.Middle || mouse.ButtonIndex == MouseButton.Left && SpaceHeld?.Invoke() == true)
        { _drag = mouse.ButtonIndex == MouseButton.Middle && (mouse.AltPressed || mouse.CtrlPressed) ? DragMode.Zoom : DragMode.Pan; _zoomValuesOnly = false; _down = _last = mouse.Position; PanStarted?.Invoke(); AcceptEvent(); return; }
        if (mouse.ButtonIndex == MouseButton.Right)
        {
            var hit = HitKey(mouse.Position);
            if (hit != null && !_selected.Contains(hit.Identity)) { _selected.Clear(); _selected.Add(hit.Identity); SelectionChanged?.Invoke(); }
            _menuPoint = mouse.Position;
            ShowMenu(mouse.Position); QueueRedraw(); AcceptEvent(); return;
        }
        if (mouse.ButtonIndex != MouseButton.Left) return;
        _gesture = false; _axisLock = AxisLock.None; _down = _last = mouse.Position;
        if (mouse.Position.Y < Plot.Position.Y)
        { _drag = DragMode.Scrub; Scrub?.Invoke(SnapScrubTime(mouse.Position.X, mouse.ShiftPressed)); AcceptEvent(); return; }

        if (mouse.Position.X < Plot.Position.X && HitKey(mouse.Position) == null && HitHandle(mouse.Position) == null && HitBoxHandle(mouse.Position) == BoxHandle.None)
        {
            if (mouse.DoubleClick) FitValues(); else { _drag = DragMode.Zoom; _zoomValuesOnly = true; }
            AcceptEvent(); return;
        }

        // Priority 1: existing keyframe diamond
        var picked = HitKey(mouse.Position);
        // Priority 2: Bezier tangent handle on selected key
        var handle = picked != null ? null : HitHandle(mouse.Position);
        if (handle is { } selectedHandle)
        {
            _activeIdentity = selectedHandle.Key.Binding.Identity; _activeKeyId = selectedHandle.Key.Key.Id;
            _drag = selectedHandle.Incoming ? DragMode.InHandle : DragMode.OutHandle;
            RememberKeys(); AcceptEvent(); return;
        }
        if (picked != null)
        {
            if (mouse.CtrlPressed)
            {
                if (!_selected.Add(picked.Identity)) _selected.Remove(picked.Identity);
            }
            else if (!_selected.Contains(picked.Identity) && !mouse.ShiftPressed) { _selected.Clear(); _selected.Add(picked.Identity); }
            else _selected.Add(picked.Identity);
            _activeIdentity = picked.Binding.Identity; _activeKeyId = picked.Key.Id;
            _drag = _selected.Contains(picked.Identity) ? DragMode.Keys : DragMode.None;
            RememberKeys(); SelectionChanged?.Invoke(); QueueRedraw(); AcceptEvent(); return;
        }
        // Priority 3: Group Transform Bounding Box handle (when 2+ keys selected)
        var boxHandle = HitBoxHandle(mouse.Position);
        if (boxHandle != BoxHandle.None && ComputeGroupBoxRect(out _boxMinT, out _boxMaxT, out _boxMinV, out _boxMaxV))
        {
            _activeBoxHandle = boxHandle;
            _drag = DragMode.BoxScale;
            _boxScaleReadoutT = 1; _boxScaleReadoutV = 1;
            RememberKeys(); AcceptEvent(); return;
        }
        // Priority 4: Alt+Click directly on a curve to insert a keyframe on that exact curve
        if (mouse.AltPressed && TryInsertKeyOnCurve(mouse.Position, allowSingleChannelOffCurve: true))
        {
            AcceptEvent(); return;
        }
        // Priority 5: Double-Click on a curve (also hits the exact curve under pointer!)
        if (mouse.DoubleClick && TryInsertKeyOnCurve(mouse.Position, allowSingleChannelOffCurve: true))
        {
            AcceptEvent(); return;
        }
        if (!mouse.CtrlPressed && !mouse.ShiftPressed) _selected.Clear();
        _drag = DragMode.Marquee; _marquee = new Rect2(mouse.Position, Vector2.Zero);
        SelectionChanged?.Invoke(); QueueRedraw(); AcceptEvent();
    }

    public override void _Input(InputEvent input)
    {
        if (_drag == DragMode.None) return;
        if (input is InputEventMouseMotion motion)
        {
            UpdateDrag(GetGlobalTransformWithCanvas().AffineInverse() * motion.Position, motion.AltPressed, motion.ShiftPressed);
            GetViewport().SetInputAsHandled();
        }
        else if (input is InputEventMouseButton { Pressed: false } button &&
                 (button.ButtonIndex == MouseButton.Left || button.ButtonIndex == MouseButton.Middle))
        {
            if (_drag == DragMode.Marquee)
                foreach (var key in AllKeys())
                    if (_marquee.HasPoint(Point(key.Key.Time, SpeedMode ? KeySpeed(key) : key.Key.Value))) _selected.Add(key.Identity);
            if (_gesture) MergeCollisions();
            if (_gesture) EditEnded?.Invoke();
            _drag = DragMode.None; _activeBoxHandle = BoxHandle.None; _axisLock = AxisLock.None; _gesture = false; SelectionChanged?.Invoke(); QueueRedraw();
            GetViewport().SetInputAsHandled();
        }
    }

    double SnapScrubTime(float pointerX, bool shiftHeld)
    {
        double raw = Seconds(pointerX);
        if (shiftHeld)
        {
            double bestTime = double.NaN;
            float bestPx = 12f;
            foreach (var k in AllKeys())
            {
                float d = Math.Abs(Point(k.Key.Time, 0).X - pointerX);
                if (d < bestPx) { bestPx = d; bestTime = k.Key.Time; }
            }
            if (!double.IsNaN(bestTime)) return Math.Clamp(bestTime, 0, Duration);
        }
        return Snap(raw);
    }

    void UpdateDrag(Vector2 at, bool alt, bool shift)
    {
        if (_drag == DragMode.Pan)
        {
            var change = at - _last;
            double panTime = -change.X / Plot.Size.X * (_timeTo - _timeFrom), panValue = change.Y / Plot.Size.Y * (_high - _low);
            PanTime(panTime); _low += panValue; _high += panValue; _last = at; QueueRedraw(); return;
        }
        if (_drag == DragMode.Zoom)
        {
            // Right and up come closer, each way by itself, around the point where the drag began.
            var change = at - _last; _last = at; var pivot = _zoomValuesOnly ? Plot.GetCenter() : _down;
            if (!_zoomValuesOnly && change.X != 0) Zoom(pivot, Math.Exp(-change.X * .008), true, false);
            if (change.Y != 0) Zoom(pivot, Math.Exp(change.Y * .008), false, true); return;
        }
        if (_drag == DragMode.Scrub) { Scrub?.Invoke(SnapScrubTime(at.X, shift)); QueueRedraw(); return; }
        if (_drag == DragMode.Marquee)
        { _marquee = new Rect2(new Vector2(Math.Min(_down.X, at.X), Math.Min(_down.Y, at.Y)), new Vector2(Math.Abs(at.X - _down.X), Math.Abs(at.Y - _down.Y))); QueueRedraw(); return; }
        if (!_gesture && at.DistanceTo(_down) < 2) return;
        if (_drag == DragMode.BoxScale)
        {
            UpdateBoxScaleDrag(at, alt, shift);
            return;
        }
        if (_drag is DragMode.InHandle or DragMode.OutHandle)
        {
            StartMutation();
            var active = ActiveKey(); if (active == null) return;
            bool incoming = _drag == DragMode.InHandle;
            SetHandle(active, incoming, at, alt); NotifyChanged(); return;
        }
        var keys = SelectedKeys().ToArray();
        if (keys.Length == 0) return;
        if (shift)
        {
            if (_axisLock == AxisLock.None && at.DistanceTo(_down) >= 4f)
                _axisLock = Math.Abs(at.X - _down.X) >= Math.Abs(at.Y - _down.Y) ? AxisLock.Time : AxisLock.Value;
        }
        else
        {
            _axisLock = AxisLock.None;
        }
        double multiplier = alt ? .1 : 1;
        double dt = _axisLock == AxisLock.Value ? 0 : (Seconds(at.X) - Seconds(_down.X)) * multiplier;
        dt = _axisLock == AxisLock.Value ? 0 : GroupKeyRetiming.ResolveDelta(
            keys.Select(k => new KeyGroupPoint(k.Binding.Identity, k.Key.Id, _original[k.Identity].Time)),
            AllKeys().Select(k => new KeyGroupPoint(k.Binding.Identity, k.Key.Id, _original.TryGetValue(k.Identity, out var originalKey) ? originalKey.Time : k.Key.Time)),
            dt, Duration, Fps);
        double dv = _axisLock == AxisLock.Time ? 0 : (Value(at.Y) - Value(_down.Y)) * multiplier;
        bool changes = keys.Any(key =>
        {
            var original = _original[key.Identity];
            return Math.Abs(key.Key.Time - (original.Time + dt)) > 1e-9 ||
                (!SpeedMode ? Math.Abs(key.Key.Value - ClampValue(key.Binding, original.Value + dv)) > 1e-9 :
                    !key.Binding.Discrete && Math.Abs(dv) > 1e-9);
        });
        if (!_gesture && !changes) return;
        StartMutation(); keys = SelectedKeys().ToArray();
        foreach (var key in keys)
        {
            var original = _original[key.Identity]; key.Key.Time = original.Time + dt;
            if (!SpeedMode) key.Key.Value = ClampValue(key.Binding, original.Value + dv);
            else if (!key.Binding.Discrete)
            {
                var speeds = _originalSpeeds[key.Identity];
                bool outgoing = !speeds.Last;
                double slope = (outgoing ? speeds.Out : speeds.In) + dv;
                SetSlope(key, !outgoing, slope);
            }
            key.Curve.Keys.Sort((a, b) => a.Time.CompareTo(b.Time));
        }
        NotifyChanged();
    }

    void UpdateBoxScaleDrag(Vector2 at, bool fromCenter, bool uniform)
    {
        var keys = SelectedKeys().ToArray();
        if (keys.Length < 2) return;
        bool scaleX = _activeBoxHandle is BoxHandle.Left or BoxHandle.Right or BoxHandle.TopLeft or BoxHandle.TopRight or BoxHandle.BottomLeft or BoxHandle.BottomRight;
        bool scaleY = !SpeedMode && _activeBoxHandle is BoxHandle.Top or BoxHandle.Bottom or BoxHandle.TopLeft or BoxHandle.TopRight or BoxHandle.BottomLeft or BoxHandle.BottomRight;
        bool isLeft = _activeBoxHandle is BoxHandle.Left or BoxHandle.TopLeft or BoxHandle.BottomLeft;
        bool isTop = _activeBoxHandle is BoxHandle.Top or BoxHandle.TopLeft or BoxHandle.TopRight;

        double spanT = _boxMaxT - _boxMinT;
        double spanV = _boxMaxV - _boxMinV;
        double anchorT = fromCenter ? (_boxMinT + _boxMaxT) * .5 : (isLeft ? _boxMaxT : _boxMinT);
        double anchorV = fromCenter ? (_boxMinV + _boxMaxV) * .5 : (isTop ? _boxMinV : _boxMaxV);

        double sT = 1.0, sV = 1.0;
        if (scaleX && spanT > 1e-6)
        {
            double startDistT = (isLeft ? _boxMinT : _boxMaxT) - anchorT;
            double deltaT = Seconds(at.X) - Seconds(_down.X);
            double curDistT = startDistT + deltaT;
            sT = Math.Clamp(curDistT / startDistT, 0.05, 50.0);
        }
        if (scaleY && spanV > 1e-6)
        {
            double startDistV = (isTop ? _boxMaxV : _boxMinV) - anchorV;
            double deltaV = Value(at.Y) - Value(_down.Y);
            double curDistV = startDistV + deltaV;
            sV = Math.Clamp(curDistV / startDistV, -50.0, 50.0);
            if (Math.Abs(sV) < 0.02) sV = sV < 0 ? -0.02 : 0.02;
        }
        if (uniform && scaleX && scaleY && spanT > 1e-6 && spanV > 1e-6)
        {
            double avg = (sT + Math.Abs(sV)) * .5;
            sT = Math.Clamp(avg, 0.05, 50.0);
            sV = sV < 0 ? -sT : sT;
        }

        // Constrain sT so no selected key leaves [0, Duration].
        if (scaleX && spanT > 1e-6)
        {
            foreach (var key in keys)
            {
                if (!_original.TryGetValue(key.Identity, out var orig)) continue;
                double rel = orig.Time - anchorT;
                if (rel > 1e-9 && anchorT + rel * sT > Duration)
                    sT = Math.Min(sT, Math.Max(0.05, (Duration - anchorT) / rel));
                if (rel < -1e-9 && anchorT + rel * sT < 0)
                    sT = Math.Min(sT, Math.Max(0.05, -anchorT / rel));
            }
        }

        if (!_gesture && Math.Abs(sT - 1.0) < 1e-5 && Math.Abs(sV - 1.0) < 1e-5) return;
        StartMutation();
        _boxScaleReadoutT = sT;
        _boxScaleReadoutV = sV;
        double slopeScale = Math.Abs(sT) > 1e-6 ? sV / sT : 1.0;

        keys = SelectedKeys().ToArray();
        foreach (var key in keys)
        {
            if (!_original.TryGetValue(key.Identity, out var orig)) continue;
            if (scaleX && spanT > 1e-6)
                key.Key.Time = Math.Clamp(anchorT + (orig.Time - anchorT) * sT, 0, Math.Max(0, Duration));
            if (scaleY && spanV > 1e-6)
                key.Key.Value = ClampValue(key.Binding, anchorV + (orig.Value - anchorV) * sV);
            if (!key.Binding.Discrete && orig.Interpolation == "Bezier" && double.IsFinite(slopeScale))
            {
                key.Key.InSlope = orig.InSlope * slopeScale;
                key.Key.OutSlope = orig.OutSlope * slopeScale;
            }
            key.Curve.Keys.Sort((a, b) => a.Time.CompareTo(b.Time));
        }
        NotifyChanged();
    }

    void SetSlope(KeyRef key, bool incoming, double slope)
    {
        if (!double.IsFinite(slope)) return;
        if (incoming)
        {
            key.Key.InSlope = slope;
            var previous = Ordered(key.Curve).LastOrDefault(k => k.Time < key.Key.Time - 1e-8);
            if (previous != null) previous.Interpolation = "Bezier";
        }
        else { key.Key.OutSlope = slope; key.Key.Interpolation = "Bezier"; }
        if (!key.Key.BrokenTangents)
        {
            key.Key.InSlope = key.Key.OutSlope = slope;
            if (IntervalAfter(key) > 0) key.Key.Interpolation = "Bezier";
            var previous = Ordered(key.Curve).LastOrDefault(k => k.Time < key.Key.Time - 1e-8);
            if (previous != null) previous.Interpolation = "Bezier";
        }
    }
    void SetHandle(KeyRef key, bool incoming, Vector2 at, bool fine)
    {
        double interval = incoming ? IntervalBefore(key) : IntervalAfter(key);
        if (interval <= 0) return;
        if (SpeedMode)
        {
            double handleSpeed = Value(at.Y);
            if (fine && _originalSpeeds.TryGetValue(key.Identity, out var original))
            { double initial = incoming ? original.In : original.Out; handleSpeed = initial + (handleSpeed - initial) * .1; }
            SetSlope(key, incoming, handleSpeed); return;
        }
        double distance = incoming ? key.Key.Time - Seconds(at.X) : Seconds(at.X) - key.Key.Time;
        var neighbor = incoming ? Ordered(key.Curve).LastOrDefault(k => k.Time < key.Key.Time - 1e-8)
            : Ordered(key.Curve).FirstOrDefault(k => k.Time > key.Key.Time + 1e-8);
        double other = neighbor == null ? 1.0 / 3 : incoming ? neighbor.OutWeight : neighbor.InWeight;
        distance = Math.Clamp(distance, interval * .005, interval * Math.Max(.005, .999 - Math.Clamp(other, 0, .99)));
        double slope = incoming ? (key.Key.Value - Value(at.Y)) / distance : (Value(at.Y) - key.Key.Value) / distance;
        if (incoming) key.Key.InWeight = distance / interval; else key.Key.OutWeight = distance / interval;
        SetSlope(key, incoming, slope);
    }
    void MergeCollisions()
    {
        foreach (var curve in SelectedKeys().Select(k => k.Curve).Distinct().ToArray()) curve.Keys.Sort((a, b) => a.Time.CompareTo(b.Time));
        NotifyChanged();
    }
    void Zoom(Vector2 at, double factor, bool horizontal, bool vertical)
    {
        if (horizontal)
        {
            double pivot = Seconds(at.X);
            if (_navigation != null) _navigation.Zoom(factor, pivot);
            else
            {
                double span = Math.Clamp((_timeTo - _timeFrom) * factor, 1.0 / Math.Max(1, Fps), Math.Max(.1, Duration));
                double fraction = Math.Clamp((pivot - _timeFrom) / Math.Max(1e-9, _timeTo - _timeFrom), 0, 1);
                _timeFrom = Math.Clamp(pivot - span * fraction, 0, Math.Max(0, Duration - span)); _timeTo = _timeFrom + span;
            }
        }
        if (vertical)
        {
            double pivot = Value(at.Y), span = Math.Clamp((_high - _low) * factor, .00001, 1e12);
            double fraction = (pivot - _low) / (_high - _low);
            _low = pivot - span * fraction; _high = _low + span;
        }
        InvalidateCurveCache();
        QueueRedraw();
    }
    void PanTime(double change)
    {
        if (_navigation != null) _navigation.Pan(change);
        else { double span = _timeTo - _timeFrom; _timeFrom = Math.Clamp(_timeFrom + change, 0, Math.Max(0, Duration - span)); _timeTo = _timeFrom + span; }
    }

    public void SelectAllKeys()
    {
        _selected.Clear();
        foreach (var key in AllKeys()) _selected.Add(key.Identity);
        SelectionChanged?.Invoke();
        QueueRedraw();
        StatusMessage?.Invoke($"Selected {_selected.Count} key(s) in Graph.");
    }
    public bool DeleteSelectedKeys()
    {
        var keys = SelectedKeys().ToArray(); if (keys.Length == 0) return false;
        BeginEdit?.Invoke(); MaterializeSelectedCurves();
        foreach (var key in SelectedKeys().ToArray()) PropertyCurveRuntime.Remove(key.Curve, key.Key.Id);
        _selected.Clear(); NotifyChanged(); return true;
    }
    public void SetPreset(string preset)
    {
        var keys = SelectedKeys().ToArray(); if (keys.Length == 0) return;
        BeginEdit?.Invoke(); MaterializeSelectedCurves();
        foreach (var key in SelectedKeys().ToArray()) PropertyCurveRuntime.ApplyPreset(key.Curve, key.Key.Id, preset);
        NotifyChanged();
    }
    public void SetSelectedTime(double time)
    {
        var keys = SelectedKeys().ToArray(); if (keys.Length == 0 || !double.IsFinite(time)) return;
        double delta = GroupKeyRetiming.ResolveDelta(keys.Select(k => new KeyGroupPoint(k.Binding.Identity, k.Key.Id, k.Key.Time)),
            AllKeys().Select(k => new KeyGroupPoint(k.Binding.Identity, k.Key.Id, k.Key.Time)), time - keys[0].Key.Time, Duration, Fps);
        if (Math.Abs(delta) < 1e-9) return;
        BeginEdit?.Invoke(); MaterializeSelectedCurves(); foreach (var key in SelectedKeys().ToArray()) key.Key.Time += delta;
        MergeCollisions(); EditEnded?.Invoke();
    }
    public void SetSelectedValue(double value)
    {
        var keys = SelectedKeys().ToArray(); if (keys.Length == 0 || !double.IsFinite(value)) return;
        BeginEdit?.Invoke(); MaterializeSelectedCurves(); foreach (var key in SelectedKeys().ToArray()) key.Key.Value = ClampValue(key.Binding, value); NotifyChanged();
    }
    public void SetSelectedSpeed(double value)
    {
        var keys = SelectedKeys().ToArray(); if (keys.Length == 0 || !double.IsFinite(value)) return;
        BeginEdit?.Invoke(); MaterializeSelectedCurves();
        foreach (var key in SelectedKeys().ToArray()) if (!key.Binding.Discrete) SetSlope(key, IntervalAfter(key) <= 0, value);
        NotifyChanged();
    }
    public void CopySelectedKeys()
    {
        var selected = SelectedKeys().ToArray(); if (selected.Length == 0) return;
        Clipboard.Clear();
        double first = selected.Min(k => k.Key.Time);
        foreach (var key in selected) Clipboard.Add(new(key.Binding.Identity, key.Binding.Path, key.Key.Time - first, PropertyCurveRuntime.Copy(key.Key)));
        StatusMessage?.Invoke($"Copied {selected.Length} key(s). Select any target parameter and press Ctrl+V to paste.");
    }
    public void CutSelectedKeys()
    {
        var selected = SelectedKeys().ToArray(); if (selected.Length == 0) return;
        CopySelectedKeys();
        DeleteSelectedKeys();
        StatusMessage?.Invoke($"Cut {selected.Length} key(s) to clipboard.");
    }
    public void ToggleBrokenTangents()
    {
        var keys = SelectedKeys().ToArray(); if (keys.Length == 0) return;
        bool breakAll = keys.Any(k => !k.Key.BrokenTangents);
        BeginEdit?.Invoke(); MaterializeSelectedCurves();
        foreach (var key in SelectedKeys().ToArray())
        {
            key.Key.BrokenTangents = breakAll;
            if (!breakAll)
            {
                double slope = IntervalAfter(key) <= 0 ? key.Key.InSlope : IntervalBefore(key) <= 0
                    ? key.Key.OutSlope : (key.Key.InSlope + key.Key.OutSlope) * .5;
                SetSlope(key, IntervalAfter(key) <= 0, slope);
            }
        }
        NotifyChanged();
        StatusMessage?.Invoke(breakAll ? "Tangents broken (independent left/right handles)." : "Tangents unified.");
    }
    public void PasteKeys() => PasteClipboard(Time);
    public const string NoRoomToDuplicate = "Nothing was duplicated: the selection reaches the last frame of the shot, so no frame is left after it for the copy.";
    public void DuplicateSelectedKeys()
    {
        var selected = SelectedKeys().ToArray(); if (selected.Length == 0) return;
        double offset = 1.0 / Math.Max(1, Fps);
        if (selected.Max(k => k.Key.Time) + offset > Duration + .000001) { StatusMessage?.Invoke(NoRoomToDuplicate); return; }
        double first = selected.Min(k => k.Key.Time);
        // A duplicate stays on the curve it came from, whichever other curves are displayed.
        var destinations = selected.Select(key => (Item: new PropertyKeyClipboard.Key(key.Binding.Identity, key.Binding.Path, key.Key.Time - first, PropertyCurveRuntime.Copy(key.Key)), Target: key.Binding)).ToList();
        PlaceKeys(destinations, first + offset, "Duplicated");
    }
    void PasteClipboard(double atTime) => PasteItems(Clipboard, atTime);
    void PasteItems(IReadOnlyList<PropertyKeyClipboard.Key> items, double atTime)
    {
        if (items.Count == 0 || Channels.Count == 0) return;
        var sourceChannels = items.Select(k => k.Channel).Distinct(StringComparer.Ordinal).ToList();
        var destinations = new List<(PropertyKeyClipboard.Key Item, AnimationChannelBinding Target)>();
        if (sourceChannels.Count == 1)
        {
            // Single-channel clipboard pastes into EVERY currently selected/displayed channel (supports X -> Y cross-parameter transfer!).
            foreach (var target in Channels)
                foreach (var item in items)
                    destinations.Add((item, target));
        }
        else
        {
            var channelIndex = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < sourceChannels.Count; i++) channelIndex[sourceChannels[i]] = i;
            foreach (var item in items)
            {
                var target = Channels.FirstOrDefault(c => c.Identity == item.Channel)
                    ?? Channels.FirstOrDefault(c => c.Path == item.Path)
                    ?? Channels[channelIndex[item.Channel] % Channels.Count];
                destinations.Add((item, target));
            }
        }
        PlaceKeys(destinations, atTime, "Pasted");
    }
    void PlaceKeys(List<(PropertyKeyClipboard.Key Item, AnimationChannelBinding Target)> destinations, double atTime, string verb)
    {
        if (destinations.Count == 0) return;
        double minOffset = destinations.Min(p => p.Item.Offset), span = destinations.Max(p => p.Item.Offset) - minOffset;
        double start = Math.Clamp(Snap(atTime), 0, Math.Max(0, Duration - span));
        BeginEdit?.Invoke(); _selected.Clear();
        foreach (var pair in destinations)
        {
            var source = pair.Item.Data; var target = pair.Target; var curve = target.EnsureCurve();
            double time = Snap(start + pair.Item.Offset - minOffset);
            var pasted = PropertyCurveRuntime.Upsert(curve, time, ClampValue(target, source.Value));
            pasted.Interpolation = source.Interpolation; pasted.InSlope = source.InSlope; pasted.OutSlope = source.OutSlope;
            pasted.InWeight = source.InWeight; pasted.OutWeight = source.OutWeight; pasted.BrokenTangents = source.BrokenTangents;
            _selected.Add(target.Identity + "/" + pasted.Id);
        }
        NotifyChanged();
        // A detail somebody zoomed into stays, unless the pasted keys are outside of it.
        if (!SpeedMode && SelectedKeys().Any(k => k.Key.Value < _low || k.Key.Value > _high)) FitValues();
        var targetNames = destinations.Select(d => d.Target.Group.Split('/').Last() + " / " + d.Target.Label).Distinct().ToArray();
        StatusMessage?.Invoke($"{verb} {destinations.Count} key(s) to {(targetNames.Length == 1 ? targetNames[0] : targetNames.Length + " curves")} at {start:0.##} s.");
    }
    void ShowMenu(Vector2 point)
    {
        if (_menu == null)
        {
            _menu = new PopupMenu(); AddChild(_menu);
            _menu.IdPressed += id =>
            {
                if (id >= 0 && id < Presets.Length) SetPreset(Presets[id]);
                else if (id == 20) DeleteSelectedKeys();
                else if (id == 21) { if (!FrameSelection()) FitCurves(); }
                else if (id == 27) FitCurves();
                else if (id == 22) CopySelectedKeys();
                else if (id == 23) PasteKeys();
                else if (id == 24) DuplicateSelectedKeys();
                else if (id == 25) TryInsertKeyOnCurve(_menuPoint, allowSingleChannelOffCurve: true);
                else if (id == 26) SelectAllKeys();
                else if (id is 10 or 11)
                {
                    var keys = SelectedKeys().ToArray(); if (keys.Length == 0) return;
                    BeginEdit?.Invoke(); MaterializeSelectedCurves(); foreach (var key in SelectedKeys().ToArray())
                    {
                        key.Key.BrokenTangents = id == 10;
                        if (id == 11)
                        {
                            double slope = IntervalAfter(key) <= 0 ? key.Key.InSlope : IntervalBefore(key) <= 0
                                ? key.Key.OutSlope : (key.Key.InSlope + key.Key.OutSlope) * .5;
                            SetSlope(key, IntervalAfter(key) <= 0, slope);
                        }
                    }
                    NotifyChanged();
                }
            };
        }
        _menu.Clear(); bool empty = SelectedKeyCount == 0;
        _menu.AddItem("Add key on curve here (Alt+Click)", 25); _menu.SetItemDisabled(_menu.ItemCount - 1, Channels.Count == 0);
        _menu.AddSeparator();
        for (int i = 0; i < Presets.Length; i++) { _menu.AddItem(Presets[i], i); _menu.SetItemDisabled(_menu.ItemCount - 1, empty); }
        _menu.AddSeparator(); _menu.AddItem("Break tangents", 10); _menu.AddItem("Unify tangents", 11);
        _menu.SetItemDisabled(_menu.ItemCount - 1, empty); _menu.SetItemDisabled(_menu.ItemCount - 2, empty);
        _menu.AddSeparator();
        _menu.AddItem("Copy keys (Ctrl+C)", 22); _menu.SetItemDisabled(_menu.ItemCount - 1, empty);
        _menu.AddItem("Paste keys at playhead (Ctrl+V)", 23); _menu.SetItemDisabled(_menu.ItemCount - 1, Clipboard.Count == 0 || Channels.Count == 0);
        _menu.AddItem("Duplicate keys (Ctrl+D)", 24); _menu.SetItemDisabled(_menu.ItemCount - 1, empty);
        _menu.AddItem("Select all visible keys (Ctrl+A)", 26); _menu.SetItemDisabled(_menu.ItemCount - 1, Channels.Count == 0);
        _menu.AddSeparator();
        _menu.AddItem("Delete selected keys (Del)", 20); _menu.SetItemDisabled(_menu.ItemCount - 1, empty);
        _menu.AddItem(empty ? "Frame curves (F)" : "Frame selected keys (F)", 21); _menu.AddItem("Whole shot (Shift+F)", 27);
        _menu.Position = (Vector2I)(GetViewport().GuiEmbedSubwindows ? GetGlobalTransformWithCanvas() * point : GetScreenTransform() * point);
        _menu.Popup();
    }
}
