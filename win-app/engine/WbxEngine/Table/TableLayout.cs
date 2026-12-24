using WbxEngine.Formula;

namespace WbxEngine.Table;

/// <summary>
/// Một cột của bảng biến thiên từ op "table" (LaTeX). Có Y: giá trị (hoặc giới hạn ở ±∞), khi đó D là "0" (y' = 0),
/// "||" (y' không tồn tại, vd √x tại 0) hoặc null (mút). Không có Y: hàm không xác định tại đó, D = "||", chỉ có giới
/// hạn Left, Right ở phía mà hàm xác định.
/// </summary>
public sealed class TableColumn
{
    public string X { get; set; } = "";
    public string? D { get; set; }
    public string? Y { get; set; }
    public string? Left { get; set; }
    public string? Right { get; set; }
}

/// <summary>Một hàng của bảng xét dấu. Marks: ký hiệu tại từng cột ("" | "0" | "||"); Signs: dấu trên từng khoảng.</summary>
public sealed class SignRow
{
    public string Label { get; set; } = "";
    public List<string> Marks { get; set; } = new();
    public List<string> Signs { get; set; } = new();
}

/// <summary>Bảng biến thiên lưu trong props của công thức (khóa camelCase). Signs: dấu y' trên từng khoảng, "/" là khoảng hàm không xác định.</summary>
public sealed class TableData
{
    public string Derivative { get; set; } = "";
    public List<TableColumn> Columns { get; set; } = new();
    public List<string> Signs { get; set; } = new();

    /// <summary>Có thì đây là bảng xét dấu của bất phương trình: mỗi nhân tử một hàng, hàng cuối là cả biểu thức; cột chỉ dùng X.</summary>
    public List<SignRow>? Rows { get; set; }
    /// <summary>Tên ẩn của bảng xét dấu.</summary>
    public string? Variable { get; set; }

    public const int MaxRows = 7;    // solver.MAX_SIGN_ROWS nhân tử và hàng cuối
    public const int MaxColumns = 8; // 6 điểm đặc biệt + hai mút, như solver.MAX_TABLE_POINTS
    public const int MaxText = 300;
    public const string Gap = "/"; // dấu của khoảng mà hàm không xác định

    /// <summary>Đúng hình dạng op "table" trả về; file board sửa tay sai hình thì không vẽ.</summary>
    public bool IsValid()
    {
        if (Rows is not null)
            return Rows.Count is >= 1 and <= MaxRows && Short(Variable) && Columns is { Count: >= 2 and <= MaxColumns } && Columns.All(c => c is not null && Short(c.X))
                && Rows.All(r => r is { Marks: not null, Signs: not null } && Short(r.Label) && r.Marks.Count == Columns.Count && r.Signs.Count == Columns.Count - 1
                    && r.Marks.All(m => m is "" or "0" or "||") && r.Signs.All(s => s is "+" or "-"));
        if (Columns is not { Count: >= 2 and <= MaxColumns } || Signs is null || Signs.Count != Columns.Count - 1) return false;
        if (!Short(Derivative) || Signs.Any(s => s is not ("+" or "-" or Gap))) return false;
        for (int i = 0; i < Columns.Count; i++)
        {
            var c = Columns[i];
            if (c is null || !Short(c.X)) return false;
            var (left, right) = Sides(i);
            if (!left && !right) return false;
            bool ok = c.Y is not null
                ? Short(c.Y) && c.Left is null && c.Right is null && (c.D is "0" or "||" || c.D is null && !(left && right))
                : c.D == "||" && (left ? Short(c.Left) : c.Left is null) && (right ? Short(c.Right) : c.Right is null);
            if (!ok) return false;
        }
        return true;
    }

    /// <summary>Hàm có xác định ở khoảng ngay bên trái, ngay bên phải cột i không.</summary>
    public (bool Left, bool Right) Sides(int i) => (i > 0 && Signs[i - 1] != Gap, i < Signs.Count && Signs[i] != Gap);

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
    /// Mức của từng giá trị hàng y, theo thứ tự trái sang phải (cột không có Y: một giá trị cho mỗi phía xác định).
    /// Mũi tên đi lên (y' &gt; 0) kết thúc ở giá trị cao và bắt đầu từ giá trị thấp; đi xuống thì ngược lại.
    /// </summary>
    public static List<Level> Levels(TableData t)
    {
        var levels = new List<Level>();
        for (int i = 0; i < t.Columns.Count; i++)
        {
            var (left, right) = t.Sides(i);
            Level? into = left ? (t.Signs[i - 1] == "+" ? Level.High : Level.Low) : null;
            Level? from = right ? (t.Signs[i] == "+" ? Level.Low : Level.High) : null;
            if (t.Columns[i].Y is null) levels.AddRange(new[] { into, from }.OfType<Level>());
            else levels.Add(into is { } a && from is { } b && a != b ? Level.Middle : (into ?? from)!.Value);
        }
        return levels;
    }

    /// <summary>null nếu dữ liệu hỏng.</summary>
    public static MathBox? Layout(TableData t, double size, ITextMeasurer measurer)
    {
        if (!t.IsValid()) return null;
        if (t.Rows is not null) return SignLayout(t, size, measurer);
        var ops = new List<DrawOp>();
        double s = size, pad = Pad * s, line = Line * s;
        MathBox Cell(string latex) => MathLayout.Layout(latex, s, measurer);
        void Put(MathBox box, double left, double baseline) => Place(ops, box, left, baseline);
        void Draw(double x0, double y0, double x1, double y1, double thickness) => ops.Add(new LineOp(x0, y0, x1, y1, thickness));

        // Dòng đạo hàm phía trên bảng.
        var derivative = Cell("y' = " + t.Derivative);
        Put(derivative, 0, derivative.Ascent);
        double top = derivative.Height + 0.6 * s;

        var cols = t.Columns;
        var xs = cols.Select(c => Cell(c.X)).ToList();
        var values = cols.Select(c => new[] { c.Y, c.Left, c.Right }.OfType<string>().Select(Cell).ToArray()).ToList();
        var zero = Cell("0");
        var signs = t.Signs.Select(sign => Cell(sign == TableData.Gap ? "" : sign)).ToList();
        string[] heads = ["x", "y'", "y"];
        var labels = heads.Select(Cell).ToList();

        double valueHeight = values.SelectMany(v => v).Max(b => b.Height);
        double rowX = xs.Max(b => b.Height) + 2 * pad;
        double rowD = Math.Max(zero.Height, signs.Count == 0 ? 0 : signs.Max(b => b.Height)) + 2 * pad;
        double rowY = 2 * valueHeight + 1.2 * s + 2 * pad;
        double head = labels.Max(b => b.Width) + 2 * pad;
        double bars = BarGap * s / 2 + 0.15 * s; // từ tâm cột tới mép giá trị hai bên "||"

        // Giá trị nằm bên trái (−1), giữa (0) hay bên phải (1) tâm cột: tránh vạch "||" và vùng gạch chéo.
        int Side(int i, int k)
        {
            bool gapLeft = i > 0 && t.Signs[i - 1] == TableData.Gap, gapRight = i < t.Signs.Count && t.Signs[i] == TableData.Gap;
            if (cols[i].Y is not null) return gapLeft ? 1 : gapRight ? -1 : 0;
            return k == 0 && t.Sides(i).Left ? -1 : 1;
        }
        var widths = cols.Select((c, i) => Math.Max(xs[i].Width, Side(i, 0) == 0
            ? values[i][0].Width : 2 * (values[i].Max(b => b.Width) + bars))).ToList();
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
            if (cols[i].D == "||") // y vẫn có giá trị thì chỉ gạch ở hàng y'
                foreach (double dx in new[] { -BarGap * s / 2, BarGap * s / 2 })
                    Draw(centers[i] + dx, yD, centers[i] + dx, cols[i].Y is null ? bottom : yY, line);
        }
        for (int i = 0; i < t.Signs.Count; i++)
            if (t.Signs[i] == TableData.Gap) Hatch(centers[i] + bars, yD, centers[i + 1] - bars, bottom);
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
                double left = Side(i, k) switch
                {
                    0 => centers[i] - b.Width / 2,
                    < 0 => centers[i] - bars - b.Width,
                    _ => centers[i] + bars,
                };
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
            node += values[i].Length;
            if (t.Signs[i] == TableData.Gap) continue;
            // mũi tên đi từ giá trị cuối của cột i tới giá trị đầu của cột i + 1
            var (from, to) = (nodes[node - 1], nodes[node]);
            Arrow(ops, from.X1 + 0.2 * s, from.Mid, to.X0 - 0.2 * s, to.Mid, line, s);
        }
        return new MathBox(width, 0, bottom + line, ops);

        // Gạch chéo 45° trong khung (x0, y0)–(x1, y1): khoảng hàm không xác định.
        void Hatch(double x0, double y0, double x1, double y1)
        {
            double h = y1 - y0;
            for (double c = x0 - h + 0.4 * s; c < x1; c += 0.4 * s) // đường đi từ (c, y1) lên (c + h, y0)
            {
                double a = Math.Max(c, x0), b = Math.Min(c + h, x1);
                if (b > a) Draw(a, y1 - (a - c), b, y1 - (b - c), line / 2);
            }
        }
    }

    /// <summary>Bảng xét dấu: hàng x, mỗi nhân tử một hàng, hàng cuối là cả biểu thức. Ô không có ký hiệu tại mốc thì kẻ vạch mảnh để dóng cột.</summary>
    private static MathBox SignLayout(TableData t, double s, ITextMeasurer measurer)
    {
        var ops = new List<DrawOp>();
        double pad = Pad * s, line = Line * s;
        MathBox Cell(string latex) => MathLayout.Layout(latex, s, measurer);
        void Draw(double x0, double y0, double x1, double y1, double thickness) => ops.Add(new LineOp(x0, y0, x1, y1, thickness));

        var xs = t.Columns.Select(c => Cell(c.X)).ToList();
        var labels = t.Rows!.Select(r => Cell(r.Label)).Prepend(Cell(t.Variable!)).ToList();
        var (zero, plus, minus) = (Cell("0"), Cell("+"), Cell("-"));
        double head = labels.Max(b => b.Width) + 2 * pad;
        var centers = new List<double> { head + pad + xs[0].Width / 2 };
        for (int i = 1; i < xs.Count; i++) centers.Add(centers[i - 1] + xs[i - 1].Width / 2 + Gap * s + xs[i].Width / 2);
        double width = centers[^1] + xs[^1].Width / 2 + pad, top = 0;

        Draw(0, 0, width, 0, line);
        for (int r = 0; r < labels.Count; r++)
        {
            double height = Math.Max(labels[r].Height, r == 0 ? xs.Max(b => b.Height) : zero.Height) + 2 * pad, bottom = top + height;
            void Center(MathBox b, double x) => Place(ops, b, x - b.Width / 2, top + (height + b.Ascent - b.Descent) / 2);
            Center(labels[r], head / 2);
            for (int i = 0; i < xs.Count; i++)
            {
                if (r == 0) { Center(xs[i], centers[i]); continue; }
                var row = t.Rows![r - 1];
                if (i < row.Signs.Count) Center(row.Signs[i] == "+" ? plus : minus, (centers[i] + centers[i + 1]) / 2);
                if (row.Marks[i] == "0") Center(zero, centers[i]);
                else if (row.Marks[i] == "||")
                    foreach (double dx in new[] { -BarGap * s / 2, BarGap * s / 2 }) Draw(centers[i] + dx, top, centers[i] + dx, bottom, line);
                else if (i > 0 && i < xs.Count - 1) Draw(centers[i], top, centers[i], bottom, line / 2);
            }
            Draw(0, bottom, width, bottom, line);
            top = bottom;
        }
        foreach (double x in new[] { 0, head, width }) Draw(x, 0, x, top, line);
        return new MathBox(width, 0, top + line, ops);
    }

    private static void Place(List<DrawOp> ops, MathBox box, double left, double baseline)
    {
        foreach (var op in box.Ops)
            ops.Add(op switch
            {
                TextOp x => x with { X = x.X + left, Baseline = x.Baseline + baseline },
                LineOp l => new LineOp(l.X0 + left, l.Y0 + baseline, l.X1 + left, l.Y1 + baseline, l.Thickness),
                _ => op,
            });
    }

    private static void Arrow(List<DrawOp> ops, double x0, double y0, double x1, double y1, double line, double s)
    {
        ops.Add(new LineOp(x0, y0, x1, y1, line));
        double angle = Math.Atan2(y1 - y0, x1 - x0), head = 0.28 * s;
        foreach (double turn in new[] { 0.45, -0.45 })
            ops.Add(new LineOp(x1, y1, x1 - head * Math.Cos(angle + turn), y1 - head * Math.Sin(angle + turn), line));
    }
}
