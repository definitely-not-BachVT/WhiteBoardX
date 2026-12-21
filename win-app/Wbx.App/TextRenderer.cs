using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.UI.Xaml;
using Windows.Foundation;
using WbxEngine.Board;

namespace Wbx.App;

/// <summary>Vẽ và đo hộp chữ (object text): Segoe UI (đủ dấu tiếng Việt), tự xuống dòng theo bề rộng hộp.</summary>
internal static class TextRenderer
{
    private static CanvasTextFormat Format(double size) => new()
    {
        FontFamily = "Segoe UI", FontSize = (float)size, WordWrapping = CanvasWordWrapping.Wrap,
        VerticalAlignment = CanvasVerticalAlignment.Top, HorizontalAlignment = CanvasHorizontalAlignment.Left,
    };

    public static void Draw(CanvasDrawingSession s, TextProps p)
    {
        using var format = Format(p.FontSize);
        using var layout = new CanvasTextLayout(s, p.Text, format, (float)p.Width, 0);
        s.DrawTextLayout(layout, (float)p.X, (float)p.Y, Color(p.Color));
    }

    /// <summary>Chiều cao khi chữ xuống dòng trong bề rộng <paramref name="width"/>.</summary>
    public static double Measure(string text, double width, double fontSize)
    {
        using var format = Format(fontSize);
        using var layout = new CanvasTextLayout(CanvasDevice.GetSharedDevice(), text, format, (float)width, 0);
        return Math.Max(1, Math.Ceiling(layout.LayoutBounds.Bottom));
    }

    private static Windows.UI.Color Color(string hex) =>
        Tok.C(0xFF000000 | Convert.ToUInt32(hex[1..], 16));
}
