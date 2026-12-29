using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace GoPrevis;

/// <summary>Writes a CMX 3600 edit decision list, which DaVinci Resolve, Premiere Pro and Avid open as a timeline.</summary>
public static class EdlWriter
{
    public sealed record Event(string Reel, string ClipName, int SourceFrame, int Frames, string Comment);

    public static string Timecode(long frame, int timebase)
    {
        long seconds = frame / timebase;
        return string.Create(CultureInfo.InvariantCulture, $"{seconds / 3600:00}:{seconds / 60 % 60:00}:{seconds % 60:00}:{frame % timebase:00}");
    }

    /// <summary>Reel names hold eight capital letters and digits in this format.</summary>
    public static string Reel(string name)
    {
        string reel = new(name.Normalize(NormalizationForm.FormD).Where(char.IsAsciiLetterOrDigit).Take(8).ToArray());
        return reel == "" ? "AX" : reel.ToUpperInvariant();
    }

    public static string Write(string title, double fps, IEnumerable<Event> events)
    {
        int timebase = FrameRates.Timebase(fps);
        var text = new StringBuilder();
        text.Append("TITLE: ").Append(OneLine(title)).Append("\r\nFCM: NON-DROP FRAME\r\n");
        long record = 3600L * timebase; int number = 1;
        foreach (var item in events)
        {
            text.Append("\r\n").Append(CultureInfo.InvariantCulture,
                $"{number:000}  {Reel(item.Reel),-8} V     C        {Timecode(item.SourceFrame, timebase)} {Timecode(item.SourceFrame + (long)item.Frames, timebase)} {Timecode(record, timebase)} {Timecode(record + item.Frames, timebase)}\r\n");
            text.Append("* FROM CLIP NAME: ").Append(OneLine(item.ClipName)).Append("\r\n");
            if (item.Comment != "") text.Append("* COMMENT: ").Append(OneLine(item.Comment)).Append("\r\n");
            record += item.Frames; number++;
        }
        return text.ToString();
    }

    static string OneLine(string text) => string.Join(' ', text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
}
