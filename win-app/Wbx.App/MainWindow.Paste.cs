using Microsoft.UI.Xaml;
using WbxEngine.Board;
using WbxEngine.Formula;
using WbxEngine.Ink;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Storage.Streams;

namespace Wbx.App;

// Gõ công thức (phím T) và dán từ clipboard (Ctrl+V): công thức, chữ, ảnh vào bảng không cần viết tay.
public sealed partial class MainWindow
{
    private Rect2 ViewCenterAnchor()
    {
        var c = ToBoard(new Point(_overlay.ActualWidth / 2, _overlay.ActualHeight / 2), _scale, _offsetX, _offsetY);
        return new Rect2(c.X, c.Y, c.X + 1, c.Y + 1);
    }

    /// <summary>Thẻ sửa LaTeX trống; bấm Lưu thì đặt công thức ở giữa màn.</summary>
    private void TypeFormula()
    {
        if (EditorOpen) return;
        CloseFlyouts();
        DismissAi();
        OpenEditor("", ViewCenterAnchor(), text => PlaceFormula(text), L.T("typeFormula"));
    }

    private async void PasteFromClipboard()
    {
        if (EditorOpen) return;
        string? text = null;
        BoardClip? clip = null;
        List<IRandomAccessStreamReference> images = [];
        var board = _board?.Id;
        try
        {
            clip = await ClipIn(Clipboard.GetContent());
            // Chữ trước ảnh: Word, Excel để cả hai và người dùng muốn chữ sửa được.
            var content = Clipboard.GetContent();
            if (content.Contains(StandardDataFormats.Text)) text = await content.GetTextAsync();
            if (string.IsNullOrWhiteSpace(text)) images = await ImagesIn(content);
        }
        catch { /* clipboard đang bị chương trình khác giữ: coi như trống */ }
        if (EditorOpen || _board?.Id != board) return; // đã mở thẻ hoặc đổi bảng trong lúc đọc clipboard
        if (clip is not null) { PasteClip(clip); return; }
        if (images.Count > 0) { await PlaceImages(images); return; }
        var paste = PasteText.Classify(text);
        switch (paste.Kind)
        {
            case PasteKind.Formula: PlaceFormula(paste.Latex, fromPaste: true); break;
            case PasteKind.Text: PlaceText(paste.Text); break;
            case PasteKind.TooLong:
                ShowToast(L.T("pasteTooLong", TextObject.MaxChars, PasteText.MaxLength), ToastKind.Info, duration: TimeSpan.FromSeconds(5));
                break;
            default: ShowToast(L.T("pasteEmpty"), ToastKind.Info, duration: TimeSpan.FromSeconds(4)); break;
        }
    }

    /// <summary>Công thức mới ở giữa màn (tránh đè vật đã có), cỡ chữ như trên màn hình lúc này; được chọn sẵn để bấm G, B, S.</summary>
    private void PlaceFormula(string latex, bool fromPaste = false)
    {
        var parsed = LatexParser.TryParse(latex);
        // Cùng cỡ chữ trên màn hình cho mọi công thức (cao thấp tuỳ nội dung), không cùng chiều cao khung.
        double fontPx = (parsed is null ? 24 : 36) / _scale;
        var size = MathRenderer.SizeFor(latex, Math.Clamp(MathRenderer.Box(latex).Height * fontPx / MathRenderer.RefSize, 10, 480));
        var c = ViewCenterAnchor();
        var props = new LatexProps
        {
            Latex = latex, Edited = true, X = c.X0 - size.Width / 2, Y = c.Y0 - size.Height / 2,
            Width = size.Width, Height = size.Height,
        };
        var (dx, dy) = ClearSpot(LatexObject.Bounds(props));
        (props.X, props.Y) = (props.X + dx, props.Y + dy);
        var id = Guid.NewGuid().ToString("n");
        if (!_engine.AddObject(LatexObject.Create(id, props))) return;
        ClearPick();
        _selectedId = id;
        if (_mode == Mode.Select) _pick = HitAt(new Point(props.X + props.Width / 2, props.Y + props.Height / 2));
        if (fromPaste && parsed is null) ShowToast(L.T("latexRaw"), ToastKind.Info, duration: TimeSpan.FromSeconds(6));
        ScheduleSave();
        MarkFrame();
    }
}
