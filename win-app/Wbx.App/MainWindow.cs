using System.Diagnostics;
using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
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
/// WhiteBoardX — WinUI 3 (unpackaged, self-contained) PC app. UI code-only (không XAML),
/// theo "WhiteBoardX Design System" v0.1 (Claude Design):
///   - MainWindow.cs        lõi: input, render Win2D, lưu, mở/đổi bảng
///   - MainWindow.Chrome.cs topbar, chip lưu, thanh công cụ nổi, bảng màu/cỡ, menu Thêm, toast
///   - MainWindow.Panels.cs danh sách bảng, modal phím tắt, chế độ trình chiếu
///
/// Render ink: 2 lớp CanvasControl (Win2D 1.4.0) chồng nhau:
///   - committed: lưới chấm + toàn bộ nét đã commit (vẽ lại khi commit/undo/pan/zoom/load)
///   - overlay:   chỉ nét đang vẽ + vòng con trỏ (incremental → p95 thấp, DESIGN §5)
/// </summary>
public sealed partial class MainWindow : Window
{
    private readonly BoardStore _store;
    private readonly CanvasControl _committed;
    private readonly CanvasControl _overlay;

    // view: screen = board * scale + offset (DIP; Win2D tự nhân DPI).
    private double _scale = 1.0, _offsetX = 0.0, _offsetY = 0.0;

    /// <summary>Chế độ con trỏ, chỉ ở giao diện (không lưu vào nét): Draw dùng <see cref="_tool"/>.</summary>
    private enum Mode { Draw, Select, Hand, Laser }

    private Mode _mode = Mode.Draw;
    private InkTool _tool = InkTool.Pen;
    private string _color = "#1F2328";
    private double _width = 3;        // bút và bút dạ quang
    private double _eraserWidth = 8;  // tẩy giữ cỡ riêng
    private double ToolWidth
    {
        get => _tool == InkTool.Eraser ? _eraserWidth : _width;
        set { if (_tool == InkTool.Eraser) _eraserWidth = value; else _width = value; }
    }
    private Stroke? _live;
    private bool _penErase; // đầu tẩy hoặc nút thân bút đang tác dụng: tẩy tạm, công cụ đang chọn không đổi
    private bool _panning;
    private Point _panStart, _panStartOffset;
    private bool _spaceDown;
    private Point? _hover; // vị trí con trỏ trên canvas → vòng xem trước cỡ nét

    private BoardDocument? _board;
    private int _revision;
    private bool _saveInFlight, _dirty, _closed;
    private int _saveFailures;
    private readonly DispatcherQueueTimer _saveTimer;

    // Đo độ trễ ink: input → Draw callback của overlay (chưa gồm compositor/vsync).
    private long _inputTs;
    private readonly List<double> _latMs = new();

    public MainWindow(BoardStore store)
    {
        _store = store;
        Title = "WhiteBoardX";
        AppWindow.Resize(new SizeInt32(1280, 800));
        LimitWindowSize();

        _committed = new CanvasControl { IsHitTestVisible = false };
        _overlay = new CanvasControl { IsTabStop = true }; // WinUI3 không có Focusable (UWP)
        AutomationSetName(_overlay, "canvas");

        _saveTimer = Timer(TimeSpan.FromSeconds(1.5), SaveNow);
        Content = BuildUi();
        SetTool(_tool); // tô nút công cụ mặc định

        _overlay.PointerPressed += OnPointerPressed;
        _overlay.PointerMoved += OnPointerMoved;
        _overlay.PointerReleased += OnPointerReleased;
        _overlay.PointerCanceled += OnPointerCanceled;
        _overlay.PointerExited += (_, _) => { _hover = null; _overlay.Invalidate(); };
        _overlay.PointerWheelChanged += OnWheel;
        EnableImageDrop();
        _committed.Draw += OnCommittedDraw;
        _overlay.Draw += OnOverlayDraw;

        // Phím tắt ở root: sự kiện nổi bọt từ mọi nút đang focus (không chỉ canvas).
        ((UIElement)Content).KeyDown += OnKeyDown;
        ((UIElement)Content).KeyUp += (_, e) => { if (e.Key == VirtualKey.Space) _spaceDown = false; };

        // Đóng cửa sổ trong lúc autosave còn chờ (1.5 s) → lưu ngay, không mất nét.
        Closed += (_, _) =>
        {
            FlushSave();
            // Hàng đợi của luồng giao diện còn chạy tới khi app thoát: hẹn giờ, kết quả AI về lúc này không được chạm vào cửa sổ đã huỷ.
            _closed = true;
            _rec?.Cts.Cancel();
            _rec = null;
            CancelSolve();
            // Laser và vùng vẽ Win2D chạy theo nhịp màn hình: tự gỡ, không để chúng gọi vào cửa sổ đã huỷ.
            CompositionTarget.Rendering -= LaserTick;
            _committed.Draw -= OnCommittedDraw;
            _overlay.Draw -= OnOverlayDraw;
            foreach (var canvas in new[] { _committed, _overlay, _ghostMath }) canvas.RemoveFromVisualTree();
            _ai.Dispose();
        };

        ((FrameworkElement)Content).Loaded += (_, _) =>
        {
            _overlay.Focus(FocusState.Programmatic);
            Boot();
        };
    }

    /// <summary>Timer một lần trên UI thread (Window.DispatcherQueue = Microsoft.UI.Dispatching).</summary>
    private DispatcherQueueTimer Timer(TimeSpan interval, Action tick)
    {
        var t = DispatcherQueue.CreateTimer();
        t.Interval = interval;
        t.IsRepeating = false;
        t.Tick += (_, _) =>
        {
            t.Stop();
            if (_closed) return;
            try { tick(); }
            catch (Exception ex) { App.LogCrash(ex); throw; } // không qua Application.UnhandledException
        };
        return t;
    }

    private static void Restart(DispatcherQueueTimer t) { t.Stop(); t.Start(); }

    // ---------------- Pointer: vẽ + pan ----------------

    private static Point ToBoard(Point screen, double scale, double ox, double oy) =>
        new((screen.X - ox) / scale, (screen.Y - oy) / scale);

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        _overlay.Focus(FocusState.Pointer);
        if (CloseFlyouts(animate: true)) return; // chạm ra ngoài bảng màu/menu: chỉ đóng, không vẽ
        if (EditorOpen) return;     // đang sửa công thức: không vẽ, không mất chữ đang gõ

        var pt = e.GetCurrentPoint(_overlay);
        // Bút Wacom, Surface: chạm bằng đầu tẩy hoặc giữ nút thân bút (Windows báo như chuột phải) là tẩy.
        _penErase = PenErases(e, pt);
        bool pan = _spaceDown || !_penErase && pt.Properties.PointerUpdateKind == PointerUpdateKind.RightButtonPressed;
        if (pan)
        {
            StartPan(pt.Position, e.Pointer);
            return;
        }
        // WinUI3: IsLeftButtonPressed true cho chuột (nút trái), bút và touch khi chạm.
        if (!(pt.Properties.IsLeftButtonPressed || _penErase) || !pt.Properties.IsPrimary)
            return;
        if (_penErase && !_selecting)
        {
            EndResize(commit: true);
            EndGraphDrag(commit: true);
            ClearPick(); // vùng chọn giữ nét cũ, tẩy xong thì không còn đúng
            BeginInk(InkTool.Eraser, _eraserWidth, pt, e.Pointer);
            return;
        }
        EndResize(commit: true); // lần kéo trước mất sự kiện thả
        if (StartResize(pt.Position, e.Pointer)) return; // trước chế độ khám phá: nửa tay nắm nằm ngoài khung
        if (Exploring && !_selecting)
        {
            EndGraphDrag(commit: true); // lần kéo trước mất sự kiện thả
            if (StartGraphDrag(pt.Position, e.Pointer)) return;
            ExitExplore(); // chạm ra ngoài: chỉ thoát, không vẽ (như đóng menu)
            _selectedId = null;
            ClearPick();
            MarkFrame();
            return;
        }
        if (StartSolidTurn(pt.Position, e.Pointer)) return;
        var bp = ToBoard(pt.Position, _scale, _offsetX, _offsetY);
        if (_selecting)
        {
            _selStart = bp;
            _selRect = Rect2.FromCorners(bp.X, bp.Y, bp.X, bp.Y);
            _overlay.CapturePointer(e.Pointer);
            return;
        }
        if (_mode == Mode.Hand)
        {
            StartPan(pt.Position, e.Pointer);
            return;
        }
        if (_mode == Mode.Select)
        {
            SelectPress(bp);
            _overlay.CapturePointer(e.Pointer);
            return;
        }
        if (_mode == Mode.Laser)
        {
            _hover = pt.Position; // ngón tay không có hover
            _laserDown = true;
            LaserPoint(bp, start: true);
            _overlay.CapturePointer(e.Pointer);
            return;
        }
        BeginInk(_tool, ToolWidth, pt, e.Pointer);
    }

    private static bool PenErases(PointerRoutedEventArgs e, PointerPoint pt) =>
        e.Pointer.PointerDeviceType == PointerDeviceType.Pen && (pt.Properties.IsEraser || pt.Properties.IsBarrelButtonPressed);

    private void BeginInk(InkTool tool, double width, PointerPoint pt, Pointer pointer)
    {
        var bp = ToBoard(pt.Position, _scale, _offsetX, _offsetY);
        // Viết tiếp thì gợi ý tự ẩn (design); tẩy có thể xoá mực đang nhận diện nên hủy luôn.
        if (_rec is not null && (_rec.Latex is not null || tool == InkTool.Eraser)) DismissAi();
        _live = _engine.BeginStroke(null, tool, _color, width);
        _live.Points.Add(new InkPoint(bp.X, bp.Y, 0, pt.Properties.Pressure));
        _overlay.CapturePointer(pointer);
        MarkInput();
    }

    private void StartPan(Point screen, Pointer pointer)
    {
        _panning = true;
        _panStart = screen;
        _panStartOffset = new Point(_offsetX, _offsetY);
        _overlay.CapturePointer(pointer);
    }

    /// <summary>Con trỏ hệ thống theo chế độ; khung khoanh nhận diện luôn là chữ thập.</summary>
    private void UpdateCursor() => _canvasHost.SetCursor(
        _resize is not null || (_hover is { } over && OverResizeHandle(over)) ? InputSystemCursorShape.SizeNorthwestSoutheast
        : OverExplored() ? InputSystemCursorShape.SizeAll
        : _selecting || _mode == Mode.Draw ? InputSystemCursorShape.Cross
        : _mode == Mode.Hand ? InputSystemCursorShape.Hand
        : _dragInk is not null || HoverOnPick() ? InputSystemCursorShape.SizeAll
        : InputSystemCursorShape.Arrow);

    private bool OverExplored() => _hover is { } h && ExploreRect() is { } r && r.Contains(h);

    /// <summary>Nét đang vẽ chỉ ở overlay → không vẽ lại lớp committed mỗi lần di chuột.</summary>
    private void MarkInput()
    {
        if (_inputTs == 0) _inputTs = Stopwatch.GetTimestamp();
        // shortcut: tẩy đang quẹt vẽ lại cả lớp committed mỗi lần di chuột — chậm khi board > vài nghìn nét; cache lớp nét tĩnh khi cần.
        if (_live?.Tool == InkTool.Eraser) _committed.Invalidate();
        _overlay.Invalidate();
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        var pt = e.GetCurrentPoint(_overlay);
        _hover = pt.Position;
        if (_live is null) _penErase = PenErases(e, pt); // lơ lửng: vòng con trỏ báo trước là sẽ tẩy
        UpdateCursor();
        if (_panning)
        {
            _offsetX = _panStartOffset.X + (pt.Position.X - _panStart.X);
            _offsetY = _panStartOffset.Y + (pt.Position.Y - _panStart.Y);
            MarkFrame();
            return;
        }
        if (_resize is not null)
        {
            MoveResize(pt.Position);
            return;
        }
        if (_graphDrag is not null)
        {
            MoveGraphDrag(pt.Position);
            return;
        }
        if (_turnFrom is not null)
        {
            MoveSolidTurn(pt.Position);
            return;
        }
        if (_selStart is Point start)
        {
            var corner = ToBoard(pt.Position, _scale, _offsetX, _offsetY);
            _selRect = Rect2.FromCorners(start.X, start.Y, corner.X, corner.Y);
            _overlay.Invalidate();
            return;
        }
        if (_pickFrom is not null || _dragFrom is not null)
        {
            SelectMove(ToBoard(pt.Position, _scale, _offsetX, _offsetY));
            return;
        }
        if (_laserDown && !e.Pointer.IsInContact) _laserDown = false; // mất sự kiện thả
        if (_laserDown)
        {
            LaserPoint(ToBoard(pt.Position, _scale, _offsetX, _offsetY), start: false);
            return;
        }
        if (_live is null)
        {
            _overlay.Invalidate(); // chỉ dời vòng con trỏ
            return;
        }
        var bp = ToBoard(pt.Position, _scale, _offsetX, _offsetY);
        var last = _live.Points[^1];
        double dx = bp.X - last.X, dy = bp.Y - last.Y;
        if (dx * dx + dy * dy < 0.25) return; // bỏ điểm sát nhau (board units)
        _live.Points.Add(new InkPoint(bp.X, bp.Y, 0, pt.Properties.Pressure));
        MarkInput();
    }

    private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        _laserDown = false;
        if (_panning)
        {
            _panning = false;
            _overlay.ReleasePointerCapture(e.Pointer);
            return;
        }
        if (_resize is not null)
        {
            _overlay.ReleasePointerCapture(e.Pointer);
            EndResize(commit: true);
            return;
        }
        if (_graphDrag is not null)
        {
            _overlay.ReleasePointerCapture(e.Pointer);
            EndGraphDrag(commit: true);
            return;
        }
        if (_turnFrom is not null)
        {
            _overlay.ReleasePointerCapture(e.Pointer);
            EndSolidTurn(commit: true);
            return;
        }
        if (_selStart is not null)
        {
            EndSelectionDrag();
            return;
        }
        if (_pickFrom is not null || _dragFrom is not null)
        {
            SelectRelease();
            return;
        }
        FinishStroke();
    }

    private void OnPointerCanceled(object sender, PointerRoutedEventArgs e) => StopPointer();

    /// <summary>Bỏ mọi thao tác kéo đang dở, giữ lại nét đang vẽ.</summary>
    private void StopPointer()
    {
        _panning = _laserDown = false;
        _selStart = null;
        EndSolidTurn(commit: false);
        EndGraphDrag(commit: false);
        EndResize(commit: false);
        if (_pickFrom is not null || _dragFrom is not null)
        {
            CancelPickDrag();
            MarkFrame();
        }
        FinishStroke();
    }

    private void FinishStroke()
    {
        if (_live is null) return;
        var stroke = _live;
        _live = null;
        if (TappedObject(stroke) is { } tapped)
        {
            _engine.CancelStroke(); // chạm vào công thức = chọn nó, không để lại chấm mực
            RevealAt(tapped, stroke.Points[0].X, stroke.Points[0].Y);
            TapObject(tapped);
        }
        else
        {
            _selectedId = null;
            if (_engine.CommitStroke())
                ScheduleSave();
        }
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

    // PointerWheelChanged: delta ±120/tick, âm = cuộn xuống (khung nhìn đi xuống; giữ Ctrl: thu nhỏ tại con trỏ).
    private void OnWheel(object sender, PointerRoutedEventArgs e)
    {
        var pt = e.GetCurrentPoint(_overlay);
        int delta = pt.Properties.MouseWheelDelta;

        if (WheelGraph(pt.Position, delta, pt.Properties.IsHorizontalMouseWheel)) return;
        if (e.KeyModifiers.HasFlag(VirtualKeyModifiers.Control))
            ZoomAt(pt.Position, Math.Exp(delta * 0.0015));
        else if (pt.Properties.IsHorizontalMouseWheel)
            _offsetX -= delta;
        else
            _offsetY += delta;
        MarkFrame();
    }

    // ---------------- Pan/zoom ----------------

    private void ZoomAt(Point p, double factor)
    {
        double newScale = Math.Clamp(_scale * factor, 0.1, 8);
        double bx = (p.X - _offsetX) / _scale;
        double by = (p.Y - _offsetY) / _scale;
        _scale = newScale;
        _offsetX = p.X - bx * _scale;
        _offsetY = p.Y - by * _scale;
        MarkFrame();
    }

    /// <summary>Nút −/+ trên topbar: zoom quanh tâm canvas.</summary>
    private void ZoomBy(double factor) =>
        ZoomAt(new Point(_overlay.ActualWidth / 2, _overlay.ActualHeight / 2), factor);

    /// <summary>Khung bao nét và công thức; null nếu bảng trống.</summary>
    private Rect2? ContentBounds() => ContentBounds(_engine);

    private static Rect2? ContentBounds(InkEngine page)
    {
        var rects = page.Strokes.Where(s => s.Points.Count > 0).Select(Rect2.Of)
            .Concat(page.Objects.Select(BoardObjects.Bounds).OfType<Rect2>())
            .ToList();
        return rects.Count == 0 ? null : rects.Aggregate((a, b) => a.Union(b));
    }

    private void ViewFit()
    {
        if (ContentBounds() is not { } bounds) { ViewReset(); return; }
        var (x0, y0, x1, y1) = bounds;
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
        var s = e.DrawingSession;
        s.Clear(Tok.Paper);
        if (_board?.Ruled == true) DrawScreenRules(s, (float)_committed.ActualWidth, (float)_committed.ActualHeight);
        else DrawDotGrid(s, (float)_committed.ActualWidth, (float)_committed.ActualHeight);

        // Nét vẽ lên lớp trong suốt riêng: tẩy khoét lớp này (không tô màu giấy) → lưới chấm, dòng kẻ vẫn lộ ra.
        float w = (float)_committed.ActualWidth, h = (float)_committed.ActualHeight;
        if (w < 1 || h < 1) return;
        if (_inkLayer is null || _inkLayer.Device != _committed.Device || _inkLayer.Dpi != _committed.Dpi ||
            _inkLayer.Size.Width != w || _inkLayer.Size.Height != h)
        {
            _inkLayer?.Dispose();
            _inkLayer = new CanvasRenderTarget(_committed, w, h);
        }
        using (var ds = _inkLayer.CreateDrawingSession())
        {
            ds.Clear(Color.FromArgb(0, 0, 0, 0));
            ApplyView(ds);
            if (_dragInk is { } drag) // đang kéo vùng chọn: vẽ đúng như sau khi thả
            {
                DrawStrokes(ds, drag.Below);
                ApplyDrag(ds);
                DrawStrokes(ds, drag.Lifted);
            }
            else DrawStrokes(ds, _engine.Strokes);
            if (_live?.Tool == InkTool.Eraser) DrawStroke(ds, _live);
        }
        // Ảnh đề bài nằm dưới lớp mực: viết lên được, tẩy mực không khoét ảnh.
        ApplyView(s);
        if (_dragInk is not null && _pick is { } moving)
        {
            DrawImages(s, _engine.Objects.Where(o => !moving.ObjectIds.Contains(o.Id)));
            ApplyDrag(s);
            DrawImages(s, _engine.Objects.Where(o => moving.ObjectIds.Contains(o.Id)));
        }
        else DrawImages(s, _engine.Objects.Select(Shown));
        s.Transform = Matrix3x2.Identity;
        s.DrawImage(_inkLayer);
        // Công thức vẽ sau lớp nét: nét tẩy cũ không khoét vào nó.
        ApplyView(s);
        if (_dragInk is not null && _pick is { } pick)
        {
            DrawObjects(s, _engine.Objects.Where(o => !pick.ObjectIds.Contains(o.Id)).ToList());
            ApplyDrag(s);
            DrawObjects(s, _engine.Objects.Where(o => pick.ObjectIds.Contains(o.Id)).ToList());
        }
        else DrawObjects(s, _resize is null ? _engine.Objects : _engine.Objects.Select(Shown).ToList());
    }

    /// <summary>Dời (hoặc co giãn, khi kéo góc các nét) phần vẽ tiếp theo theo độ kéo vùng chọn (tọa độ board).</summary>
    private void ApplyDrag(CanvasDrawingSession s) =>
        s.Transform = (_resize is { } r ? Matrix3x2.CreateScale((float)r.Factor, new Vector2((float)r.Frame.X0, (float)r.Frame.Y0))
            : Matrix3x2.CreateTranslation((float)_dragBy.X, (float)_dragBy.Y)) * s.Transform;

    private CanvasRenderTarget? _inkLayer;

    /// <summary>Lưới chấm 24 DIP (design --paper-dot) đi theo pan/zoom; thưa dần khi thu nhỏ.</summary>
    private void DrawDotGrid(CanvasDrawingSession s, float w, float h)
    {
        double step = 24 * _scale;
        while (step < 12) step *= 2;
        float ox = (float)(((_offsetX % step) + step) % step);
        float oy = (float)(((_offsetY % step) + step) % step);
        for (float y = oy; y < h; y += (float)step)
            for (float x = ox; x < w; x += (float)step)
                s.FillCircle(x, y, 1.2f, Tok.PaperDot);
    }

    private const double RuleStep = 48;

    /// <summary>Dòng kẻ ngang đi theo pan/zoom, thưa dần khi thu nhỏ; nét luôn 1 DIP.</summary>
    private void DrawScreenRules(CanvasDrawingSession s, float w, float h)
    {
        double step = RuleStep * _scale;
        while (step < 24) step *= 2;
        for (double y = ((_offsetY % step) + step) % step; y < h; y += step)
            s.DrawLine(0, (float)y, w, (float)y, Tok.PaperRule, 1);
    }

    private void OnOverlayDraw(object sender, CanvasDrawEventArgs e)
    {
        var s = e.DrawingSession;
        s.Clear(Color.FromArgb(0, 0, 0, 0));
        ApplyView(s);
        // Chỉ nét đang vẽ (tẩy đang quẹt vẽ ở lớp committed để khoét lớp nét).
        // Không vẽ lại nét đã commit ở đây: bút dạ quang sẽ bị chồng alpha 2 lần.
        if (_live is not null && _live.Tool != InkTool.Eraser)
            DrawStroke(s, _live);
        DrawAiMarks(s);
        DrawSolidHandle(s);
        DrawResizeHandle(s);
        DrawLaser(s);
        if (_hover is Point h && !_panning && !_selecting && (_mode == Mode.Draw || _penErase) && !OverExplored() && !OverResizeHandle(h))
            DrawCursorRing(s, h);
        if (_inputTs != 0)
        {
            _latMs.Add(Stopwatch.GetElapsedTime(_inputTs).TotalMilliseconds);
            _inputTs = 0;
        }
    }

    /// <summary>Con trỏ bút = vòng tròn đúng đường kính nét, màu đang chọn; tẩy: nét đứt (design §00, §01).</summary>
    private void DrawCursorRing(CanvasDrawingSession s, Point h)
    {
        s.Transform = Matrix3x2.Identity;
        bool erase = _penErase || _tool == InkTool.Eraser;
        float r = (float)Math.Max(3, InkTools.Thickness(erase ? InkTool.Eraser : _tool, erase ? _eraserWidth : _width) * _scale / 2);
        var c = new Vector2((float)h.X, (float)h.Y);
        s.DrawCircle(c, r + 1.25f, Colors.White, 1f);
        if (erase)
            s.DrawCircle(c, r, Tok.C(0xFF5B6570), 1.5f, new CanvasStrokeStyle { DashStyle = CanvasDashStyle.Dash });
        else
            s.DrawCircle(c, r, Ui.ParseHex(_color), 1.5f);
    }

    /// <summary>Ma trận view: screen = board × scale + offset (khớp canvas 2D setTransform).</summary>
    private void ApplyView(CanvasDrawingSession s)
    {
        s.Transform = Matrix3x2.CreateScale((float)_scale, (float)_scale)
                    * Matrix3x2.CreateTranslation((float)_offsetX, (float)_offsetY);
    }

    /// <summary>eraseWith null: tẩy khoét thành trong suốt (lớp nét trên lưới); có màu → tô màu nền (ảnh nền đặc).</summary>
    private void DrawStrokes(CanvasDrawingSession s, IReadOnlyList<Stroke> strokes, Color? eraseWith = null)
    {
        foreach (var st in strokes)
            DrawStroke(s, st, eraseWith);
    }

    private void DrawStroke(CanvasDrawingSession s, Stroke st, Color? eraseWith = null)
    {
        if (st.Points.Count == 0) return;
        var blend = s.Blend;
        if (st.Tool == InkTool.Eraser && eraseWith is null) s.Blend = CanvasBlend.Copy;
        try { DrawStrokeCore(s, st, eraseWith); }
        finally { s.Blend = blend; }
    }

    private void DrawStrokeCore(CanvasDrawingSession s, Stroke st, Color? eraseWith)
    {
        double thickness = InkTools.Thickness(st.Tool, st.Width);
        var brushColor = Ui.ParseHex(st.Color);
        if (st.Tool == InkTool.Highlighter)
            brushColor = Color.FromArgb(0x59, brushColor.R, brushColor.G, brushColor.B); // alpha 35%
        else if (st.Tool == InkTool.Eraser)
            brushColor = eraseWith ?? Color.FromArgb(0, 0, 0, 0);

        var brush = new CanvasSolidColorBrush(s, brushColor);
        var style = new CanvasStrokeStyle
        {
            StartCap = CanvasCapStyle.Round,
            EndCap = CanvasCapStyle.Round,
            LineJoin = CanvasLineJoin.Round,
        };

        var pts = st.Points.Select(p => new Vector2((float)p.X, (float)p.Y)).ToList();

        // Áp lực bút: chỉ Pen và chỉ khi pressure thực sự thay đổi (InkTools.HasPressure).
        // Mỗi đoạn mid-point → mid-point là 1 bezier riêng với độ dày theo P của điểm điều khiển.
        if (InkTools.HasPressure(st))
        {
            var from = pts[0];
            for (int i = 1; i < pts.Count; i++)
            {
                var to = i < pts.Count - 1 ? (pts[i] + pts[i + 1]) / 2 : pts[i];
                float w = (float)(thickness * InkTools.PressureFactor(st.Points[i].P));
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

    private void MarkFrame()
    {
        if (_closed) return; // phép tính vừa huỷ khi đóng cửa sổ
        // shortcut: committed vẽ lại toàn bộ nét mỗi lần commit/pan/zoom — cache CanvasRenderTarget khi board > vài nghìn nét làm pan giật.
        _committed.Invalidate();
        _overlay.Invalidate();
        UpdateChromeState();
        UpdateEmptyHint();
        RenderObjectBar();
        PositionAiLayer();
    }

    // ---------------- Lệnh ----------------

    // Nội dung bảng đổi thì nhận diện đang dở không còn đúng với nét → bỏ.
    private void Undo() { EndResize(commit: false); CommitGraph(); DismissAi(); ClearPick(); if (_engine.Undo()) ScheduleSave(); MarkFrame(); }
    private void Redo() { EndResize(commit: false); CommitGraph(); DismissAi(); ClearPick(); if (_engine.Redo()) ScheduleSave(); MarkFrame(); }

    private void ClearBoard()
    {
        DismissAi();
        ClearPick();
        if (!_engine.ClearAll()) return;
        MarkFrame();
        ScheduleSave();
        // Không hỏi trước (lệnh hoàn tác được), nhưng phải cho thấy cách lấy lại: một chạm nhầm không mất cả tiết dạy.
        ShowToast(L.T("cleared"), ToastKind.Info, L.T("undoAction"), Undo, TimeSpan.FromSeconds(8));
    }

    // ---------------- Keyboard ----------------

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    // WinUI3 KeyRoutedEventArgs không có KeyModifiers — đọc Ctrl/Shift qua user32.
    private static bool CtrlDown() => (GetAsyncKeyState(0x11) & 0x8000) != 0;
    private static bool ShiftDown() => (GetAsyncKeyState(0x10) & 0x8000) != 0;

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        // Đang gõ (tìm/đổi tên bảng): chỉ Esc thuộc về app; chữ cái thuộc về ô nhập.
        if (FocusManager.GetFocusedElement(Content.XamlRoot) is TextBox && e.Key != VirtualKey.Escape)
            return;
        // Thẻ sửa/dựng hình đang mở: phím thuộc về thẻ (ô chọn điểm không được kích hoạt S, G, K…), trừ Esc.
        if (EditorOpen && e.Key != VirtualKey.Escape) return;
        // Modal phím tắt đang mở: chỉ Esc / F1 / ? (không đổi công cụ phía sau lớp mờ).
        if (_modalLayer.Visibility == Visibility.Visible &&
            e.Key is not (VirtualKey.Escape or VirtualKey.F1 or (VirtualKey)191))
            return;

        bool ctrl = CtrlDown(), shift = ShiftDown();
        e.Handled = true;
        switch (e.Key)
        {
            case VirtualKey.Escape: HandleEscape(); break;
            case VirtualKey.F1:
            case (VirtualKey)191 when shift: ToggleShortcuts(); break; // ?  (VK_OEM_2)
            case VirtualKey.Space: _spaceDown = true; e.Handled = false; break;

            case VirtualKey.Z when ctrl: if (shift) Redo(); else Undo(); break; // Ctrl+Shift+Z = redo
            case VirtualKey.Y when ctrl: Redo(); break;
            case VirtualKey.S when ctrl: SaveNow(); break;
            case VirtualKey.E when ctrl: ExportPng(); break;
            case VirtualKey.P when ctrl: ExportPdf(); break;
            case VirtualKey.C when ctrl: CopySelection(); break;
            case VirtualKey.D when ctrl: DuplicateSelection(); break;
            case VirtualKey.N when ctrl: NewBoard(); break;
            case VirtualKey.PageUp: CloseFlyouts(); GoToPage(PageIndex - 1); break;
            case VirtualKey.PageDown: CloseFlyouts(); GoToPage(PageIndex + 1); break;
            case VirtualKey.B when ctrl: ToggleSidebar(); break;

            case VirtualKey.V when !ctrl: SetMode(Mode.Select); break;
            case VirtualKey.Q when !ctrl: SetMode(Mode.Hand); break;
            case VirtualKey.L when !ctrl: SetMode(Mode.Laser); break;
            case VirtualKey.D when !ctrl: ToggleCover(); break;
            case VirtualKey.N when !ctrl: ToggleSnap(); break;
            case VirtualKey.P when !ctrl: SetTool(InkTool.Pen); break;
            case VirtualKey.H when !ctrl: SetTool(InkTool.Highlighter); break;
            case VirtualKey.E when !ctrl: SetTool(InkTool.Eraser); break;
            case VirtualKey.M when !ctrl: ToggleStyleFlyout(); break;
            case (VirtualKey)219: StepWidth(-1); break; // [  (VK_OEM_4)
            case (VirtualKey)221: StepWidth(+1); break; // ]  (VK_OEM_6)
            case (VirtualKey)187 or VirtualKey.Add when ctrl: StepWidth(+1); break;      // Ctrl + (VK_OEM_PLUS / numpad)
            case (VirtualKey)189 or VirtualKey.Subtract when ctrl: StepWidth(-1); break; // Ctrl − (VK_OEM_MINUS / numpad)
            case VirtualKey.F when !ctrl: TogglePresentation(); break;
            case VirtualKey.R when !ctrl: ToggleRecognize(); break;
            case VirtualKey.T when !ctrl: TypeFormula(); break;
            case VirtualKey.X when !ctrl: AddText(); break;
            case VirtualKey.V when ctrl: PasteFromClipboard(); break;
            case VirtualKey.Enter when _rec?.Latex is not null && !EditorOpen: AcceptRecognition(); break;
            case VirtualKey.Delete when (_pick is not null || _selectedId is not null) && _sidebar.Visibility != Visibility.Visible:
                DeleteSelected();
                break;
            case VirtualKey.S when !ctrl: if (shift) StepsSelected(); else SolveSelected(); break;
            case VirtualKey.G when !ctrl: GraphSelected(); break;
            case VirtualKey.B when !ctrl: TableSelected(); break;
            case VirtualKey.K when !ctrl: OpenSolidMenu(); break;
            case VirtualKey.Left or VirtualKey.Up when shift && ResizeCorner() is not null: ResizeSelected(1 / ResizeStep); break;
            case VirtualKey.Right or VirtualKey.Down when shift && ResizeCorner() is not null: ResizeSelected(ResizeStep); break;
            case VirtualKey.Left when Exploring: PanGraph(0.1, 0); break;
            case VirtualKey.Right when Exploring: PanGraph(-0.1, 0); break;
            case VirtualKey.Up when Exploring: PanGraph(0, 0.1); break;
            case VirtualKey.Down when Exploring: PanGraph(0, -0.1); break;
            case VirtualKey.Left when SelectedSolid() is not null: RotateSelected(-SolidStep, 0); break;
            case VirtualKey.Right when SelectedSolid() is not null: RotateSelected(SolidStep, 0); break;
            case VirtualKey.Up when SelectedSolid() is not null: RotateSelected(0, -SolidStep); break;
            case VirtualKey.Down when SelectedSolid() is not null: RotateSelected(0, SolidStep); break;

            case VirtualKey.Number1 or VirtualKey.NumberPad1 when shift: ViewFit(); break;
            case VirtualKey.Number0 or VirtualKey.NumberPad0 when shift: ViewReset(); break;
            default: e.Handled = false; break;
        }
    }

    /// <summary>Esc đóng lớp trên cùng: modal → bảng màu/menu → nhận diện → đổi tên/xoá → danh sách bảng → trình chiếu.</summary>
    private void HandleEscape()
    {
        if (CloseShortcuts()) return;
        if (CloseFlyouts(toTrigger: true)) return;
        if (_resize is not null) { EndResize(commit: false); return; }
        if (Exploring) { ExitExplore(); return; } // Esc lần nữa mới bỏ chọn
        if (CloseAi()) return;
        if (CancelListEdit()) return;
        if (CloseSidebar()) return;
        if (_presenting) TogglePresentation();
    }

    // ---------------- Lưu (local, autosave) ----------------

    private void ScheduleSave()
    {
        _dirty = true;
        SetSaveState(SaveState.Editing);
        // Bảng đổi sau khi xoá nội dung: nút Hoàn tác của toast giờ sẽ gỡ thay đổi mới, không phải lệnh xoá.
        if (_toastKind == ToastKind.Info && _toastText.Text == L.T("cleared")) HideToast();
        if (_toastKind == ToastKind.Ok && _undoPdf is not null && _toastHandler == _undoPdf) HideToast(); // đã viết lên trang vừa nhập
        Restart(_saveTimer); // debounce 1.5 s sau nét cuối
    }

    private void FlushSave()
    {
        CommitGraph();
        if (_dirty) SaveNow();
    }

    private void SaveNow()
    {
        if (_board is null || _saveInFlight) return;
        _saveTimer.Stop();
        _saveInFlight = true;
        bool retryConflict = false;
        try
        {
            _board.WritePages(PagesToSave());
            _board = _store.Save(_board, _revision);
            _revision = _board.Revision;
            _dirty = false;
            _saveFailures = 0;
            SetSaveState(SaveState.Saved);
            if (_toastKind == ToastKind.Error) HideToast();
        }
        catch (BoardConflictException ex)
        {
            // 2 nguồn cùng sửa: lấy bản nhiều nội dung hơn (DESIGN §3).
            var cur = _store.Get(_board.Id);
            if (cur is not null && cur.ReadPages().Sum(p => LatexObject.ContentWeight(p.Strokes.Count, p.Objects))
                > _pages.Sum(p => LatexObject.ContentWeight(p.Engine.Strokes.Count, p.Engine.Objects)))
            {
                LoadBoard(cur, fit: false);
                SetSaveState(SaveState.Reloaded);
                ShowToast(L.T("reloaded"), ToastKind.Info, duration: TimeSpan.FromSeconds(6));
            }
            else if (++_saveFailures < 3)
            {
                _revision = ex.ServerRevision; // bản của ta mới hơn → ghi đè
                retryConflict = true;
            }
            else SaveFailed();
        }
        catch
        {
            // Design: tự thử lại 3 lần trước khi báo lỗi.
            if (++_saveFailures < 3) _saveTimer.Start();
            else SaveFailed();
        }
        finally
        {
            _saveInFlight = false;
        }
        if (retryConflict) SaveNow();
    }

    private void SaveFailed()
    {
        SetSaveState(SaveState.Error);
        ShowToast(L.T("saveErr"), ToastKind.Error, L.T("retry"), () => { _saveFailures = 0; SaveNow(); });
    }

    // ---------------- Mở / đổi bảng ----------------

    private void Boot()
    {
        var list = _store.List();
        var doc = list.Count > 0 ? _store.Get(list[0].Id) : null;
        LoadBoard(doc ?? _store.Create(L.T("newBoard", DateTime.Now.ToString("dd/MM/yyyy")), Prefs.Current.Ruled), fit: true);
        WakeToolbar();
    }

    private void LoadBoard(BoardDocument doc, bool fit)
    {
        _board = doc;
        _revision = doc.Revision;
        _dirty = false;
        _saveFailures = 0;
        _live = null;
        DismissAi();
        CancelSolve();
        ClearPick();
        ForgetImages();
        _revealed.Clear();
        _selectedId = null;
        _title.Text = doc.Name;
        if (_toastKind is ToastKind.Info or ToastKind.Ok) HideToast(); // nút Hoàn tác ở đó thuộc về bảng cũ
        LoadPages(doc, fit ? 0 : PageIndex);
        SetSaveState(SaveState.Saved);
        if (fit) ViewFit();
        MarkFrame();
    }

    private void OpenBoard(string id)
    {
        if (_board?.Id == id) { CloseSidebar(animate: true); return; }
        FlushSave();
        var doc = _store.Get(id);
        if (doc is null) { RenderBoardList(); return; }
        LoadBoard(doc, fit: true);
        CloseSidebar(animate: true);
    }

    private void NewBoard()
    {
        FlushSave();
        LoadBoard(_store.Create(L.T("newBoard", DateTime.Now.ToString("dd/MM/yyyy HH:mm")), Prefs.Current.Ruled), fit: true);
        if (_sidebar.Visibility == Visibility.Visible) RenderBoardList();
    }

    // ---------------- Xuất PNG ----------------

    /// <summary>Ảnh của một vùng board trên nền đặc (nét tẩy tô màu nền). Chỉ PNG, PDF kẻ dòng (<paramref name="ruled"/>): dòng kẻ làm sai nhận diện.
    /// <paramref name="content"/>: chỉ vẽ nét và vật trong vùng này, dòng kẻ vẫn phủ hết ảnh.</summary>
    private CanvasRenderTarget RenderToImage(IReadOnlyList<Stroke> strokes, IReadOnlyList<ObjectJson> objects,
        Rect2 bounds, double pad, double maxScale, Color background, bool ruled = false, Rect2? content = null)
    {
        var area = bounds.Inflate(pad);
        var device = _committed.Device;
        float scale = (float)Math.Min(maxScale, device.MaximumBitmapSizeInPixels / Math.Max(area.Width, area.Height));
        var image = new CanvasRenderTarget(device, (float)area.Width * scale, (float)area.Height * scale, 96);
        using var ds = image.CreateDrawingSession();
        ds.Clear(background);
        ds.Transform = Matrix3x2.CreateTranslation((float)-area.X0, (float)-area.Y0) * Matrix3x2.CreateScale(scale);
        if (ruled)
            for (double y = Math.Ceiling(area.Y0 / RuleStep) * RuleStep; y < area.Y1; y += RuleStep)
                ds.DrawLine((float)area.X0, (float)y, (float)area.X1, (float)y, Tok.PaperRule, 1);
        using var clip = content is { } c ? ds.CreateLayer(1, new Rect(c.X0, c.Y0, c.Width, c.Height)) : null;
        if (ruled || objects.Any(o => o.Type == ImageObject.Type))
        {
            // Có ảnh, dòng kẻ dưới mực: nét tẩy phải khoét mực như trên màn hình, không tô màu nền lên chúng.
            DrawImages(ds, objects);
            using var ink = new CanvasRenderTarget(device, (float)image.Size.Width, (float)image.Size.Height, 96);
            using (var layer = ink.CreateDrawingSession())
            {
                layer.Clear(Color.FromArgb(0, 0, 0, 0));
                layer.Transform = ds.Transform;
                DrawStrokes(layer, strokes);
            }
            var view = ds.Transform;
            ds.Transform = Matrix3x2.Identity;
            ds.DrawImage(ink);
            ds.Transform = view;
        }
        else DrawStrokes(ds, strokes, eraseWith: background);
        DrawObjects(ds, objects);
        return image;
    }

    /// <summary>
    /// Xuất PNG khung bao toàn bộ nét và công thức của trang đang mở, nền giấy, 2× cho sắc nét khi chiếu.
    /// shortcut: lưu thẳng vào Pictures\WhiteBoardX (không hộp thoại Save As) — thêm FileSavePicker khi user cần chọn chỗ.
    /// </summary>
    private async void ExportPng()
    {
        if (ContentBounds() is not { } bounds) { ShowToast(L.T("exportEmpty"), ToastKind.Info, duration: TimeSpan.FromSeconds(4)); return; }
        try
        {
            var (strokes, objects, ruled) = (_engine.Strokes.ToArray(), _engine.Objects.ToArray(), _board?.Ruled == true); // có thể sang trang khác trong lúc chờ ảnh
            using var images = await WaitForImages(objects);
            // > nửa nét dày nhất (cỡ tới 48 → dạ quang 192)
            double pad = Math.Max(40,
                strokes.Select(st => InkTools.Thickness(st.Tool, st.Width)).DefaultIfEmpty(0).Max() / 2 + 4);
            using var rt = RenderToImage(strokes, objects, bounds, pad, 2.0, Tok.Paper, ruled);
            var file = ExportPath("png");
            await rt.SaveAsync(file, CanvasBitmapFileFormat.Png);
            ShowToast(L.T("exported"), ToastKind.Ok, L.T("openFolder"), () => ShowInFolder(file), TimeSpan.FromSeconds(4));
        }
        catch
        {
            ShowToast(L.T("exportErr"), ToastKind.Error, L.T("retry"), ExportPng, TimeSpan.FromSeconds(10));
        }
    }

    private static void AutomationSetName(UIElement e, string key) =>
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(e, L.T(key));
}

/// <summary>Grid chứa canvas: giữ con trỏ hệ thống của vùng vẽ (vòng cỡ nét vẽ ở overlay).</summary>
internal sealed partial class CanvasHost : Grid
{
    private InputSystemCursorShape? _shape;

    public CanvasHost() => SetCursor(InputSystemCursorShape.Cross);

    public void SetCursor(InputSystemCursorShape shape)
    {
        if (_shape == shape) return;
        _shape = shape;
        ProtectedCursor = InputSystemCursor.Create(shape);
    }
}
