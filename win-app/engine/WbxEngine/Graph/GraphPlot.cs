using System.Text.Json;
using WbxEngine.Ink;

namespace WbxEngine.Graph;

/// <summary>Một đường từ op "graph": nhánh y = cây theo x, hoặc đường thẳng đứng x = X. Row: dòng của hệ.</summary>
public sealed class GraphCurve
{
    public int Row { get; set; }
    public JsonElement? Y { get; set; }
    public double? X { get; set; }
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

    public double ValueOf(string param) => Values.TryGetValue(param, out double v) && double.IsFinite(v) ? v : 1;
}

public readonly record struct Pt(double X, double Y);

/// <summary>Các đoạn liền của một nhánh (ngắt ở tiệm cận và ngoài miền xác định).</summary>
public sealed record PlotLine(int Row, IReadOnlyList<IReadOnlyList<Pt>> Pieces);

/// <summary>Kết quả dựng đồ thị theo tọa độ toán: khung nhìn (Y0 dưới, Y1 trên) và bước lưới.</summary>
public sealed record Plot(Rect2 View, double StepX, double StepY, IReadOnlyList<PlotLine> Lines,
    IReadOnlyList<(int Row, double X)> Verticals, IReadOnlyList<Pt> Points);

public static class GraphPlot
{
    public const double DefaultRange = 10; // x ∈ [−10, 10]
    public const double MinSpan = 1e-3, MaxSpan = 1e6, MaxCenter = 1e7; // giới hạn khi người dùng tự dời, phóng
    private const int Samples = 400, Bisections = 40;

    /// <summary>null nếu dữ liệu hỏng (file sửa tay). <paramref name="aspect"/> = rộng / cao của khung vẽ.</summary>
    public static Plot? Build(GraphData data, double aspect)
    {
        var values = data.Params.ToDictionary(p => p, data.ValueOf);
        var branches = new List<(int Row, Func<double, double> F)>();
        var verticals = new List<(int Row, double X)>();
        foreach (var c in data.Curves)
        {
            if (c.Row < 0) return null; // file board sửa tay: row âm làm lệch chỉ số màu/kiểu nét
            if (c.X is { } vx && double.IsFinite(vx)) verticals.Add((c.Row, vx));
            else if (GraphExpr.TryParse(c.Y) is { } expr) branches.Add((c.Row, x => GraphExpr.Eval(expr, x, values)));
            else return null;
        }
        var points = data.Points.Where(p => p is [var px, var py] && double.IsFinite(px) && double.IsFinite(py))
            .Select(p => new Pt(p[0], p[1])).ToList();

        Rect2 view;
        // Khung lưu trong board chỉ dùng khi cỡ hợp lý: khung khổng lồ (tràn thành ∞) làm vòng vẽ lưới chạy mãi.
        if (data.View is [var vx0, var vy0, var vx1, var vy1] && new[] { vx0, vy0, vx1, vy1 }.All(double.IsFinite)
            && vx1 - vx0 is > 1e-9 and < 1e9 && vy1 - vy0 is > 1e-9 and < 1e9)
            view = new Rect2(vx0, vy0, vx1, vy1);
        else
        {
            var (x0, x1) = XRange(verticals.Select(v => v.X).Concat(points.Select(p => p.X)));
            var (y0, y1) = YRange(branches.Select(b => b.F), points, x0, x1, aspect);
            if ((y1 - y0) * aspect > 3 * (x1 - x0) && Focus(branches.Select(b => b.F), points, x0, x1, aspect) is { } focus)
                (x0, y0, x1, y1) = focus;
            // Cao hơn khung 1:1 không quá 3 lần (vd đường tròn cắt đường thẳng): nới trục x để giữ 1:1, đường tròn không méo.
            double span = (y1 - y0) * aspect, mid = (x0 + x1) / 2;
            if (span > x1 - x0 && span <= 3 * (x1 - x0)) (x0, x1) = (mid - span / 2, mid + span / 2);
            view = new Rect2(x0, y0, x1, y1);
        }
        var (left, right, bottom, top) = (view.X0, view.X1, view.Y0, view.Y1);
        var lines = branches.Select(b => new PlotLine(b.Row, Pieces(b.F, view))).ToList();
        return new Plot(view, NiceStep((right - left) / 8), NiceStep((top - bottom) / 6), lines, verticals, points);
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
        double lo = keys.Min(k => k.X), hi = keys.Max(k => k.X), pad = Math.Max(2, (hi - lo) / 2);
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
