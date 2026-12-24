using System.Text.RegularExpressions;
using Microsoft.Graphics.Canvas;
using Windows.Foundation;
using WbxEngine.Ai;
using WbxEngine.Board;
using WbxEngine.Table;

namespace Wbx.App;

/// <summary>
/// Bảng biến thiên của hàm số, bảng xét dấu của bất phương trình (phím B): dữ liệu từ dịch vụ, dàn bởi <see cref="TableLayout"/>, vẽ như công thức
/// trong khung dưới công thức (dưới cả kết quả giải). Đi theo công thức khi kéo, xoá, hoàn tác, xuất ảnh.
/// </summary>
public sealed partial class MainWindow
{
    private const double TableScale = 0.8; // chữ trong bảng nhỏ hơn công thức một chút
    private const double TablePad = 0.3;   // lề giấy trắng quanh bảng, theo cỡ chữ

    private void ApplyTable(string id, LatexProps p, AiReply reply)
    {
        var data = new TableData { Derivative = reply.Derivative ?? "", Columns = reply.Columns ?? [], Signs = reply.Signs ?? [], Rows = reply.Rows, Variable = reply.Variable };
        if (MathRenderer.Box(data) is not { } box) { ShowSolveError(null, AiOp.Table); return; }
        _revealed.Remove(TableKey(id)); // bảng mới: đậy lại nếu đang bật
        // Cùng tỉ lệ board/cỡ chuẩn với công thức, để chữ trong bảng to tương ứng với chữ đã viết.
        double k = p.Height / MathRenderer.Box(p.Latex).Height * TableScale * (p.TableZoom ?? 1), pad = 2 * TablePad * 100 * k;
        (p.Table, p.TableWidth, p.TableHeight) = (data, box.Width * k + pad, box.Height * k + pad);
        if (UpdateFormula(id, p)) ScheduleSave();
    }

    private static void DrawTable(CanvasDrawingSession s, LatexProps p)
    {
        if (LatexObject.TableArea(p) is not { } a || p.Table is null || MathRenderer.Box(p.Table) is not { } box) return;
        var rect = new Rect(a.X0, a.Y0, a.Width, a.Height);
        float radius = (float)(a.Height * 0.03);
        s.FillRoundedRectangle(rect, radius, radius, Tok.C(0xFFFFFFFF));
        double inset = TablePad * 100 * (a.Width / (box.Width + 2 * TablePad * 100));
        MathRenderer.Draw(s, box, new Rect(a.X0 + inset, a.Y0 + inset, a.Width - 2 * inset, a.Height - 2 * inset), Tok.C(0xFF1F2328));
    }

    /// <summary>
    /// Trình đọc màn hình không đọc được bảng vẽ: tóm tắt y', khoảng đồng biến/nghịch biến và cực trị.
    /// </summary>
    private static string DescribeTable(TableData t)
    {
        if (!t.IsValid()) return "";
        var cols = t.Columns;
        string Interval(int i) => $"({Plain(cols[i].X)}; {Plain(cols[i + 1].X)})";
        string Join(IEnumerable<string> items) => string.Join(" " + L.T("and") + " ", items);
        var up = Enumerable.Range(0, t.Signs.Count).Where(i => t.Signs[i] == "+").Select(Interval).ToList();
        var down = Enumerable.Range(0, t.Signs.Count).Where(i => t.Signs[i] == "-").Select(Interval).ToList();
        if (t.Rows is { } rows)
        {
            var last = rows[^1]; // các hàng nhân tử chỉ để lập ra hàng này
            var said = new List<string> { L.T("signName", Plain(last.Label)) };
            void Say(string key, IEnumerable<string> items) { if (items.Any()) said.Add(L.T(key, Join(items))); }
            Say("signPlus", Enumerable.Range(0, last.Signs.Count).Where(i => last.Signs[i] == "+").Select(Interval));
            Say("signMinus", Enumerable.Range(0, last.Signs.Count).Where(i => last.Signs[i] == "-").Select(Interval));
            Say("signZero", cols.Where((_, i) => last.Marks[i] == "0").Select(c => Plain(c.X)));
            Say("signNone", cols.Where((_, i) => last.Marks[i] == "||").Select(c => Plain(c.X)));
            return string.Join(" ", said);
        }
        var parts = new List<string> { L.T("tableName", Plain(t.Derivative)) };
        if (up.Count > 0) parts.Add(L.T("tableUp", Join(up)));
        if (down.Count > 0) parts.Add(L.T("tableDown", Join(down)));
        for (int i = 1; i < cols.Count - 1; i++)
            if (cols[i].Y is not null && t.Sides(i) == (true, true) && t.Signs[i - 1] != t.Signs[i])
                parts.Add(L.T(t.Signs[i - 1] == "+" ? "tableMax" : "tableMin", Plain(cols[i].X), Plain(cols[i].Y!)));
        return string.Join(" ", parts);
    }

    /// <summary>LaTeX của solver → chữ đọc được: \frac{a}{b} → a/b, \sqrt{a} → √a, \infty → ∞.</summary>
    private static string Plain(string latex)
    {
        string s = latex.Replace(@"\infty", "∞").Replace(@"\pi", "π").Replace(@"\approx", "≈").Replace(@"\left", "").Replace(@"\right", "");
        for (string last = ""; last != s;)
        {
            last = s;
            s = Regex.Replace(s, @"\\frac\{([^{}]*)\}\{([^{}]*)\}", "($1)/($2)");
            s = Regex.Replace(s, @"\\sqrt\{([^{}]*)\}", "√($1)");
            s = Regex.Replace(s, @"\^\{([^{}]*)\}", "^$1");
        }
        for (string last = ""; last != s;) // bỏ ngoặc thừa quanh một số, một chữ, x^2: "(√(6))/(3)" → "√6/3"
        {
            last = s;
            s = Regex.Replace(s, @"\(([\w√∞^]+)\)", "$1");
        }
        return s.Replace("\\", "").Replace("{", "").Replace("}", "").Replace("-", "−").Trim();
    }
}
