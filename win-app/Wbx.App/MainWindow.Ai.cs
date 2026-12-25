using System.Diagnostics;
using System.Numerics;
using System.Text.Json.Nodes;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.System;
using WbxEngine.Ai;
using WbxEngine.Board;
using WbxEngine.Formula;
using WbxEngine.Ink;

namespace Wbx.App;

/// <summary>
/// Nhận diện công thức (design "07 · AI pattern"): R → khoanh chữ nhật → thẻ gợi ý (Chấp nhận / Sửa / Bỏ qua);
/// chấp nhận thì nét bút được thay bằng object "latex". Chạm vào công thức để chọn (Giải / Sửa / Xoá),
/// chạm đúp để sửa.
/// </summary>
public sealed partial class MainWindow
{
    private sealed class Recognition(StrokeSelection selection)
    {
        public StrokeSelection Selection { get; } = selection;
        public CancellationTokenSource Cts { get; } = new();
        public string? Latex { get; set; } // null = đang chờ model
        public string LatexCompute { get; set; } = "";
        /// <summary>Chuỗi hiện trên thẻ gợi ý: cách app sẽ tính (dấu nhân hiện ⋅), để thấy ca đọc sai trước khi nhận.</summary>
        public string? Preview => Latex is null || LatexCompute.Length == 0 ? Latex : LatexCompute;
        public string? Model { get; set; }
        /// <summary>Cách đọc khác để chạm chọn; null = đang tìm.</summary>
        public List<AiChoice>? Choices { get; set; }
    }

    private readonly AiService _ai = AiService.FromEnvironment();
    private Recognition? _rec;
    private bool _selecting;
    private Point? _selStart; // tọa độ board, đang kéo khung khoanh
    private Rect2 _selRect;

    private string? _selectedId; // object latex đang chọn
    private string? _lastTapId;
    private long _lastTapTs;

    private Canvas _aiLayer = null!; // không nền → không chặn bút ở ngoài các thẻ
    private Border _aiCard = null!, _objectBar = null!, _editor = null!;
    private Grid _ghost = null!;                // khung xem trước gợi ý
    private StackPanel? _ghostHost;             // thẻ đang giữ _ghost
    private CanvasControl _ghostMath = null!;
    private StackPanel? _choiceRow;             // hàng "cách đọc khác" của thẻ đang hiện
    private TextBox _editorBox = null!;
    private Action? _editorClosed; // dọn dẹp khi thẻ đang mở đóng lại, bằng cách nào cũng vậy
    private Rect2 _editorAnchor;
    private Action<string>? _editorSave;

    private bool EditorOpen => _editor.Visibility == Visibility.Visible;

    private Canvas BuildAiLayer()
    {
        _aiLayer = new Canvas();
        _aiCard = FloatingCard();
        Anim.OnShow(_aiCard, 150);
        _objectBar = FloatingCard();
        _editor = FloatingCard();
        AutomationProperties.SetLiveSetting(_aiCard, AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(_objectBar, AutomationLiveSetting.Polite);
        BuildGhost();
        return _aiLayer;
    }

    private void BuildGhost()
    {
        _ghostMath = new CanvasControl { Margin = new Thickness(10, 4, 10, 4) };
        _ghostMath.Draw += (c, e) =>
        {
            if (_rec?.Preview is { } latex)
                MathRenderer.Draw(e.DrawingSession, latex, new Rect(4, 4, c.Size.Width - 8, c.Size.Height - 8), Tok.C(0xFF4A6FC2));
        };
        _ghost = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            Children =
            {
                new Microsoft.UI.Xaml.Shapes.Rectangle
                {
                    Stroke = Tok.GhostLine, StrokeThickness = 1.5, StrokeDashArray = [4, 3],
                    Fill = Tok.GhostBg, RadiusX = 10, RadiusY = 10,
                },
                _ghostMath,
            },
        };
    }

    private Border FloatingCard()
    {
        var card = new Border
        {
            Background = Tok.Surface, BorderBrush = Tok.LinePaper, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12), Padding = new Thickness(8), Visibility = Visibility.Collapsed,
        };
        Ui.Elevate(card, 16);
        card.SizeChanged += (_, _) => PositionAiLayer();
        _aiLayer.Children.Add(card);
        return card;
    }

    // ---------------- Chế độ khoanh ----------------

    private void ToggleRecognize()
    {
        bool wasSelecting = _selecting;
        DismissAi();
        if (wasSelecting) return;
        _selecting = true;
        ClearPick();
        _selectedId = null;
        ShowToast(L.T("selectHint"), ToastKind.Info);
        // Nạp model (~2 s) trong lúc người dùng đang kéo khung.
        _ = _ai.SendAsync(new JsonObject { ["op"] = "ping" }, AiService.RequestTimeout);
        MarkFrame();
    }

    private void HideSelectHint()
    {
        if (_toastKind == ToastKind.Info && (_toastText.Text == L.T("selectHint") || _toastText.Text == L.T("selectEmpty")))
            HideToast();
    }

    private void EndSelectionDrag()
    {
        _selStart = null;
        if (Math.Max(_selRect.Width, _selRect.Height) * _scale < 8) { _overlay.Invalidate(); return; } // chỉ chạm
        var selection = StrokeSelection.InRect(_engine.Strokes, _selRect);
        if (selection is null)
        {
            ShowToast(L.T("selectEmpty"), ToastKind.Info); // vẫn ở chế độ khoanh để thử lại
            _overlay.Invalidate();
            return;
        }
        HideSelectHint();
        _selecting = false;
        Recognize(selection);
    }

    // ---------------- Nhận diện ----------------

    private async void Recognize(StrokeSelection selection)
    {
        var rec = new Recognition(selection);
        _rec = rec;
        RenderAiCard();
        _overlay.Invalidate();
        var png = Path.Combine(Path.GetTempPath(), $"wbx-sel-{Guid.NewGuid():n}.png");
        try
        {
            var area = selection.Bounds;
            double pad = 16 + selection.Strokes.Where(s => s.Tool == InkTool.Pen).Max(s => s.Width) / 2;
            double maxScale = Math.Min(2.0, 2048 / (Math.Max(area.Width, area.Height) + 2 * pad));
            using (var image = RenderToImage(selection.Strokes, [], area, pad, maxScale, Colors.White))
                await image.SaveAsync(png, CanvasBitmapFileFormat.Png);
            if (rec != _rec) return;

            var reply = await _ai.RecognizeAsync(png, rec.Cts.Token);
            if (rec != _rec) return; // đã hủy hoặc đã khoanh vùng khác
            if (!reply.Ok) { DismissAi(); ShowAiError(reply.Error); return; }

            var latex = LatexObject.StripDelimiters(reply.Latex ?? "");
            if (latex.Length == 0)
            {
                DismissAi();
                ShowToast(L.T("aiEmpty"), ToastKind.Info, duration: TimeSpan.FromSeconds(4));
                return;
            }
            rec.Latex = latex;
            rec.LatexCompute = LatexObject.StripDelimiters(reply.LatexCompute ?? "");
            rec.Model = reply.Model;
            RenderAiCard();
            _ = LoadChoices(rec);
        }
        catch (Exception ex)
        {
            App.LogCrash(ex);
            if (rec != _rec) return;
            DismissAi();
            ShowAiError(null);
        }
        finally
        {
            try { File.Delete(png); }
            catch (IOException) { /* tiến trình AI còn đang đọc (vừa hủy) — để Windows dọn %TEMP% */ }
        }
    }

    /// <summary>Hỏi thêm sau khi thẻ đã hiện: kết quả đầu không phải chờ. Lỗi thì coi như không có cách đọc khác.</summary>
    private async Task LoadChoices(Recognition rec)
    {
        var reply = await _ai.AlternativesAsync(rec.Cts.Token);
        if (rec != _rec) return;
        rec.Choices = (reply.Choices ?? [])
            .Select(c => new AiChoice(LatexObject.StripDelimiters(c.Latex), LatexObject.StripDelimiters(c.LatexCompute)))
            .Where(c => c.Latex.Length > 0).ToList();
        ShowChoices();
    }

    /// <summary>Điền hàng cách đọc khác tại chỗ: thẻ giữ nguyên cỡ, nút Chấp nhận không chạy khỏi ngón tay.</summary>
    private void ShowChoices()
    {
        if (_rec is not { } rec || _choiceRow is not { } row) return;
        row.Children.Clear();
        if (rec.Choices is not { Count: > 0 } choices)
        {
            row.Children.Add(Ui.Text(L.T(rec.Choices is null ? "choicesLoading" : "choicesNone"), 13, Tok.InkSoft));
            return;
        }
        row.Children.Add(Ui.Text(L.T("choices"), 13, Tok.InkSoft));
        for (int i = 0; i < choices.Count; i++)
        {
            int index = i;
            row.Children.Add(ChoiceButton(choices[i], () =>
            {
                // Đổi chỗ: cách đọc đang hiện thành một lựa chọn, chạm lại là quay về.
                var old = new AiChoice(rec.Latex!, rec.LatexCompute);
                (rec.Latex, rec.LatexCompute) = choices[index];
                choices[index] = old;
                RenderAiCard();
            }));
        }
    }

    private Button ChoiceButton(AiChoice choice, Action act)
    {
        var latex = choice.LatexCompute.Length > 0 ? choice.LatexCompute : choice.Latex; // như Recognition.Preview
        var box = MathRenderer.Box(latex);
        const double high = 36, widest = 190;
        double k = Math.Min(0.2, Math.Min(high / Math.Max(1, box.Height), widest / Math.Max(1, box.Width)));
        double w = Math.Max(8, box.Width * k), h = Math.Max(8, box.Height * k);
        // Ảnh vẽ một lần: CanvasControl tạo mới cho từng nút sẽ rò bộ nhớ nếu không tự gỡ.
        var image = new CanvasImageSource(CanvasDevice.GetSharedDevice(), (float)w + 8, (float)h + 8,
            (float)(96 * (_overlay.XamlRoot?.RasterizationScale ?? 1)));
        using (var ds = image.CreateDrawingSession(Colors.Transparent))
            MathRenderer.Draw(ds, box, new Rect(4, 4, w, h), Tok.Ink.Color);
        var b = Ui.Btn(new Image { Source = image, Width = w + 8, Height = h + 8 }, 0, 48, 10, Tok.Subtle, Tok.LinePaper, Tok.Ink);
        b.MinWidth = 48;
        b.Padding = new Thickness(8, 0, 8, 0);
        Tip(b, L.T("choiceTip", latex));
        b.Click += (_, _) => act();
        return b;
    }

    private void ShowAiError(AiError? error)
    {
        if (error?.Code == "cancelled") return;
        if (error is not null) App.LogCrash(new InvalidOperationException($"AI {error.Code}: {error.Message}"));
        var key = error?.Code switch { "unavailable" => "aiUnavailable", "timeout" => "aiTimeout", _ => "aiFailed" };
        ShowToast(L.T(key), ToastKind.Error, duration: TimeSpan.FromSeconds(6));
    }

    private void AcceptRecognition(string? editedLatex = null)
    {
        if (_rec is not { Latex: { } latex } rec) return;
        var area = rec.Selection.Bounds;
        var text = editedLatex ?? latex;
        bool edited = text != latex;
        // Chuỗi thô (không dựng được) hiện cỡ nhỏ, tránh một dòng LaTeX khổng lồ.
        var size = MathRenderer.SizeFor(text, Math.Clamp(area.Height, 28, LatexParser.TryParse(text) switch { null => 40, Fenced { Body: Lines } => 480, _ => 240 }));
        var props = new LatexProps
        {
            Latex = text,
            // Sửa tay → chuỗi tính của model đã cũ; bước giải sẽ suy lại từ Latex.
            LatexCompute = edited ? "" : rec.LatexCompute,
            Edited = edited,
            X = area.X0,
            Y = (area.Y0 + area.Y1 - size.Height) / 2,
            Width = size.Width,
            Height = size.Height,
            SourceStrokeIds = rec.Selection.InkIds.ToList(),
            Model = rec.Model,
        };
        DismissAi();
        if (_engine.ReplaceStrokes(props.SourceStrokeIds, LatexObject.Create(Guid.NewGuid().ToString("n"), props)))
            ScheduleSave();
        else
            ShowToast(L.T("aiStale"), ToastKind.Info, duration: TimeSpan.FromSeconds(4));
        MarkFrame();
    }

    /// <summary>Bỏ mọi trạng thái nhận diện đang dở (khoanh, chờ, gợi ý, ô sửa).</summary>
    private void DismissAi()
    {
        CloseEditor();
        if (_selecting) { HideSelectHint(); _selecting = false; }
        _selStart = null;
        _rec?.Cts.Cancel();
        _rec = null;
        RenderAiCard();
        _overlay.Invalidate();
    }

    /// <summary>Esc: ô sửa → nhận diện đang dở → phép giải đang chờ → bỏ chọn.</summary>
    private bool CloseAi()
    {
        if (EditorOpen) { CloseEditor(); return true; }
        if (_selecting || _rec is not null) { DismissAi(); return true; }
        if (_solving is not null) { CancelSolve(); MarkFrame(); return true; }
        if (!ClearPick() && _selectedId is null) return false;
        _selectedId = null;
        MarkFrame();
        return true;
    }

    // ---------------- Công thức trên bảng ----------------

    /// <summary>Id công thức nếu nét vừa vẽ chỉ là một cú chạm (&lt; 6 DIP) lên nó.</summary>
    private string? TappedObject(Stroke stroke)
    {
        if (stroke.Points.Count == 0) return null;
        var r = Rect2.Of(stroke);
        if (Math.Max(r.Width, r.Height) * _scale >= 6) return null;
        return BoardObjects.HitTest(_engine.Objects, stroke.Points[0].X, stroke.Points[0].Y)?.Id;
    }

    private void TapObject(string id)
    {
        bool twice = _lastTapId == id && Stopwatch.GetElapsedTime(_lastTapTs) < TimeSpan.FromMilliseconds(500);
        _lastTapId = id;
        _lastTapTs = Stopwatch.GetTimestamp();
        _selectedId = id;
        if (!twice) return;
        if (SelectedGraph() is not null) EnterExplore();
        else EditSelected();
    }

    /// <summary>Khung object đang chọn (công thức, khối 3D, đồ thị), hoặc null.</summary>
    private Rect2? SelectedBounds() => SelectedObject() is { } obj ? BoardObjects.Bounds(obj) : null;

    private LatexProps? SelectedProps() => SelectedObject() is { } obj ? LatexObject.Read(obj) : null;

    private void EditSelected()
    {
        if (SelectedText() is not null) { EditText(); return; }
        if (_selectedId is not { } id || SelectedProps() is not { } props) return;
        OpenEditor(props.Latex, LatexObject.Bounds(props), text =>
        {
            if (text == props.Latex) return;
            var size = MathRenderer.Resize(props.Latex, text, props.Height); // giữ nguyên cỡ chữ
            props.Y += (props.Height - size.Height) / 2;
            (props.Width, props.Height) = (size.Width, size.Height);
            props.Latex = text;
            props.LatexCompute = "";
            props.Edited = true;
            (props.Result, props.ResultWidth, props.ResultHeight) = (null, 0, 0); // kết quả cũ không còn đúng
            (props.Table, props.TableWidth, props.TableHeight) = (null, 0, 0);
            if (UpdateFormula(id, props)) ScheduleSave();
            MarkFrame();
        });
    }

    /// <summary>Xoá vùng chọn của công cụ Select, hoặc công thức đang chọn.</summary>
    private void DeleteSelected()
    {
        if (_pick is null && _selectedId is null) return;
        CloseEditor();
        bool changed;
        if (_pick is { } pick)
        {
            DismissAi(); // có thể xoá nét đang được nhận diện
            ClearPick();
            changed = _engine.Remove(pick);
        }
        else changed = _engine.RemoveObject(_selectedId!);
        _selectedId = null;
        if (changed) ScheduleSave();
        MarkFrame();
    }

    // ---------------- Thẻ nổi ----------------

    private static Button CardButton(string text, Action act, bool primary = false, string? tip = null)
    {
        var fg = primary ? Tok.OnAccent : Tok.Ink;
        var b = Ui.Btn(Ui.Text(text, 14, fg, FontWeights.SemiBold), 0, 48, 10,
            primary ? Tok.Accent : Tok.Subtle, primary ? Tok.AccentStrong : Tok.LinePaper, fg);
        b.MinWidth = 48;
        b.Padding = new Thickness(14, 0, 14, 0);
        Tip(b, tip ?? text);
        b.Click += (_, _) => act();
        return b;
    }

    private TextBlock _editorError = null!;

    /// <summary>Dòng báo lỗi ngay dưới ô nhập của thẻ (không dùng toast ở xa); ẩn khi không có lỗi.</summary>
    private static TextBlock InlineError()
    {
        var t = new TextBlock { FontSize = 13, TextWrapping = TextWrapping.Wrap, MaxWidth = 380, Visibility = Visibility.Collapsed };
        AutomationProperties.SetLiveSetting(t, AutomationLiveSetting.Assertive);
        return t;
    }

    private static void ShowInlineError(TextBlock t, string? message, Brush color)
    {
        bool changed = t.Text != (message ?? "") || (message is not null && t.Visibility != Visibility.Visible);
        t.Text = message ?? "";
        t.Foreground = color;
        t.Visibility = message is null ? Visibility.Collapsed : Visibility.Visible;
        if (changed && message is not null && FrameworkElementAutomationPeer.FromElement(t) is { } peer)
            peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private static WrapRow Wrap(params UIElement[] items)
    {
        var row = new WrapRow();
        foreach (var item in items) row.Children.Add(item);
        return row;
    }

    private static StackPanel Row(params UIElement[] items)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var item in items) row.Children.Add(item);
        return row;
    }

    private void RenderAiCard()
    {
        if (_rec is null) { _aiCard.Visibility = Visibility.Collapsed; return; }
        if (_rec.Latex is not { } latex)
        {
            var status = Ui.Text(L.T("recognizing"), 14, Tok.Ink);
            status.Margin = new Thickness(8, 0, 4, 0);
            _aiCard.Child = Row(status, CardButton(L.T("cancel"), DismissAi, tip: L.T("cancel") + " · Esc"));
            AutomationProperties.SetName(_aiCard, L.T("recognizing"));
        }
        else
        {
            // Một khung xem trước dùng lại: tháo khỏi thẻ cũ trước khi gắn vào thẻ mới.
            // Không dùng _ghost.Parent: thẻ cũ đã rời cây giao diện thì Parent có thể null dù vẫn đang giữ nó.
            _ghostHost?.Children.Remove(_ghost);
            var box = MathRenderer.Box(_rec.Preview!);
            double k = Math.Min(0.3, 440 / Math.Max(1, box.Width)); // cỡ chữ 30, hẹp lại nếu quá dài
            _ghostMath.Width = box.Width * k + 8; // chừa 4 mỗi bên cho nét chữ nghiêng
            _ghostMath.Height = box.Height * k + 8;
            _ghostMath.Invalidate();
            _choiceRow = Row();
            (_choiceRow.MinWidth, _choiceRow.MinHeight) = (492, 48); // đủ hai cách đọc: thẻ không nở ra, không nhảy chỗ
            _aiCard.Child = _ghostHost = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    _ghost,
                    Row(CardButton(L.T("accept") + "  ↵", () => AcceptRecognition(), primary: true, tip: L.T("accept") + " · Enter"),
                        CardButton(L.T("edit"), () => OpenEditor(latex, _rec.Selection.Bounds, AcceptRecognition)),
                        CardButton("✕", DismissAi, tip: L.T("dismiss"))),
                    _choiceRow,
                },
            };
            ShowChoices();
            AutomationProperties.SetName(_aiCard, L.T("suggestion", _rec.Preview!));
        }
        _aiCard.Visibility = EditorOpen ? Visibility.Collapsed : Visibility.Visible;
        if (FrameworkElementAutomationPeer.FromElement(_aiCard) is { } peer)
            peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        PositionAiLayer();
    }

    private void RenderObjectBar()
    {
        if (_explore != _selectedId) _explore = null; // chọn thứ khác hoặc bỏ chọn là thoát
        var props = SelectedProps();
        if (_resize is not null) { _objectBar.Visibility = Visibility.Collapsed; return; }
        if (_dragInk is null && props is null && SelectedSolid() is { } solid) { RenderSolidBar(solid); return; }
        if (_dragInk is null && props is null && SelectedGraph() is { } graphProps) { RenderGraphBar(graphProps); return; }
        if (_dragInk is null && props is null && SelectedText() is { } text) { RenderTextBar(text); return; }
        if (_dragInk is null && props is null && SelectedImage() is { } image) { RenderImageBar(image); return; }
        if (props is null) _selectedId = null;
        if (_dragInk is not null || (props is null && _pick is null)) { _objectBar.Visibility = Visibility.Collapsed; return; }
        if (props is null) { RenderPickBar(_pick!); return; }
        _objectBar.MaxWidth = Math.Max(200, _overlay.ActualWidth - 16); // cửa sổ hẹp: hàng nút xuống dòng
        bool busy = _solving?.Id == _selectedId;
        bool covered = Covered(_selectedId!, props), tableCovered = TableCovered(_selectedId!, props);
        var tag = string.Join('|', _selectedId, L.Vi, busy, covered, tableCovered, Prefs.Current.CoverResults, props.Result, props.Latex, props.Table is not null, props.Table?.Derivative);
        bool changed = _objectBar.Tag as string != tag; // chỉ dựng lại khi có gì đổi (giữ focus)
        if (changed)
        {
            _objectBar.Tag = tag;
            if (busy)
            {
                var status = Ui.Text(L.T("solving"), 14, Tok.Ink);
                status.Margin = new Thickness(8, 0, 4, 0);
                _objectBar.Child = Row(status,
                    CardButton(L.T("cancel"), () => { CancelSolve(); MarkFrame(); }, tip: L.T("cancel") + " · Esc"));
            }
            else
            {
                var row = Wrap(
                    CardButton(L.T("solveBtn"), SolveSelected, primary: true, tip: L.T("solve") + " · S"),
                    CardButton(L.T("stepsBtn"), StepsSelected, tip: L.T("steps") + " · Shift+S"),
                    CardButton(L.T("graphBtn"), GraphSelected, tip: L.T("graph") + " · G"),
                    LatexObject.IsInequality(props.Latex)
                        ? CardButton(L.T("signBtn"), TableSelected, tip: L.T("signTable") + " · B")
                        : CardButton(L.T("tableBtn"), TableSelected, tip: L.T("table") + " · B"),
                    CardButton(L.T("edit"), EditSelected, tip: L.T("editLatex")),
                    CardButton(L.T("deleteObj"), DeleteSelected, tip: L.T("deleteObj") + " · Del"));
                if (Prefs.Current.CoverResults && (props.Result is not null || props.Table is not null)) // một nút cho cả đáp án và bảng
                    row.Children.Insert(1, CardButton(L.T(covered || tableCovered ? "coverOpen" : "coverClose"),
                        () => { if (_selectedId is { } id) Reveal(covered || tableCovered, id, TableKey(id)); }));
                if (props.Table is not null) AddResizeButtons(row, "tableSize");
                _objectBar.Child = row;
            }
            // Trình đọc màn hình không đọc được hình vẽ trên bảng: đọc trạng thái, kết quả và đồ thị qua thanh này.
            var name = busy ? L.T("solving") : covered ? props.Latex + ". " + L.T("coverTap") : props.Result is { } result ? L.T("resultName", result) : props.Latex;
            if (!busy && props.Table is { } table) name += ". " + (tableCovered ? L.T("coverTable") : DescribeTable(table));
            AutomationProperties.SetName(_objectBar, name);
        }
        _objectBar.Visibility = EditorOpen ? Visibility.Collapsed : Visibility.Visible;
        if (changed && FrameworkElementAutomationPeer.FromElement(_objectBar) is { } peer)
            peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    /// <summary>Thanh nổi của vùng chọn nhiều thứ hoặc chỉ có nét: nút Xoá cho chuột, bút và chạm.</summary>
    private void RenderPickBar(BoardSelection pick)
    {
        int count = pick.Picks.Sum(p => p.Taken.Count) + pick.ObjectIds.Count;
        var tag = string.Join('|', "pick", L.Vi, count, pick.Picks.Count > 0, InkPick() is not null);
        bool changed = _objectBar.Tag as string != tag;
        if (changed)
        {
            _objectBar.Tag = tag;
            var row = Row(CardButton(L.T("copyBtn"), CopySelection, tip: L.T("copyCmd") + " · Ctrl+C"),
                CardButton(L.T("duplicateBtn"), DuplicateSelection, tip: L.T("duplicateBtn") + " · Ctrl+D"));
            if (pick.Picks.Count > 0) row.Children.Add(CardButton(L.T("restyleBtn"), () => ToggleStyleFlyout(animate: true), tip: L.T("restyle") + " · M"));
            if (InkPick() is not null) AddResizeButtons(row, "inkSize");
            row.Children.Add(CardButton(L.T("deleteObj"), DeleteSelected, tip: L.T("deleteObj") + " · Del"));
            _objectBar.Child = row;
            AutomationProperties.SetName(_objectBar, L.T("pickName", count));
        }
        _objectBar.Visibility = EditorOpen ? Visibility.Collapsed : Visibility.Visible;
        if (changed && FrameworkElementAutomationPeer.FromElement(_objectBar) is { } peer)
            peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void OpenEditor(string latex, Rect2 anchor, Action<string> save, string? title = null)
    {
        _editorSave = save;
        _editorAnchor = anchor;
        _editorBox = new TextBox
        {
            Text = latex, Width = 380, MaxHeight = 160, TextWrapping = TextWrapping.Wrap, FontFamily = Tok.Mono, FontSize = 14,
        };
        AutomationProperties.SetName(_editorBox, title ?? L.T("editLatex"));
        _editorBox.KeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Enter) return;
            e.Handled = true;
            SaveEditor();
        };
        // Xem trước công thức đã dựng: giáo viên không đọc LaTeX thô vẫn thấy mình đang sửa thành gì.
        var preview = new CanvasControl { Height = 64, Margin = new Thickness(8, 4, 8, 4) };
        preview.Draw += (c, e) =>
        {
            var text = LatexObject.StripDelimiters(_editorBox.Text);
            if (text.Length > 0) MathRenderer.Draw(e.DrawingSession, text, new Rect(0, 0, c.Size.Width, c.Size.Height), Tok.C(0xFF1F2328));
        };
        preview.Unloaded += (s, _) => ((CanvasControl)s).RemoveFromVisualTree(); // mỗi lần sửa một control mới: trả tài nguyên Win2D
        var previewBox = new Border
        {
            Background = Tok.PaperB,
            BorderBrush = Tok.LinePaper, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Child = preview,
        };
        _editorError = InlineError();
        void Refresh()
        {
            var text = LatexObject.StripDelimiters(_editorBox.Text);
            preview.Invalidate();
            AutomationProperties.SetName(previewBox, L.T("latexPreview", text));
            // Chữ thô vẫn lưu được (công thức dạng lạ hiện như chữ), chỉ báo trước; ô trống thì báo khi bấm Lưu.
            ShowInlineError(_editorError, text.Length > 0 && LatexParser.TryParse(text) is null ? L.T("latexRaw") : null, Tok.Warn);
        }
        _editorBox.TextChanged += (_, _) => Refresh();
        _editor.Child = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                Ui.Text(title ?? L.T("editLatex"), 13, Tok.InkSoft, FontWeights.SemiBold),
                _editorBox,
                previewBox,
                _editorError,
                Row(CardButton(L.T("save") + "  ↵", SaveEditor, primary: true, tip: L.T("save") + " · Enter"),
                    CardButton(L.T("cancel"), CloseEditor, tip: L.T("cancel") + " · Esc")),
            },
        };
        Refresh();
        _editor.Visibility = Visibility.Visible;
        _aiCard.Visibility = _objectBar.Visibility = Visibility.Collapsed;
        _editorBox.Loaded += (s, _) => { var box = (TextBox)s; box.Focus(FocusState.Programmatic); box.SelectionStart = box.Text.Length; };
        PositionAiLayer();
    }

    private void SaveEditor()
    {
        var text = LatexObject.StripDelimiters(_editorBox.Text);
        if (text.Length == 0) // để trống: giữ ô sửa mở, nói rõ vì sao
        {
            ShowInlineError(_editorError, L.T("latexEmpty"), Tok.Danger);
            _editorBox.Focus(FocusState.Programmatic);
            return;
        }
        var save = _editorSave;
        CloseEditor();
        save?.Invoke(text);
    }

    private void CloseEditor()
    {
        if (!EditorOpen) return;
        _editor.Visibility = Visibility.Collapsed;
        _editorSave = null;
        _editorClosed?.Invoke();
        _editorClosed = null;
        _overlay.Focus(FocusState.Programmatic);
        if (_rec is not null) _aiCard.Visibility = Visibility.Visible;
        MarkFrame();
    }

    /// <summary>Đặt các thẻ theo khung nhìn hiện tại (gọi lại khi pan/zoom/đổi cỡ).</summary>
    private void PositionAiLayer()
    {
        if (_editor.Visibility == Visibility.Visible) PlaceBeside(_editor, _editorAnchor);
        if (_aiCard.Visibility == Visibility.Visible && _rec is not null) PlaceBeside(_aiCard, _rec.Selection.Bounds);
        if (_objectBar.Visibility == Visibility.Visible)
        {
            _objectBar.MaxWidth = Math.Max(200, _overlay.ActualWidth - 16); // hàng nút của đồ thị xuống hàng theo số này
            if (SelectedBounds() is { } b) PlaceAbove(_objectBar, b);
            else if (_pick is { } pick) PlaceAbove(_objectBar, pick.Bounds);
            ClearOfResizeHandle(_objectBar);
        }
        PlaceToast();
    }

    /// <summary>Toast ở trên-giữa; đè lên thanh nổi hay thẻ đang mở thì chuyển xuống dưới, ngay trên thanh công cụ.</summary>
    private void PlaceToast()
    {
        if (_toast.Visibility != Visibility.Visible) return;
        _toast.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); // chữ vừa đổi, ActualWidth còn cũ
        var size = _toast.DesiredSize;
        double top = _recordPill.Visibility == Visibility.Visible ? 68 : 16; // đang ghi: nằm dưới nút dừng
        var slot = new Rect((_overlay.ActualWidth - size.Width) / 2, top - 8, size.Width, size.Height + 16);
        bool covers = new FrameworkElement[] { _objectBar, _editor, _aiCard }.Any(c =>
        {
            if (c.Visibility != Visibility.Visible) return false;
            var r = new Rect(new Point(Canvas.GetLeft(c), Canvas.GetTop(c)), SizeOf(c));
            r.Intersect(slot);
            return !r.IsEmpty;
        });
        _toast.VerticalAlignment = covers ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        _toast.Margin = covers ? new Thickness(16, 0, 16, 24 + _toolbar.ActualHeight + 12) : new Thickness(16, top, 16, 0);
    }

    private Rect ToScreen(Rect2 r) => new(
        r.X0 * _scale + _offsetX, r.Y0 * _scale + _offsetY, r.Width * _scale, r.Height * _scale);

    private Size SizeOf(FrameworkElement e)
    {
        if (e.ActualWidth > 0) return new Size(e.ActualWidth, e.ActualHeight);
        e.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return e.DesiredSize;
    }

    /// <summary>Bên phải vùng, cách 16 (design); không đủ chỗ thì xuống dưới; luôn nằm trong canvas.</summary>
    private void PlaceBeside(FrameworkElement card, Rect2 board)
    {
        var r = ToScreen(board);
        var size = SizeOf(card);
        double x = r.Right + 16, y = r.Y + (r.Height - size.Height) / 2;
        if (x + size.Width > _overlay.ActualWidth - 8) (x, y) = (r.X, r.Bottom + 16);
        Place(card, x, y, size, r);
    }

    /// <summary>
    /// Thanh nút của vật đang chọn: trên, dưới, phải rồi trái của vật — chỗ đầu tiên nằm trọn trong canvas, không đè vật,
    /// thanh công cụ, thanh zoom. Không còn chỗ nào (vật gần kín màn hình) thì mới đè, theo <see cref="Place"/>.
    /// </summary>
    private void PlaceAbove(FrameworkElement card, Rect2 board)
    {
        var r = ToScreen(board);
        var size = SizeOf(card);
        var spot = SpotAround(size, r) ?? (SelectedGraph() is null ? null : LeastCovering(size, r));
        if (spot is not { } at) { Place(card, r.X, r.Y - size.Height - 8, size, r); return; }
        Canvas.SetLeft(card, at.X);
        Canvas.SetTop(card, at.Y);
    }

    /// <summary>Góc màn hình che vật ít nhất. Góc trên trái xét sau cùng: chú thích của đồ thị ở đó.</summary>
    private Point? LeastCovering(Size size, Rect r)
    {
        double right = Math.Max(8, _overlay.ActualWidth - size.Width - 8), bottom = _overlay.ActualHeight - size.Height - 8;
        var blockers = Blockers();
        double Covered(Point p) { var c = new Rect(p.X, p.Y, size.Width, size.Height); c.Intersect(r); return c.IsEmpty ? 0 : c.Width * c.Height; }
        return new Point[] { new(right, 8), new(8, bottom), new(right, bottom), new(8, 8) }
            .Where(p => p.Y >= 8 && !blockers.Any(b => Overlaps(new Rect(p.X, p.Y, size.Width, size.Height), b)))
            .Select(p => (Point?)p).MinBy(p => Math.Round(Covered(p!.Value)));
    }

    /// <summary>Chỗ quanh vật không đè vật và các thanh cố định; null nếu không còn.</summary>
    private Point? SpotAround(Size size, Rect r)
    {
        var blockers = Blockers();
        (double X, double Y)[] spots =
            [(r.X, r.Y - size.Height - 8), (r.X, r.Bottom + 8), (r.Right + 8, r.Y), (r.X - size.Width - 8, r.Y)];
        foreach (var (sx, sy) in spots)
        {
            double x = Math.Clamp(sx, 8, Math.Max(8, _overlay.ActualWidth - size.Width - 8));
            double y = Math.Clamp(sy, 8, Math.Max(8, _overlay.ActualHeight - size.Height - 8));
            var spot = new Rect(x, y, size.Width, size.Height);
            if (!blockers.Append(r).Any(b => Overlaps(spot, b))) return new Point(x, y);
        }
        return null;
    }

    private static bool Overlaps(Rect a, Rect b)
    {
        a.Intersect(b);
        return !a.IsEmpty && a.Width > 0 && a.Height > 0;
    }

    private List<Rect> Blockers() => new FrameworkElement[] { _toolbar, _zoomBox }
        .Where(e => e.Visibility == Visibility.Visible && e.ActualWidth > 0)
        .Select(e => e.TransformToVisual(_aiLayer).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight))).ToList();

    /// <summary>
    /// Trong canvas và không đè thanh công cụ, thanh zoom (che mất nút của thẻ): đè thì lên trên vùng neo,
    /// không đủ chỗ thì sát phía trên vật cản.
    /// </summary>
    private void Place(FrameworkElement card, double x, double y, Size size, Rect anchor)
    {
        double ClampY(double v) => Math.Clamp(v, 8, Math.Max(8, _overlay.ActualHeight - size.Height - 8));
        x = Math.Clamp(x, 8, Math.Max(8, _overlay.ActualWidth - size.Width - 8));
        var blockers = Blockers();
        List<Rect> Hit(double top) => blockers.Where(b =>
        {
            var r = new Rect(x, top, size.Width, size.Height);
            r.Intersect(b);
            return !r.IsEmpty;
        }).ToList();
        y = ClampY(y);
        if (Hit(y) is [_, ..] hit)
        {
            double above = anchor.Y - size.Height - 8;
            y = above >= 8 && Hit(above).Count == 0 ? above : ClampY(hit.Min(b => b.Y) - size.Height - 8);
        }
        Canvas.SetLeft(card, x);
        Canvas.SetTop(card, y);
    }

    // ---------------- Vẽ Win2D ----------------

    private void DrawObjects(CanvasDrawingSession s, IReadOnlyList<ObjectJson> objects)
    {
        foreach (var obj in objects)
        {
            if (SolidObject.Read(obj) is { } solid) SolidRenderer.Draw(s, obj.Id, solid);
            if (GraphObject.Read(obj) is { } graph) GraphRenderer.Draw(s, obj.Id, graph);
            if (TextObject.Read(obj) is { } text) TextRenderer.Draw(s, text);
            if (LatexObject.Read(obj) is not { Width: > 0, Height: > 0 } p) continue;
            MathRenderer.Draw(s, p.Latex, new Rect(p.X, p.Y, p.Width, p.Height), Tok.C(0xFF1F2328));
            if (Covered(obj.Id, p) && LatexObject.ResultArea(p) is { } hidden) DrawCover(s, hidden);
            else if (LatexObject.ResultArea(p) is { } r) // kết quả màu nhấn, phân biệt với đề
                MathRenderer.Draw(s, p.Result!, new Rect(r.X0, r.Y0, r.Width, r.Height), Tok.C(0xFF1D5BD6));
            if (TableCovered(obj.Id, p) && LatexObject.TableArea(p) is { } table) DrawCover(s, table, maxText: table.Width * 0.08);
            else DrawTable(s, p);
        }
    }

    /// <summary>Khung khoanh, vùng đang nhận diện và công thức đang chọn (vẽ ở overlay, tọa độ board).</summary>
    private void DrawAiMarks(CanvasDrawingSession s)
    {
        float line = (float)(1.5 / _scale);
        using var dashed = new CanvasStrokeStyle { DashStyle = CanvasDashStyle.Dash };
        void Region(Rect2 r, bool dash)
        {
            var rect = new Rect(r.X0, r.Y0, r.Width, r.Height);
            float radius = (float)(10 / _scale);
            s.FillRoundedRectangle(rect, radius, radius, Tok.C(0x0F1D5BD6));
            if (dash) s.DrawRoundedRectangle(rect, radius, radius, Tok.C(0x731D5BD6), line, dashed);
            else s.DrawRoundedRectangle(rect, radius, radius, Tok.C(0xFF1D5BD6), Exploring ? 3 * line : line);
        }
        if (_selStart is not null) Region(_selRect, dash: true);
        if (_rec is not null) Region(_rec.Selection.Bounds.Inflate(10 / _scale), dash: true);
        if (_pickFrom is not null) Region(_pickArea, dash: true);
        if (SelectedBounds() is { } b) Region(Dragged(b).Inflate(6 / _scale), dash: false);
        else if (_pick is { } pick) Region(Dragged(pick.Bounds).Inflate(6 / _scale), dash: false);
    }
}
