using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;
using Windows.UI;
using WbxEngine.Board;

namespace Wbx.App;

/// <summary>Vẽ khối 3D kiểu hình biểu diễn SGK (design AI #10): cạnh thấy nét liền, cạnh khuất nét đứt, nhãn đỉnh.</summary>
internal static class SolidRenderer
{
    private static readonly Color Edge = Tok.C(0xFF1F2328), Hidden = Tok.C(0xFF5B6570), Label = Tok.C(0xFF1D5BD6),
        Face = Tok.C(0x121D5BD6);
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
        foreach (var e in view.Edges.Where(e => e.Hidden)) s.DrawLine(At(e.A), At(e.B), Hidden, 2f, Dashed);
        foreach (var e in view.Edges.Where(e => !e.Hidden)) s.DrawLine(At(e.A), At(e.B), Edge, 3f, Round);
        for (int i = 0; i < p.Labels.Count; i++)
        {
            var (x, y) = view.LabelAnchor(i, SolidObject.LabelGap);
            s.DrawText(p.Labels[i], new Vector2((float)x, (float)y), Label, LabelFormat);
        }
    }
}
