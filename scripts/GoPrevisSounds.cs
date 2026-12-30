using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis;

/// <summary>Sounds of the scene: import, editing, playback in time with the picture and the mix for exported videos.</summary>
public partial class GoPrevisApp
{
    static readonly string[] SoundFilters = { "*.wav,*.mp3,*.flac,*.ogg,*.opus,*.m4a,*.aac,*.aif,*.aiff,*.wma,*.mp4,*.mov,*.mkv,*.webm,*.avi,*.m4v ; Sound and video", "*.* ; All files" };
    List<SoundData> _sounds = new();
    string _selectedSoundId = "";
    Control? _soundPanel;
    SoundLaneView? _soundLane;
    SoundPlayback? _soundPlayback;

    static SoundFile FileOf(SoundData sound) => SoundLibrary.Get(sound.Path);

    void ApplySounds(IEnumerable<SoundData>? sounds, string baseDirectory)
    {
        _sounds = (sounds ?? Array.Empty<SoundData>()).Select(s => s.Copy()).ToList();
        foreach (var sound in _sounds)
        {
            if (!Path.IsPathRooted(sound.Path)) sound.Path = Path.GetFullPath(Path.Combine(baseDirectory, sound.Path));
            var file = SoundLibrary.Get(sound.Path, true);
            if (sound.Duration <= 0) RunSafeAsync(() => MeasureSoundAsync(sound, file), "Sound");
            else if (!file.Loading.IsCompleted) RunSafeAsync(async () => { await file.Loading; RefreshSounds(); }, "Sound");
        }
        if (_sounds.All(s => s.Id != _selectedSoundId)) _selectedSoundId = "";
        RefreshSounds();
    }
    async Task MeasureSoundAsync(SoundData sound, SoundFile file)
    {
        await file.Loading; if (file.Problem == null) sound.Duration = Math.Max(1.0 / SoundMixer.Rate, file.Duration - sound.Offset);
        RefreshSounds();
    }

    void RefreshSounds()
    {
        if (_soundPanel == null || !IsInsideTree()) return;
        FitSoundLane(); _soundLane!.QueueRedraw();
    }
    float _soundPanelFitted;
    void FitSoundLane()
    {
        if (_soundPanel == null || _soundLane == null) return;
        _soundPanel.Visible = _sounds.Count > 0;
        int rows = _soundLane.ArrangeRows(); _soundLane.CustomMinimumSize = new Vector2(0, rows * SoundLaneView.RowHeight + 2);
        _soundPanel.CustomMinimumSize = new Vector2(0, Math.Min(rows * SoundLaneView.RowHeight + 2, Math.Max(44, (_animationWorkspace?.Size.Y ?? 0) * .4f)));
        if (CutMode && _soundPanelFitted != _soundPanel.CustomMinimumSize.Y * (_sounds.Count > 0 ? 1 : 0)) { _soundPanelFitted = _soundPanel.CustomMinimumSize.Y * (_sounds.Count > 0 ? 1 : 0); ApplyResponsiveLayout(); }
    }
    Control BuildSoundLane()
    {
        _soundLane = new SoundLaneView { App = this, SizeFlagsHorizontal = SizeFlags.ExpandFill, FocusMode = FocusModeEnum.All, ClipContents = true };
        var scroll = new ScrollContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled }; scroll.AddChild(_soundLane);
        _soundPanel = scroll; scroll.Visible = false; return scroll;
    }

    // ---- Editing ----

    void ImportSound()
    {
        if (OperationRunning()) return;
        ChooseFile("Import sound", FileDialog.FileModeEnum.OpenFile, SoundFilters, path => RunSafeAsync(() => AddSoundAsync(path, _time), "Import sound"), purpose: "sound");
    }

    async Task<SoundData?> AddSoundAsync(string path, double start)
    {
        Status("Reading " + Path.GetFileName(path) + "…");
        var file = SoundLibrary.Get(path, true); await file.Loading;
        if (file.Problem != null) { Error(file.Problem); return null; }
        var sound = new SoundData { Name = Path.GetFileNameWithoutExtension(path), Path = Path.GetFullPath(path), Start = start, Duration = file.Duration };
        EditSounds($"{sound.Name} added at {start:0.##} s · {file.Duration:0.##} s long.", () => { _sounds.Add(sound); _selectedSoundId = sound.Id; });
        return _sounds.Contains(sound) ? sound : null;
    }

    void EditSounds(string status, Action edit)
    {
        if (OperationRunning()) return;
        PushUndo(); edit(); RefreshSounds(); RefreshProjectDirtyState(); Status(status);
    }
    void RemoveSound(SoundData sound) => EditSounds(sound.Name + " removed. The file stays where it is.", () => _sounds.Remove(sound));
    bool DeleteSelectedSound()
    {
        if (_soundLane?.HasFocus() != true || _sounds.FirstOrDefault(s => s.Id == _selectedSoundId) is not { } sound) return false;
        RemoveSound(sound); return true;
    }
    void SplitSound(SoundData sound, double time)
    {
        if (time <= sound.Start || time >= sound.End) { Status("Move the playhead inside the sound to cut it there."); return; }
        var second = sound.Copy(); second.Id = Guid.NewGuid().ToString("N"); second.Start = time; second.Offset += time - sound.Start; second.Duration = sound.End - time;
        EditSounds($"{sound.Name} cut at {time:0.##} s.", () => { sound.Duration = time - sound.Start; _sounds.Insert(_sounds.IndexOf(sound) + 1, second); _selectedSoundId = second.Id; });
    }
    void DuplicateSound(SoundData sound)
    {
        var copy = sound.Copy(); copy.Id = Guid.NewGuid().ToString("N"); copy.Start = sound.End;
        EditSounds(sound.Name + " repeated at " + copy.Start.ToString("0.##") + " s.", () => { _sounds.Insert(_sounds.IndexOf(sound) + 1, copy); _selectedSoundId = copy.Id; });
    }
    void EditSoundDetails(SoundData sound)
    {
        if (OperationRunning()) return;
        var dialog = new ConfirmationDialog { Title = "Sound", Exclusive = true }; dialog.GetOkButton().Text = "Apply"; AddChild(dialog);
        var name = new LineEdit { Text = sound.Name, CustomMinimumSize = new Vector2(280, 0), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var volume = Spin(-60, 24, .5, sound.Volume, true); volume.AllowLesser = true; volume.Suffix = "dB";
        var start = Spin(0, Math.Max(_duration, sound.Start), .001, sound.Start, true); start.AllowLesser = true;
        var muted = new CheckButton { Text = "Muted", ButtonPressed = sound.Muted };
        var grid = new GridContainer { Columns = 2 }; grid.AddThemeConstantOverride("h_separation", 10); grid.AddThemeConstantOverride("v_separation", 7);
        foreach (var (label, field) in new (string, Control)[] { ("Name", name), ("Volume", volume), ("Starts at (s)", start), ("", muted), ("File", Text(sound.Path, 10, true)) }) { grid.AddChild(Text(label, 12, true)); grid.AddChild(field); }
        dialog.AddChild(grid); dialog.RegisterTextEnter(name);
        dialog.Confirmed += () =>
        {
            foreach (var spin in new[] { volume, start }) spin.Apply();
            EditSounds(name.Text + " updated.", () => { sound.Name = name.Text; sound.Volume = volume.Value; if (Math.Abs(start.Value - sound.Start) > .0006) sound.Start = start.Value; sound.Muted = muted.ButtonPressed; });
        };
        dialog.VisibilityChanged += () => { if (!dialog.Visible) dialog.QueueFree(); };
        dialog.PopupCentered(); volume.GetLineEdit().GrabFocus();
    }

    // ---- Mixing ----

    static SoundMixer Mixer(IEnumerable<SoundData> sounds) => new(sounds.Select(s => (Sound: s, File: FileOf(s))).Where(s => s.File.Ready && s.Sound.Duration > 0).Select(s => (s.Sound, s.File.Samples)));

    /// <summary>The mix of scene ranges as raw samples in a temporary file, or null when the scene has no sound there.</summary>
    async Task<string?> WriteSoundMixAsync(IReadOnlyList<(double Start, double Length)> ranges, List<string> problems, CancellationToken cancellation)
    {
        var sounds = _sounds.Where(s => !s.Muted).Select(s => s.Copy()).ToList();
        foreach (var file in sounds.Select(FileOf).Distinct())
        {
            await file.Loading.WaitAsync(cancellation);
            if (file.Problem is { } problem && !problems.Contains(problem)) problems.Add(problem);
        }
        sounds.RemoveAll(s => !FileOf(s).Ready || !ranges.Any(r => s.Start < r.Start + r.Length && s.End > r.Start));
        if (sounds.Count == 0) return null;
        string path = Path.Combine(Path.GetTempPath(), "goprevis-mix-" + Guid.NewGuid().ToString("N") + ".pcm");
        await Task.Run(() => { using var mixer = Mixer(sounds); using var stream = File.Create(path); mixer.Write(stream, ranges); }, cancellation);
        return path;
    }
    static string[] SoundInput(string mix) => new[] { "-f", "s16le", "-ar", SoundMixer.Rate.ToString(), "-ac", "2", "-i", mix };
    static async Task WriteWavAsync(string mix, string wav, CancellationToken cancellation)
    {
        var result = await ShotVideoEncoder.RunProcessAsync(ShotVideoEncoder.FindBinary("ffmpeg"), new[] { "-hide_banner", "-loglevel", "error", "-nostdin", "-n" }.Concat(SoundInput(mix)).Concat(new[] { "-rf64", "auto", wav }), null, cancellation);
        if (result.ExitCode != 0) throw new IOException("The sound could not be written. " + result.Error.Trim());
    }

    // ---- Playback ----

    /// <summary>Runs after the picture has moved to its new time.</summary>
    void UpdateSoundPlayback(double delta)
    {
        if (!_playing || _sounds.All(s => s.Muted)) { if (_soundPlayback != null) { _soundPlayback.Dispose(); _soundPlayback = null; } return; }
        IReadOnlyList<(double, double)> ranges; bool loop = false;
        if (_playingCut) ranges = PlacedShots().Skip(_cutIndex).Select(p => (p.Start, p.End)).ToList();
        else if (_workArea.Enabled) { ranges = new[] { (_workArea.Start, _workArea.End) }; loop = true; }
        else ranges = new[] { (0.0, _duration) };
        if (_soundPlayback == null || !_soundPlayback.Follow(ranges, loop, _playingCut, _sounds, _time, delta))
        {
            _soundPlayback?.Dispose(); _soundPlayback = new SoundPlayback(this, ranges, loop, _playingCut, _sounds, _time);
        }
    }

    /// <summary>Feeds the mix to the sound card a little ahead of the picture and keeps both together.</summary>
    sealed class SoundPlayback : IDisposable
    {
        readonly AudioStreamPlayer _player;
        readonly AudioStreamGeneratorPlayback _output;
        readonly SoundMixer _mixer;
        readonly PlaybackCursor _picture, _sound;
        readonly bool _cut;
        readonly string _content;
        readonly int _capacity;
        long _pushed;
        int _apart;
        double _elapsed, _shift;
        /// <summary>How far the heard sound is behind the picture, in seconds.</summary>
        public double Delay { get; private set; }
        public double HeardSeconds => (_pushed - (_capacity - _output.GetFramesAvailable())) / (double)SoundMixer.Rate;

        static string Content(List<SoundData> sounds) => string.Join('|', sounds.Select(s => FormattableString.Invariant($"{s.Path};{s.Start};{s.Offset};{s.Duration};{s.Volume};{s.Muted};{FileOf(s).Ready}")));

        public SoundPlayback(GoPrevisApp app, IReadOnlyList<(double, double)> ranges, bool loop, bool cut, List<SoundData> sounds, double time)
        {
            _content = Content(sounds); _cut = cut; _mixer = Mixer(sounds); _picture = new(ranges, loop, time); _sound = new(ranges, loop, time);
            _player = new AudioStreamPlayer { Name = "SceneSound", Bus = SoundBus, Stream = new AudioStreamGenerator { MixRate = SoundMixer.Rate, BufferLength = .3f } };
            app.AddChild(_player); _player.Play(); _output = (AudioStreamGeneratorPlayback)_player.GetStreamPlayback(); _capacity = _output.GetFramesAvailable(); Fill();
        }

        /// <summary>False when something else is played now and the playback has to start again.</summary>
        public bool Follow(IReadOnlyList<(double Start, double End)> ranges, bool loop, bool cut, List<SoundData> sounds, double time, double delta)
        {
            _picture.Advance(delta); _elapsed += delta;
            bool same = cut ? _cut : !_cut && _picture.Same(ranges, loop);
            // At the very end of a range rounding can move one of the two times on a frame earlier, so only a lasting difference is a jump.
            _apart = !_picture.Ended && Math.Abs(_picture.Time - time) > .1 ? _apart + 1 : 0;
            if (!same || _apart > 1 || _content != Content(sounds)) return false;
            Delay = _elapsed + _shift - HeardSeconds;
            // A long pause of the program empties the buffer. What should have been heard meanwhile is left out.
            if (Delay > .08) { _sound.Advance(Delay); _shift -= Delay; }
            else if (Delay < -.08) { int wait = (int)Math.Min(_output.GetFramesAvailable(), -Delay * SoundMixer.Rate); _output.PushBuffer(new Vector2[wait]); _pushed += wait; _shift += wait / (double)SoundMixer.Rate; }
            Fill(); return true;
        }

        void Fill()
        {
            int frames = _output.GetFramesAvailable(); if (frames <= 0) return;
            var mix = new float[frames * 2]; _sound.Read(_mixer, mix);
            _output.PushBuffer(System.Runtime.InteropServices.MemoryMarshal.Cast<float, Vector2>(mix)); _pushed += frames;
        }

        public void Dispose() { _player.Stop(); _player.QueueFree(); _output.Dispose(); _mixer.Dispose(); }
    }
    /// <summary>The output of scene sounds; the tests listen on a bus of their own.</summary>
    static string SoundBus = "Master";

    // ---- Lane on the time axis ----

    sealed partial class SoundLaneView : Control
    {
        public GoPrevisApp App = null!;
        public const float RowHeight = 34;
        enum Drag { None, Move, In, Out, Seek }
        Drag _drag;
        SoundData? _sound;
        SoundData _before = new();
        float _pressX, _panFrom = float.NaN;
        bool _edited;
        readonly Dictionary<string, int> _rows = new(StringComparer.Ordinal);

        Rect2 Column => App.TimeColumnIn(this);
        double ViewStart => App._animationTimeRange.Start;
        double ViewLength => App._animationTimeRange.End - App._animationTimeRange.Start;
        float X(double time) { var column = Column; return column.Position.X + column.Size.X * (float)((time - ViewStart) / ViewLength); }
        double PerPixel => ViewLength / Column.Size.X;

        /// <summary>Sounds that do not overlap share a row. A dragged sound keeps its row until it is dropped.</summary>
        public int ArrangeRows()
        {
            if (_drag is Drag.None or Drag.Seek)
            {
                _rows.Clear(); var ends = new List<double>();
                foreach (var sound in App._sounds.OrderBy(s => s.Start))
                {
                    int row = ends.FindIndex(end => end <= sound.Start + 1e-6); if (row < 0) { row = ends.Count; ends.Add(0); }
                    ends[row] = sound.Duration > 0 ? sound.End : double.PositiveInfinity; _rows[sound.Id] = row;
                }
            }
            return _rows.Count == 0 ? 0 : _rows.Values.Max() + 1;
        }
        public Rect2 Box(SoundData sound)
        {
            float from = X(sound.Start), to = sound.Duration > 0 ? X(sound.End) : from + 120;
            return new Rect2(from, _rows.GetValueOrDefault(sound.Id) * RowHeight + 2, Math.Max(3, to - from), RowHeight - 4);
        }

        public override void _Draw()
        {
            var font = GetThemeDefaultFont(); var column = Column; float left = column.Position.X, right = left + column.Size.X;
            int rows = _rows.Count == 0 ? 0 : _rows.Values.Max() + 1;
            for (int row = 0; row < rows; row++)
            {
                float y = row * RowHeight; DrawRect(new Rect2(0, y, left - 3, RowHeight - 1), new Color("1b1b20")); DrawRect(new Rect2(left, y + 1, column.Size.X, RowHeight - 2), new Color("1c2226"));
                var names = App._sounds.Where(s => _rows.GetValueOrDefault(s.Id, -1) == row).ToList();
                DrawString(font, new Vector2(8, y + 21), "♪ " + (names.Count == 1 ? names[0].Name : "Sound " + (row + 1)), HorizontalAlignment.Left, left - 14, 11, new Color("a9ccd6"));
            }
            foreach (var sound in App._sounds)
            {
                var box = Box(sound); float from = Math.Max(left, box.Position.X), to = Math.Min(right, box.End.X); if (to <= from) continue;
                var file = FileOf(sound); bool selected = sound.Id == App._selectedSoundId;
                var shown = new Rect2(from, box.Position.Y, to - from, box.Size.Y);
                DrawRect(shown, new Color(file.Problem != null ? "4a2a2a" : sound.Muted ? "26282b" : "254750"));
                if (file.Ready && file.Peaks.Length > 0)
                {
                    float middle = box.Position.Y + box.Size.Y * .5f + 4, half = box.Size.Y * .5f - 5, gain = (float)Math.Pow(10, sound.Volume / 20) / 255; double pixel = PerPixel * SoundFile.PeaksPerSecond;
                    double at = (sound.Offset + (from - box.Position.X) * PerPixel) * SoundFile.PeaksPerSecond; var color = new Color(sound.Muted ? "55595e" : "6fb3c4");
                    for (float x = from; x < to; x++, at += pixel)
                    {
                        int first = (int)at, last = Math.Max(first, (int)(at + pixel) - 1); if (first >= file.Peaks.Length) break; int peak = 0;
                        for (int i = Math.Max(0, first); i <= last && i < file.Peaks.Length; i++) peak = Math.Max(peak, file.Peaks[i]);
                        float height = Math.Min(1, peak * gain) * half; DrawRect(new Rect2(x, middle - height - .5f, Math.Min(1, to - x), height * 2 + 1), color);
                    }
                }
                DrawRect(shown, new Color(selected ? "d5f2fa" : "4c7480"), false, selected ? 1.6f : 1);
                string label = sound.Name + (file.Problem != null ? "  missing or unreadable" : !file.Loading.IsCompleted ? "  reading…" : "") + (sound.Muted ? "  muted" : "") + (sound.Volume != 0 ? "  " + sound.Volume.ToString("+0.#;-0.#") + " dB" : "");
                if (to - from > 18) DrawString(font, new Vector2(from + 5, box.Position.Y + 11), label, HorizontalAlignment.Left, to - from - 8, 10, new Color(file.Problem != null ? "ffb3a8" : "e4f4f8"));
            }
            float head = X(App._time); if (head >= left && head <= right) DrawLine(new Vector2(head, 0), new Vector2(head, rows * RowHeight), new Color("f2ecff"), 1.5f);
        }

        (SoundData Sound, Drag Part)? Hit(Vector2 point)
        {
            foreach (var sound in App._sounds.AsEnumerable().Reverse())
            {
                var box = Box(sound); if (point.X < Column.Position.X || !box.Grow(1).HasPoint(point)) continue;
                float edge = Math.Min(6, box.Size.X / 4);
                return (sound, sound.Duration <= 0 ? Drag.Move : point.X <= box.Position.X + edge ? Drag.In : point.X >= box.End.X - edge ? Drag.Out : Drag.Move);
            }
            return null;
        }

        void Seek(float x) => App.SetTime(Math.Round((ViewStart + (x - Column.Position.X) * PerPixel) * App._fps) / App._fps);

        public override void _GuiInput(InputEvent input)
        {
            if (App.NavigateTime(this, input, ref _panFrom)) return;
            if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left } left)
            {
                if (left.Pressed)
                {
                    GrabFocus(); if (App.IsBusy) return;
                    if (Hit(left.Position) is { } hit)
                    {
                        App._selectedSoundId = hit.Sound.Id; App._timeline.ClearKeySelection(); QueueRedraw();
                        if (left.DoubleClick) { App.EditSoundDetails(hit.Sound); AcceptEvent(); return; }
                        _drag = hit.Part; _sound = hit.Sound; _before = hit.Sound.Copy(); _pressX = left.Position.X; _edited = false;
                    }
                    else { App._selectedSoundId = ""; if (left.Position.X >= Column.Position.X) { App.StopHistoryPlayback(); _drag = Drag.Seek; Seek(left.Position.X); } QueueRedraw(); }
                }
                else
                {
                    var drag = _drag; _drag = Drag.None;
                    if (_edited && _sound != null) { App.RefreshSounds(); App.RefreshProjectDirtyState(); App.Status($"{_sound.Name} · {_sound.Start:0.##}–{_sound.End:0.##} s."); }
                    _sound = null; _edited = false;
                }
                AcceptEvent();
            }
            else if (input is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } right && !App.IsBusy && Hit(right.Position) is { } target)
            {
                GrabFocus(); App._selectedSoundId = target.Sound.Id; QueueRedraw(); ShowMenu(target.Sound, right.Position); AcceptEvent();
            }
            else if (input is InputEventMouseMotion motion)
            {
                if (_drag == Drag.None) { MouseDefaultCursorShape = Hit(motion.Position) is { Part: Drag.In or Drag.Out } ? CursorShape.Hsize : CursorShape.Arrow; TooltipText = Hit(motion.Position) is { } over ? FileOf(over.Sound).Problem ?? over.Sound.Path : ""; return; }
                if (_drag == Drag.Seek) Seek(motion.Position.X); else if (_edited || Math.Abs(motion.Position.X - _pressX) > 3) Change((motion.Position.X - _pressX) * PerPixel);
                AcceptEvent();
            }
        }

        void Change(double seconds)
        {
            // Edges land on whole frames of the scene.
            double Frame(double time) => Math.Round(time * App._fps) / App._fps;
            double frame = 1.0 / App._fps, start = _before.Start, offset = _before.Offset, duration = _before.Duration, length = FileOf(_before).Ready ? FileOf(_before).Duration : double.PositiveInfinity;
            if (_drag == Drag.Move) start = Frame(start + seconds);
            else if (_drag == Drag.In)
            {
                double moved = Math.Clamp(Frame(start + seconds) - start, -offset, duration - frame); start += moved; offset += moved; duration -= moved;
            }
            else duration = Math.Clamp(Frame(_before.End + seconds) - start, frame, Math.Max(frame, length - offset));
            if (_sound!.Start == start && _sound.Offset == offset && _sound.Duration == duration) return;
            if (!_edited) { App.PushUndo(); _edited = true; }
            _sound.Start = start; _sound.Offset = offset; _sound.Duration = duration; QueueRedraw();
        }

        void ShowMenu(SoundData sound, Vector2 position)
        {
            var menu = new PopupMenu(); AddChild(menu);
            foreach (var (id, text) in new[] { (0, "Volume, name, start…"), (1, sound.Muted ? "Unmute" : "Mute"), (2, "Cut at the playhead"), (3, "Repeat after the end"), (4, "Move to the playhead"), (5, "Remove") }) menu.AddItem(text, id);
            menu.IdPressed += id =>
            {
                switch (id)
                {
                    case 0: App.EditSoundDetails(sound); break;
                    case 1: App.EditSounds(sound.Name + (sound.Muted ? " unmuted." : " muted."), () => sound.Muted = !sound.Muted); break;
                    case 2: App.SplitSound(sound, App._time); break;
                    case 3: App.DuplicateSound(sound); break;
                    case 4: App.EditSounds($"{sound.Name} starts at {App._time:0.##} s.", () => sound.Start = App._time); break;
                    case 5: App.RemoveSound(sound); break;
                }
            };
            menu.PopupHide += menu.QueueFree;
            menu.Position = (Vector2I)(GetScreenPosition() + position); menu.Popup();
        }
    }
}
