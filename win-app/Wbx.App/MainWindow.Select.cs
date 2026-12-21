using Microsoft.UI.Xaml;
using Windows.Foundation;
using WbxEngine.Board;
using WbxEngine.Ink;

namespace Wbx.App;

/// <summary>
/// Công cụ Select (V): khoanh chọn nét và công thức, kéo để di chuyển, Delete để xoá. Trong lúc kéo chỉ vẽ lệch;
/// thả tay mới ghi vào engine (một bước hoàn tác).
/// </summary>
public sealed partial class MainWindow
{
    private BoardSelection? _pick;
    private Point? _pickFrom;  // tọa độ board, đang kéo khung chọn
    private Rect2 _pickArea;
    private Point? _dragFrom;  // tọa độ board, đang nhấn trên vùng chọn
    private Point _dragBy;
    private (Stroke[] Below, Stroke[] Lifted)? _dragInk; // chỉ có khi đã kéo quá ngưỡng chạm

    /// <summary>Dịch chuyển nhỏ hơn 6 DIP vẫn là một cú chạm.</summary>
    private bool IsTap(double dx, double dy) => Math.Max(Math.Abs(dx), Math.Abs(dy)) * _scale < 6;

    private BoardSelection? HitAt(Point at) =>
        BoardSelection.At(_engine.Strokes, _engine.Objects, at.X, at.Y, 8 / _scale);

    private void SelectPress(Point at)
    {
        CancelPickDrag(); // lần kéo trước có thể không nhận được sự kiện thả (mất capture, ngón thứ hai)
        // Nhấn trong vùng đang chọn thì kéo cả vùng; ngoài vùng thì chọn thứ dưới con trỏ, trống thì khoanh mới.
        if (_pick?.Bounds.Inflate(8 / _scale).Contains(at.X, at.Y) != true) _pick = HitAt(at);
        if (_pick is null)
        {
            _pickFrom = at;
            _pickArea = Rect2.FromCorners(at.X, at.Y, at.X, at.Y);
        }
        else
        {
            _dragFrom = at;
            _dragBy = default;
        }
        SyncPickedFormula();
        MarkFrame();
    }

    private void SelectMove(Point at)
    {
        if (_pickFrom is { } start)
        {
            _pickArea = Rect2.FromCorners(start.X, start.Y, at.X, at.Y);
            _overlay.Invalidate();
            return;
        }
        if (_dragFrom is not { } from || _pick is not { } pick) return;
        var by = new Point(at.X - from.X, at.Y - from.Y);
        if (_dragInk is null)
        {
            if (IsTap(by.X, by.Y)) return;
            DismissAi(); // nét sắp đổi chỗ, nhận diện đang dở không còn đúng
            _dragInk = (pick.Remaining(_engine.Strokes).ToArray(), pick.Lifted(_engine.Strokes).ToArray());
            _objectBar.Visibility = Visibility.Collapsed;
        }
        _dragBy = by;
        _committed.Invalidate();
        _overlay.Invalidate();
    }

    private void SelectRelease()
    {
        if (_pickFrom is not null)
        {
            _pickFrom = null;
            if (!IsTap(_pickArea.Width, _pickArea.Height))
                _pick = BoardSelection.InRect(_engine.Strokes, _engine.Objects, _pickArea);
            SyncPickedFormula();
            if (_pick is null && IsTap(_pickArea.Width, _pickArea.Height)) // chạm ảnh nền: hiện thanh để mở khoá, không kéo được
                _selectedId = BoardObjects.HitImage(_engine.Objects, _pickArea.X0, _pickArea.Y0, locked: true)?.Id;
        }
        else if (_dragFrom is { } from && _pick is { } pick)
        {
            bool dragged = _dragInk is not null;
            (_dragFrom, _dragInk) = (null, null);
            if (!dragged) // chạm: chọn đúng thứ vừa chạm; chạm đúp công thức mở ô sửa
            {
                _pick = HitAt(from);
                SyncPickedFormula();
                if (_selectedId is { } id)
                {
                    RevealAt(id, from.X, from.Y);
                    TapObject(id);
                }
            }
            else if (!IsTap(_dragBy.X, _dragBy.Y)) // kéo rồi trả về chỗ cũ thì không đổi gì
            {
                _pick = _engine.Move(pick, _dragBy.X, _dragBy.Y);
                if (_pick is not null) ScheduleSave();
                SyncPickedFormula();
            }
        }
        else return;
        MarkFrame();
    }

    /// <summary>Chọn đúng một công thức thì dùng thanh Giải/Sửa/Xoá sẵn có.</summary>
    private void SyncPickedFormula() =>
        _selectedId = _pick is { Picks.Count: 0, ObjectIds.Count: 1 } pick ? pick.ObjectIds[0] : null;

    private void CancelPickDrag() => (_pickFrom, _dragFrom, _dragInk) = (null, null, null);

    /// <summary>Bỏ vùng chọn (đổi công cụ, hoàn tác, đổi bảng…). false nếu không có gì để bỏ.</summary>
    private bool ClearPick()
    {
        bool had = _pick is not null || _pickFrom is not null;
        if (_pick is not null) _selectedId = null;
        _pick = null;
        CancelPickDrag();
        return had;
    }

    /// <summary>Vùng bao đang hiện của một thứ được chọn: dời theo tay khi đang kéo.</summary>
    private Rect2 Dragged(Rect2 r) => _dragInk is null ? r
        : _resize is { } z ? new Rect2(r.X0, r.Y0, r.X0 + r.Width * z.Factor, r.Y0 + r.Height * z.Factor)
        : new Rect2(r.X0 + _dragBy.X, r.Y0 + _dragBy.Y, r.X1 + _dragBy.X, r.Y1 + _dragBy.Y);

    private bool HoverOnPick() =>
        _pick is { } pick && _hover is { } h
        && ToBoard(h, _scale, _offsetX, _offsetY) is var at && pick.Bounds.Contains(at.X, at.Y);
}
