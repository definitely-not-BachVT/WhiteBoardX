using WbxEngine.Formula;

namespace WbxEngine.Table;

/// <summary>
/// Một cột của bảng biến thiên từ op "table" (LaTeX). Hai mút ±∞ có Y; điểm y' = 0 có D = "0" và Y;
/// điểm không xác định có D = "||", Left và Right (giới hạn hai phía).
/// </summary>
public sealed class TableColumn
{
    public string X { get; set; } = "";
    public string? D { get; set; }
    public string? Y { get; set; }
    public string? Left { get; set; }
    public string? Right { get; set; }
}

/// <summary>Bảng biến thiên lưu trong props của công thức (khóa camelCase). Signs: dấu y' trên từng khoảng.</summary>
public sealed class TableData
{
    public string Derivative { get; set; } = "";
    public List<TableColumn> Columns { get; set; } = new();
    public List<string> Signs { get; set; } = new();

    public const int MaxColumns = 8; // 6 điểm đặc biệt + hai mút, như solver.MAX_TABLE_POINTS
    public const int MaxText = 300;

    /// <summary>Đúng hình dạng op "table" trả về; file board sửa tay sai hình thì không vẽ.</summary>
    public bool IsValid()
    {
        if (Columns is not { Count: >= 2 and <= MaxColumns } || Signs is null || Signs.Count != Columns.Count - 1) return false;
        if (!Short(Derivative) || Signs.Any(s => s is not ("+" or "-"))) return false;
        for (int i = 0; i < Columns.Count; i++)
        {
            var c = Columns[i];
            if (c is null || !Short(c.X)) return false;
            bool end = i == 0 || i == Columns.Count - 1;
            bool ok = end ? c.D is null && Short(c.Y) && c.Left is null && c.Right is null
                : c.D switch
                {
                    "0" => Short(c.Y) && c.Left is null && c.Right is null,
                    "||" => c.Y is null && Short(c.Left) && Short(c.Right),
                    _ => false,
                };
            if (!ok) return false;
        }
        return true;
    }

    private static bool Short(string? s) => s is { Length: > 0 and <= MaxText };
}

/// <summary>
/// Dàn bảng biến thiên kiểu SGK thành lệnh vẽ (như <see cref="MathLayout"/>): dòng y' = … rồi bảng ba hàng x, y', y.
/// Hộp trả về có gốc ở góc trên trái (Ascent = 0), y dương hướng xuống.
/// </summary>
public static class TableLayout
{
    private const double Gap = 2.4;      // khoảng giữa hai cột, theo cỡ chữ: đủ chỗ cho dấu và mũi tên
    private const double Pad = 0.35;
    private const double Line = 0.045;
    private const double BarGap = 0.14;  // hai vạch của "||"

    /// <summary>Vị trí giá trị trong hàng y: 1 cao, −1 thấp, 0 giữa (mũi tên đi qua, vd x³ tại 0).</summary>
    public enum Level { Low = -1, Middle = 0, High = 1 }

    /// <summary>
    /// Mức của từng giá trị hàng y, theo thứ tự trái sang phải (điểm không xác định có hai giá trị).
    /// Mũi tên đi lên (y' &gt; 0) kết thúc ở giá trị cao và bắt đầu từ giá trị thấp; đi xuống thì ngược lại.
    /// </summary>
    public static List<Level> Levels(TableData t)
    {
        var levels = new List<Level>();
        for (int i = 0; i < t.Columns.Count; i++)
        {
            Level? into = i > 0 ? (t.Signs[i - 1] == "+" ? Level.High : Level.Low) : null;
            Level? from = i < t.Signs.Count ? (t.Signs[i] == "+" ? Level.Low : Level.High) : null;
            if (t.Columns[i].D == "||") levels.AddRange([into!.Value, from!.Value]);
            else levels.Add(into is { } a && from is { } b && a != b ? Level.Middle : (into ?? from)!.Value);
        }
        return levels;
    }

    /// <summary>null nếu dữ liệu hỏng.</summary>
    public static MathBox? Layout(TableData t, double size, ITextMeasurer measurer)
    {
        if (!t.IsValid()) return null;
        var ops = new List<DrawOp>();
        double s = size, pad = Pad * s, line = Line * s;
        MathBox Cell(string latex) => MathLayout.Layout(latex, s, measurer);
        void Put(MathBox box, double left, double baseline)
        {
            foreach (var op in box.Ops)
                ops.Add(op switch
                {
                    TextOp x => x with { X = x.X + left, Baseline = x.Baseline + baseline },
                    LineOp l => new LineOp(l.X0 + left, l.Y0 + baseline, l.X1 + left, l.Y1 + baseline, l.Thickness),
                    _ => op,
                });
        }
        void Draw(double x0, double y0, double x1, double y1, double thickness) => ops.Add(new LineOp(x0, y0, x1, y1, thickness));

        // Dòng đạo hàm phía trên bảng.
        var derivative = Cell("y' = " + t.Derivative);
        Put(derivative, 0, derivative.Ascent);
        double top = derivative.Height + 0.6 * s;

        var cols = t.Columns;
        var xs = cols.Select(c => Cell(c.X)).ToList();
        var values = cols.Select(c => c.D == "||" ? new[] { Cell(c.Left!), Cell(c.Right!) } : [Cell(c.Y!)]).ToList();
        var zero = Cell("0");
        var signs = t.Signs.Select(sign => Cell(sign)).ToList();
        string[] heads = ["x", "y'", "y"];
        var labels = heads.Select(Cell).ToList();

        double valueHeight = values.SelectMany(v => v).Max(b => b.Height);
        double rowX = xs.Max(b => b.Height) + 2 * pad;
        double rowD = Math.Max(zero.Height, signs.Count == 0 ? 0 : signs.Max(b => b.Height)) + 2 * pad;
        double rowY = 2 * valueHeight + 1.2 * s + 2 * pad;
        double head = labels.Max(b => b.Width) + 2 * pad;
        double bars = BarGap * s / 2 + 0.15 * s; // từ tâm cột tới mép giá trị hai bên "||"

        var widths = cols.Select((c, i) => c.D == "||"
            ? Math.Max(xs[i].Width, 2 * (Math.Max(values[i][0].Width, values[i][1].Width) + bars))
            : Math.Max(xs[i].Width, values[i][0].Width)).ToList();
        var centers = new List<double> { head + pad + widths[0] / 2 };
        for (int i = 1; i < cols.Count; i++) centers.Add(centers[i - 1] + widths[i - 1] / 2 + Gap * s + widths[i] / 2);
        double width = centers[^1] + widths[^1] / 2 + pad;
        double yX = top, yD = top + rowX, yY = yD + rowD, bottom = yY + rowY;

        // Khung, đường kẻ hàng và cột tiêu đề.
        Draw(0, yX, width, yX, line); Draw(0, yD, width, yD, line); Draw(0, yY, width, yY, line); Draw(0, bottom, width, bottom, line);
        Draw(0, yX, 0, bottom, line); Draw(width, yX, width, bottom, line); Draw(head, yX, head, bottom, line);
        double[] rowTops = [yX, yD, yY], rowHeights = [rowX, rowD, rowY];
        for (int r = 0; r < 3; r++)
            Put(labels[r], (head - labels[r].Width) / 2, rowTops[r] + (rowHeights[r] + labels[r].Ascent - labels[r].Descent) / 2);
        double Middle(MathBox b, double rowTop, double rowHeight) => rowTop + (rowHeight + b.Ascent - b.Descent) / 2;

        // Hàng x và y'.
        for (int i = 0; i < cols.Count; i++)
        {
            Put(xs[i], centers[i] - xs[i].Width / 2, Middle(xs[i], yX, rowX));
            if (cols[i].D == "0") Put(zero, centers[i] - zero.Width / 2, Middle(zero, yD, rowD));
            if (cols[i].D == "||")
                foreach (double dx in new[] { -BarGap * s / 2, BarGap * s / 2 })
                    Draw(centers[i] + dx, yD, centers[i] + dx, bottom, line);
        }
        for (int i = 0; i < signs.Count; i++)
            Put(signs[i], (centers[i] + centers[i + 1]) / 2 - signs[i].Width / 2, Middle(signs[i], yD, rowD));

        // Hàng y: giá trị cao/thấp/giữa, nối bằng mũi tên chéo.
        var levels = Levels(t);
        var nodes = new List<(double X0, double X1, double Mid)>(); // mép trái, mép phải, tâm dọc của từng giá trị
        int n = 0;
        for (int i = 0; i < cols.Count; i++)
            for (int k = 0; k < values[i].Length; k++)
            {
                var b = values[i][k];
                double left = values[i].Length == 1 ? centers[i] - b.Width / 2
                    : k == 0 ? centers[i] - bars - b.Width : centers[i] + bars;
                double baseline = levels[n++] switch
                {
                    Level.High => yY + pad + b.Ascent,
                    Level.Low => bottom - pad - b.Descent,
                    _ => Middle(b, yY, rowY),
                };
                Put(b, left, baseline);
                nodes.Add((left, left + b.Width, baseline - (b.Ascent - b.Descent) / 2));
            }
        for (int i = 0, node = 0; i < t.Signs.Count; i++)
        {
            node += values[i].Length; // mũi tên đi từ giá trị cuối của cột i tới giá trị đầu của cột i + 1
            var (from, to) = (nodes[node - 1], nodes[node]);
            Arrow(ops, from.X1 + 0.2 * s, from.Mid, to.X0 - 0.2 * s, to.Mid, line, s);
        }
        return new MathBox(width, 0, bottom + line, ops);
    }

    private static void Arrow(List<DrawOp> ops, double x0, double y0, double x1, double y1, double line, double s)
    {
        ops.Add(new LineOp(x0, y0, x1, y1, line));
        double angle = Math.Atan2(y1 - y0, x1 - x0), head = 0.28 * s;
        foreach (double turn in new[] { 0.45, -0.45 })
            ops.Add(new LineOp(x1, y1, x1 - head * Math.Cos(angle + turn), y1 - head * Math.Sin(angle + turn), line));
    }
}
