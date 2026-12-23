using System.Globalization;
using WbxEngine.Ink;

namespace WbxEngine.Graph;

/// <summary>Thêm hàm vào đồ thị đã có và vẽ lại công thức gốc mà vẫn giữ các phần đã thêm.</summary>
public static class GraphEdit
{
    public const int MaxRows = 4, MaxParams = 4, MaxExtras = 8; // 4 màu và kiểu nét phân biệt được

    /// <summary>Bản mới có thêm hàm <paramref name="added"/> (một dòng, không nhận hệ); null nếu quá số dòng hoặc tham số. Khung nhìn tự chọn lại.</summary>
    public static GraphData? Add(GraphData g, GraphData added, string name)
    {
        int rows = Rows(g);
        var merged = Copy(g);
        merged.OwnRows = Own(g);
        merged.Curves = [.. g.Curves, .. added.Curves.Select(c => Shift(c, rows))];
        merged.Params = [.. g.Params.Union(added.Params).Order(StringComparer.Ordinal)];
        merged.Names = [.. NamesOf(g, rows), name];
        merged.View = null;
        return Rows(added) != 1 || rows >= MaxRows || merged.Params.Count > MaxParams ? null : merged;
    }

    /// <summary>
    /// Công thức gốc vừa vẽ lại thành <paramref name="own"/>: ghép lại các hàm, tiếp tuyến, miền tô và giá trị tham số
    /// của <paramref name="old"/>. Phần nào trỏ tới dòng gốc không còn nữa thì bỏ.
    /// </summary>
    public static GraphData Redraw(GraphData old, GraphData own)
    {
        int before = Own(old), after = Rows(own);
        int? Map(int row) => row >= before ? row - before + after : row < after ? row : null;
        var extra = old.Curves.Where(c => c.Row >= before).ToList();
        var names = extra.SelectMany(VariablesOf).Where(v => v != "x");
        var g = Copy(own);
        g.OwnRows = after;
        g.Curves = [.. own.Curves, .. extra.Select(c => Shift(c, after - before))];
        g.Params = [.. own.Params.Union(names).Order(StringComparer.Ordinal)];
        g.Names = [.. NamesOf(own, after), .. NamesOf(old, Rows(old)).Skip(before)];
        g.Tangents = [.. old.Tangents.Where(t => Map(t.Row) is not null).Select(t => new GraphTangent { Row = Map(t.Row)!.Value, X0 = t.X0 })];
        g.Fills = [.. old.Fills.Where(f => Map(f.Row) is not null && (f.Other is not { } o || Map(o) is not null))
            .Select(f => new GraphFill { Row = Map(f.Row)!.Value, Other = f.Other is { } o ? Map(o) : null, A = f.A, B = f.B })];
        g.Values = g.Params.Where(old.Values.ContainsKey).ToDictionary(p => p, p => old.Values[p]);
        return g;
    }

    /// <summary>Bỏ mọi hàm, tiếp tuyến và miền tô đã thêm, chỉ còn công thức gốc.</summary>
    public static GraphData Original(GraphData g)
    {
        int own = Own(g);
        var o = Copy(g);
        o.Curves = [.. g.Curves.Where(c => c.Row < own)];
        o.Names = [.. NamesOf(g, own)];
        (o.Tangents, o.Fills) = ([], []);
        var used = o.Curves.SelectMany(VariablesOf).ToHashSet();
        o.Params = [.. g.Params.Where(used.Contains)];
        o.Values = g.Values.Where(v => used.Contains(v.Key)).ToDictionary(v => v.Key, v => v.Value);
        return o;
    }

    public static bool HasExtras(GraphData g) => Rows(g) > Own(g) || g.Tangents.Count > 0 || g.Fills.Count > 0;

    public static int Rows(GraphData g) => g.Curves.Count == 0 ? 0 : Math.Max(0, g.Curves.Max(c => c.Row)) + 1;

    private static int Own(GraphData g) => g.OwnRows > 0 ? g.OwnRows : Rows(g);

    /// <summary>Dòng có đồ thị y = f(x): chọn được cho tiếp tuyến và tô miền.</summary>
    public static List<int> FunctionRows(GraphData g) => [.. g.Curves.Where(c => c.Y is not null).Select(c => c.Row).Distinct().Order()];

    /// <summary>Khung nới ra cho thấy các điểm này, giữ tỉ lệ; đã nằm trong khung thì trả nguyên.</summary>
    public static Rect2 Including(Rect2 v, IEnumerable<Pt> points)
    {
        double k = 1, cx = (v.X0 + v.X1) / 2, cy = (v.Y0 + v.Y1) / 2;
        foreach (var p in points)
            k = Math.Max(k, Math.Max(Math.Abs(p.X - cx) / (v.Width / 2), Math.Abs(p.Y - cy) / (v.Height / 2)));
        if (k <= 1 || !(Math.Max(v.Width, v.Height) * k * 1.15 <= GraphPlot.MaxSpan)) return v;
        k *= 1.15;
        return new(cx - v.Width / 2 * k, cy - v.Height / 2 * k, cx + v.Width / 2 * k, cy + v.Height / 2 * k);
    }

    /// <summary>Thanh kéo tham số chạy từ −L đến L: L = 10, giá trị lớn hơn thì nới tới 20, 50, 100…</summary>
    public static double SliderLimit(double value) => Math.Max(10, GraphPlot.NiceStep(Math.Abs(value)));

    /// <summary>Số người dùng gõ: "1,5", "1.5", "-2", "1/3"; null nếu không phải số.</summary>
    public static double? ParseNumber(string text)
    {
        var parts = text.Replace('−', '-').Replace(',', '.').Split('/');
        if (parts.Length > 2) return null;
        double value = 0;
        for (int i = 0; i < parts.Length; i++)
        {
            if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out double n)) return null;
            value = i == 0 ? n : value / n;
        }
        return double.IsFinite(value) && Math.Abs(value) <= GraphPlot.MaxSpan ? value : null;
    }

    private static IEnumerable<string> NamesOf(GraphData g, int rows) => Enumerable.Range(0, rows).Select(i => g.Names.ElementAtOrDefault(i) ?? "");

    public static GraphData Copy(GraphData g) => new()
    {
        Curves = g.Curves, Params = g.Params, Points = g.Points, Values = new(g.Values), View = g.View, Names = g.Names,
        OwnRows = g.OwnRows, Cross = g.Cross, Tangents = [.. g.Tangents], Fills = [.. g.Fills],
    };

    private static GraphCurve Shift(GraphCurve c, int by) => new()
    {
        Row = c.Row + by, Y = c.Y, X = c.X, At = c.At, Zero = c.Zero, From = c.From, To = c.To, FromOpen = c.FromOpen, ToOpen = c.ToOpen,
    };

    private static IEnumerable<string> VariablesOf(GraphCurve c) =>
        new[] { c.Y, c.At, c.Zero }.SelectMany(e => Variables(GraphExpr.TryParse(e)));

    private static IEnumerable<string> Variables(Expr? e) => e switch
    {
        Var v => [v.Name],
        Call c => c.Args.SelectMany(Variables),
        _ => [],
    };
}
