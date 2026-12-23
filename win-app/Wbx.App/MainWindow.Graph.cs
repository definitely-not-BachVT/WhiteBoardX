using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using WbxEngine.Ai;
using WbxEngine.Board;
using WbxEngine.Graph;
using WbxEngine.Ink;
using Windows.Foundation;
using VirtualKey = Windows.System.VirtualKey;

namespace Wbx.App;

/// <summary>
/// Đồ thị của công thức (phím G): dữ liệu từ dịch vụ, thành khối graph2d riêng (kéo đi độc lập), vẽ bởi
/// <see cref="GraphRenderer"/>. Thanh kéo tham số vẽ lại ngay bằng C#; dừng kéo 0,4 s mới ghi vào board (một bước
/// hoàn tác, một lần lưu).
/// </summary>
public sealed partial class MainWindow
{
    private const double GraphMinHeight = 240, GraphAspect = 1.5;
    private DispatcherQueueTimer? _paramTimer;
    private Action? _paramTyped; // ô số tham số đang gõ dở; CommitGraph nhận số này trước khi ghi
    private Action? _showParams; // đưa thanh kéo và ô số về giá trị hiện tại (sau Ctrl+Z, sau khi gõ)
    private string? _paramId; // khối đồ thị có giá trị tham số hoặc khung nhìn đang chờ ghi
    private string? _explore;  // khối đồ thị đang ở chế độ di chuyển trong khung
    private (Point From, Rect2 View)? _graphDrag;
    private Size _graphBarSize; // cỡ thanh nổi khi hiện đủ nút
    private bool _graphTools;   // người dùng đang mở đủ nút dù thanh che đồ thị

    private bool Exploring => _explore is not null && _explore == _selectedId && _dragInk is null;

    /// <summary>Khung đồ thị trên màn hình khi đang di chuyển trong khung.</summary>
    private Rect? ExploreRect() => Exploring && SelectedGraph() is { } p ? ToScreen(GraphObject.Bounds(p)) : null;

    private void EnterExplore()
    {
        _explore = _selectedId;
        _lastTapId = null;
        _overlay.Focus(FocusState.Programmatic); // phím mũi tên, Esc
        ShowToast(L.T("exploreHint"), ToastKind.Info);
        MarkFrame();
    }

    private void ExitExplore()
    {
        EndGraphDrag(commit: true);
        CommitGraph();
        _explore = null;
        _overlay.Focus(FocusState.Programmatic); // nút "Xong" bị dựng lại, không để mất focus
        MarkFrame();
    }

    /// <summary>Khung nhìn đang hiện của khối đang chọn (kể cả phần chưa ghi).</summary>
    private Rect2? CurrentView() =>
        _selectedId is { } id && SelectedGraph() is { } p ? GraphRenderer.PlotFor(id, p)?.View : null;

    private void PreviewView(Rect2 v)
    {
        if (_selectedId is not { } id) return;
        Pend(id);
        GraphRenderer.PreviewView[id] = [v.X0, v.Y0, v.X1, v.Y1];
        _committed.Invalidate();
    }

    /// <summary>Lăn, bấm nút, phím mũi tên liên tiếp gộp thành một lần ghi (một bước hoàn tác).</summary>
    private void CommitGraphSoon()
    {
        _paramTimer ??= Timer(TimeSpan.FromMilliseconds(400), WriteGraph);
        Restart(_paramTimer);
    }

    private void Pend(string id)
    {
        if (_paramId is { } other && other != id) CommitGraph(); // khối khác còn giá trị chưa ghi
        _paramId = id;
    }

    private void ZoomGraph(double factor, double fx = 0.5, double fy = 0.5)
    {
        if (CurrentView() is not { } v) return;
        PreviewView(GraphPlot.Zoomed(v, factor, fx, fy));
        CommitGraphSoon();
    }

    private void PanGraph(double fx, double fy)
    {
        if (CurrentView() is not { } v) return;
        PreviewView(GraphPlot.Panned(v, fx, fy));
        CommitGraphSoon();
    }

    /// <summary>Khung tự chọn theo giá trị tham số hiện tại, như lúc mới vẽ.</summary>
    private void ResetGraphView()
    {
        CommitGraph();
        if (SelectedGraph() is not { } p) return;
        p.Graph.View = null;
        if (GraphPlot.Build(p.Graph, p.Width / p.Height) is not { } plot) return;
        PreviewView(plot.View);
        CommitGraph();
    }

    private bool StartGraphDrag(Point screen, Pointer pointer)
    {
        if (ExploreRect() is not { } r || !r.Contains(screen)) return false;
        CommitGraph(); // ghi phần còn chờ: mỗi lần kéo là một bước hoàn tác riêng, huỷ kéo không mất phần trước
        if (CurrentView() is not { } v) return false;
        _graphDrag = (screen, v);
        _overlay.CapturePointer(pointer);
        return true;
    }

    private void MoveGraphDrag(Point screen)
    {
        if (_graphDrag is not { } drag || ExploreRect() is not { } r) return;
        PreviewView(GraphPlot.Panned(drag.View, (screen.X - drag.From.X) / r.Width, (screen.Y - drag.From.Y) / r.Height));
    }

    /// <summary>Thả tay: ghi khung nhìn một lần; bị huỷ thì trả về chỗ cũ.</summary>
    private void EndGraphDrag(bool commit)
    {
        if (_graphDrag is null) return;
        _graphDrag = null;
        if (!commit && _paramId is { } id) GraphRenderer.PreviewView.Remove(id);
        CommitGraph();
        MarkFrame();
    }

    /// <summary>Lăn trong khung đang khám phá: phóng quanh con trỏ; lăn ngang: dời. false = để bảng cuộn như thường.</summary>
    private bool WheelGraph(Point screen, int delta, bool horizontal)
    {
        if (ExploreRect() is not { } r || !r.Contains(screen)) return false;
        if (_graphDrag is not null) return true;
        if (horizontal) PanGraph(-delta / r.Width, 0);
        else ZoomGraph(Math.Exp(delta * 0.0015), (screen.X - r.X) / r.Width, (screen.Y - r.Y) / r.Height);
        return true;
    }

    private GraphProps? SelectedGraph() => SelectedObject() is { } obj ? GraphObject.Read(obj) : null;

    /// <summary>
    /// Đồ thị của công thức <paramref name="id"/>: cập nhật khối đã vẽ từ công thức này (giữ chỗ, cỡ và giá trị tham
    /// số) hoặc tạo khối mới bên phải cả khối công thức; một bước hoàn tác. Khối đồ thị được chọn để hiện thanh kéo.
    /// </summary>
    private void ApplyGraph(string id, LatexProps p, AiReply reply)
    {
        CommitGraph(); // giá trị tham số đang chờ ghi cũng được giữ
        var data = new GraphData { Curves = reply.Curves ?? [], Params = reply.Params ?? [], Points = reply.Points ?? [], Cross = reply.Cross };
        if (GraphEdit.Rows(data) == 1) data.Names = [p.Latex];
        var existing = _engine.Objects.FirstOrDefault(o => GraphObject.Read(o)?.SourceId == id);
        var old = existing is null ? null : GraphObject.Read(existing);
        bool empty = data.Curves.Count == 0;
        if (old is not null) data = GraphEdit.Redraw(old.Graph, data); // giữ giá trị đã kéo và các phần đã thêm
        if (empty || GraphPlot.Build(data, GraphAspect) is not { } plot) { ShowSolveError(null, AiOp.Graph); return; }
        var v = plot.View;
        data.View = [v.X0, v.Y0, v.X1, v.Y1];
        GraphProps graph;
        if (existing is not null && old is not null)
        {
            (graph = old).Graph = data;
            if (!_engine.UpdateObject(GraphObject.Create(existing.Id, graph))) return;
        }
        else
        {
            double height = Math.Max(GraphMinHeight, 2 * p.Height);
            graph = new GraphProps
            {
                Graph = data, X = LatexObject.Bounds(p).X1 + LatexObject.GraphGap, Y = p.Y,
                Width = height * GraphAspect, Height = height, SourceId = id,
            };
            existing = GraphObject.Create(Guid.NewGuid().ToString("n"), graph);
            if (!_engine.AddObject(existing)) return;
        }
        ClearPick();
        _selectedId = existing.Id;
        if (_mode == Mode.Select) _pick = HitAt(new Point(graph.X + graph.Width / 2, graph.Y + graph.Height / 2));
        ScheduleSave();
        MarkFrame();
    }

    /// <summary>
    /// Ghi công thức <paramref name="id"/> (kết quả, bảng biến thiên, sửa tay có thể làm khung lớn ra): đồ thị của chính
    /// công thức này mà bị đè thì đẩy sang phải; khung lớn xuống đè nét hay object bên dưới thì dời chúng xuống như chèn
    /// dòng. Tất cả cùng một bước hoàn tác. false nếu công thức không còn.
    /// </summary>
    private bool UpdateFormula(string id, LatexProps p)
    {
        var bounds = LatexObject.Bounds(p);
        var changed = new List<ObjectJson> { LatexObject.Create(id, p) };
        foreach (var obj in _engine.Objects)
            if (GraphObject.Read(obj) is { } g && g.SourceId == id && GraphObject.Bounds(g).Intersects(bounds))
            {
                g.X = bounds.X1 + LatexObject.GraphGap;
                changed.Add(GraphObject.Create(obj.Id, g));
            }
        List<Stroke> strokes = [];
        if (_engine.Objects.FirstOrDefault(o => o.Id == id) is { } old && BoardObjects.Bounds(old) is { } before)
        {
            var skip = changed.Select(o => o.Id).ToHashSet();
            (strokes, var pushed) = BoardObjects.MakeRoom(before, bounds,
                _engine.StrokeInProgress ? _engine.Strokes.SkipLast(1) : _engine.Strokes, _engine.Objects, skip); // nét dở luôn ở cuối
            changed.AddRange(pushed);
        }
        return _engine.UpdateObjects(changed, strokes);
    }

    /// <summary>Thanh nổi của khối đồ thị: thanh kéo tham số (nếu có) và nút Xoá; trình đọc màn hình đọc các giao điểm.</summary>
    private void RenderGraphBar(GraphProps p)
    {
        bool exploring = Exploring;
        var tag = string.Join('|', "graph", _selectedId, exploring, L.Vi, string.Join(',', p.Graph.Params), p.Graph.Curves.Count,
            string.Join(';', p.Graph.Points.Select(q => string.Join(',', q))), ExtrasTag(p.Graph), _solving?.Id == _selectedId);
        tag += "|" + Math.Round(_overlay.ActualWidth);
        string shown = _objectBar.Tag as string ?? "";
        bool changed = !shown.StartsWith(tag + "|bar", StringComparison.Ordinal);
        void Build(bool crowded)
        {
            _objectBar.Tag = $"{tag}|bar|{crowded}|{_graphTools}";
            BuildGraphBar(p, exploring, compact: crowded && !_graphTools, toggle: crowded);
        }
        if (changed)
        {
            if (!shown.StartsWith($"graph|{_selectedId}|", StringComparison.Ordinal)) _graphTools = false; // sang đồ thị khác
            Build(crowded: false);
            _objectBar.Visibility = Visibility.Visible;
            _objectBar.MaxWidth = Math.Max(200, _overlay.ActualWidth - 16);
            _objectBar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            _graphBarSize = _objectBar.DesiredSize;
        }
        // Quanh đồ thị hết chỗ (phóng gần kín màn hình) thì chỉ để thanh kéo và nút mở công cụ. Đang kéo hay gõ dở thì
        // không dựng lại: núm kéo, ô số sẽ biến mất dưới tay.
        if (changed || _paramId is null && _paramTyped is null)
        {
            bool crowded = SpotAround(_graphBarSize, ToScreen(GraphObject.Bounds(p))) is null;
            if (!crowded) _graphTools = false;
            if (_objectBar.Tag as string != $"{tag}|bar|{crowded}|{_graphTools}") Build(crowded);
        }
        _showParams?.Invoke();
        var plot = GraphRenderer.PlotFor(_selectedId!, p); // theo tham số đang kéo
        AutomationProperties.SetName(_objectBar, DescribeGraph(p.Graph, plot?.Points ?? []) + (plot is null ? "" : DescribeExtras(plot)));
        _objectBar.Visibility = EditorOpen ? Visibility.Collapsed : Visibility.Visible;
        if (changed && FrameworkElementAutomationPeer.FromElement(_objectBar) is { } peer)
            peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    /// <summary><paramref name="compact"/>: chỉ thanh kéo tham số; <paramref name="toggle"/>: có nút mở, thu gọn công cụ.</summary>
    private void BuildGraphBar(GraphProps p, bool exploring, bool compact, bool toggle)
    {
        _showParams = null;
        var switcher = CardButton(L.T(compact ? "graphTools" : "graphToolsHide"), () =>
        {
            CommitGraph();
            _graphTools = compact;
            MarkFrame();
            _overlay.Focus(FocusState.Programmatic); // nút vừa bấm bị dựng lại
        }, tip: L.T(compact ? "graphToolsTip" : "graphToolsHideTip"));
        if (compact)
        {
            var line = Wrap();
            if (p.Graph.Params.Count > 0)
            {
                var sliders = (FrameworkElement)ParamSliders(_selectedId!, p.Graph.Params);
                sliders.VerticalAlignment = VerticalAlignment.Center;
                line.Children.Add(sliders);
            }
            if (exploring) line.Children.Add(CardButton(L.T("exploreDone"), ExitExplore, primary: true, tip: L.T("exploreDone") + " · Esc"));
            line.Children.Add(switcher);
            _objectBar.Child = line;
            return;
        }
        var stack = new StackPanel();
        stack.Children.Add(Wrap(
            exploring
                ? CardButton(L.T("exploreDone"), ExitExplore, primary: true, tip: L.T("exploreDone") + " · Esc")
                : CardButton(L.T("explore"), EnterExplore, tip: L.T("exploreTip")),
            CardButton("+", () => ZoomGraph(1.25), tip: L.T("zoomIn")),
            CardButton("−", () => ZoomGraph(0.8), tip: L.T("zoomOut")),
            CardButton(L.T("resetView"), ResetGraphView),
            CardButton(L.T("deleteObj"), DeleteSelected, tip: L.T("deleteObj") + " · Del")));
        AddResizeButtons((WrapRow)stack.Children[0], "graphSize");
        if (toggle) ((WrapRow)stack.Children[0]).Children.Add(switcher);
        var teach = GraphTeachRow(p.Graph);
        if (_solving?.Id == _selectedId)
        {
            foreach (var b in teach.Children.OfType<Button>()) b.IsEnabled = false;
            teach.Children.Add(Ui.Text(L.T("solving"), 14, Tok.InkSoft));
            ((FrameworkElement)teach.Children[^1]).VerticalAlignment = VerticalAlignment.Center;
        }
        stack.Spacing = 8;
        stack.Children.Add(teach);
        if (p.Graph.Params.Count > 0) stack.Children.Add(ParamSliders(_selectedId!, p.Graph.Params));
        _objectBar.Child = stack;
    }

    /// <summary>Giá trị tham số đang hiện của khối <paramref name="id"/> (kể cả phần chưa ghi); null nếu khối không còn.</summary>
    private Dictionary<string, double>? ParamValues(string id) =>
        GraphRenderer.Preview.GetValueOrDefault(id)
        ?? (_engine.Objects.FirstOrDefault(o => o.Id == id) is { } obj && GraphObject.Read(obj)?.Graph is { } g ? g.Params.ToDictionary(n => n, g.ValueOf) : null);

    private void SetParam(string id, string name, double value)
    {
        if (ParamValues(id) is not { } values || !values.ContainsKey(name)) return; // khối đã xoá, hoặc G lại làm mất tham số
        Pend(id);
        GraphRenderer.Preview[id] = new(values) { [name] = value };
        CommitGraphSoon();
        MarkFrame();
    }

    /// <summary>Mỗi tham số của đồ thị (m, n, …) có thanh kéo và ô điền số; hai tham số một hàng để thanh nổi ít che đồ thị.</summary>
    private UIElement ParamSliders(string id, List<string> names)
    {
        var panel = new StackPanel { Spacing = 2, Margin = new Thickness(4, 0, 4, 0) };
        StackPanel row = Row();
        foreach (var name in names)
        {
            var label = Ui.Text(name, 18, Tok.Ink, font: new FontFamily("Cambria Math"));
            label.FontStyle = Windows.UI.Text.FontStyle.Italic;
            label.VerticalAlignment = VerticalAlignment.Center;
            label.MinWidth = 16; // m rộng hơn n: các thanh kéo vẫn thẳng cột
            var slider = new Slider
            {
                Minimum = -10, Maximum = 10, StepFrequency = 0.1, SmallChange = 0.1, LargeChange = 1, Width = 160,
                IsThumbToolTipEnabled = false, VerticalAlignment = VerticalAlignment.Center,
            };
            var box = new TextBox { Width = 84, MaxLength = 16, VerticalAlignment = VerticalAlignment.Center };
            var error = InlineError();
            AutomationProperties.SetName(slider, L.T("paramName", name));
            AutomationProperties.SetName(box, L.T("paramValue", name));
            string shown = ""; // chữ do app ghi vào ô: khác đi nghĩa là người dùng đang gõ
            bool showing = false;

            void Show(bool overTyping)
            {
                if (ParamValues(id) is not { } values || !values.TryGetValue(name, out double v)) return;
                showing = true;
                // Chỉ nới, không thu lại: khoảng đổi giữa lúc kéo thì núm nhảy khỏi con trỏ.
                double limit = Math.Max(slider.Maximum, GraphEdit.SliderLimit(v));
                (slider.Minimum, slider.Maximum, slider.LargeChange) = (-limit, limit, limit / 10);
                slider.StepFrequency = slider.SmallChange = limit / 100;
                slider.Value = v;
                if (overTyping || box.Text == shown)
                {
                    box.Text = shown = GraphRenderer.Number(v, 1e-4);
                    ShowInlineError(error, null, Tok.Danger);
                }
                showing = false;
            }
            void Accept()
            {
                if (_paramTyped == Accept) _paramTyped = null;
                if (box.Text == shown) return;
                if (GraphEdit.ParseNumber(box.Text) is not { } v) { ShowInlineError(error, L.T("graphErrNumber"), Tok.Danger); return; }
                shown = box.Text;
                if (ParamValues(id)?.GetValueOrDefault(name) == v) Show(overTyping: true); // gõ lại số cũ: không thêm bước hoàn tác
                else SetParam(id, name, v);
            }
            slider.ValueChanged += (_, e) =>
            {
                if (showing) return;
                if (_paramTyped == Accept) _paramTyped = null;
                shown = box.Text; // kéo thì bỏ số đang gõ dở
                SetParam(id, name, Math.Round(e.NewValue, 1));
            };
            box.TextChanged += (_, _) =>
            {
                if (showing || box.Text == shown) return;
                if (_paramTyped != Accept) _paramTyped?.Invoke();
                _paramTyped = Accept;
                ShowInlineError(error, null, Tok.Danger);
            };
            box.GotFocus += (_, _) => box.SelectAll();
            box.LostFocus += (_, _) => { Accept(); PositionAiLayer(); };
            box.KeyDown += (_, e) =>
            {
                if (e.Key == VirtualKey.Enter)
                {
                    Accept();
                    WriteGraph(); // mỗi lần Enter là một bước hoàn tác
                    if (error.Visibility == Visibility.Collapsed) box.SelectAll();
                    PositionAiLayer();
                }
                else if (e.Key == VirtualKey.Escape)
                {
                    _paramTyped = null;
                    Show(overTyping: true);
                    _overlay.Focus(FocusState.Programmatic);
                }
                else return;
                e.Handled = true;
            };
            _showParams += () => Show(overTyping: false);
            if (row.Children.Count % 2 == 0) panel.Children.Add(row = Row());
            row.Spacing = 20;
            row.Children.Add(new StackPanel { Children = { Row(label, slider, box), error } });
        }
        return panel;
    }

    private void CommitGraph()
    {
        _paramTyped?.Invoke();
        WriteGraph();
    }

    /// <summary>Ghi giá trị đang kéo; số đang gõ dở thì để yên (hẹn giờ của lần kéo trước có thể chạy giữa lúc gõ).</summary>
    private void WriteGraph()
    {
        _paramTimer?.Stop();
        if (_paramId is not { } id) return;
        _paramId = null;
        bool slid = GraphRenderer.Preview.Remove(id, out var values);
        bool moved = GraphRenderer.PreviewView.Remove(id, out var view);
        if (!(slid || moved) || _engine.Objects.FirstOrDefault(o => o.Id == id) is not { } obj
            || GraphObject.Read(obj) is not { } p) return;
        if (slid) p.Graph.Values = values!;
        if (moved) p.Graph.View = view;
        if (_engine.UpdateObject(GraphObject.Create(id, p))) ScheduleSave();
        MarkFrame();
    }

    /// <summary>Đọc được bằng trình đọc màn hình: số đường và các giao điểm.</summary>
    private static string DescribeGraph(GraphData graph, IEnumerable<Pt> crossings)
    {
        var points = string.Join("; ", crossings.Select(p => $"({GraphRenderer.Number(p.X)}; {GraphRenderer.Number(p.Y)})"));
        return L.T("graphName", GraphEdit.Rows(graph)) + (points.Length > 0 ? " " + L.T("graphPoints", points) : "");
    }
}
