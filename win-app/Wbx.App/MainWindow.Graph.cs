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

namespace Wbx.App;

/// <summary>
/// Đồ thị của công thức (phím G): dữ liệu từ dịch vụ, thành khối graph2d riêng (kéo đi độc lập), vẽ bởi
/// <see cref="GraphRenderer"/>. Thanh kéo tham số vẽ lại ngay bằng C#; dừng kéo 0,4 s mới ghi vào board (một bước
/// hoàn tác, một lần lưu).
/// </summary>
public sealed partial class MainWindow
{
    private const double GraphMinHeight = 240, GraphAspect = 1.5, ParamRange = 10;
    private DispatcherQueueTimer? _paramTimer;
    private string? _paramId; // khối đồ thị có giá trị tham số hoặc khung nhìn đang chờ ghi
    private string? _explore;  // khối đồ thị đang ở chế độ di chuyển trong khung
    private (Point From, Rect2 View)? _graphDrag;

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
        _paramTimer ??= Timer(TimeSpan.FromMilliseconds(400), CommitGraph);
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
        var data = new GraphData { Curves = reply.Curves ?? [], Params = reply.Params ?? [], Points = reply.Points ?? [] };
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
        bool changed = _objectBar.Tag as string != tag;
        if (changed)
        {
            _objectBar.Tag = tag;
            var stack = new StackPanel();
            stack.Children.Add(Row(
                exploring
                    ? CardButton(L.T("exploreDone"), ExitExplore, primary: true, tip: L.T("exploreDone") + " · Esc")
                    : CardButton(L.T("explore"), EnterExplore, tip: L.T("exploreTip")),
                CardButton("+", () => ZoomGraph(1.25), tip: L.T("zoomIn")),
                CardButton("−", () => ZoomGraph(0.8), tip: L.T("zoomOut")),
                CardButton(L.T("resetView"), ResetGraphView),
                CardButton(L.T("deleteObj"), DeleteSelected, tip: L.T("deleteObj") + " · Del")));
            AddResizeButtons((StackPanel)stack.Children[0], "graphSize");
            var teach = GraphTeachRow(p.Graph);
            if (_solving?.Id == _selectedId)
            {
                foreach (var b in teach.Children.OfType<Button>()) b.IsEnabled = false;
                teach.Children.Add(Ui.Text(L.T("solving"), 14, Tok.InkSoft));
                ((FrameworkElement)teach.Children[^1]).VerticalAlignment = VerticalAlignment.Center;
            }
            stack.Spacing = 8;
            stack.Children.Add(teach);
            if (p.Graph.Params.Count > 0) stack.Children.Add(ParamSliders(_selectedId!, p.Graph));
            _objectBar.Child = stack;
        }
        AutomationProperties.SetName(_objectBar, DescribeGraph(p.Graph)
            + (GraphRenderer.PlotFor(_selectedId!, p) is { } plot ? DescribeExtras(plot) : "")); // theo tham số đang kéo
        _objectBar.Visibility = EditorOpen ? Visibility.Collapsed : Visibility.Visible;
        if (changed && FrameworkElementAutomationPeer.FromElement(_objectBar) is { } peer)
            peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    /// <summary>Thanh kéo cho từng tham số của đồ thị (a, b, …), nằm dưới các nút của công thức.</summary>
    private UIElement ParamSliders(string id, GraphData graph)
    {
        var panel = new StackPanel { Spacing = 2, Margin = new Thickness(4, 0, 4, 0) };
        foreach (var name in graph.Params)
        {
            var label = Ui.Text(name, 18, Tok.Ink, font: new FontFamily("Cambria Math"));
            label.FontStyle = Windows.UI.Text.FontStyle.Italic;
            label.VerticalAlignment = VerticalAlignment.Center;
            var value = Ui.Text(GraphRenderer.Number(graph.ValueOf(name)), 14, Tok.InkSoft);
            value.VerticalAlignment = VerticalAlignment.Center;
            value.MinWidth = 44;
            var slider = new Slider
            {
                Minimum = -ParamRange, Maximum = ParamRange, StepFrequency = 0.1, SmallChange = 0.1, LargeChange = 1,
                Value = Math.Clamp(graph.ValueOf(name), -ParamRange, ParamRange), Width = 200,
                VerticalAlignment = VerticalAlignment.Center,
            };
            AutomationProperties.SetName(slider, L.T("paramName", name));
            slider.ValueChanged += (_, e) =>
            {
                if (!GraphRenderer.Preview.TryGetValue(id, out var values))
                    GraphRenderer.Preview[id] = values = graph.Params.ToDictionary(n => n, graph.ValueOf);
                values[name] = Math.Round(e.NewValue, 1);
                value.Text = GraphRenderer.Number(values[name]);
                Pend(id);
                CommitGraphSoon();
                MarkFrame();
            };
            panel.Children.Add(Row(label, slider, value));
        }
        return panel;
    }

    private void CommitGraph()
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
    private static string DescribeGraph(GraphData graph)
    {
        var points = string.Join("; ", graph.Points.Where(p => p.Length == 2)
            .Select(p => $"({GraphRenderer.Number(p[0])}; {GraphRenderer.Number(p[1])})"));
        return L.T("graphName", GraphEdit.Rows(graph)) + (points.Length > 0 ? " " + L.T("graphPoints", points) : "");
    }
}
