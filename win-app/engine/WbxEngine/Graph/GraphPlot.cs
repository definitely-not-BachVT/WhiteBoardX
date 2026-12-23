using System.Text.Json;
using System.Text.Json.Serialization;
using WbxEngine.Ink;

namespace WbxEngine.Graph;

/// <summary>Một đường từ op "graph": nhánh y = cây theo x, đường thẳng đứng x = X, hoặc đường đứng theo tham số x = At. Row: dòng của hệ.</summary>
public sealed class GraphCurve
{
    public int Row { get; set; }
    public JsonElement? Y { get; set; }
    public double? X { get; set; }
    /// <summary>Cây của vị trí đường đứng phụ thuộc tham số (x = m).</summary>
    public JsonElement? At { get; set; }
    /// <summary>Đường <see cref="At"/> chỉ xuất hiện khi cây này bằng 0: x + my = 2 thành x = 2 lúc m = 0.</summary>
    public JsonElement? Zero { get; set; }
    /// <summary>Miền của một khúc (hàm từng khúc); null là vô cực. From = To là một điểm lẻ.</summary>
    public double? From { get; set; }
    public double? To { get; set; }
    public bool FromOpen { get; set; }
    public bool ToOpen { get; set; }
}

/// <summary>Tiếp tuyến của các nhánh dòng <c>Row</c> tại x = <c>X0</c>.</summary>
public sealed class GraphTangent
{
    public int Row { get; set; }
    public double X0 { get; set; }
}

/// <summary>Miền tô giữa dòng <c>Row</c> và dòng <c>Other</c> (null: trục Ox) khi x từ <c>A</c> tới <c>B</c>.</summary>
public sealed class GraphFill
{
    public int Row { get; set; }
    public int? Other { get; set; }
    public double A { get; set; }
    public double B { get; set; }
}

/// <summary>Đồ thị lưu trong props của công thức (khóa camelCase). Values: vị trí các thanh kéo tham số.</summary>
public sealed class GraphData
{
    public List<GraphCurve> Curves { get; set; } = new();
    public List<string> Params { get; set; } = new();
    public List<double[]> Points { get; set; } = new();
    public Dictionary<string, double> Values { get; set; } = new();
    /// <summary>Khung nhìn [x0, y0, x1, y1] chốt lúc vẽ lần đầu, để kéo tham số không làm khung nhảy; null = tự chọn.</summary>
    public double[]? View { get; set; }
    /// <summary>LaTeX của từng dòng cho chú thích; thiếu hoặc trống thì chú thích là số dòng.</summary>
    public List<string> Names { get; set; } = new();
    /// <summary>Số dòng đến từ công thức gốc; các dòng sau do người dùng thêm. 0: tất cả là gốc.</summary>
    public int OwnRows { get; set; }
    /// <summary>Hệ hai phương trình có tham số (dòng 0 và 1): giao điểm tính lại theo giá trị tham số mỗi lần dựng.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Cross { get; set; }
    public List<GraphTangent> Tangents { get; set; } = new();
    public List<GraphFill> Fills { get; set; } = new();

    public double ValueOf(string param) => Values.TryGetValue(param, out double v) && double.IsFinite(v) ? v : 1;
}

public readonly record struct Pt(double X, double Y);

/// <summary>Các đoạn liền của một nhánh (ngắt ở tiệm cận và ngoài miền xác định).</summary>
public sealed record PlotLine(int Row, IReadOnlyList<IReadOnlyList<Pt>> Pieces);

/// <summary>Đầu mút của một khúc: chấm rỗng (không thuộc đồ thị) hoặc chấm đặc.</summary>
public readonly record struct PlotMark(int Row, Pt At, bool Open);

/// <summary>Tiếp tuyến y = Slope·x + Intercept tại điểm At.</summary>
public readonly record struct PlotTangent(int Row, Pt At, double Slope, double Intercept);

/// <summary>Miền tô: đường biên trên rồi biên dưới đi ngược lại, và diện tích.</summary>
public sealed record PlotFill(int Row, IReadOnlyList<Pt> Outline, double Area);

/// <summary>Kết quả dựng đồ thị theo tọa độ toán: khung nhìn (Y0 dưới, Y1 trên) và bước lưới.</summary>
public sealed record Plot(Rect2 View, double StepX, double StepY, IReadOnlyList<PlotLine> Lines,
    IReadOnlyList<(int Row, double X)> Verticals, IReadOnlyList<Pt> Points, IReadOnlyList<PlotMark> Marks,
    IReadOnlyList<PlotTangent> Tangents, IReadOnlyList<PlotFill> Fills);

public static class GraphPlot
{
    public const double DefaultRange = 10; // x ∈ [−10, 10]
    public const double MinSpan = 1e-3, MaxSpan = 1e6, MaxCenter = 1e7; // giới hạn khi người dùng tự dời, phóng
    private const int Samples = 400, Bisections = 40;

    /// <summary>null nếu dữ liệu hỏng (file sửa tay). <paramref name="aspect"/> = rộng / cao của khung vẽ.</summary>
    public static Plot? Build(GraphData data, double aspect)
    {
        if (Branches(data) is not { } branches) return null;
        var verticals = new List<(int Row, double X)>();
        var values = data.Params.ToDictionary(p => p, data.ValueOf);
        foreach (var c in data.Curves)
        {
            if (c.Row < 0) return null; // file board sửa tay: row âm làm lệch chỉ số màu/kiểu nét
            if (c.X is { } vx) verticals.Add((c.Row, vx));
            if (c.At is null) continue;
            if (GraphExpr.TryParse(c.At) is not { } at || c.Zero is not null && GraphExpr.TryParse(c.Zero) is null) return null;
            bool shows = GraphExpr.TryParse(c.Zero) is not { } zero || Math.Abs(GraphExpr.Eval(zero, double.NaN, values)) < 1e-12;
            if (shows && GraphExpr.Eval(at, double.NaN, values) is var line && double.IsFinite(line)) verticals.Add((c.Row, line));
        }
        var marks = Marks(data, branches);
        var points = data.Points.Where(p => p is [var px, var py] && double.IsFinite(px) && double.IsFinite(py))
            .Select(p => new Pt(p[0], p[1])).ToList();
        if (data.Cross) points = Crossings(branches, verticals, -DefaultRange, DefaultRange);

        Rect2 view;
        // Khung lưu trong board chỉ dùng khi cỡ hợp lý: khung khổng lồ (tràn thành ∞) làm vòng vẽ lưới chạy mãi.
        if (data.View is [var vx0, var vy0, var vx1, var vy1] && new[] { vx0, vy0, vx1, vy1 }.All(double.IsFinite)
            && vx1 - vx0 is > 1e-9 and < 1e9 && vy1 - vy0 is > 1e-9 and < 1e9)
            view = new Rect2(vx0, vy0, vx1, vy1);
        else
        {
            var shown = points.Concat(marks.Select(m => m.At)).ToList(); // đầu mút của khúc cũng phải nằm trong khung
            var (x0, x1) = XRange(verticals.Select(v => v.X).Concat(shown.Select(p => p.X)));
            var (y0, y1) = YRange(branches.Select(b => b.F), shown, x0, x1, aspect);
            if ((y1 - y0) * aspect > 3 * (x1 - x0) && Focus(branches.Select(b => b.F), shown, x0, x1, aspect) is { } focus)
                (x0, y0, x1, y1) = focus;
            // Cao hơn khung 1:1 không quá 3 lần (vd đường tròn cắt đường thẳng): nới trục x để giữ 1:1, đường tròn không méo.
            double span = (y1 - y0) * aspect, mid = (x0 + x1) / 2;
            if (span > x1 - x0 && span <= 3 * (x1 - x0)) (x0, x1) = (mid - span / 2, mid + span / 2);
            view = new Rect2(x0, y0, x1, y1);
        }
        var (left, right, bottom, top) = (view.X0, view.X1, view.Y0, view.Y1);
        if (data.Cross) points = Crossings(branches, verticals, left, right);
        var lines = branches.Select(b => new PlotLine(b.Row, Pieces(b.F, view))).ToList();
        return new Plot(view, NiceStep((right - left) / 8), NiceStep((top - bottom) / 6), lines, verticals, points, marks,
            data.Tangents.SelectMany(t => TangentsAt(branches, t.Row, t.X0)).ToList(),
            data.Fills.Select(f => Fill(branches, f)).OfType<PlotFill>().ToList());
    }

    /// <summary>Các nhánh y = f(x) kèm miền; null nếu có đường hỏng.</summary>
    private static List<(int Row, Func<double, double> F, Func<double, double> Raw, GraphCurve Curve)>? Branches(GraphData data)
    {
        var values = data.Params.ToDictionary(p => p, data.ValueOf);
        var list = new List<(int, Func<double, double>, Func<double, double>, GraphCurve)>();
        foreach (var c in data.Curves)
        {
            if (c.X is { } x0) { if (double.IsFinite(x0)) continue; return null; }
            if (c.At is not null) continue;
            if (GraphExpr.TryParse(c.Y) is not { } expr) return null;
            double raw(double x) => GraphExpr.Eval(expr, x, values);
            double lo = c.From ?? double.NegativeInfinity, hi = c.To ?? double.PositiveInfinity;
            bool inside(double x) => (c.FromOpen ? x > lo : x >= lo) && (c.ToOpen ? x < hi : x <= hi);
            list.Add((c.Row, x => inside(x) ? raw(x) : double.NaN, raw, c));
        }
        return list;
    }

    /// <summary>
    /// Chấm ở đầu mút các khúc. Hai khúc nối liền nhau (một bên lấy đầu mút, bên kia không) thì không chấm; x ≠ a chỉ
    /// một chấm rỗng.
    /// </summary>
    private static List<PlotMark> Marks(GraphData data, List<(int Row, Func<double, double> F, Func<double, double> Raw, GraphCurve Curve)> branches)
    {
        var all = new List<PlotMark>();
        foreach (var (row, _, raw, c) in branches)
        {
            void Add(double? end, bool open, double inward)
            {
                if (end is not { } x || !double.IsFinite(x)) return;
                double y = raw(x);
                if (!double.IsFinite(y) && open) // giới hạn một phía (sin x / x tại 0); không hội tụ là tiệm cận (ln x, 1/√x)
                {
                    double unit = Math.Max(1, Math.Abs(x)), far = raw(x + inward * 1e-4 * unit);
                    y = raw(x + inward * 1e-6 * unit);
                    if (!(Math.Abs(y - far) <= 1e-3 * (1 + Math.Abs(y)))) return;
                }
                if (double.IsFinite(y) && Math.Abs(y) < 1e5) all.Add(new(row, new Pt(x, y), open));
            }
            Add(c.From, c.FromOpen, 1);
            if (c.To != c.From) Add(c.To, c.ToOpen, -1);
        }
        bool Same(PlotMark a, PlotMark b) => a.Row == b.Row && a.At.X == b.At.X && Math.Abs(a.At.Y - b.At.Y) <= 1e-6 * (1 + Math.Abs(a.At.Y));
        return all.Where((m, i) => !all.Any(o => o.Open != m.Open && Same(o, m)) && !all.Take(i).Any(o => Same(o, m))).ToList();
    }

    /// <summary>
    /// Giao điểm của dòng 0 và dòng 1 có x trong [x0, x1], gồm cả chỗ tiếp xúc và đầu mút miền xác định (đường tròn).
    /// Trống nếu hai đường trùng nhau trên một đoạn.
    /// </summary>
    private static List<Pt> Crossings(List<(int Row, Func<double, double> F, Func<double, double> Raw, GraphCurve Curve)> branches,
        List<(int Row, double X)> verticals, double x0, double x1)
    {
        const int n = 1000, max = 16;
        var found = new List<Pt>();
        bool Add(double x, double y, double gap, double tolerance)
        {
            if (!double.IsFinite(y) || !(Math.Abs(gap) <= tolerance * (1 + Math.Abs(y)))) return true;
            double near = 1e-6 * (x1 - x0);
            if (!found.Any(p => Math.Abs(p.X - x) < near && Math.Abs(p.Y - y) < near * (1 + Math.Abs(y)))) found.Add(new Pt(Math.Round(x, 9), Math.Round(y, 9)));
            return found.Count <= max;
        }
        foreach (var (row, x) in verticals.Where(v => v.Row < 2 && v.X >= x0 && v.X <= x1))
            foreach (var b in branches.Where(b => b.Row == 1 - row)) Add(x, b.F(x), 0, 0);
        foreach (var a in branches.Where(b => b.Row == 0))
            foreach (var b in branches.Where(b => b.Row == 1))
            {
                double h(double x) => a.F(x) - b.F(x);
                bool At(double x, double tolerance) => Add(x, a.F(x), h(x), tolerance);
                bool Root(double lo, double hi) // h đổi dấu trên [lo, hi]; qua tiệm cận thì |h| lớn, bị loại
                {
                    double sign = Math.Sign(h(lo));
                    for (int i = 0; i < 60; i++)
                        if (h((lo + hi) / 2) * sign > 0) lo = (lo + hi) / 2;
                        else hi = (lo + hi) / 2;
                    return At(hi, 1e-6);
                }
                var xs = new List<double>();
                for (int i = 0; i <= n; i++)
                {
                    double x = x0 + (x1 - x0) * i / n;
                    if (i > 0 && double.IsFinite(h(x)) != double.IsFinite(h(xs[^1])))
                    {
                        double edge = double.IsFinite(h(x)) ? Edge(h, good: x, bad: xs[^1]) : Edge(h, good: xs[^1], bad: x);
                        if (!At(edge, 1e-5)) return []; // √ ở mép miền: sai số cỡ căn của bước chia đôi
                        xs.Add(edge);
                    }
                    xs.Add(x);
                }
                var hs = xs.Select(h).ToArray();
                for (int i = 0; i < xs.Count; i++)
                {
                    if (hs[i] == 0 && !At(xs[i], 0)) return [];
                    if (i > 0 && hs[i - 1] * hs[i] < 0 && !Root(xs[i - 1], xs[i])) return [];
                    // Cùng dấu ba điểm liền mà |h| nhỏ nhất ở giữa: tiếp xúc, hoặc hai giao điểm lọt giữa hai mẫu.
                    if (i < 2 || !(hs[i - 2] * hs[i - 1] > 0 && hs[i - 1] * hs[i] > 0
                        && Math.Abs(hs[i - 1]) <= Math.Abs(hs[i - 2]) && Math.Abs(hs[i - 1]) <= Math.Abs(hs[i]))) continue;
                    double lo = xs[i - 2], hi = xs[i], s = Math.Sign(hs[i - 1]);
                    for (int k = 0; k < 80; k++)
                    {
                        double p = lo + (hi - lo) * 0.382, q = lo + (hi - lo) * 0.618;
                        if (s * h(p) <= s * h(q)) hi = q;
                        else lo = p;
                    }
                    double low = (lo + hi) / 2;
                    bool more = s * h(low) < -1e-12 * (1 + Math.Abs(a.F(low))) ? Root(xs[i - 2], low) && Root(low, xs[i]) : At(low, 1e-9);
                    if (!more) return [];
                }
            }
        return [.. found.OrderBy(p => p.X).ThenBy(p => p.Y)];
    }

    /// <summary>
    /// Tiếp tuyến của mọi nhánh dòng <paramref name="row"/> tại x₀ (đường tròn có hai). Trống nếu không có đạo hàm ở
    /// đó: ngoài miền, điểm gãy, hoặc tiếp tuyến thẳng đứng.
    /// </summary>
    public static IReadOnlyList<PlotTangent> TangentsAt(GraphData data, int row, double x0) =>
        Branches(data) is { } branches ? TangentsAt(branches, row, x0).ToList() : [];

    private static IEnumerable<PlotTangent> TangentsAt(
        List<(int Row, Func<double, double> F, Func<double, double> Raw, GraphCurve Curve)> branches, int row, double x0)
    {
        if (!double.IsFinite(x0)) yield break;
        // Dòng nhiều khúc: ghép các khúc rời nhau thành một hàm, để điểm nối liền mạch vẫn có tiếp tuyến.
        bool pieces = branches.Any(b => b.Row == row && (b.Curve.From ?? b.Curve.To) is not null);
        var fs = pieces ? [RowFunction(branches, row)] : branches.Where(b => b.Row == row).Select(b => b.F).ToList();
        foreach (var f in fs)
        {
            double h = 1e-4 * Math.Max(1, Math.Abs(x0)), y = f(x0);
            double Side(double s) => (-3 * y + 4 * f(x0 + s) - f(x0 + 2 * s)) / (2 * s);
            double right = Side(h), left = Side(-h), slope = (left + right) / 2, finer = (Side(h / 8) + Side(-h / 8)) / 2;
            double close = 1e-2 * (1 + Math.Abs(slope));
            if (!(Math.Abs(right - left) < close && Math.Abs(finer - slope) < close)) continue; // NaN cũng rơi vào đây
            double central = (8 * (f(x0 + h) - f(x0 - h)) - (f(x0 + 2 * h) - f(x0 - 2 * h))) / (12 * h);
            central = Math.Round(central, 8);
            yield return new(row, new Pt(x0, y), central, y - central * x0);
        }
    }

    private static Func<double, double> RowFunction(
        List<(int Row, Func<double, double> F, Func<double, double> Raw, GraphCurve Curve)> branches, int row)
    {
        var fs = branches.Where(b => b.Row == row).Select(b => b.F).ToArray();
        return x => fs.Select(f => f(x)).Where(double.IsFinite).DefaultIfEmpty(double.NaN).First();
    }

    /// <summary>Miền tô và diện tích, hoặc null: cận sai, hàm không xác định hay ra vô cực trong đoạn.</summary>
    public static PlotFill? Fill(GraphData data, GraphFill fill) => Branches(data) is { } branches ? Fill(branches, fill) : null;

    private static PlotFill? Fill(List<(int Row, Func<double, double> F, Func<double, double> Raw, GraphCurve Curve)> branches, GraphFill fill)
    {
        const int n = 2000;
        if (!double.IsFinite(fill.A) || !double.IsFinite(fill.B) || fill.A >= fill.B) return null;
        // Đường tròn có hai nhánh trên cùng một x: không phải hàm số, không rõ tô phần nào.
        bool isFunction(int row) => branches.Count(b => b.Row == row && b.Curve.From is null && b.Curve.To is null) <= 1;
        if (!isFunction(fill.Row) || fill.Other is { } o && !isFunction(o)) return null;
        var f = RowFunction(branches, fill.Row);
        var g = fill.Other is { } other ? RowFunction(branches, other) : _ => 0;
        var (a, b) = (new double[n + 1], new double[n + 1]);
        for (int i = 0; i <= n; i++)
        {
            double x = fill.A + (fill.B - fill.A) * i / n;
            (a[i], b[i]) = (f(x), g(x));
            if (!double.IsFinite(a[i]) || !double.IsFinite(b[i])) return null;
        }
        double Simpson(int step)
        {
            double sum = 0;
            for (int i = 0; i + 2 * step <= n; i += 2 * step)
                sum += Math.Abs(a[i] - b[i]) + 4 * Math.Abs(a[i + step] - b[i + step]) + Math.Abs(a[i + 2 * step] - b[i + 2 * step]);
            return sum * step * (fill.B - fill.A) / n / 3;
        }
        double area = Simpson(1);
        if (Math.Abs(area - Simpson(5)) > 0.01 * area + 1e-9) return null; // có tiệm cận trong đoạn: tích phân không hội tụ
        Pt At(int i, double[] v) => new(fill.A + (fill.B - fill.A) * i / n, v[i]);
        var ids = Enumerable.Range(0, n / 10 + 1).Select(i => i * 10).ToList();
        return new(fill.Row, [.. ids.Select(i => At(i, a)), .. ids.AsEnumerable().Reverse().Select(i => At(i, b))], area);
    }

    /// <summary>Kéo nội dung sang phải <paramref name="fx"/> và xuống <paramref name="fy"/> (phần của khung) thì khung nhìn đi ngược lại.</summary>
    public static Rect2 Panned(Rect2 v, double fx, double fy)
    {
        double dx = -fx * v.Width, dy = fy * v.Height;
        var moved = new Rect2(v.X0 + dx, v.Y0 + dy, v.X1 + dx, v.Y1 + dy);
        return Math.Abs(moved.X0 + moved.X1) / 2 <= MaxCenter && Math.Abs(moved.Y0 + moved.Y1) / 2 <= MaxCenter ? moved : v;
    }

    /// <summary>
    /// <paramref name="factor"/> &gt; 1 là phóng to; điểm ở (<paramref name="fx"/>, <paramref name="fy"/>) tính từ góc trên trái
    /// đứng yên. Hai trục cùng hệ số nên tỉ lệ khung không đổi.
    /// </summary>
    public static Rect2 Zoomed(Rect2 v, double factor, double fx, double fy)
    {
        factor = factor > 1
            ? Math.Min(factor, Math.Max(1, Math.Min(v.Width, v.Height) / MinSpan))
            : Math.Max(factor, Math.Min(1, Math.Max(v.Width, v.Height) / MaxSpan));
        double x = v.X0 + v.Width * fx, y = v.Y1 - v.Height * fy; // y toán hướng lên, fy hướng xuống
        double x0 = x - (x - v.X0) / factor, y1 = y + (v.Y1 - y) / factor;
        return new Rect2(x0, y1 - v.Height / factor, x0 + v.Width / factor, y1);
    }

    /// <summary>[−10, 10], nới ra cho giao điểm và đường thẳng đứng nằm ngoài.</summary>
    private static (double, double) XRange(IEnumerable<double> xs)
    {
        double lo = -DefaultRange, hi = DefaultRange;
        foreach (double x in xs) { lo = Math.Min(lo, x); hi = Math.Max(hi, x); }
        double pad = (hi - lo) * (lo < -DefaultRange || hi > DefaultRange ? 0.1 : 0);
        return (lo - pad, hi + pad);
    }

    /// <summary>
    /// Bỏ 5% giá trị cao nhất và thấp nhất (đuôi tiệm cận), gồm cả giao điểm. Vừa khung tỉ lệ 1:1 thì dùng 1:1,
    /// để đường tròn tròn.
    /// </summary>
    private static (double, double) YRange(IEnumerable<Func<double, double>> fs, List<Pt> points, double x0, double x1, double aspect)
    {
        var ys = new List<double>();
        foreach (var f in fs)
            for (int i = 0; i <= Samples; i++)
                if (f(x0 + (x1 - x0) * i / Samples) is var y && double.IsFinite(y)) ys.Add(y);
        double lo, hi;
        if (ys.Count == 0) (lo, hi) = (0, 0);
        else
        {
            ys.Sort();
            int cut = ys.Count >= 20 ? ys.Count / 20 : 0;
            (lo, hi) = (ys[cut], ys[ys.Count - 1 - cut]);
        }
        if (ys.Count == 0 && points.Count > 0) (lo, hi) = (points[0].Y, points[0].Y);
        foreach (var p in points) { lo = Math.Min(lo, p.Y); hi = Math.Max(hi, p.Y); }
        return PadY(lo, hi, 0.1, x0, x1, aspect);
    }

    /// <summary>
    /// Đường cong quá cao so với khung (đa thức bậc 3/4, mũ): khung quanh nghiệm, cực trị, giao trục tung và giao
    /// điểm, như hình trong SGK (phần vượt khung bị cắt). null nếu không tìm thấy điểm nào.
    /// </summary>
    private static Rect2? Focus(IEnumerable<Func<double, double>> fs, List<Pt> points, double x0, double x1, double aspect)
    {
        var keys = new List<Pt>(points);
        foreach (var f in fs)
        {
            double ppy = double.NaN, px = double.NaN, py = double.NaN;
            for (int i = 0; i <= Samples; i++)
            {
                double x = x0 + (x1 - x0) * i / Samples, y = f(x);
                if (double.IsFinite(y) && double.IsFinite(py))
                {
                    double mid = f((px + x) / 2); // đổi dấu qua tiệm cận không phải nghiệm
                    if (py * y <= 0 && py != 0 && double.IsFinite(mid) && mid >= Math.Min(py, y) && mid <= Math.Max(py, y))
                        keys.Add(new Pt(Math.Abs(py) < Math.Abs(y) ? px : x, 0));
                    if (double.IsFinite(ppy) && (py - ppy) * (y - py) < 0) keys.Add(new Pt(px, py));
                }
                (ppy, px, py) = (double.IsFinite(py) ? py : double.NaN, x, y);
            }
            if (0 >= x0 && 0 <= x1 && f(0) is var y0 && double.IsFinite(y0)) keys.Add(new Pt(0, y0));
        }
        if (keys.Count == 0) return null;
        double lo = keys.Min(k => k.X), hi = keys.Max(k => k.X);
        double pad = hi - lo < 1e-9 ? 5 : Math.Max(2, (hi - lo) / 2); // chỉ có một điểm (2ˣ, eˣ): ±5 mới thấy dáng đường cong
        var (fx0, fx1) = (Math.Max(x0, lo - pad), Math.Min(x1, hi + pad));
        var (fy0, fy1) = PadY(keys.Min(k => k.Y), keys.Max(k => k.Y), 0.25, fx0, fx1, aspect);
        return new Rect2(fx0, fy0, fx1, fy1);
    }

    /// <summary>Thêm lề (tối thiểu 1); vừa khung tỉ lệ 1:1 thì giãn ra 1:1.</summary>
    private static (double, double) PadY(double lo, double hi, double share, double x0, double x1, double aspect)
    {
        double pad = Math.Max((hi - lo) * share, 1);
        (lo, hi) = (lo - pad, hi + pad);
        double equal = (x1 - x0) / aspect;
        if (hi - lo <= equal)
        {
            double mid = (lo + hi) / 2;
            (lo, hi) = (mid - equal / 2, mid + equal / 2);
        }
        return (lo, hi);
    }

    /// <summary>
    /// Lấy mẫu đều, ngắt nét ở tiệm cận (bước nhảy lớn hơn cả khung mà điểm giữa không nằm giữa hai đầu) và
    /// chia đôi tới mép miền xác định, để √ bắt đầu đúng ở 0 và hai nửa đường tròn khép lại.
    /// </summary>
    public static List<IReadOnlyList<Pt>> Pieces(Func<double, double> f, Rect2 view)
    {
        double height = view.Height, lo = view.Y0 - 4 * height, hi = view.Y1 + 4 * height;
        Pt At(double x, double y) => new(x, Math.Clamp(y, lo, hi)); // Win2D không vẽ tốt tọa độ khổng lồ
        var pieces = new List<IReadOnlyList<Pt>>();
        var current = new List<Pt>();
        void Close()
        {
            if (current.Count >= 2) pieces.Add(current);
            current = new List<Pt>();
        }

        double px = double.NaN, py = double.NaN;
        for (int i = 0; i <= Samples; i++)
        {
            double x = view.X0 + view.Width * i / Samples, y = f(x);
            bool ok = double.IsFinite(y), had = double.IsFinite(py);
            if (i > 0 && ok != had)
            {
                double edge = had ? Edge(f, good: px, bad: x) : Edge(f, good: x, bad: px);
                current.Add(At(edge, f(edge)));
                if (had) Close();
            }
            else if (ok && had && Math.Abs(y - py) > height)
            {
                double mid = f((px + x) / 2);
                if (!(double.IsFinite(mid) && mid >= Math.Min(py, y) && mid <= Math.Max(py, y))) Close();
            }
            if (ok) current.Add(At(x, y));
            (px, py) = (x, y);
        }
        Close();
        return pieces;
    }

    /// <summary>Điểm cuối còn xác định giữa một x có giá trị và một x không có.</summary>
    private static double Edge(Func<double, double> f, double good, double bad)
    {
        for (int i = 0; i < Bisections; i++)
        {
            double mid = (good + bad) / 2;
            if (double.IsFinite(f(mid))) good = mid;
            else bad = mid;
        }
        return good;
    }

    /// <summary>Bước lưới đẹp 1, 2, 5 × 10ⁿ, không nhỏ hơn <paramref name="raw"/>.</summary>
    public static double NiceStep(double raw)
    {
        if (!(raw > 0) || !double.IsFinite(raw)) return 1;
        double scale = Math.Pow(10, Math.Floor(Math.Log10(raw))), f = raw / scale;
        return (f <= 1 ? 1 : f <= 2 ? 2 : f <= 5 ? 5 : 10) * scale;
    }
}
