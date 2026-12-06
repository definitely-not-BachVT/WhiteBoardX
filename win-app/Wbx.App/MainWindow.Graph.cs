using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WbxEngine.Ai;
using WbxEngine.Board;
using WbxEngine.Graph;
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
    private string? _paramId; // khối đồ thị có giá trị tham số đang chờ ghi

    private GraphProps? SelectedGraph() =>
        _engine.Objects.FirstOrDefault(o => o.Id == _selectedId) is { } obj ? GraphObject.Read(obj) : null;

    /// <summary>
    /// Đồ thị của công thức <paramref name="id"/>: cập nhật khối đã vẽ từ công thức này (giữ chỗ, cỡ và giá trị tham
    /// số) hoặc tạo khối mới bên phải cả khối công thức; một bước hoàn tác. Khối đồ thị được chọn để hiện thanh kéo.
    /// </summary>
    private void ApplyGraph(string id, LatexProps p, AiReply reply)
    {
        var data = new GraphData { Curves = reply.Curves ?? [], Params = reply.Params ?? [], Points = reply.Points ?? [] };
        var existing = _engine.Objects.FirstOrDefault(o => GraphObject.Read(o)?.SourceId == id);
        var old = existing is null ? null : GraphObject.Read(existing);
        foreach (var name in data.Params) // giữ giá trị đã kéo khi vẽ lại cùng tham số; khung tính theo các giá trị này
            if (old is not null && old.Graph.Values.TryGetValue(name, out double value)) data.Values[name] = value;
        if (data.Curves.Count == 0 || GraphPlot.Build(data, GraphAspect) is not { } plot) { ShowSolveError(null, AiOp.Graph); return; }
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
    /// công thức này mà bị đè thì đẩy sang phải, cùng một bước hoàn tác. false nếu công thức không còn.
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
        return _engine.UpdateObjects(changed);
    }

    /// <summary>Thanh nổi của khối đồ thị: thanh kéo tham số (nếu có) và nút Xoá; trình đọc màn hình đọc các giao điểm.</summary>
    private void RenderGraphBar(GraphProps p)
    {
        var tag = string.Join('|', "graph", _selectedId, L.Vi, string.Join(',', p.Graph.Params), p.Graph.Curves.Count,
            string.Join(';', p.Graph.Points.Select(q => string.Join(',', q))));
        bool changed = _objectBar.Tag as string != tag;
        if (changed)
        {
            _objectBar.Tag = tag;
            var stack = new StackPanel();
            stack.Children.Add(Row(CardButton(L.T("deleteObj"), DeleteSelected, tip: L.T("deleteObj") + " · Del")));
            if (p.Graph.Params.Count > 0) stack.Children.Add(ParamSliders(_selectedId!, p.Graph));
            _objectBar.Child = stack;
            AutomationProperties.SetName(_objectBar, DescribeGraph(p.Graph));
        }
        _objectBar.Visibility = EditorOpen ? Visibility.Collapsed : Visibility.Visible;
        if (changed && FrameworkElementAutomationPeer.FromElement(_objectBar) is { } peer)
            peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    /// <summary>Thanh kéo cho từng tham số của đồ thị (a, b, …), nằm dưới các nút của công thức.</summary>
    private UIElement ParamSliders(string id, GraphData graph)
    {
        var panel = new StackPanel { Spacing = 2, Margin = new Thickness(4, 8, 4, 0) };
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
                if (_paramId is { } other && other != id) CommitParams(); // khối khác còn giá trị chưa ghi
                _paramId = id;
                _paramTimer ??= Timer(TimeSpan.FromMilliseconds(400), CommitParams);
                Restart(_paramTimer);
                MarkFrame();
            };
            panel.Children.Add(Row(label, slider, value));
        }
        return panel;
    }

    private void CommitParams()
    {
        _paramTimer?.Stop();
        if (_paramId is not { } id || !GraphRenderer.Preview.Remove(id, out var values)) { _paramId = null; return; }
        _paramId = null;
        if (_engine.Objects.FirstOrDefault(o => o.Id == id) is not { } obj || GraphObject.Read(obj) is not { } p)
            return;
        p.Graph.Values = values;
        if (_engine.UpdateObject(GraphObject.Create(id, p))) ScheduleSave();
        MarkFrame();
    }

    /// <summary>Đọc được bằng trình đọc màn hình: số đường và các giao điểm.</summary>
    private static string DescribeGraph(GraphData graph)
    {
        var points = string.Join("; ", graph.Points.Where(p => p.Length == 2)
            .Select(p => $"({GraphRenderer.Number(p[0])}; {GraphRenderer.Number(p[1])})"));
        return L.T("graphName", graph.Curves.Count) + (points.Length > 0 ? " " + L.T("graphPoints", points) : "");
    }
}
