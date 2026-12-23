using WbxEngine.Ink;

namespace WbxEngine.Export;

/// <summary>
/// Chia nội dung bảng (rộng vô hạn) thành các trang A4: theo cột từ trái sang, trong cột từ trên xuống, cắt ở khoảng
/// trống giữa các vật; chỉ cắt ngang một vật khi nó lớn hơn cả trang.
/// </summary>
public sealed record PdfPages(bool Landscape, double PointsPerUnit, IReadOnlyList<Rect2> Areas)
{
    public const double ShortSide = 595.28, LongSide = 841.89, Margin = 28.35; // A4 và lề 1 cm, đơn vị point
    // Lớn nhất bằng cỡ trên màn 100%; bảng rộng thì thu lại, nhưng không quá mức này (chữ viết còn đọc được khi in).
    private const double MaxScale = 0.75, MinScale = 0.4;

    public double PaperWidth => Landscape ? LongSide : ShortSide;
    public double PaperHeight => Landscape ? ShortSide : LongSide;

    /// <summary>Cả phần in được của tờ giấy có góc trên trái là <paramref name="area"/>: dòng kẻ phủ kín tờ, nội dung thì không.</summary>
    public Rect2 Sheet(Rect2 area) => new(area.X0, area.Y0,
        area.X0 + (PaperWidth - 2 * Margin) / PointsPerUnit, area.Y0 + (PaperHeight - 2 * Margin) / PointsPerUnit);

    /// <summary>Cỡ trên bảng của một trang tài liệu nhập vào: xuất lại vẫn vừa một tờ, còn dư chút cho chữ viết lấn mép.</summary>
    public static (double Width, double Height) FitSheet(double width, double height)
    {
        var (w, h) = width > height ? (1020, 700) : (700, 1020);
        double scale = Math.Min(w / width, h / height);
        return (width * scale, height * scale);
    }

    /// <summary>null nếu không có gì để xuất.</summary>
    public static PdfPages? Split(IReadOnlyList<Rect2> items)
    {
        if (items.Count == 0) return null;
        var all = items.Aggregate((a, b) => a.Union(b));
        var empty = new PdfPages(all.Width > all.Height, 0, []);
        double width = empty.PaperWidth - 2 * Margin, height = empty.PaperHeight - 2 * Margin;
        double scale = Math.Clamp(width / Math.Max(1, all.Width), MinScale, MaxScale);
        var areas = new List<Rect2>();
        foreach (var (x0, x1) in Cut(items.Select(r => (r.X0, r.X1)), width / scale))
        {
            var column = items.Where(r => r.X0 < x1 && r.X1 > x0 || r.X0 == r.X1 && r.X0 >= x0 && r.X0 <= x1).ToList();
            areas.AddRange(Cut(column.Select(r => (r.Y0, r.Y1)), height / scale).Select(y => new Rect2(x0, y.Lo, x1, y.Hi)));
        }
        return empty with { PointsPerUnit = scale, Areas = areas };
    }

    /// <summary>Các đoạn dài tối đa <paramref name="size"/> phủ hết nội dung, bắt đầu ở đầu một cụm vật nếu được.</summary>
    private static List<(double Lo, double Hi)> Cut(IEnumerable<(double Lo, double Hi)> spans, double size)
    {
        size *= 1 + 1e-9; // nội dung đã thu vừa khít trang: sai số làm tròn không được đẻ thêm trang trắng
        var clusters = new List<(double Lo, double Hi)>(); // các vật chồng nhau theo trục này gộp thành một cụm
        foreach (var s in spans.OrderBy(s => s.Lo))
            if (clusters.Count > 0 && s.Lo <= clusters[^1].Hi) clusters[^1] = (clusters[^1].Lo, Math.Max(clusters[^1].Hi, s.Hi));
            else clusters.Add(s);
        var parts = new List<(double, double)>();
        for (int i = 0; i < clusters.Count;)
        {
            double start = clusters[i].Lo, end = clusters[i].Hi;
            for (; end - start > size; start += size) parts.Add((start, start + size)); // cụm lớn hơn trang
            for (i++; i < clusters.Count && clusters[i].Hi - start <= size; i++) end = clusters[i].Hi;
            parts.Add((start, end));
        }
        return parts;
    }
}
