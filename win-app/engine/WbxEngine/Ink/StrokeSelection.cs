namespace WbxEngine.Ink;

/// <summary>Khung chữ nhật theo tọa độ board.</summary>
public readonly record struct Rect2(double X0, double Y0, double X1, double Y1)
{
    public static Rect2 FromCorners(double ax, double ay, double bx, double by) =>
        new(Math.Min(ax, bx), Math.Min(ay, by), Math.Max(ax, bx), Math.Max(ay, by));

    public double Width => X1 - X0;
    public double Height => Y1 - Y0;
    public bool Contains(double x, double y) => x >= X0 && x <= X1 && y >= Y0 && y <= Y1;
    public bool Intersects(Rect2 o) => X0 <= o.X1 && o.X0 <= X1 && Y0 <= o.Y1 && o.Y0 <= Y1;
    public Rect2 Inflate(double d) => new(X0 - d, Y0 - d, X1 + d, Y1 + d);
    public Rect2 Union(Rect2 o) => new(Math.Min(X0, o.X0), Math.Min(Y0, o.Y0), Math.Max(X1, o.X1), Math.Max(Y1, o.Y1));

    /// <summary>Khung bao các điểm của nét (không tính độ dày). Nét phải có ít nhất một điểm.</summary>
    public static Rect2 Of(Stroke s)
    {
        var r = new Rect2(s.Points[0].X, s.Points[0].Y, s.Points[0].X, s.Points[0].Y);
        foreach (var p in s.Points)
            r = new(Math.Min(r.X0, p.X), Math.Min(r.Y0, p.Y), Math.Max(r.X1, p.X), Math.Max(r.Y1, p.Y));
        return r;
    }
}

/// <summary>
/// Nét được chọn để nhận diện. <see cref="Strokes"/> gồm nét bút và nét tẩy chạm vào chúng, giữ thứ tự vẽ
/// (tẩy chỉ xoá nét vẽ trước nó); <see cref="InkIds"/> chỉ gồm nét bút — những nét sẽ bị thay khi chấp nhận.
/// </summary>
public sealed record StrokeSelection(IReadOnlyList<Stroke> Strokes, IReadOnlyList<string> InkIds, Rect2 Bounds)
{
    /// <summary>
    /// Chọn nét bút có ít nhất nửa chiều dài nằm trong vùng khoanh. Không dùng "khung bao giao nhau":
    /// chấp nhận sẽ gỡ nét, nên đường trục dài hay khung vẽ quanh công thức không được bị cuốn theo.
    /// Bút dạ quang bị bỏ qua. null nếu không có nét bút nào.
    /// </summary>
    public static StrokeSelection? InRect(IReadOnlyList<Stroke> strokes, Rect2 area)
    {
        var ink = strokes.Where(s => s.Tool == InkTool.Pen && s.Points.Count > 0 && InsideFraction(s, area) >= 0.5).ToList();
        if (ink.Count == 0) return null;
        var bounds = ink.Select(Rect2.Of).Aggregate((a, b) => a.Union(b));
        var chosen = strokes.Where(s => s.Points.Count > 0 && (
            ink.Contains(s) ||
            (s.Tool == InkTool.Eraser && Rect2.Of(s).Inflate(InkTools.Thickness(s.Tool, s.Width) / 2).Intersects(bounds)))).ToList();
        return new StrokeSelection(chosen, ink.Select(s => s.Id).ToList(), bounds);
    }

    /// <summary>Tỉ lệ chiều dài nét nằm trong vùng (lấy mẫu đều trên từng đoạn; nét đã snap chỉ còn 2 điểm).</summary>
    internal static double InsideFraction(Stroke s, Rect2 area)
    {
        const int Steps = 16;
        double inside = 0, total = 0;
        for (int i = 1; i < s.Points.Count; i++)
        {
            var (a, b) = (s.Points[i - 1], s.Points[i]);
            double len = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
            for (int k = 0; k < Steps; k++)
            {
                double t = (k + 0.5) / Steps;
                if (area.Contains(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t)) inside += len / Steps;
            }
            total += len;
        }
        if (total > 0) return inside / total;
        return area.Contains(s.Points[0].X, s.Points[0].Y) ? 1 : 0; // chấm
    }
}
