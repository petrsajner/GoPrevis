using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Godot;
using GoPrevis;

namespace GoPrevis.Tests;

/// <summary>Film rates, shots, edit lists, pictures, lenses and sound: everything that needs no running editor.</summary>
internal static class ShotAndFilmChecks
{
    static bool Near(double a, double b, double tolerance = 1e-6) => Math.Abs(a - b) <= tolerance;

    public static void Run(Action<string, Action> run, Action<bool, string> check)
    {
        run("FrameRates", () =>
        {
            check(FrameRates.Rational(23.976) == (24000, 1001) && FrameRates.Rational(29.97) == (30000, 1001) && FrameRates.Rational(59.94) == (60000, 1001), "film rates are exact fractions");
            check(FrameRates.Rational(25) == (25, 1) && FrameRates.Rational(12.5) == (12500, 1000) && FrameRates.Rational(240) == (240, 1), "other rates stay as typed");
            check(FrameRates.Timebase(23.976) == 24 && FrameRates.Timebase(24) == 24 && FrameRates.Argument(29.97) == "30000/1001" && FrameRates.Argument(24) == "24", "timecode base and video argument");
        });
        run("ShotSequence", () =>
        {
            var shots = new[] { new ShotData { Name = "SH010", Start = 1.01, End = 2 }, new ShotData { Name = "SH020", Start = 3, End = 9 }, new ShotData { Name = "SH030", Start = 7, End = 8 } };
            var placed = ShotSequence.Place(shots, 4, 24);
            check(Near(placed[0].Start, 1) && Near(placed[1].CutStart, 1) && Near(placed[1].End, 4) && Near(placed[2].CutStart, 2), "shots lie on whole frames, one after another");
            check(Near(placed[2].Length, 1 / 24.0) && ShotSequence.Frames(1, 1.8, 24) == 20 && ShotSequence.NextName(shots) == "SH040", "a shot past the end keeps one frame");
        });
        run("EdlWriter", () =>
        {
            string edl = EdlWriter.Write("Kočka\na myš", 23.976, new[] { new EdlWriter.Event("SH010", "SH010.mp4", 0, 36, "first"), new EdlWriter.Event("Žluť 2", "b.mp4", 12, 24, "") });
            check(edl.StartsWith("TITLE: Kočka a myš\r\nFCM: NON-DROP FRAME\r\n", StringComparison.Ordinal) && edl.Contains("001  SH010    V     C        00:00:00:00 00:00:01:12 01:00:00:00 01:00:01:12"), "the first event");
            check(edl.Contains("002  ZLUT2    V     C        00:00:00:12 00:00:01:12 01:00:01:12 01:00:02:12") && edl.Contains("* COMMENT: first"), "events follow each other on the record side");
        });
        run("PdfWriter", () =>
        {
            string path = Path.GetTempFileName();
            try
            {
                PdfWriter.WritePictures(path, new[] { new PdfWriter.Page(new byte[] { 1, 2, 3 }, 300, 200), new PdfWriter.Page(new byte[] { 4 }, 100, 100) }, "Storyboard");
                string text = Encoding.Latin1.GetString(File.ReadAllBytes(path)); int table = int.Parse(text[(text.LastIndexOf("startxref", StringComparison.Ordinal) + 10)..].Split('\n')[0]);
                var offsets = text[table..].Split('\n').Where(l => l.EndsWith(" n ", StringComparison.Ordinal)).Select(l => int.Parse(l[..10])).ToList();
                check(text[table..].StartsWith("xref", StringComparison.Ordinal) && offsets.Count == 9 && offsets.Select((o, i) => text[o..].StartsWith(i + 1 + " 0 obj", StringComparison.Ordinal)).All(x => x), "the table of a PDF points at its objects");
                check(text.Contains("/Count 2") && text.Contains("/Width 300 /Height 200"), "one page for each picture");
            }
            finally { File.Delete(path); }
        });
        run("TemporaryFiles", () =>
        {
            string directory = Directory.CreateTempSubdirectory("goprevis-test-").FullName, file = Path.Combine(directory, "scene.glb"); File.WriteAllText(file, "x");
            using (new FileStream(file, FileMode.Open, System.IO.FileAccess.Read, FileShare.Read)) TemporaryFiles.Remove(directory);
            check(System.Threading.SpinWait.SpinUntil(() => !Directory.Exists(directory), 4000), "a file that another program still reads is removed a little later");
        });
        run("PNG", () =>
        {
            string path = Path.GetTempFileName(); var random = new Random(5); var pixels = new byte[37 * 11 * 3]; random.NextBytes(pixels);
            try
            {
                Png16BitWriter.WriteRgb8(path, 37, 11, pixels); byte[] file = File.ReadAllBytes(path); int data = file.AsSpan().IndexOf("IDAT"u8);
                int length = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(data - 4)); using var zlib = new System.IO.Compression.ZLibStream(new MemoryStream(file, data + 4, length), System.IO.Compression.CompressionMode.Decompress); using var raw = new MemoryStream(); zlib.CopyTo(raw);
                byte[] rows = raw.ToArray(); int stride = 37 * 3; bool same = rows.Length == (stride + 1) * 11;
                for (int y = 0; y < 11 && same; y++) for (int x = 0; x < stride; x++) { int at = y * (stride + 1) + 1 + x; if (rows[y * (stride + 1)] == 2) rows[at] += rows[at - stride - 1]; same &= rows[at] == pixels[y * stride + x]; }
                check(same, "a picture is read back exactly as written");
            }
            finally { File.Delete(path); }
        });
        run("Camera optics", () =>
        {
            var (near, far) = CameraOpticsData.SharpRange(50, 2.8, 3, 36); check(near is > 2.7 and < 2.85 && far is > 3.15 and < 3.35, "depth of field of 50 mm f/2.8 at 3 m");
            check(double.IsPositiveInfinity(CameraOpticsData.SharpRange(24, 11, 5, 36).Far), "beyond the hyperfocal distance everything is sharp");
            var broken = new CameraOpticsData { SensorWidth = float.NaN, Aperture = -1, FocusDistance = 0, ShiftX = float.NaN, ShiftY = .146f }.ValidatedCopy();
            check(broken.SensorWidth == 36 && broken.Aperture == 2.8f && broken.FocusDistance == 5 && broken.ShiftX == 0 && broken.ShiftY == .146f, "values that describe no lens become the defaults");
        });
        run("SoundMixer", TestMixer);

        void TestMixer()
        {
            string path = Path.GetTempFileName();
            try
            {
                // One second of a constant level: left 0.25, right -0.5.
                var bytes = new byte[SoundMixer.Rate * 4]; for (int i = 0; i < SoundMixer.Rate; i++) { BitConverter.TryWriteBytes(bytes.AsSpan(i * 4), (short)8192); BitConverter.TryWriteBytes(bytes.AsSpan(i * 4 + 2), (short)-16384); }
                File.WriteAllBytes(path, bytes);
                using (var mixer = new SoundMixer(new[] { (new SoundData { Start = 1, Offset = .5, Duration = .4 }, path), (new SoundData { Start = 1.2, Duration = 5, Volume = -6.0206 }, path), (new SoundData { Muted = true }, path) }))
                {
                    float[] At(double time) { var one = new float[2]; mixer.Add(SoundMixer.Frames(time), one); return one; }
                    check(At(.9)[0] == 0 && Near(At(1.1)[0], .25) && Near(At(1.1)[1], -.5), "a sound is heard at its place, left and right apart");
                    check(Near(At(1.3)[0], .375, 1e-4) && Near(At(1.5)[0], .125, 1e-4) && At(2.21)[0] == 0, "sounds add up with their volume and end with their file");
                    check(Math.Abs(At(1)[0]) < .01 && Math.Abs(At(1.39999)[0] - .125) < .01, "a cut inside a sound does not click");
                    using var output = new MemoryStream(); mixer.Write(output, new[] { (1.05, 1 / 3.0), (0.0, 1 / 3.0), (1.05, 1 / 3.0) }); byte[] written = output.ToArray();
                    check(written.Length == SoundMixer.Rate * 4 && BitConverter.ToInt16(written, 4) == 8192 && BitConverter.ToInt16(written, 20000 * 4) == 0 && BitConverter.ToInt16(written, 32004 * 4) == 8192, "ranges are written one after another without losing a sample");
                }
                var loop = new PlaybackCursor(new[] { (1.0, 1.5) }, true, 1.4); loop.Advance(.35); check(Near(loop.Time, 1.25), "a loop keeps the rest of the step");
                var cut = new PlaybackCursor(new[] { (4.0, 5.0), (1.0, 2.0) }, false, 4.75); cut.Advance(.5); check(Near(cut.Time, 1.25), "a cut goes on in the next shot"); cut.Advance(2); check(cut.Ended, "and ends after the last");
                check(new PlaybackCursor(new[] { (1.0, 1.0) }, true, 1).Ended, "an empty loop ends");
            }
            finally { File.Delete(path); }
        }
    }
}
