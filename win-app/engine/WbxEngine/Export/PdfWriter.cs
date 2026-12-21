using System.Globalization;
using System.Text;

namespace WbxEngine.Export;

/// <summary>Một trang: ảnh JPEG (RGB) đặt ở góc trên-trái trong lề, cỡ tính bằng point.</summary>
public sealed record PdfImage(byte[] Jpeg, int PixelWidth, int PixelHeight, double Width, double Height);

/// <summary>
/// Ghi PDF 1.4 tối thiểu, mỗi trang một ảnh.
/// shortcut: trang là ảnh nên chữ trong PDF không chọn, không tìm được — chuyển sang in vector khi người dùng cần.
/// </summary>
public static class PdfWriter
{
    public static void Write(Stream output, PdfPages layout, IReadOnlyList<PdfImage> pages)
    {
        var offsets = new List<long>();
        long at = 0;
        void Raw(byte[] bytes) { output.Write(bytes); at += bytes.Length; }
        void Text(string s) => Raw(Encoding.ASCII.GetBytes(s));
        void Object(string body, byte[]? stream = null)
        {
            offsets.Add(at);
            Text($"{offsets.Count} 0 obj\n{body}\n");
            if (stream is not null) { Text("stream\n"); Raw(stream); Text("\nendstream\n"); }
            Text("endobj\n");
        }
        static string N(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

        Text("%PDF-1.4\n");
        Raw([(byte)'%', 0xE2, 0xE3, 0xCF, 0xD3, (byte)'\n']); // báo cho công cụ chuyển file đây là file nhị phân
        Object("<< /Type /Catalog /Pages 2 0 R >>");
        Object($"<< /Type /Pages /Count {pages.Count} /Kids [{string.Join(' ', pages.Select((_, i) => $"{3 + 3 * i} 0 R"))}]"
            + $" /MediaBox [0 0 {N(layout.PaperWidth)} {N(layout.PaperHeight)}] >>");
        for (int i = 0; i < pages.Count; i++)
        {
            var p = pages[i];
            int id = 3 + 3 * i;
            var draw = Encoding.ASCII.GetBytes(
                $"q {N(p.Width)} 0 0 {N(p.Height)} {N(PdfPages.Margin)} {N(layout.PaperHeight - PdfPages.Margin - p.Height)} cm /I Do Q");
            Object($"<< /Type /Page /Parent 2 0 R /Contents {id + 1} 0 R /Resources << /XObject << /I {id + 2} 0 R >> >> >>");
            Object($"<< /Length {draw.Length} >>", draw);
            Object($"<< /Type /XObject /Subtype /Image /Width {p.PixelWidth} /Height {p.PixelHeight} /ColorSpace /DeviceRGB"
                + $" /BitsPerComponent 8 /Filter /DCTDecode /Length {p.Jpeg.Length} >>", p.Jpeg);
        }
        long xref = at;
        Text($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n"); // mỗi dòng đúng 20 byte
        foreach (long offset in offsets) Text($"{offset:D10} 00000 n \n");
        Text($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
    }
}
