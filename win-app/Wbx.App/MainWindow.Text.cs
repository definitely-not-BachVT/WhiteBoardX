using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using Windows.System;
using WbxEngine.Board;
using WbxEngine.Ink;

namespace Wbx.App;

// Hộp chữ (object text): đề bài, ghi chú. Dán chữ thường hoặc phím X; chạm đúp để sửa; kéo góc đổi bề rộng.
public sealed partial class MainWindow
{
    private const double TextSizeStep = 1.2;

    private TextProps? SelectedText() => SelectedObject() is { } obj ? TextObject.Read(obj) : null;

    private static TextProps FitText(TextProps p)
    {
        p.Height = TextRenderer.Measure(p.Text, p.Width, p.FontSize);
        return p;
    }

    /// <summary>Ghi hộp chữ đã đổi (chữ, bề rộng, cỡ): cao lên đè nét hay object bên dưới thì dời chúng xuống, một bước hoàn tác.</summary>
    private bool UpdateText(string id, TextProps p)
    {
        var changed = new List<ObjectJson> { TextObject.Create(id, p) };
        List<Stroke> strokes = [];
        if (_engine.Objects.FirstOrDefault(o => o.Id == id) is { } old && BoardObjects.Bounds(old) is { } before)
        {
            (strokes, var pushed) = BoardObjects.MakeRoom(before, TextObject.Bounds(p),
                _engine.StrokeInProgress ? _engine.Strokes.SkipLast(1) : _engine.Strokes, _engine.Objects, new HashSet<string> { id });
            changed.AddRange(pushed);
        }
        return _engine.UpdateObjects(changed, strokes);
    }

    /// <summary>Hộp chữ mới ở giữa màn (tránh đè vật đã có), cỡ chữ và bề rộng như trên màn hình lúc này; được chọn sẵn.</summary>
    private void PlaceText(string text)
    {
        var props = FitText(new TextProps
        {
            Text = text, Width = Math.Clamp(480 / _scale, TextObject.MinWidth, 4000),
            FontSize = Math.Clamp(TextObject.DefaultFontSize / _scale, TextObject.MinFontSize, TextObject.MaxFontSize), Color = _color,
        });
        var c = ViewCenterAnchor();
        double top = ToBoard(new Point(0, 0), _scale, _offsetX, _offsetY).Y + 24 / _scale; // đoạn dài thì bắt đầu từ mép trên màn
        (props.X, props.Y) = (c.X0 - props.Width / 2, Math.Max(top, c.Y0 - props.Height / 2));
        (props.X, props.Y) = FreeSpot(TextObject.Bounds(props));
        var id = Guid.NewGuid().ToString("n");
        if (!_engine.AddObject(TextObject.Create(id, props))) return;
        ClearPick();
        _selectedId = id;
        if (_mode == Mode.Select) _pick = HitAt(new Point(props.X + props.Width / 2, props.Y + Math.Min(props.Height, 40) / 2));
        ScheduleSave();
        MarkFrame();
    }

    /// <summary>Góc trên-trái cho vật mới: chỗ trống gần <paramref name="box"/> nhất; hết chỗ trên màn thì dưới mọi thứ đã có rồi cuộn tới.</summary>
    private (double X, double Y) FreeSpot(Rect2 box, bool avoidInk = false)
    {
        var (dx, dy) = ClearSpot(box, avoidInk);
        var spot = new Rect2(box.X0 + dx, box.Y0 + dy, box.X1 + dx, box.Y1 + dy);
        if (!Taken(avoidInk).Any(r => r.Intersects(spot)) || ContentBounds() is not { } all) return (spot.X0, spot.Y0);
        double y = all.Y1 + 24 / _scale;
        _offsetY = 24 - y * _scale;
        return (spot.X0, y);
    }

    private void AddText()
    {
        if (EditorOpen) return;
        CloseFlyouts();
        DismissAi();
        OpenTextEditor("", ViewCenterAnchor(), text => PlaceText(text));
    }

    private void EditText()
    {
        if (_selectedId is not { } id || SelectedText() is not { } props) return;
        OpenTextEditor(props.Text, TextObject.Bounds(props), text =>
        {
            if (text == props.Text) return;
            props.Text = text;
            if (UpdateText(id, FitText(props))) ScheduleSave();
            MarkFrame();
        });
    }

    private void ChangeTextSize(double factor)
    {
        if (_selectedId is not { } id || SelectedText() is not { } p) return;
        double next = Math.Clamp(p.FontSize * factor, TextObject.MinFontSize, TextObject.MaxFontSize);
        if (next == p.FontSize) return;
        p.FontSize = next;
        _pick = null;
        if (UpdateText(id, FitText(p))) ScheduleSave();
        MarkFrame();
    }

    /// <summary>Thẻ nhập chữ nhiều dòng (dùng chung khung thẻ sửa LaTeX): Ctrl+Enter lưu, Esc huỷ.</summary>
    private void OpenTextEditor(string initial, Rect2 anchor, Action<string> save)
    {
        _editorSave = null;
        _editorAnchor = anchor;
        var box = new TextBox
        {
            Text = initial, Width = 420, MinHeight = 120, MaxHeight = 240, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
            FontSize = 15, MaxLength = TextObject.MaxChars, IsSpellCheckEnabled = false,
        };
        AutomationProperties.SetName(box, L.T("textTitle"));
        var error = InlineError();
        void Save()
        {
            var text = TextObject.Normalize(box.Text);
            if (text.Length == 0) // để trống: giữ thẻ mở, nói rõ vì sao
            {
                ShowInlineError(error, L.T("textEmpty"), Tok.Danger);
                box.Focus(FocusState.Programmatic);
                return;
            }
            CloseEditor();
            save(text);
        }
        box.KeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Enter || !CtrlDown()) return;
            e.Handled = true;
            Save();
        };
        box.TextChanged += (_, _) => ShowInlineError(error, null, Tok.Danger);
        _editor.Child = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                Ui.Text(L.T("textTitle"), 13, Tok.InkSoft, Microsoft.UI.Text.FontWeights.SemiBold),
                box,
                error,
                Row(CardButton(L.T("save") + "  Ctrl+↵", Save, primary: true, tip: L.T("save") + " · Ctrl+Enter"),
                    CardButton(L.T("cancel"), CloseEditor, tip: L.T("cancel") + " · Esc")),
            },
        };
        _editor.Visibility = Visibility.Visible;
        _aiCard.Visibility = _objectBar.Visibility = Visibility.Collapsed;
        box.Loaded += (s, _) => { var b = (TextBox)s; b.Focus(FocusState.Programmatic); b.SelectionStart = b.Text.Length; };
        PositionAiLayer();
    }

    /// <summary>Thanh nổi của hộp chữ: Sửa, cỡ chữ − +, Xoá; trình đọc màn hình đọc nội dung chữ.</summary>
    private void RenderTextBar(TextProps p)
    {
        var tag = string.Join('|', "text", _selectedId, L.Vi, p.Text);
        bool changed = _objectBar.Tag as string != tag;
        if (changed)
        {
            _objectBar.Tag = tag;
            string name = L.T("textSize");
            _objectBar.Child = Row(
                CardButton(L.T("edit"), EditText, primary: true, tip: L.T("edit") + " · " + L.T("textTitle")),
                CardButton(name + " −", () => ChangeTextSize(1 / TextSizeStep), tip: L.T("shrink", name)),
                CardButton(name + " +", () => ChangeTextSize(TextSizeStep), tip: L.T("grow", name)),
                CardButton(L.T("deleteObj"), DeleteSelected, tip: L.T("deleteObj") + " · Del"));
            AutomationProperties.SetName(_objectBar, p.Text);
        }
        _objectBar.Visibility = EditorOpen ? Visibility.Collapsed : Visibility.Visible;
        if (changed && FrameworkElementAutomationPeer.FromElement(_objectBar) is { } peer)
            peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
