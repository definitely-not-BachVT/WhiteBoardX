using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WbxEngine.Ai;
using WbxEngine.Board;
using WbxEngine.Graph;

namespace Wbx.App;

/// <summary>
/// Đồ thị của công thức (phím G): dữ liệu từ dịch vụ, vẽ bởi <see cref="GraphRenderer"/> trong khung bên phải.
/// Thanh kéo tham số vẽ lại ngay bằng C#; dừng kéo 0,4 s mới ghi vào board (một bước hoàn tác, một lần lưu).
/// </summary>
public sealed partial class MainWindow
{
    private const double GraphMinHeight = 240, GraphAspect = 1.5, ParamRange = 10;
    private DispatcherQueueTimer? _paramTimer;
    private string? _paramId; // công thức có giá trị tham số đang chờ ghi

    private void ApplyGraph(string id, LatexProps p, AiReply reply)
    {
        var data = new GraphData { Curves = reply.Curves ?? [], Params = reply.Params ?? [], Points = reply.Points ?? [] };
        if (data.Curves.Count == 0 || GraphPlot.Build(data, GraphAspect) is not { } plot) { ShowSolveError(null, graph: true); return; }
        var v = plot.View;
        data.View = [v.X0, v.Y0, v.X1, v.Y1];
        // Giữ giá trị tham số đã kéo khi vẽ lại cùng tham số.
        foreach (var name in data.Params)
            if (p.Graph?.Values.TryGetValue(name, out double old) == true) data.Values[name] = old;
        double height = Math.Max(GraphMinHeight, 2 * p.Height);
        (p.Graph, p.GraphWidth, p.GraphHeight) = (data, height * GraphAspect, height);
        if (_engine.UpdateObject(LatexObject.Create(id, p))) ScheduleSave();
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
                if (_paramId is { } other && other != id) CommitParams(); // công thức khác còn giá trị chưa ghi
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
        if (_engine.Objects.FirstOrDefault(o => o.Id == id) is not { } obj || LatexObject.Read(obj) is not { Graph: { } graph } p)
            return;
        graph.Values = values;
        if (_engine.UpdateObject(LatexObject.Create(id, p))) ScheduleSave();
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
