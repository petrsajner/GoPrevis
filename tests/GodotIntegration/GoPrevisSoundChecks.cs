using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    async Task RunSoundChecksAndQuit()
    {
        try { await RunSoundChecks(); GetTree().Quit(0); }
        catch (Exception error) { GD.PushError("SOUND_FAILED " + error); GetTree().Quit(1); }
    }

    /// <summary>Sounds on the time axis: import, mixing, editing, playback in time with the picture, export, archives and agents.</summary>
    async Task RunSoundChecks()
    {
        int checks = 0; bool window = DisplayServer.GetName() != "headless";
        void Check(bool value, string message) { Require(value, "Sound: " + message); checks++; GD.Print("PASS Sound: " + message); }
        async Task Settle(int frames = 4) { for (int i = 0; i < frames; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        bool Near(double a, double b, double tolerance = 1e-6) => Math.Abs(a - b) < tolerance;
        string root = Path.GetFullPath(ProjectSettings.GlobalizePath("res://output/sound-checks/run-" + Guid.NewGuid().ToString("N")[..10])); Directory.CreateDirectory(root);
        // Nothing may be heard while the tests run.
        AudioServer.AddBus(); AudioServer.SetBusName(AudioServer.BusCount - 1, "SoundTest"); AudioServer.SetBusMute(AudioServer.BusCount - 1, true); SoundBus = "SoundTest";

        // A tone at half volume between the given times, silence elsewhere.
        string Tone(string name, double length, int rate, int channels, params (double From, double To)[] tones)
        {
            string path = Path.Combine(root, name); int frames = (int)(length * rate); using var writer = new BinaryWriter(File.Create(path));
            writer.Write("RIFF"u8); writer.Write(36 + frames * channels * 2); writer.Write("WAVEfmt "u8); writer.Write(16); writer.Write((short)1); writer.Write((short)channels); writer.Write(rate); writer.Write(rate * channels * 2); writer.Write((short)(channels * 2)); writer.Write((short)16); writer.Write("data"u8); writer.Write(frames * channels * 2);
            for (int i = 0; i < frames; i++) { double t = i / (double)rate; short value = tones.Any(x => t >= x.From && t < x.To) ? (short)(16384 * Math.Cos((t - tones.First(x => t < x.To).From) * 1000 * Math.Tau)) : (short)0; for (int c = 0; c < channels; c++) writer.Write(value); }
            return path;
        }
        // Loud passages of any media file: beginning and end of each, and the highest level.
        async Task<(List<(double From, double To)> Tones, double Peak, double Length)> Listen(string media)
        {
            string raw = Path.Combine(root, "listen-" + Guid.NewGuid().ToString("N") + ".raw");
            var result = await ShotVideoEncoder.RunProcessAsync(ShotVideoEncoder.FindBinary("ffmpeg"), new[] { "-hide_banner", "-loglevel", "error", "-nostdin", "-y", "-i", media, "-map", "0:a:0", "-f", "s16le", "-ar", "48000", "-ac", "2", raw }, null, default);
            if (result.ExitCode != 0) throw new IOException(result.Error);
            var samples = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(File.ReadAllBytes(raw)).ToArray(); var tones = new List<(double, double)>(); int peak = 0; double from = -1, last = -1;
            for (int i = 0; i < samples.Length; i += 2)
            {
                int level = Math.Abs((int)samples[i]); peak = Math.Max(peak, level); double t = i / 96000.0;
                if (level > 3000) { if (from < 0) from = t; last = t; } else if (from >= 0 && t - last > .01) { tones.Add((from, last)); from = -1; }
            }
            if (from >= 0) tones.Add((from, last)); return (tones, peak / 32768.0, samples.Length / 96000.0);
        }

        NewSceneCore(); _duration = 4; _durationField.Value = 4; AddFromLibrary("box"); SetTime(0); await Settle();
        Check(_sounds.Count == 0 && !_soundPanel!.Visible, "a scene without sounds keeps the timeline as it was");

        // ---- Import and mixing ----
        string mono = Tone("Steps.wav", 2, 44100, 1, (.5, .6), (1.5, 1.6)), stereo = Tone("Music.wav", 1, 48000, 2, (0, 1));
        var steps = (await AddSoundAsync(mono, 1))!; await Settle(); var file = FileOf(steps);
        Check(Near(steps.Duration, 2, .001) && steps.Name == "Steps" && steps.Start == 1 && _soundPanel!.Visible, "an imported sound begins at the playhead with its whole length");
        Check(file.Peaks.Length is >= 200 and <= 201 && file.Peaks[45] < 3 && file.Peaks[55] is > 120 and < 132 && file.Peaks[70] < 3, "the waveform shows where the sound is");
        string[] problems = Array.Empty<string>();
        async Task<(List<(double From, double To)> Tones, double Peak, double Length)> Mix(params (double, double)[] ranges)
        {
            var list = new List<string>(); string? raw = await WriteSoundMixAsync(ranges, list, default); problems = list.ToArray(); if (raw == null) return (new(), 0, 0);
            string wav = Path.Combine(root, "mix-" + Guid.NewGuid().ToString("N")[..6] + ".wav"); await WriteWavAsync(raw, wav, default); File.Delete(raw); return await Listen(wav);
        }
        var heard = await Mix((0, 4));
        Check(heard.Tones.Count == 2 && Near(heard.Tones[0].From, 1.5, .002) && Near(heard.Tones[0].To, 1.6, .002) && Near(heard.Tones[1].From, 2.5, .002) && Near(heard.Length, 4), "the mix has every tone at its scene time");
        Check(Near(heard.Peak, .5, .01), "a mono file keeps its level");
        steps.Volume = -6.0206; heard = await Mix((0, 4)); Check(Near(heard.Peak, .25, .01), "the volume is in decibels"); steps.Volume = 0;
        heard = await Mix((2.4, .3), (1.4, .3)); Check(heard.Tones.Count == 2 && Near(heard.Tones[0].From, .1, .002) && Near(heard.Tones[1].From, .4, .002) && Near(heard.Length, .6), "a cut takes the sound of each shot in its order");
        var music = (await AddSoundAsync(stereo, 1.25))!; heard = await Mix((0, 4)); Check(heard.Tones.Count == 2 && Near(heard.Tones[0].From, 1.25, .002) && heard.Peak > .9, "overlapping sounds are added together"); music.Muted = true;
        heard = await Mix((0, 4)); Check(Near(heard.Tones[0].From, 1.5, .002), "a muted sound is left out"); music.Muted = false;
        int undo = _documentStore.UndoCount; await AddSoundAsync(Path.Combine(root, "nothing.wav"), 0); File.WriteAllText(Path.Combine(root, "text.wav"), "not a sound"); await AddSoundAsync(Path.Combine(root, "text.wav"), 0);
        Check(_sounds.Count == 2 && _documentStore.UndoCount == undo, "a file that is missing or no sound is reported and changes nothing");
        foreach (var dialog in GetChildren().OfType<AcceptDialog>()) dialog.Hide();

        // ---- Mouse on the lane ----
        await Settle(); FitSoundLane(); await Settle(); if (window) { await DrawnFrame(); GetViewport().GetTexture().GetImage().SavePng(Path.Combine(root, "lane.png")); }
        Check(!Near(_soundLane!.Box(steps).Position.Y, _soundLane.Box(music).Position.Y), "overlapping sounds have their own rows");
        double perPixel = (_animationTimeRange.End - _animationTimeRange.Start) / (_soundLane.Box(steps).Size.X / steps.Duration * (_animationTimeRange.End - _animationTimeRange.Start));
        async Task Drag(Vector2 from, double seconds)
        {
            float to = from.X + (float)(seconds / perPixel);
            _soundLane!._GuiInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = from });
            for (int i = 1; i <= 4; i++) _soundLane._GuiInput(new InputEventMouseMotion { Position = new Vector2(Mathf.Lerp(from.X, to, i / 4f), from.Y) });
            _soundLane._GuiInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = new Vector2(to, from.Y) }); await Settle(1);
        }
        SoundData Current(string id) => _sounds.First(s => s.Id == id); undo = _documentStore.UndoCount;
        var box = _soundLane.Box(steps); await Drag(box.GetCenter(), -.5);
        Check(Near(steps.Start, .5) && _documentStore.UndoCount == undo + 1, "dragging moves a sound by whole frames in one Undo step");
        box = _soundLane.Box(steps); await Drag(new Vector2(box.Position.X + 2, box.GetCenter().Y), .25);
        Check(Near(steps.Start, .75) && Near(steps.Offset, .25) && Near(steps.End, 2.5, .001), "dragging the beginning trims it and leaves the rest in place");
        heard = await Mix((0, 4)); Check(heard.Tones.Any(t => Near(t.To, 1.1, .002) || Near(t.From, 1, .002)), "a trimmed sound stays in time");
        box = _soundLane.Box(steps); await Drag(new Vector2(box.End.X - 2, box.GetCenter().Y), 9); Check(Near(steps.End, 2.5, .001), "a sound ends with its file");
        box = _soundLane.Box(steps); await Drag(new Vector2(box.End.X - 2, box.GetCenter().Y), -.5); Check(Near(steps.End, 2, .001), "dragging the end shortens it");
        Undo(); Undo(); Undo(); steps = Current(steps.Id); music = Current(music.Id); Check(Near(steps.Start, 1) && steps.Offset == 0 && Near(steps.Duration, 2, .001), "Undo brings the sound back");
        SplitSound(steps, 2); Check(_sounds.Count == 3 && Near(_sounds[1].Start, 2) && Near(_sounds[1].Offset, 1) && Near(steps.End, 2) && Near(_sounds[1].End, 3, .001), "a cut makes two sounds that continue each other");
        heard = await Mix((0, 4)); Check(Near(heard.Tones[^1].From, 2.5, .002), "both parts are heard at their old time");
        _selectedSoundId = _sounds[1].Id; _soundLane.GrabFocus(); if (_soundLane.HasFocus()) { Check(DeleteSelectedSound() && _sounds.Count == 2, "Delete removes the selected sound"); Undo(); }
        Undo(); steps = Current(steps.Id); music = Current(music.Id); DuplicateSound(steps); Check(_sounds.Count == 3 && Near(_sounds[1].Start, steps.End), "a sound can be repeated"); Undo(); steps = Current(steps.Id); music = Current(music.Id); music.Muted = true;

        // ---- Playback ----
        async Task<double> Play(double seconds)
        {
            var delays = new List<double>(); ulong until = Time.GetTicksMsec() + (ulong)(seconds * 1000); int frames = 0;
            while (Time.GetTicksMsec() < until && _playing) { await Settle(1); if (_soundPlayback != null && ++frames > 20) delays.Add(Math.Abs(_soundPlayback.Delay)); }
            // A single slow frame of the machine is caught up by the next one, so the usual delay counts.
            return delays.Count == 0 ? 1 : delays.Order().ElementAt(delays.Count / 2);
        }
        SetTime(.5); SetPlaying(true); double delay = await Play(1.2); var first = _soundPlayback; GD.Print(FormattableString.Invariant($"SOUND playback delay={delay:0.000} heard={first?.HeardSeconds:0.000} time={_time:0.000}"));
        Check(first != null && delay < .08 && Near(first.HeardSeconds, _time - .5, .2), "the sound runs together with the picture");
        SetTime(2.5); await Settle(3); Check(_soundPlayback != null && _soundPlayback != first, "a jump of the playhead moves the sound too"); SetPlaying(false); await Settle(2); Check(_soundPlayback == null, "stopping stops the sound");
        ApplyWorkArea(new WorkAreaData { Enabled = true, Start = 1, End = 1.5 }); SetTime(1); SetPlaying(true); await Settle(2); first = _soundPlayback; delay = await Play(1.3);
        GD.Print(FormattableString.Invariant($"SOUND loop delay={delay:0.000} same={_soundPlayback == first} playing={_playing} time={_time:0.000}"));
        Check(first != null && _soundPlayback == first && delay < .08, "a loop between In and Out plays without restarting"); SetPlaying(false); ApplyWorkArea(new WorkAreaData { Enabled = false, Start = 0, End = 4 });
        var cursor = new PlaybackCursor(new[] { (1.0, 1.5), (3.0, 3.25) }, false, 1.25); cursor.Advance(.35); Check(Near(cursor.Time, 3.1), "a cut goes on in the next shot without losing time"); cursor.Advance(.15); Check(cursor.Ended, "a cut ends after its last shot");
        SetTime(1); AddShot(); _shots[0].Start = 2; _shots[0].End = 2.4; AddShot(); _shots[1].Start = 1; _shots[1].End = 1.8; TogglePlayCut(); await Settle(2); first = _soundPlayback; delay = await Play(.9);
        GD.Print(FormattableString.Invariant($"SOUND cut delay={delay:0.000} same={_soundPlayback == first} cut={_playingCut} time={_time:0.000}"));
        Check(first != null && _playingCut && _soundPlayback == first && delay < .08, "the cut plays its sound over the change of shots"); SetPlaying(false); await Settle(2);

        // ---- Saving ----
        string project = Path.Combine(root, "sound.goprevis"); SaveTo(project); Check(!_projectDirty, "saving clears the unsaved state"); steps.Volume = -3; RefreshProjectDirtyState(); Check(_projectDirty, "a change of a sound is an unsaved change"); SaveTo(project);
        NewSceneCore(); Check(_sounds.Count == 0 && !_soundPanel!.Visible, "a new scene has no sounds"); LoadProjectFromPath(project); await Settle();
        if (_projectDirty) GD.Print("SOUND unsaved after opening: " + _status.Text + " | " + string.Join(" ", _sounds.Select(x => FormattableString.Invariant($"{x.Name} {x.Start} {x.Offset} {x.Duration} {x.Volume} {x.Muted}"))));
        Check(_sounds.Count == 2 && _sounds[0].Volume == -3 && Near(_sounds[0].Start, 1) && File.Exists(_sounds[0].Path) && _sounds[0].Path != mono && !_projectDirty, "sounds are saved with the project, files included");
        string pack = Path.Combine(root, "sound.goprevispack"); SaveTo(pack); NewSceneCore(); LoadProjectFromPath(pack); await Settle();
        Check(_sounds.Count == 2 && FileOf(_sounds[0]) is { } packed && await Loaded(packed), "a scene archive carries the sounds");
        static async Task<bool> Loaded(SoundFile sound) { await sound.Loading; return sound.Problem == null; }
        LoadProjectFromPath(project); await Settle(); steps = _sounds[0]; music = _sounds[1]; steps.Volume = 0;

        // ---- Export ----
        SetTime(0); async Task<ShotExportResult> Export(string name, bool video) => await ExportShotAsync(new ShotExportSettings { OutputDirectory = Path.Combine(root, name), Width = 160, Height = 90, Fps = 24, StartSeconds = 1, EndSeconds = 3, IncludePose = false, IncludeDepth = false, ExportMp4 = video, ExportPngSequence = !video });
        if (window)
        {
            var clip = await Export("video", true); heard = await Listen(Path.Combine(clip.Directory, "color.mp4"));
            Check(heard.Tones.Count == 2 && Near(heard.Tones[0].From, .5, .01) && Near(heard.Tones[1].From, 1.5, .01) && Near(heard.Length, 2, .05), "an exported video has the sound of its part of the scene");
            var pictures = await Export("pictures", false); heard = await Listen(Path.Combine(pictures.Directory, "sound.wav")); Check(Near(heard.Tones[0].From, .5, .002) && Near(heard.Length, 2), "pictures come with a sound file");
            var cut = await ExportAllShotsAsync(new ShotExportSettings { OutputDirectory = Path.Combine(root, "cut"), Width = 160, Height = 90, Fps = 24, IncludePose = false, IncludeDepth = false });
            heard = await Listen(Path.Combine(cut.Directory, "cut.mp4")); GD.Print("SOUND cut " + string.Join(" ", heard.Tones) + " length " + heard.Length);
            Check(heard.Tones.Count == 1 && Near(heard.Tones[0].From, 10 / 24.0 + .5, .012), "the joined cut has the sound of each shot at its place");
        }

        // ---- Missing file ----
        // Files that are also in an archive come from there, so this needs one of its own.
        await AddSoundAsync(Tone("Voice.wav", 1, 48000, 1, (.2, .4)), 3); steps = _sounds[^1]; _sounds.Remove(steps); _sounds.Insert(0, steps);
        string stored = steps.Path; File.Move(stored, stored + ".away"); ApplySounds(_sounds.ToList(), ""); steps = _sounds[0]; Check(MissingFiles().Any(m => AssetLocator.Paths.Equals(m.Path, stored)), "a missing sound is on the list of missing files");
        heard = await Mix((0, 4)); Check(problems.Length == 1 && ShotExportSoundNote().Contains("without Voice"), "an export says which sound it had to leave out");
        File.Move(stored + ".away", stored); ApplySounds(_sounds.ToList(), ""); steps = _sounds[0]; await FileOf(steps).Loading; Check(FileOf(steps).Ready && MissingFiles().Count == 0, "a file that has come back is used again");

        // ---- For agents ----
        async Task Edit(string operations) { var edit = JsonNode.Parse("{\"operations\":[" + operations + "]}")!.AsObject(); edit["expectedRevision"] = McpDocumentRevision(); McpEdit(edit, CancellationToken.None); await Settle(); }
        await Edit("{\"op\":\"set_sounds\",\"id\":\"scene\",\"sounds\":[{\"id\":\"" + steps.Id + "\",\"start\":2,\"volumeDb\":-6},{\"path\":" + System.Text.Json.JsonSerializer.Serialize(stereo) + ",\"start\":0.5}]}"); await FileOf(_sounds[1]).Loading; await Settle();
        Check(_sounds.Count == 2 && _sounds[0].Path == steps.Path && _sounds[0].Start == 2 && _sounds[0].Volume == -6 && _sounds[1].Name == "Music" && Near(_sounds[1].Duration, 1, .001), "an agent sets the sounds of the scene");
        bool refused = false; try { await Edit("{\"op\":\"set_sounds\",\"id\":\"scene\",\"sounds\":[{\"path\":\"C:/nowhere/none.wav\",\"start\":0}]}"); } catch (Exception ex) { refused = ex.Message.Contains("none.wav"); }
        Check(refused && _sounds.Count == 2, "an agent learns about a wrong path and the scene stays");
        SoundBus = "Master"; GD.Print("SOUND_OK checks=" + checks + " output=" + root);
    }
}
