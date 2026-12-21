using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;
using Windows.Foundation;
using Windows.UI;
using WbxEngine.Board;
using WbxEngine.Graph;

namespace Wbx.App;

/// <summary>Vẽ khối đồ thị (object graph2d, tạo bằng phím G) bằng Win2D, tọa độ board.</summary>
internal static class GraphRenderer
{
    // Okabe–Ito: phân biệt được với người mù màu đỏ–lục. Mỗi dòng của hệ còn khác kiểu nét, nên không chỉ dựa vào màu.
    private static readonly Color[] Colors = [Tok.C(0xFF0072B2), Tok.C(0xFFD55E00), Tok.C(0xFF009E73), Tok.C(0xFFCC79A7)];
    private static readonly CanvasDashStyle[] Dashes =
        [CanvasDashStyle.Solid, CanvasDashStyle.Dash, CanvasDashStyle.Dot, CanvasDashStyle.DashDot];
    private static readonly Color Grid = Tok.C(0x141F2328), Axis = Tok.C(0x8C1F2328), Frame = Tok.C(0x331F2328),
        Label = Tok.C(0xFF5B6570), Ink = Tok.C(0xFF1F2328), Paper = Tok.C(0xFFFFFFFF), Halo = Tok.C(0xE6FFFFFF);
    private const int CacheLimit = 64;
    private static readonly Dictionary<string, Plot?> Plots = new();
    private static readonly Dictionary<double, CanvasTextFormat> Formats = new();

    /// <summary>Giá trị tham số đang kéo (chưa ghi vào board) theo id khối đồ thị.</summary>
    public static readonly Dictionary<string, Dictionary<string, double>> Preview = new();

    /// <summary>Khung nhìn đang dời, phóng (chưa ghi vào board) theo id khối đồ thị.</summary>
    public static readonly Dictionary<string, double[]> PreviewView = new();

    public static Plot? PlotFor(string id, GraphProps p)
    {
        var (graph, area) = (p.Graph, GraphObject.Bounds(p));
        var values = Preview.GetValueOrDefault(id);
        var view = PreviewView.GetValueOrDefault(id);
        if (values is not null || view is not null)
            graph = new GraphData { Curves = graph.Curves, Params = graph.Params, Points = graph.Points, View = view ?? graph.View, Values = values ?? graph.Values };
        // Vẽ lại mỗi khung hình: chỉ dựng lại khi dữ liệu hoặc tỉ lệ khung đổi.
        string key = JsonSerializer.Serialize(graph) + "|" + area.Width / area.Height;
        if (Plots.TryGetValue(key, out var plot)) return plot;
        if (Plots.Count >= CacheLimit) Plots.Clear();
        return Plots[key] = GraphPlot.Build(graph, area.Width / area.Height);
    }

    public static void Draw(CanvasDrawingSession s, string id, GraphProps p)
    {
        var a = GraphObject.Bounds(p);
        var rect = new Rect(a.X0, a.Y0, a.Width, a.Height);
        float u = (float)(a.Height / 240), radius = 8 * u; // đơn vị theo cỡ khung, để thu phóng cùng bảng
        s.FillRoundedRectangle(rect, radius, radius, Paper);
        if (PlotFor(id, p) is { } plot)
            using (s.CreateLayer(1f, rect)) // không vẽ tràn ra ngoài khung
                DrawPlot(s, plot, rect, u, p.Graph);
        s.DrawRoundedRectangle(rect, radius, radius, Frame, u);
    }

    private static void DrawPlot(CanvasDrawingSession s, Plot plot, Rect r, float u, GraphData graph)
    {
        var v = plot.View;
        float X(double x) => (float)(r.X + (x - v.X0) / v.Width * r.Width);
        float Y(double y) => (float)(r.Y + (v.Y1 - y) / v.Height * r.Height);
        float font = 12 * u;

        foreach (double x in Ticks(v.X0, v.X1, plot.StepX)) s.DrawLine(X(x), (float)r.Top, X(x), (float)r.Bottom, Grid, u);
        foreach (double y in Ticks(v.Y0, v.Y1, plot.StepY)) s.DrawLine((float)r.Left, Y(y), (float)r.Right, Y(y), Grid, u);
        // Trục nằm ngoài khung thì nhãn bám mép, vẫn đọc được tọa độ.
        float axisY = Math.Clamp(Y(0), (float)r.Top, (float)r.Bottom), axisX = Math.Clamp(X(0), (float)r.Left, (float)r.Right);
        if (v.Y0 <= 0 && v.Y1 >= 0) s.DrawLine((float)r.Left, axisY, (float)r.Right, axisY, Axis, 1.5f * u);
        if (v.X0 <= 0 && v.X1 >= 0) s.DrawLine(axisX, (float)r.Top, axisX, (float)r.Bottom, Axis, 1.5f * u);
        float labelY = Math.Min(axisY + 2 * u, (float)r.Bottom - font * 1.4f);
        // Nhãn sát mép bị khung cắt mất chữ ("−10" thành "10"): bỏ hẳn thay vì hiện sai.
        float edge = 2 * font;
        // Phóng sâu, số dài hơn khoảng cách hai vạch: ghi cách một vạch cho khỏi dính nhau.
        int widest = Math.Max(Number(v.X0, plot.StepX).Length, Number(v.X1, plot.StepX).Length);
        double every = widest * 0.6 * font > r.Width * plot.StepX / v.Width * 0.85 ? 2 * plot.StepX : plot.StepX;
        foreach (double x in Ticks(v.X0, v.X1, every))
            if (Math.Abs(x) > plot.StepX / 2 && X(x) > r.Left + edge && X(x) < r.Right - edge)
                Text(s, Number(x, plot.StepX), X(x), labelY, font, Label, center: true);
        float labelX = Math.Clamp(axisX + 4 * u, (float)r.Left + 2 * u, (float)r.Right - 6 * font);
        foreach (double y in Ticks(v.Y0, v.Y1, plot.StepY))
            if (Math.Abs(y) > plot.StepY / 2 && Y(y) > r.Top + font && Y(y) < r.Bottom - font)
                Text(s, Number(y, plot.StepY), labelX, Y(y) - font * 0.7f, font, Label, center: false);

        foreach (var line in plot.Lines)
            foreach (var piece in line.Pieces)
            {
                using var path = new CanvasPathBuilder(s);
                path.BeginFigure(X(piece[0].X), Y(piece[0].Y));
                for (int i = 1; i < piece.Count; i++) path.AddLine(X(piece[i].X), Y(piece[i].Y));
                path.EndFigure(CanvasFigureLoop.Open);
                using var geometry = CanvasGeometry.CreatePath(path);
                using var style = Style(line.Row);
                s.DrawGeometry(geometry, ColorOf(line.Row), 2.25f * u, style);
            }
        foreach (var (row, x) in plot.Verticals)
        {
            using var style = Style(row);
            s.DrawLine(X(x), (float)r.Top, X(x), (float)r.Bottom, ColorOf(row), 2.25f * u, style);
        }

        foreach (var p in plot.Points)
        {
            var at = new Vector2(X(p.X), Y(p.Y));
            s.FillCircle(at, 4.5f * u, Paper);
            s.FillCircle(at, 3.5f * u, Ink);
            Text(s, $"({Number(p.X)}; {Number(p.Y)})", at.X + 6 * u, at.Y - font * 1.6f, font, Ink, center: false, halo: true);
        }

        // Chú thích cho hệ: mẫu nét + số dòng, đọc được cả khi không phân biệt màu.
        var rows = graph.Curves.Select(c => c.Row).Distinct().Order().ToList();
        if (rows.Count < 2) return;
        float top = (float)r.Top + 6 * u, left = (float)r.Left + 6 * u, rowHeight = font * 1.5f;
        s.FillRoundedRectangle(new Rect(left, top, 64 * u, rows.Count * rowHeight + 4 * u), 4 * u, 4 * u, Halo);
        for (int i = 0; i < rows.Count; i++)
        {
            float y = top + 2 * u + i * rowHeight + rowHeight / 2;
            using var style = Style(rows[i]);
            s.DrawLine(left + 6 * u, y, left + 30 * u, y, ColorOf(rows[i]), 2.25f * u, style);
            Text(s, $"({rows[i] + 1})", left + 36 * u, y - font * 0.7f, font, Ink, center: false);
        }
    }

    private static Color ColorOf(int row) => Colors[row % Colors.Length];

    private static CanvasStrokeStyle Style(int row) => new()
    {
        DashStyle = Dashes[row % Dashes.Length], StartCap = CanvasCapStyle.Round, EndCap = CanvasCapStyle.Round,
        LineJoin = CanvasLineJoin.Round, DashCap = CanvasCapStyle.Round,
    };

    private static IEnumerable<double> Ticks(double lo, double hi, double step)
    {
        // Kiểm bằng số thực trước khi ép sang long (ép số khổng lồ bị tràn): khung hỏng thì không vẽ lưới.
        if (!(step > 0) || !double.IsFinite(lo / step) || !double.IsFinite(hi / step) || (hi - lo) / step > 200) yield break;
        long first = (long)Math.Ceiling(lo / step), last = (long)Math.Floor(hi / step);
        for (long k = first; k <= last; k++) yield return k * step;
    }

    /// <summary>Số kiểu Việt như kết quả giải: dấu phẩy thập phân, dấu trừ thật, tối đa 2 chữ số lẻ (nhiều hơn nếu bước lưới nhỏ).</summary>
    public static string Number(double value, double step = 1)
    {
        int digits = Math.Clamp((int)Math.Ceiling(-Math.Log10(step)), 2, 10);
        double rounded = Math.Round(value, digits);
        if (rounded == 0) rounded = 0; // bỏ "-0"
        return rounded.ToString("0." + new string('#', digits), CultureInfo.InvariantCulture).Replace('.', ',').Replace('-', '−');
    }

    private static void Text(CanvasDrawingSession s, string text, float x, float y, float size, Color color, bool center, bool halo = false)
    {
        var format = Format(size);
        using var layout = new CanvasTextLayout(s, text, format, 0, 0);
        var b = layout.LayoutBounds;
        float left = center ? x - (float)b.Width / 2 : x;
        if (halo)
            s.FillRoundedRectangle(new Rect(left - size * 0.25, y, b.Width + size * 0.5, b.Height), size * 0.25f, size * 0.25f, Halo);
        s.DrawTextLayout(layout, left, y, color);
    }

    private static CanvasTextFormat Format(double size)
    {
        size = Math.Round(size, 1);
        if (Formats.TryGetValue(size, out var format)) return format;
        if (Formats.Count >= CacheLimit) { foreach (var f in Formats.Values) f.Dispose(); Formats.Clear(); }
        return Formats[size] = new CanvasTextFormat
        {
            FontFamily = "Segoe UI", FontSize = (float)size, WordWrapping = CanvasWordWrapping.NoWrap,
        };
    }
}
