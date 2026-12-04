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
    private static readonly CanvasStrokeStyle Dashed = new()
    {
        CustomDashStyle = [4f, 3.5f], DashCap = CanvasCapStyle.Round, StartCap = CanvasCapStyle.Round, EndCap = CanvasCapStyle.Round,
    };
    private static readonly CanvasTextFormat LabelFormat = new()
    {
        FontFamily = "Cambria Math", FontStyle = Windows.UI.Text.FontStyle.Italic, FontSize = 22,
        HorizontalAlignment = CanvasHorizontalAlignment.Center, VerticalAlignment = CanvasVerticalAlignment.Center,
    };

    /// <summary>Góc xoay đang kéo (chưa ghi vào board) theo id khối.</summary>
    public static readonly Dictionary<string, (double Yaw, double Pitch)> Preview = new();

    public static void Draw(CanvasDrawingSession s, string id, SolidProps p)
    {
        if (Preview.TryGetValue(id, out var turn)) (p.Yaw, p.Pitch) = turn;
        var view = SolidObject.View(p);
        var model = SolidObject.Model(p);
        Vector2 At(int i) => new((float)view.Points[i].X, (float)view.Points[i].Y);
        for (int f = 0; f < model.Faces.Count; f++)
        {
            if (!view.FaceVisible[f]) continue;
            using var face = CanvasGeometry.CreatePolygon(s, model.Faces[f].Select(At).ToArray());
            s.FillGeometry(face, Face);
        }
        var extras = SolidObject.Extras(p, view);
        static Vector2 V((double X, double Y) q) => new((float)q.X, (float)q.Y);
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
                if (path.Hidden[i]) s.DrawLine(a, b, color == Edge ? Hidden : color, 2f, Dashed);
                else s.DrawLine(a, b, color, width, Round);
            }
        }
        foreach (var e in view.Edges.Where(e => e.Hidden)) s.DrawLine(At(e.A), At(e.B), Hidden, 2f, Dashed);
        foreach (var e in view.Edges.Where(e => !e.Hidden)) s.DrawLine(At(e.A), At(e.B), Edge, 3f, Round);
        foreach (var seg in extras.Segments) Path(seg, Edge, 2.5f);
        foreach (var cut in extras.Sections.OfType<ViewPath>()) Path(cut, Cut, 2.5f);
        var labels = SolidObject.AllLabels(p);
        for (int i = 0; i < labels.Count; i++)
        {
            if (i >= p.Labels.Count) s.FillCircle(V(extras.Points[i]), 3.5f, Edge); // điểm dựng: chấm đậm
            var (x, y) = view.LabelAnchor(extras.Points[i], SolidObject.LabelGap);
            s.DrawText(labels[i], new Vector2((float)x, (float)y), Label, LabelFormat);
        }
    }
}
