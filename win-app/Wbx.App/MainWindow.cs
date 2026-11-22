using System.Numerics;
using System.Runtime.InteropServices;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Input;
using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.Graphics;
using Windows.System;
using Windows.UI;
using WbxEngine.Board;
using WbxEngine.Ink;
using WbxEngine.Storage;

namespace Wbx.App;

/// <summary>
/// WhiteBoardX — WinUI 3 (unpackaged, self-contained) PC app. UI code-only (không XAML).
///
/// Render ink: 2 lớp &lt;see cref="CanvasControl"/&gt; (Win2D 1.4.0, GPU) chồng nhau:
///   - committed: toàn bộ stroke đã commit (re-render khi undo/zoom/load)
///   - overlay:   ~40 nét gần nhất + nét đang vẽ (incremental → p95 thấp, DESIGN §5)
/// Win2D 1.4.0: render qua event Draw (args.DrawingSession), kick bằng Invalidate()
/// — không còn CreateDrawingSession() như bản cũ. Pan/zoom = ma trận view
/// (scale × translation, khớp setTransform của web version).
/// Eraser MVP: nét màu giấy (overpaint) — destination-out composite để P1.
/// </summary>
public sealed class MainWindow : Window
{
    private readonly BoardStore _store;
    private readonly InkEngine _engine = new();
    private readonly CanvasControl _committed;
    private readonly CanvasControl _overlay;

    // view: screen = board * scale + offset (DIP; Win2D tự nhân DPI).
    private double _scale = 1.0, _offsetX = 0.0, _offsetY = 0.0;

    private InkTool _tool = InkTool.Pen;
    private string _color = "#1F2328";
    private double _width = 3;
    private Stroke? _live;
    private bool _panning;
    private Point _panStart, _panStartOffset;
    private bool _spaceDown;

    private BoardDocument? _board;
    private int _revision;
    private bool _saveInFlight;
    private readonly Windows.System.DispatcherQueue _uiQueue;
    private readonly System.Threading.Timer _saveTimer;

    private readonly TextBlock _zoomLabel;
    private readonly TextBlock _saveState;
    private readonly TextBlock _title;

    private readonly Dictionary<InkTool, Button> _toolButtons = new();
    private readonly List<Action> _relabel = new();
    private Slider _widthSlider = null!; // gán trong BuildUi

    // Đo độ trễ ink: input → Draw callback của overlay (chưa gồm compositor/vsync).
    private long _inputTs;
    private readonly List<double> _latMs = new();

    private static readonly Color Paper = Color.FromArgb(255, 250, 250, 247);

    public MainWindow(BoardStore store)
    {
        _store = store;
        Title = "WhiteBoardX";
        AppWindow.Resize(new SizeInt32(1280, 800));

        Content = BuildUi(out _committed, out _overlay, out _zoomLabel, out _saveState, out _title);
        SetTool(InkTool.Pen);
        _overlay.IsTabStop = true; // WinUI3 không có UIElement.Focusable (UWP)
        _overlay.PointerPressed += OnPointerPressed;
        _overlay.PointerMoved += OnPointerMoved;
        _overlay.PointerReleased += OnPointerReleased;
        _overlay.PointerCanceled += OnPointerCanceled;
        _overlay.KeyDown += OnKeyDown;
        _overlay.KeyUp += OnKeyUp;
        _overlay.PointerWheelChanged += OnWheel;

        // Win2D 1.4.0: Draw event thay cho CreateDrawingSession().
        _committed.Draw += OnCommittedDraw;
        _overlay.Draw += OnOverlayDraw;

        // WinUI3 projection không có DispatcherQueueTimer ctor 0-arg/1-arg —
        // dùng System.Threading.Timer + DispatcherQueue.TryEnqueue (quay về UI thread).
        _uiQueue = Windows.System.DispatcherQueue.GetForCurrentThread();
        _saveTimer = new System.Threading.Timer(
            _ => _uiQueue.TryEnqueue(() => { _ = SaveNow(); }),
            null,
            System.Threading.Timeout.InfiniteTimeSpan,
            System.Threading.Timeout.InfiniteTimeSpan);

        // WinUI3: Window không có event Opened/Loaded (đó là UWP) — FrameworkElement.Loaded
        // là hook chuẩn: fire khi control đã layout xong (canvas có ActualWidth/Height).
        ((FrameworkElement)Content).Loaded += async (_, _) =>
        {
            _overlay.Focus(Microsoft.UI.Xaml.FocusState.Programmatic);
            await Boot();
        };
    }

    // ---------------- UI ----------------

    private UIElement BuildUi(out CanvasControl committed, out CanvasControl overlay,
        out TextBlock zoom, out TextBlock saveState, out TextBlock title)
    {
        var root = new Grid();

        // Tool rail (trái, nền graphite — khớp token --chrome của web version).
        var rail = new StackPanel
        {
            Width = 74,
            Background = new SolidColorBrush(Color.FromArgb(255, 0x26, 0x2B, 0x33)),
            VerticalAlignment = VerticalAlignment.Stretch,
        };
        // Chọn công cụ bằng chuột/bút/touch (input-map §1: mỗi hành động ≥ 2 đường dẫn).
        foreach (var (tool, glyph, key) in new[] {
            (InkTool.Pen, "✎", "pen"), (InkTool.Highlighter, "▮", "highlighter"), (InkTool.Eraser, "⌫", "eraser") })
        {
            var tb = RailButton(glyph, key, () => SetTool(tool));
            _toolButtons[tool] = tb;
            rail.Children.Add(tb);
        }
        rail.Children.Add(RailButton("↶", "undo", Undo));
        rail.Children.Add(RailButton("↷", "redo", Redo));
        rail.Children.Add(RailButton("✕", "clear", ClearBoard));
        rail.Children.Add(RailButton("⤓", "export", () => _ = ExportPng()));

        // 2 cột: hàng ngang 6 ô (156px) tràn rail 74px.
        var swatches = new VariableSizedWrapGrid
        {
            Orientation = Orientation.Horizontal, MaximumRowsOrColumns = 2,
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 10),
        };
        foreach (var (hex, key) in new[] {
            ("#1F2328", "cBlack"), ("#C6363B", "cRed"), ("#1D5BD6", "cBlue"),
            ("#0A7A4A", "cGreen"), ("#D97706", "cOrange"), ("#7C3AED", "cPurple") })
        {
            var b = new Button
            {
                Width = 18, Height = 18,
                Margin = new Thickness(4),
                Background = new SolidColorBrush(ParseColor(hex)),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0), // không đặt FontSize = 0: WinUI 3 ném ArgumentException
            };
            Loc(() =>
            {
                ToolTipService.SetToolTip(b, L.T(key));
                AutomationProperties.SetName(b, L.T(key));
            });
            b.Click += (_, _) => _color = hex;
            swatches.Children.Add(b);
        }
        rail.Children.Add(swatches);

        var widthRow = new StackPanel { Margin = new Thickness(16, 10, 16, 10) };
        var widthLabel = new TextBlock
        {
            FontSize = 9,
            Foreground = new SolidColorBrush(Color.FromArgb(255, 0x7B, 0x85, 0x91)),
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        Loc(() => widthLabel.Text = L.T("width"));
        widthRow.Children.Add(widthLabel);
        _widthSlider = new Slider { Minimum = 1, Maximum = 8, Value = 3, Width = 40, Margin = new Thickness(0, 6, 0, 0) };
        _widthSlider.ValueChanged += (_, e) => _width = e.NewValue;
        widthRow.Children.Add(_widthSlider);
        rail.Children.Add(widthRow);
        Grid.SetColumn(rail, 0);
        root.Children.Add(rail);

        // Stage (topbar + canvas).
        var stage = new Grid();
        stage.RowDefinitions.Add(new RowDefinition { Height = new GridLength(52, GridUnitType.Pixel) });
        stage.RowDefinitions.Add(new RowDefinition());
        Grid.SetColumn(stage, 1);
        root.Children.Add(stage);

        var topbar = new Grid { Padding = new Thickness(14, 0, 14, 0) }; // WinUI3: Thickness chỉ có ctor 1-arg và 4-arg
        Grid.SetRow(topbar, 0);
        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        title = new TextBlock
        {
            FontSize = 15,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = 320, TextTrimming = TextTrimming.CharacterEllipsis,
        };
        saveState = new TextBlock
        {
            Text = L.T("autosave"), FontSize = 12,
            Foreground = new SolidColorBrush(Color.FromArgb(255, 0x5B, 0x65, 0x70)),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        left.Children.Add(title);
        left.Children.Add(saveState);
        topbar.Children.Add(left);

        var right = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        zoom = new TextBlock
        {
            Text = "100%", FontSize = 12,
            Foreground = new SolidColorBrush(Color.FromArgb(255, 0x5B, 0x65, 0x70)),
            FontFamily = new FontFamily("Consolas, Cascadia Code"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
        };
        right.Children.Add(zoom);
        right.Children.Add(GhostButton(() => L.T("fit"), "fitTip", ViewFit));
        right.Children.Add(GhostButton(() => "1:1", "resetTip", ViewReset));
        right.Children.Add(GhostButton(() => L.T("langBtn"), "langTip", () =>
        {
            L.Toggle();
            foreach (var relabel in _relabel) relabel();
            _saveState.Text = L.T("autosave");
        }));
        topbar.Children.Add(right);
        stage.Children.Add(topbar);

        // Canvas: 2 lớp Win2D trên nền giấy.
        var wrap = new Grid { Background = new SolidColorBrush(Paper) };
        Grid.SetRow(wrap, 1);
        committed = new CanvasControl { IsHitTestVisible = false };
        overlay = new CanvasControl();
        wrap.Children.Add(committed);
        wrap.Children.Add(overlay);
        stage.Children.Add(wrap);

        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(74) });
        root.ColumnDefinitions.Add(new ColumnDefinition());
        return root;
    }

    /// <summary>Gán chuỗi ngay + đăng ký để gán lại khi đổi ngôn ngữ.</summary>
    private void Loc(Action relabel)
    {
        relabel();
        _relabel.Add(relabel);
    }

    private Button RailButton(string glyph, string tipKey, Action onClick)
    {
        var b = new Button
        {
            Width = 48, Height = 48,
            Margin = new Thickness(4),
            HorizontalAlignment = HorizontalAlignment.Center,
            Background = new SolidColorBrush(Color.FromArgb(255, 0x31, 0x37, 0x42)),
            Foreground = new SolidColorBrush(Color.FromArgb(255, 0xCF, 0xD5, 0xDD)),
            Content = glyph, FontSize = 18,
        };
        Loc(() =>
        {
            ToolTipService.SetToolTip(b, L.T(tipKey));
            AutomationProperties.SetName(b, L.T(tipKey)); // glyph-only → screen reader cần tên
        });
        b.Click += (_, _) => onClick();
        return b;
    }

    private Button GhostButton(Func<string> text, string tipKey, Action onClick)
    {
        var b = new Button
        {
            Margin = new Thickness(8, 0, 0, 0),
            Height = 30, FontSize = 12,
        };
        Loc(() =>
        {
            b.Content = text();
            ToolTipService.SetToolTip(b, L.T(tipKey));
        });
        b.Click += (_, _) => onClick();
        return b;
    }

    private static readonly SolidColorBrush RailIdle = new(Color.FromArgb(255, 0x31, 0x37, 0x42));
    private static readonly SolidColorBrush RailActive = new(Color.FromArgb(255, 0x1D, 0x5B, 0xD6));

    private void SetTool(InkTool tool)
    {
        _tool = tool;
        foreach (var (t, b) in _toolButtons)
            b.Background = t == tool ? RailActive : RailIdle;
    }

    private void SetWidth(double w) => _widthSlider.Value = Math.Clamp(w, 1, 8); // ValueChanged cập nhật _width

    private void Undo() { if (_engine.Undo()) { MarkFrame(); ScheduleSave(); } }
    private void Redo() { if (_engine.Redo()) { MarkFrame(); ScheduleSave(); } }

    // ---------------- Pointer: vẽ + pan ----------------

    private static Point ToBoard(Point screen, double scale, double ox, double oy) =>
        new((screen.X - ox) / scale, (screen.Y - oy) / scale);

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var pt = e.GetCurrentPoint(_overlay);
        bool pan = _spaceDown || pt.Properties.PointerUpdateKind == PointerUpdateKind.RightButtonPressed;
        if (pan)
        {
            _panning = true;
            _panStart = pt.Position;
            _panStartOffset = new Point(_offsetX, _offsetY);
            _overlay.CapturePointer(e.Pointer);
            return;
        }
        // WinUI3: không có PointerUpdateKind.ContactStart — IsLeftButtonPressed
        // true cho chuột (nút trái), bút và touch khi chạm (IsPrimary = pointer thứ nhất).
        if (!pt.Properties.IsLeftButtonPressed || !pt.Properties.IsPrimary)
            return;
        var bp = ToBoard(pt.Position, _scale, _offsetX, _offsetY);
        _live = _engine.BeginStroke(null, _tool, _color, _width);
        _live.Points.Add(new InkPoint(bp.X, bp.Y, 0, pt.Properties.Pressure));
        _overlay.CapturePointer(e.Pointer);
        MarkInput();
    }

    /// <summary>Nét đang vẽ chỉ ở overlay → không vẽ lại lớp committed mỗi lần di chuột.</summary>
    private void MarkInput()
    {
        if (_inputTs == 0) _inputTs = Stopwatch.GetTimestamp();
        _overlay.Invalidate();
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        var pt = e.GetCurrentPoint(_overlay);
        if (_panning)
        {
            _offsetX = _panStartOffset.X + (pt.Position.X - _panStart.X);
            _offsetY = _panStartOffset.Y + (pt.Position.Y - _panStart.Y);
            MarkFrame();
            return;
        }
        if (_live is null) return;
        var bp = ToBoard(pt.Position, _scale, _offsetX, _offsetY);
        var last = _live.Points[^1];
        double dx = bp.X - last.X, dy = bp.Y - last.Y;
        if (dx * dx + dy * dy < 0.25) return; // bỏ điểm sát nhau (board units)
        _live.Points.Add(new InkPoint(bp.X, bp.Y, 0, pt.Properties.Pressure));
        MarkInput();
    }

    private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_panning)
        {
            _panning = false;
            _overlay.ReleasePointerCapture(e.Pointer);
            return;
        }
        FinishStroke();
    }

    private void OnPointerCanceled(object sender, PointerRoutedEventArgs e)
    {
        _panning = false;
        FinishStroke();
    }

    private void FinishStroke()
    {
        if (_live is null) return;
        _live = null;
        if (_engine.CommitStroke())
            ScheduleSave();
        MarkFrame();
        ReportLatency();
    }

    /// <summary>p95 độ trễ ink (500 mẫu gần nhất) lên thanh tiêu đề — mục tiêu ≤ 35 ms (RESEARCH §11).</summary>
    private void ReportLatency()
    {
        if (_latMs.Count < 10) return;
        if (_latMs.Count > 500) _latMs.RemoveRange(0, _latMs.Count - 500);
        var sorted = _latMs.Order().ToList();
        double p95 = sorted[(int)Math.Ceiling(sorted.Count * 0.95) - 1];
        Title = $"WhiteBoardX — ink p95 {p95:0.0} ms (n={sorted.Count})";
    }

    // WinUI 3 không có WheelChanged (đó là event UWP) — CanvasControl dùng
    // PointerWheelChanged (PointerRoutedEventArgs). Delta bánh xe nằm ở
    // PointerPointProperties.MouseWheelDelta (±120/tick), Ctrl ở e.KeyModifiers.
    // GetCurrentPoint cho vị trí con trỏ thật → zoom đúng tại con trỏ (không
    // cần "gốc zoom = tâm view" như bản MVP).
    private void OnWheel(object sender, PointerRoutedEventArgs e)
    {
        var pt = e.GetCurrentPoint(_overlay);
        int delta = pt.Properties.MouseWheelDelta;

        if (e.KeyModifiers.HasFlag(VirtualKeyModifiers.Control))
        {
            double px = pt.Position.X, py = pt.Position.Y;
            double factor = Math.Exp(-delta * 0.0015);
            double newScale = Math.Clamp(_scale * factor, 0.1, 8);
            double bx = (px - _offsetX) / _scale;
            double by = (py - _offsetY) / _scale;
            _scale = newScale;
            _offsetX = px - bx * _scale;
            _offsetY = py - by * _scale;
        }
        else if (pt.Properties.IsHorizontalMouseWheel)
        {
            _offsetX -= delta;
        }
        else
        {
            _offsetY -= delta;
        }
        MarkFrame();
    }

    // ---------------- Pan/zoom helpers ----------------

    private (double X0, double Y0, double X1, double Y1) StrokeBounds()
    {
        double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
        foreach (var s in _engine.Strokes)
            foreach (var p in s.Points)
            {
                if (p.X < x0) x0 = p.X;
                if (p.Y < y0) y0 = p.Y;
                if (p.X > x1) x1 = p.X;
                if (p.Y > y1) y1 = p.Y;
            }
        return (x0, y0, x1, y1);
    }

    private void ViewFit()
    {
        if (_engine.Strokes.Count == 0) { ViewReset(); return; }
        var (x0, y0, x1, y1) = StrokeBounds();
        double w = _overlay.ActualWidth, h = _overlay.ActualHeight;
        if (w <= 0 || h <= 0) return;
        double pad = 60;
        _scale = Math.Clamp(Math.Min((w - 2 * pad) / (x1 - x0), (h - 2 * pad) / (y1 - y0)), 0.1, 4);
        _offsetX = (w - (x1 - x0) * _scale) / 2 - x0 * _scale;
        _offsetY = (h - (y1 - y0) * _scale) / 2 - y0 * _scale;
        MarkFrame();
    }

    private void ViewReset()
    {
        _scale = 1; _offsetX = 0; _offsetY = 0;
        MarkFrame();
    }

    // ---------------- Render (Win2D 1.4.0) ----------------

    private void OnCommittedDraw(object sender, CanvasDrawEventArgs e)
    {
        e.DrawingSession.Clear(Paper);
        ApplyView(e.DrawingSession);
        DrawStrokes(e.DrawingSession, _engine.Strokes);
    }

    private void OnOverlayDraw(object sender, CanvasDrawEventArgs e)
    {
        e.DrawingSession.Clear(Color.FromArgb(0, 0, 0, 0));
        ApplyView(e.DrawingSession);
        // Chỉ nét đang vẽ (eraser = màu giấy đè lên lớp committed bên dưới).
        // Không vẽ lại nét đã commit ở đây: highlighter sẽ bị chồng alpha 2 lần.
        if (_live is not null)
            DrawStroke(e.DrawingSession, _live);
        if (_inputTs != 0)
        {
            _latMs.Add(Stopwatch.GetElapsedTime(_inputTs).TotalMilliseconds);
            _inputTs = 0;
        }
    }

    /// <summary>Ma trận view: screen = board × scale + offset (khớp canvas 2D setTransform).</summary>
    private void ApplyView(CanvasDrawingSession s)
    {
        s.Transform = Matrix3x2.CreateScale((float)_scale, (float)_scale)
                    * Matrix3x2.CreateTranslation((float)_offsetX, (float)_offsetY);
    }

    private void DrawStrokes(CanvasDrawingSession s, IReadOnlyList<Stroke> strokes)
    {
        foreach (var st in strokes)
            DrawStroke(s, st);
    }

    private void DrawStroke(CanvasDrawingSession s, Stroke st)
    {
        if (st.Points.Count == 0) return;

        double thickness = st.Width;
        var brushColor = ParseColor(st.Color);
        if (st.Tool == InkTool.Highlighter)
        {
            thickness *= 4;
            brushColor = Color.FromArgb(0x59, brushColor.R, brushColor.G, brushColor.B);
        }
        else if (st.Tool == InkTool.Eraser)
        {
            thickness *= 2.5;
            brushColor = Paper; // overpaint nền giấy (MVP; composite destination-out ở P1)
        }

        var brush = new CanvasSolidColorBrush(s, brushColor);
        var style = new CanvasStrokeStyle
        {
            StartCap = CanvasCapStyle.Round,
            EndCap = CanvasCapStyle.Round,
            LineJoin = CanvasLineJoin.Round,
        };

        var pts = st.Points.Select(p => new Vector2((float)p.X, (float)p.Y)).ToList();

        // Áp lực bút: chỉ Pen và chỉ khi pressure thực sự thay đổi (chuột luôn 0.5 → nét đều).
        // Mỗi đoạn mid-point → mid-point là 1 bezier riêng với độ dày theo P của điểm điều khiển.
        if (st.Tool == InkTool.Pen && pts.Count >= 3 && st.Points.Any(p => Math.Abs(p.P - st.Points[0].P) > 0.05))
        {
            var from = pts[0];
            for (int i = 1; i < pts.Count; i++)
            {
                var to = i < pts.Count - 1 ? (pts[i] + pts[i + 1]) / 2 : pts[i];
                float w = (float)(thickness * PressureFactor(st.Points[i].P));
                using var seg = new CanvasPathBuilder(s);
                seg.BeginFigure(from);
                seg.AddQuadraticBezier(pts[i], to);
                seg.EndFigure(CanvasFigureLoop.Open);
                using var g = CanvasGeometry.CreatePath(seg);
                s.DrawGeometry(g, brush, w, style);
                from = to;
            }
            return;
        }

        switch (pts.Count)
        {
            case 1:
                s.DrawLine(pts[0], new Vector2(pts[0].X + 0.1f, pts[0].Y), brush, (float)thickness, style);
                break;
            case 2:
                s.DrawLine(pts[0], pts[1], brush, (float)thickness, style);
                break;
            default:
                // Nét mượt: quadratic mid-point smoothing (khớp engine JS ink.js).
                var path = new CanvasPathBuilder(s);
                path.BeginFigure(pts[0].X, pts[0].Y);
                for (int i = 1; i < pts.Count - 1; i++)
                {
                    float mx = (pts[i].X + pts[i + 1].X) / 2;
                    float my = (pts[i].Y + pts[i + 1].Y) / 2;
                    path.AddQuadraticBezier(pts[i], new Vector2(mx, my));
                }
                path.AddLine(pts[^1]);
                path.EndFigure(CanvasFigureLoop.Open);
                var geom = CanvasGeometry.CreatePath(path);
                s.DrawGeometry(geom, brush, (float)thickness, style);
                break;
        }
    }

    /// <summary>P 0.5 (chuột/mặc định) → ×1; P 0 → ×0.4; P 1 → ×1.6.</summary>
    private static double PressureFactor(double p) => 0.4 + 1.2 * Math.Clamp(p, 0, 1);

    private void MarkFrame()
    {
        // Win2D 1.4.0 coalesce tự động; Draw event render 2 lớp.
        // shortcut: committed vẽ lại toàn bộ nét mỗi lần commit/pan/zoom — cache CanvasRenderTarget khi board > vài nghìn nét làm pan giật.
        _committed.Invalidate();
        _overlay.Invalidate();
        _zoomLabel.Text = $"{_scale * 100:0}%";
    }

    // ---------------- Keyboard ----------------

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    // WinUI3 KeyRoutedEventArgs không có KeyModifiers (UWP-only) —
    // đọc trạng thái Ctrl/Shift global qua user32.
    private static bool CtrlDown() => (GetAsyncKeyState(0x11) & 0x8000) != 0;
    private static bool ShiftDown() => (GetAsyncKeyState(0x10) & 0x8000) != 0;

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Space:
                _spaceDown = true;
                e.Handled = true;
                break;
            case VirtualKey.E when CtrlDown():
                _ = ExportPng(); e.Handled = true; break;
            case VirtualKey.P:
                SetTool(InkTool.Pen); e.Handled = true; break;
            case VirtualKey.H:
                SetTool(InkTool.Highlighter); e.Handled = true; break;
            case VirtualKey.E:
                SetTool(InkTool.Eraser); e.Handled = true; break;
            case (VirtualKey)219: // [  (VK_OEM_4)
                SetWidth(_width - 1); e.Handled = true; break;
            case (VirtualKey)221: // ]  (VK_OEM_6)
                SetWidth(_width + 1); e.Handled = true; break;
            case VirtualKey.Z when CtrlDown():
                if (ShiftDown()) Redo(); else Undo(); // Ctrl+Shift+Z = redo (input-map §2)
                e.Handled = true; break;
            case VirtualKey.Y when CtrlDown():
                Redo();
                e.Handled = true; break;
            case VirtualKey.S when CtrlDown():
                _ = SaveNow(); e.Handled = true; break;
            case VirtualKey.Number1 when ShiftDown():
                ViewFit(); e.Handled = true; break;
            case VirtualKey.NumberPad1 when ShiftDown():
                ViewFit(); e.Handled = true; break;
            case VirtualKey.Number0 when ShiftDown():
                ViewReset(); e.Handled = true; break;
            case VirtualKey.NumberPad0 when ShiftDown():
                ViewReset(); e.Handled = true; break;
            case VirtualKey.F1:
                _saveState.Text = L.T("help");
                e.Handled = true; break;
        }
    }

    private void OnKeyUp(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Space) _spaceDown = false;
    }

    // ---------------- Lưu (local, autosave) ----------------

    private void ScheduleSave()
    {
        _saveState.Text = L.T("editing");
        // debounce: reset timer 1.5s (do not fire khi chưa gọi).
        _saveTimer.Change(TimeSpan.FromSeconds(1.5), System.Threading.Timeout.InfiniteTimeSpan);
    }

    private async Task SaveNow()
    {
        if (_board is null || _saveInFlight) return;
        _saveInFlight = true;
        try
        {
            _board.Strokes = _engine.Strokes.Select(StrokeJson.FromEngine).ToList();
            _board = _store.Save(_board, _revision);
            _revision = _board.Revision;
            _saveState.Text = L.T("saved", DateTime.Now.ToString("HH:mm:ss"));
        }
        catch (BoardConflictException ex)
        {
            // 2 nguồn cùng sửa: lấy bản nhiều nét hơn (khớp DESIGN §3).
            var cur = _store.Get(_board.Id);
            if (cur is not null && cur.Strokes.Count > _engine.Strokes.Count)
            {
                _board = cur;
                _revision = cur.Revision;
                _engine.Load(cur.Strokes.Select(x => x.ToEngine()).ToList());
                MarkFrame();
                _saveState.Text = L.T("reloaded");
            }
            else
            {
                _revision = ex.ServerRevision;
                _ = SaveNow(); // thử lại (bản của ta mới hơn)
                return;
            }
        }
        catch
        {
            _saveState.Text = L.T("saveErr");
        }
        finally
        {
            _saveInFlight = false;
        }
        await Task.CompletedTask;
    }

    private async Task Boot()
    {
        var list = _store.List();
        if (list.Count > 0)
        {
            var doc = _store.Get(list[0].Id);
            if (doc is not null)
            {
                _board = doc;
                _revision = doc.Revision;
            }
        }
        _board ??= _store.Create(L.T("newBoard", DateTime.Now.ToString("dd/MM/yyyy")));
        _revision = _board.Revision;
        _title.Text = _board.Name;
        _engine.Load(_board.Strokes.Select(x => x.ToEngine()).ToList());
        ViewFit();
        MarkFrame();
        await Task.CompletedTask;
    }

    /// <summary>
    /// Xuất PNG khung bao toàn bộ nét, nền giấy, 2× cho sắc nét khi chiếu.
    /// shortcut: lưu thẳng vào Pictures\WhiteBoardX (không hộp thoại Save As) — thêm FileSavePicker khi user cần chọn chỗ.
    /// </summary>
    private async Task ExportPng()
    {
        if (_engine.Strokes.Count == 0) { _saveState.Text = L.T("exportEmpty"); return; }
        try
        {
            var (x0, y0, x1, y1) = StrokeBounds();
            const double pad = 40; // > nửa nét dày nhất (highlighter 8×4/2)
            var device = _committed.Device;
            float scale = (float)Math.Min(2.0,
                device.MaximumBitmapSizeInPixels / Math.Max(x1 - x0 + 2 * pad, y1 - y0 + 2 * pad));
            float w = (float)(x1 - x0 + 2 * pad), h = (float)(y1 - y0 + 2 * pad);
            using var rt = new CanvasRenderTarget(device, w * scale, h * scale, 96);
            using (var ds = rt.CreateDrawingSession())
            {
                ds.Clear(Paper);
                ds.Transform = Matrix3x2.CreateTranslation((float)(pad - x0), (float)(pad - y0))
                             * Matrix3x2.CreateScale(scale);
                DrawStrokes(ds, _engine.Strokes);
            }
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "WhiteBoardX");
            Directory.CreateDirectory(dir);
            var safe = string.Concat((_board?.Name ?? "board").Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c));
            var file = Path.Combine(dir, $"{safe}-{DateTime.Now:yyyyMMdd-HHmmss}.png");
            await rt.SaveAsync(file, CanvasBitmapFileFormat.Png);
            _saveState.Text = L.T("exported", file);
        }
        catch
        {
            _saveState.Text = L.T("exportErr");
        }
    }

    private void ClearBoard()
    {
        if (_engine.Strokes.Count == 0) return;
        while (_engine.CanUndo) _engine.Undo();
        MarkFrame();
        ScheduleSave();
    }

    private static Color ParseColor(string hex)
    {
        if (hex is { Length: 7 } && hex[0] == '#')
        {
            try
            {
                return Color.FromArgb(
                    255,
                    (byte)Convert.ToInt32(hex.Substring(1, 2), 16),
                    (byte)Convert.ToInt32(hex.Substring(3, 2), 16),
                    (byte)Convert.ToInt32(hex.Substring(5, 2), 16));
            }
            catch { /* fall through */ }
        }
        return Color.FromArgb(255, 0x1F, 0x23, 0x28);
    }
}
