using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;
using Windows.UI;
using WbxEngine.Board;
using WbxEngine.Solid;

namespace Wbx.App;

/// <summary>Vẽ khối 3D kiểu hình biểu diễn SGK (design AI #10): cạnh thấy nét liền, cạnh khuất nét đứt, nhãn đỉnh.</summary>
internal static class SolidRenderer
{
    private static readonly Color Edge = Tok.C(0xFF1F2328), Hidden = Tok.C(0xFF5B6570), Label = Tok.C(0xFF1D5BD6),
        Face = Tok.C(0x121D5BD6), Cut = Tok.C(0xFFD55E00), CutFill = Tok.C(0x33D55E00);
    private static readonly CanvasStrokeStyle Round = new() { StartCap = CanvasCapStyle.Round, EndCap = CanvasCapStyle.Round, LineJoin = CanvasLineJoin.Round };
    // Mẫu nét đứt tính theo bề dày nét (Win2D), nên tự to theo khối.
    private static readonly CanvasStrokeStyle Dashed = new()
    {
        CustomDashStyle = [3.5f, 2.8f], DashCap = CanvasCapStyle.Round, StartCap = CanvasCapStyle.Round, EndCap = CanvasCapStyle.Round,
        LineJoin = CanvasLineJoin.Round,
    };
    private const float EdgeWidth = 3.5f, HiddenWidth = 2.5f, ExtraWidth = 3f, DotRadius = 4f, LabelSize = 22;
    private static readonly Dictionary<int, CanvasTextFormat> Formats = new();

    /// <summary>Chữ nhãn theo cỡ khối, làm tròn tới 1/4 px để không tạo quá nhiều định dạng.</summary>
    private static CanvasTextFormat LabelFormat(float u)
    {
        int key = (int)Math.Round(LabelSize * u * 4);
        if (Formats.TryGetValue(key, out var f)) return f;
        if (Formats.Count > 64) Formats.Clear(); // shortcut: không Dispose định dạng cũ, chỉ đáng lo nếu zoom hàng nghìn mức khác nhau
        return Formats[key] = new CanvasTextFormat
        {
            FontFamily = "Cambria Math", FontStyle = Windows.UI.Text.FontStyle.Italic, FontSize = Math.Max(1, key / 4f),
            HorizontalAlignment = CanvasHorizontalAlignment.Center, VerticalAlignment = CanvasVerticalAlignment.Center,
        };
    }

    /// <summary>Góc xoay đang kéo (chưa ghi vào board) theo id khối.</summary>
    public static readonly Dictionary<string, (double Yaw, double Pitch)> Preview = new();

    public static void Draw(CanvasDrawingSession s, string id, SolidProps p)
    {
        if (Preview.TryGetValue(id, out var turn)) (p.Yaw, p.Pitch) = turn;
        var view = SolidObject.View(p);
        var model = SolidObject.Model(p);
        Vector2 At(int i) => new((float)view.Points[i].X, (float)view.Points[i].Y);
        static Vector2 V((double X, double Y) q) => new((float)q.X, (float)q.Y);
        float u = (float)SolidObject.Unit(p);
        double gap = SolidObject.LabelGap * u;
        var format = LabelFormat(u);
        // Cạnh khuất vẽ trước, cạnh thấy đè lên; mỗi đường gấp khúc vẽ một lần cho nét đứt liền mạch.
        void Edges(IEnumerable<ViewEdge> edges)
        {
            foreach (var (path, hidden) in SolidObject.Chains(edges).OrderByDescending(c => c.Hidden))
            {
                using var builder = new CanvasPathBuilder(s);
                bool closed = path.Count > 2 && path[0] == path[^1];
                builder.BeginFigure(At(path[0]));
                foreach (int v in path.Skip(1).Take(closed ? path.Count - 2 : path.Count - 1)) builder.AddLine(At(v));
                builder.EndFigure(closed ? CanvasFigureLoop.Closed : CanvasFigureLoop.Open);
                using var geo = CanvasGeometry.CreatePath(builder);
                if (hidden) s.DrawGeometry(geo, Hidden, HiddenWidth * u, Dashed);
                else s.DrawGeometry(geo, Edge, EdgeWidth * u, Round);
            }
        }
        bool curved = SolidPresets.IsCurved(p.Kind);
        // Khối tròn xoay có hàng trăm mặt nhỏ: tô không khử răng cưa để mép giữa các mặt không thành vệt.
        if (curved) s.Antialiasing = CanvasAntialiasing.Aliased;
        if (p.Kind == SolidPresets.Sphere) s.FillCircle(V(view.Project(model.Center)), (float)(SolidPresets.Radius * p.Size), Face);
        else for (int f = 0; f < model.Faces.Count; f++)
        {
            if (!view.FaceVisible[f]) continue;
            using var face = CanvasGeometry.CreatePolygon(s, model.Faces[f].Select(At).ToArray());
            s.FillGeometry(face, Face);
        }
        s.Antialiasing = CanvasAntialiasing.Antialiased;
        if (curved)
        {
            var centers = SolidObject.LabelPoints(p, view);
            if (centers.Count == 2) s.DrawLine(V(centers[0]), V(centers[1]), Hidden, HiddenWidth * u, Dashed); // trục / đường cao
            Edges(SolidObject.Outline(p, view));
            if (p.Kind == SolidPresets.Sphere) // hình chiếu song song của mặt cầu là đường tròn bán kính R
                s.DrawCircle(V(centers[0]), (float)(SolidPresets.Radius * p.Size), Edge, EdgeWidth * u);
            for (int i = 0; i < centers.Count; i++)
            {
                s.FillCircle(V(centers[i]), DotRadius * u, Edge);
                bool apex = p.Kind == SolidPresets.Cone && i == 0;
                var at = apex ? view.LabelAnchor(centers[i], gap) : (centers[i].X + gap, centers[i].Y + 0.7 * gap);
                s.DrawText(p.Labels[i], V(at), Label, format);
            }
            return;
        }
        var extras = SolidObject.Extras(p, view);
        // Thiết diện tô màu cam (Okabe–Ito, khác màu nhãn xanh), nằm dưới các cạnh.
        foreach (var cut in extras.Sections.OfType<ViewPath>())
        {
            using var poly = CanvasGeometry.CreatePolygon(s, cut.Points.Select(V).ToArray());
            s.FillGeometry(poly, CutFill);
        }
        void Path(ViewPath path, Color color, float width)
        {
            for (int i = 0; i < path.Hidden.Count; i++)
            {
                var (a, b) = (V(path.Points[i]), V(path.Points[(i + 1) % path.Points.Count]));
                if (path.Hidden[i]) s.DrawLine(a, b, color == Edge ? Hidden : color, HiddenWidth * u, Dashed);
                else s.DrawLine(a, b, color, width * u, Round);
            }
        }
        Edges(view.Edges);
        foreach (var seg in extras.Segments) Path(seg, Edge, ExtraWidth);
        foreach (var cut in extras.Sections.OfType<ViewPath>()) Path(cut, Cut, ExtraWidth);
        var labels = SolidObject.AllLabels(p);
        for (int i = 0; i < labels.Count; i++)
        {
            if (i >= p.Labels.Count) s.FillCircle(V(extras.Points[i]), DotRadius * u, Edge); // điểm dựng: chấm đậm
            var (x, y) = view.LabelAnchor(extras.Points[i], gap);
            s.DrawText(labels[i], new Vector2((float)x, (float)y), Label, format);
        }
    }
}
