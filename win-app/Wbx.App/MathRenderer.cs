using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;
using Windows.Foundation;
using Windows.UI;
using System.Text.Json;
using WbxEngine.Formula;
using WbxEngine.Table;

namespace Wbx.App;

/// <summary>
/// Vẽ công thức bằng Cambria Math: <see cref="MathLayout"/> dàn trang ở cỡ chuẩn, rồi co giãn đều vào khung.
/// Khung của object latex = hộp công thức, nên chạm/chọn/xuất ảnh khớp với hình vẽ. Chỉ gọi từ luồng UI.
/// </summary>
internal static class MathRenderer
{
    private const double Ref = 100;
    public const double RefSize = Ref; // cỡ chữ (DIP) mà Box() dàn trang
    private const int CacheLimit = 2000;
    private static readonly Dictionary<(string Text, double Size), CanvasTextLayout> Glyphs = new();
    private static readonly Dictionary<string, MathBox> Boxes = new();
    private static readonly CanvasStrokeStyle Round = new() { StartCap = CanvasCapStyle.Round, EndCap = CanvasCapStyle.Round };

    private sealed class Measurer : ITextMeasurer
    {
        // Ascent/descent khai báo của Cambria Math lớn bất thường → đo theo phần mực thật (DrawBounds).
        public GlyphSize Measure(string text, double size)
        {
            var layout = Glyph(text, size);
            double width = layout.LayoutBoundsIncludingTrailingWhitespace.Width;
            var ink = layout.DrawBounds;
            if (!double.IsFinite(ink.Top) || !double.IsFinite(ink.Height) || ink.Height <= 0)
                return new GlyphSize(width, 0, 0); // khoảng trắng/rỗng
            double baseline = layout.LineMetrics[0].Baseline;
            return new GlyphSize(width, Math.Max(0, baseline - ink.Top), Math.Max(0, ink.Bottom - baseline));
        }
    }

    private static CanvasTextLayout Glyph(string text, double size)
    {
        if (Glyphs.TryGetValue((text, size), out var layout)) return layout;
        using var format = new CanvasTextFormat
        {
            FontFamily = "Cambria Math", FontSize = (float)size, WordWrapping = CanvasWordWrapping.NoWrap,
        };
        return Glyphs[(text, size)] = new CanvasTextLayout(CanvasDevice.GetSharedDevice(), text, format, 0, 0);
    }

    public static MathBox Box(string latex)
    {
        if (Boxes.TryGetValue(latex, out var box)) return box;
        TrimCache();
        return Boxes[latex] = MathLayout.Layout(latex, Ref, new Measurer());
    }

    private static void TrimCache()
    {
        if (Boxes.Count < CacheLimit && Glyphs.Count < CacheLimit) return;
        foreach (var layout in Glyphs.Values) layout.Dispose();
        Glyphs.Clear();
        Boxes.Clear();
    }

    /// <summary>Bảng biến thiên dàn ở cùng cỡ chuẩn với công thức; null nếu dữ liệu hỏng.</summary>
    public static MathBox? Box(TableData table)
    {
        string key = "table|" + JsonSerializer.Serialize(table);
        if (Boxes.TryGetValue(key, out var box)) return box;
        TrimCache();
        if (TableLayout.Layout(table, Ref, new Measurer()) is not { } built) return null;
        return Boxes[key] = built;
    }

    /// <summary>Kích thước khung khi công thức cao <paramref name="height"/>.</summary>
    public static Size SizeFor(string latex, double height)
    {
        var box = Box(latex);
        return new Size(Math.Max(1, box.Width * height / box.Height), height);
    }

    /// <summary>Khung mới khi đổi nội dung mà giữ nguyên cỡ chữ.</summary>
    public static Size Resize(string oldLatex, string newLatex, double oldHeight)
    {
        double k = oldHeight / Box(oldLatex).Height;
        return SizeFor(newLatex, Box(newLatex).Height * k);
    }

    public static void Draw(CanvasDrawingSession s, string latex, Rect area, Color color) => Draw(s, Box(latex), area, color);

    /// <summary>Co giãn đều hộp đã dàn (công thức hoặc bảng biến thiên) vào khung.</summary>
    public static void Draw(CanvasDrawingSession s, MathBox box, Rect area, Color color)
    {
        float k = (float)Math.Min(area.Width / Math.Max(1, box.Width), area.Height / box.Height);
        if (!(k > 0)) return;
        var view = s.Transform;
        var place = Matrix3x2.CreateScale(k)
                  * Matrix3x2.CreateTranslation((float)area.X, (float)(area.Y + box.Ascent * k)) * view;
        s.Transform = place;
        foreach (var op in box.Ops)
        {
            if (op is LineOp line)
                s.DrawLine((float)line.X0, (float)line.Y0, (float)line.X1, (float)line.Y1, color, (float)line.Thickness, Round);
            else if (op is TextOp text)
            {
                var layout = Glyph(text.Text, text.Size);
                var origin = new Vector2((float)text.X, (float)text.Baseline);
                if (text.ScaleY != 1) s.Transform = Matrix3x2.CreateScale(1, (float)text.ScaleY, origin) * place;
                s.DrawTextLayout(layout, origin.X, origin.Y - layout.LineMetrics[0].Baseline, color);
                s.Transform = place;
            }
        }
        s.Transform = view;
    }
}
