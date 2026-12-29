using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace GoPrevis;

/// <summary>Writes a PDF whose pages are pictures. Drawn pages keep every font and language exactly as designed.</summary>
public static class PdfWriter
{
    public sealed record Page(byte[] Jpeg, int Width, int Height);

    /// <param name="pageWidth">Page width in points (1/72 inch). A4 landscape is 842 × 595.</param>
    public static void WritePictures(string path, IReadOnlyList<Page> pages, string title, double pageWidth = 841.89)
    {
        if (pages.Count == 0) throw new ArgumentException("The document has no pages.");
        string temporary = path + ".tmp";
        try
        {
            using (var file = File.Create(temporary))
            {
                var offsets = new List<long>();
                void Text(string value) => file.Write(Encoding.Latin1.GetBytes(value));
                void Begin() { offsets.Add(file.Position); Text(offsets.Count + " 0 obj\n"); }
                Text("%PDF-1.5\n%\u00e2\u00e3\u00cf\u00d3\n");
                Begin(); Text("<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
                Begin(); Text("<< /Type /Pages /Count " + pages.Count + " /Kids [");
                for (int i = 0; i < pages.Count; i++) Text((4 + i * 3) + " 0 R ");
                Text("] >>\nendobj\n");
                Begin(); Text("<< /Producer (GoPrevis) /Title <FEFF" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(title)) + "> >>\nendobj\n");
                foreach (var page in pages)
                {
                    string width = pageWidth.ToString("0.###", CultureInfo.InvariantCulture), height = (pageWidth * page.Height / page.Width).ToString("0.###", CultureInfo.InvariantCulture);
                    int number = offsets.Count + 1;
                    Begin(); Text($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {width} {height}] /Contents {number + 1} 0 R /Resources << /XObject << /P {number + 2} 0 R >> >> >>\nendobj\n");
                    string content = $"q {width} 0 0 {height} 0 0 cm /P Do Q";
                    Begin(); Text($"<< /Length {content.Length} >>\nstream\n{content}\nendstream\nendobj\n");
                    Begin(); Text($"<< /Type /XObject /Subtype /Image /Width {page.Width} /Height {page.Height} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length {page.Jpeg.Length} >>\nstream\n");
                    file.Write(page.Jpeg); Text("\nendstream\nendobj\n");
                }
                long table = file.Position;
                Text($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
                foreach (long offset in offsets) Text(offset.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
                Text($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R /Info 3 0 R >>\nstartxref\n{table}\n%%EOF\n");
            }
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
