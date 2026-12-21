using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using WbxEngine.Board;
using WbxEngine.Ink;

namespace Wbx.App;

/// <summary>
/// Đổi cỡ khối đồ thị và bảng biến thiên: kéo tay nắm góc dưới-phải (giữ tỉ lệ), hai nút trên thanh nổi hoặc
/// Shift+mũi tên. Trong lúc kéo chỉ hiện thử; thả tay mới ghi (một bước hoàn tác).
/// </summary>
public sealed partial class MainWindow
{
    private const double ResizeStep = 1.2;
    private (string? Id, Point From, Rect2 Frame, double Factor)? _resize; // From: tọa độ màn hình; Id null: đang đổi cỡ các nét được chọn

    /// <summary>Object theo đúng cỡ đang hiện (kể cả lúc đang kéo, chưa ghi).</summary>
    private ObjectJson Shown(ObjectJson obj) =>
        _resize is { } r && r.Id == obj.Id ? BoardObjects.Resized(obj, r.Factor) : obj;

    private ObjectJson? SelectedObject() =>
        _engine.Objects.FirstOrDefault(o => o.Id == _selectedId) is { } obj ? Shown(obj) : null;

    private Point? ResizeCorner() =>
        _dragInk is null && !_selecting && ResizeFrame() is { } frame && ToScreen(frame) is var r ? new Point(r.Right, r.Bottom) : null;

    private Rect2? ResizeFrame() => SelectedObject() is { } obj ? BoardObjects.ResizeFrame(obj) : InkPick()?.Bounds;

    private bool OverResizeHandle(Point screen)
    {
        if (ResizeCorner() is not { } c) return false;
        double dx = screen.X - c.X, dy = screen.Y - c.Y;
        return dx * dx + dy * dy <= HandleRadius * HandleRadius;
    }

    private bool StartResize(Point screen, Pointer pointer)
    {
        if (!OverResizeHandle(screen)) return false;
        CommitGraph(); // khung nhìn còn chờ ghi là một bước hoàn tác riêng
        if (ResizeFrame() is not { } frame) return false;
        _resize = (_selectedId, screen, frame, 1);
        if (InkPick() is { } pick) _dragInk = (pick.Remaining(_engine.Strokes).ToArray(), pick.Lifted(_engine.Strokes).ToArray()); // vẽ thử như lúc kéo vùng chọn
        _overlay.CapturePointer(pointer);
        return true;
    }

    private void MoveResize(Point screen)
    {
        if (_resize is not { } r) return;
        double factor = BoardObjects.CornerFactor(r.Frame, (screen.X - r.From.X) / _scale, (screen.Y - r.From.Y) / _scale);
        if (r.Id is null && InkPick() is { } pick) factor = LimitScale(pick, factor);
        _resize = r with { Factor = factor };
        MarkFrame();
    }

    private void EndResize(bool commit)
    {
        if (_resize is not { } r) return;
        _resize = null;
        if (r.Id is null) _dragInk = null;
        if (commit && r.Factor != 1) { if (r.Id is { } id) ApplyResize(id, r.Factor); else ScalePick(r.Factor); }
        MarkFrame();
    }

    private void ResizeSelected(double factor)
    {
        CommitGraph();
        if (_selectedId is { } id) ApplyResize(id, factor);
        else ScalePick(factor);
        MarkFrame();
    }

    private void ApplyResize(string id, double factor)
    {
        if (_engine.Objects.FirstOrDefault(o => o.Id == id) is not { } obj) return;
        var next = BoardObjects.Resized(obj, factor);
        if (BoardObjects.ResizeFrame(next) == BoardObjects.ResizeFrame(obj)) return; // đã chạm giới hạn
        _pick = null; // vùng bao của công cụ Select đã cũ; vẫn giữ object đang chọn
        if (TextObject.Read(next) is { } text) // đổi bề rộng: xuống dòng khác đi nên đo lại chiều cao
        {
            if (UpdateText(id, FitText(text))) ScheduleSave();
            return;
        }
        // Bảng to ra có thể đè đồ thị của chính công thức: UpdateFormula đẩy nó sang phải, cùng một bước.
        if (LatexObject.Read(next) is { } p ? UpdateFormula(id, p) : _engine.UpdateObject(next)) ScheduleSave();
    }

    private void AddResizeButtons(StackPanel row, string nameKey)
    {
        string name = L.T(nameKey);
        row.Children.Add(CardButton(name + " −", () => ResizeSelected(1 / ResizeStep), tip: L.T("shrink", name) + " · Shift+←"));
        row.Children.Add(CardButton(name + " +", () => ResizeSelected(ResizeStep), tip: L.T("grow", name) + " · Shift+→"));
    }

    /// <summary>Hết chỗ phía trên thì thẻ bị đẩy đè lên khối; né tay nắm (nó vẽ ở lớp dưới, bị che là không kéo được).</summary>
    private void ClearOfResizeHandle(FrameworkElement card)
    {
        if (ResizeCorner() is not { } c) return;
        var size = SizeOf(card);
        double x = Canvas.GetLeft(card), y = Canvas.GetTop(card);
        if (c.X + HandleRadius <= x || c.X - HandleRadius >= x + size.Width
            || c.Y + HandleRadius <= y || c.Y - HandleRadius >= y + size.Height) return;
        double left = c.X - HandleRadius - size.Width;
        Canvas.SetLeft(card, left >= 8 ? left : Math.Min(c.X + HandleRadius, Math.Max(8, _overlay.ActualWidth - size.Width - 8)));
    }

    private void DrawResizeHandle(CanvasDrawingSession s)
    {
        if (_graphDrag is not null) return; // đang dời trục
        if (ResizeCorner() is not { } c) return;
        s.Transform = Matrix3x2.Identity;
        var v = new Vector2((float)c.X, (float)c.Y);
        var white = Tok.C(0xFFFFFFFF);
        s.FillCircle(v, 16, Tok.C(0xFF1D5BD6));
        s.DrawCircle(v, 16, white, 2);
        Vector2 a = v - new Vector2(6, 6), b = v + new Vector2(6, 6); // mũi tên chéo hai đầu
        s.DrawLine(a, b, white, 2);
        s.DrawLine(a, a + new Vector2(6, 0), white, 2);
        s.DrawLine(a, a + new Vector2(0, 6), white, 2);
        s.DrawLine(b, b - new Vector2(6, 0), white, 2);
        s.DrawLine(b, b - new Vector2(0, 6), white, 2);
    }
}
