using System.Text.Json;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using WbxEngine.Board;
using WbxEngine.Graph;
using WbxEngine.Ink;

namespace Wbx.App;

/// <summary>Phần dạy học trên đồ thị đang chọn: thêm hàm vào cùng hệ trục, tiếp tuyến tại x₀, tô miền giữa hai đường.</summary>
public sealed partial class MainWindow
{
    /// <summary>Phần của đồ thị quyết định thanh nút và mô tả; tham số và khung nhìn thì không (đang kéo không dựng lại).</summary>
    private static string ExtrasTag(GraphData g) => JsonSerializer.Serialize(new { g.Names, g.Tangents, g.Fills, n = GraphEdit.Rows(g) });

    private StackPanel GraphTeachRow(GraphData g)
    {
        var row = Row(
            CardButton(L.T("graphAddBtn"), () => OpenAddFunction(""), tip: L.T("graphAdd")),
            CardButton(L.T("graphTangentBtn"), () => OpenGraphForm(fill: false), tip: L.T("graphTangent")),
            CardButton(L.T("graphFillBtn"), () => OpenGraphForm(fill: true), tip: L.T("graphFill")));
        if (GraphEdit.HasExtras(g))
            row.Children.Add(CardButton(L.T("graphOriginalBtn"), () =>
            {
                if (_selectedId is { } id) EditGraph(id, GraphEdit.Original);
            }, tip: L.T("graphOriginal")));
        return row;
    }

    /// <summary>Sửa dữ liệu đồ thị thành một bước hoàn tác. Đọc lại object từ engine: nó có thể vừa bị dời, kéo tham số hoặc xoá.</summary>
    private bool EditGraph(string id, Func<GraphData, GraphData?> edit)
    {
        CommitGraph();
        if (_engine.Objects.FirstOrDefault(o => o.Id == id) is not { } obj || GraphObject.Read(obj) is not { } p
            || edit(GraphEdit.Copy(p.Graph)) is not { } data || GraphPlot.Build(data, p.Width / p.Height) is not { } plot) return false;
        data.View = [plot.View.X0, plot.View.Y0, plot.View.X1, plot.View.Y1];
        p.Graph = data;
        if (!_engine.UpdateObject(GraphObject.Create(id, p))) return false;
        ScheduleSave();
        MarkFrame();
        return true;
    }

    private void OpenAddFunction(string latex)
    {
        if (_selectedId is not { } id || SelectedGraph() is not { } p) return;
        if (GraphEdit.Rows(p.Graph) >= GraphEdit.MaxRows) { ShowToast(L.T("graphFull", GraphEdit.MaxRows), ToastKind.Info); return; }
        OpenEditor(latex, GraphObject.Bounds(p), text => AddFunction(id, text), L.T("graphAddTitle"));
    }

    private async void AddFunction(string id, string latex)
    {
        CancelSolve();
        var solving = new Solving(id);
        _solving = solving;
        MarkFrame();
        try
        {
            var reply = await _ai.GraphAsync(latex, solving.Cts.Token);
            if (solving != _solving) return;
            _solving = null;
            if (!reply.Ok) ShowSolveError(reply.Error, AiOp.Graph);
            else
            {
                var added = new GraphData { Curves = reply.Curves ?? [], Params = reply.Params ?? [] };
                if (EditGraph(id, g =>
                    {
                        if (g.Names.Count == 0 && GraphEdit.Rows(g) == 1) g.Names = [SourceLatex(id)]; // đồ thị vẽ từ bản cũ
                        return GraphEdit.Add(g, added, latex);
                    })) return;
                if (_engine.Objects.All(o => o.Id != id)) return; // khối bị xoá trong lúc chờ
                ShowToast(L.T("graphAddLimit", GraphEdit.MaxRows, GraphEdit.MaxParams), ToastKind.Info, duration: TimeSpan.FromSeconds(6));
            }
            if (_selectedId == id && !EditorOpen) OpenAddFunction(latex); // không mất chữ đã gõ
        }
        catch (Exception ex)
        {
            App.LogCrash(ex);
            if (solving != _solving) return;
            _solving = null;
            ShowSolveError(null);
        }
        finally { MarkFrame(); }
    }

    private string SourceLatex(string graphId) =>
        _engine.Objects.FirstOrDefault(o => o.Id == graphId) is { } obj && GraphObject.Read(obj)?.SourceId is { } source
        && _engine.Objects.FirstOrDefault(o => o.Id == source) is { } formula ? LatexObject.Read(formula)?.Latex ?? "" : "";

    /// <summary>Tên dòng trong ô chọn: "(1) y=x^2"; LaTeX phức tạp thì chỉ ghi số, khớp với chú thích trong khung.</summary>
    private static string RowName(GraphData g, int row) =>
        g.Names.ElementAtOrDefault(row) is { Length: > 0 and <= 24 } name && !name.Contains('\\') ? $"({row + 1})  {name}" : $"({row + 1})";

    /// <summary>Thẻ nhập cho tiếp tuyến (x₀) hoặc tô miền (hai đường, hai cận); Enter để thêm, Esc để đóng.</summary>
    private void OpenGraphForm(bool fill)
    {
        CommitGraph();
        if (_selectedId is not { } id || SelectedGraph() is not { } p) return;
        var rows = GraphEdit.FunctionRows(p.Graph);
        if (rows.Count == 0) { ShowToast(L.T("graphNoFunction"), ToastKind.Info); return; }
        StackPanel Field(string label, Control c)
        {
            AutomationProperties.SetName(c, label);
            return new StackPanel { Spacing = 4, Children = { Ui.Text(label, 13, Tok.InkSoft), c } };
        }
        TextBox Number(string text) => new() { Text = text, Width = 84, MaxLength = 16 };
        var names = rows.Select(r => RowName(p.Graph, r)).ToList();
        var first = new ComboBox { ItemsSource = names, SelectedIndex = 0, MinWidth = 96 };
        var second = new ComboBox { ItemsSource = names.Prepend(L.T("graphAxis")).ToList(), SelectedIndex = rows.Count > 1 ? 2 : 0, MinWidth = 96 };
        TextBox a = Number(fill ? "0" : "1"), b = Number("1");
        var fields = Row();
        if (rows.Count > 1) fields.Children.Add(Field(L.T(fill ? "graphCurve1" : "graphCurve"), first));
        if (fill && rows.Count > 1) fields.Children.Add(Field(L.T("graphCurve2"), second));
        fields.Children.Add(Field(fill ? L.T("graphFrom") : "x₀", a));
        if (fill) fields.Children.Add(Field(L.T("graphTo"), b));
        var error = InlineError();
        void Fail(string key, Control at) { ShowInlineError(error, L.T(key), Tok.Danger); at.Focus(FocusState.Programmatic); }
        void Clear() => ShowInlineError(error, null, Tok.Danger);
        foreach (var box in new[] { a, b }) box.TextChanged += (_, _) => Clear();
        foreach (var box in new[] { first, second }) box.SelectionChanged += (_, _) => Clear();

        void Submit()
        {
            if (GraphEdit.ParseNumber(a.Text) is not { } from) { Fail("graphErrNumber", a); return; }
            if (p.Graph.Tangents.Count + p.Graph.Fills.Count >= GraphEdit.MaxExtras) { Fail("graphErrFull", a); return; }
            int row = rows[Math.Max(0, first.SelectedIndex)];
            List<Pt> show;
            Action<GraphData> add;
            if (!fill)
            {
                var found = GraphPlot.TangentsAt(p.Graph, row, from);
                if (found.Count == 0) { Fail("graphErrTangent", a); return; }
                show = [.. found.Select(t => t.At)];
                add = g => g.Tangents.Add(new() { Row = row, X0 = from });
            }
            else
            {
                if (GraphEdit.ParseNumber(b.Text) is not { } to) { Fail("graphErrNumber", b); return; }
                if (from >= to) { Fail("graphErrOrder", b); return; }
                int? other = rows.Count > 1 && second.SelectedIndex > 0 ? rows[second.SelectedIndex - 1] : null;
                if (other == row) { Fail("graphErrSame", second); return; }
                var region = new GraphFill { Row = row, Other = other, A = from, B = to };
                if (GraphPlot.Fill(p.Graph, region) is not { } found) { Fail("graphErrFill", a); return; }
                show = [.. found.Outline];
                add = g => g.Fills.Add(region);
            }
            CloseEditor();
            EditGraph(id, g =>
            {
                add(g);
                if (GraphPlot.Build(g, p.Width / p.Height)?.View is { } v && GraphEdit.Including(v, show) is var w)
                    g.View = [w.X0, w.Y0, w.X1, w.Y1]; // phần vừa thêm nằm ngoài khung thì nới khung cho thấy
                return g;
            });
        }
        string title = L.T(fill ? "graphFillTitle" : "graphTangentTitle");
        var card = new StackPanel
        {
            Spacing = 12,
            Children =
            {
                Ui.Text(title, 13, Tok.InkSoft, FontWeights.SemiBold), fields, error,
                Row(CardButton(L.T("add") + "  ↵", Submit, primary: true, tip: L.T("add") + " · Enter"),
                    CardButton(L.T("cancel"), CloseEditor, tip: L.T("cancel") + " · Esc")),
            },
        };
        card.KeyDown += (_, e) =>
        {
            if (e.Key != Windows.System.VirtualKey.Enter) return;
            e.Handled = true;
            Submit();
        };
        AutomationProperties.SetName(card, title);
        _editorSave = null;
        _editorAnchor = GraphObject.Bounds(p);
        _editor.Child = card;
        _editor.Visibility = Visibility.Visible;
        _aiCard.Visibility = _objectBar.Visibility = Visibility.Collapsed;
        card.Loaded += (_, _) => { a.Focus(FocusState.Programmatic); a.SelectAll(); };
        PositionAiLayer();
    }

    private static string DescribeExtras(Plot plot) => string.Concat(
        plot.Tangents.Select(t => " " + L.T("graphTangentDesc", GraphRenderer.Number(t.At.X), GraphRenderer.LineEquation(t)))
            .Concat(plot.Fills.Select(f => " " + L.T("graphFillDesc", GraphRenderer.Number(f.Area)))));
}
