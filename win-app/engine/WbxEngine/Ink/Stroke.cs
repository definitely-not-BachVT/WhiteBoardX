namespace WbxEngine.Ink;

public enum InkTool { Pen, Eraser, Highlighter }

/// <summary>Một nét vẽ véc-tơ (tool, màu, độ rộng + danh sách điểm).</summary>
public sealed class Stroke
{
    public string Id { get; set; } = Guid.NewGuid().ToString("n");
    public InkTool Tool { get; set; } = InkTool.Pen;
    public string Color { get; set; } = "#1F2328"; // #RRGGBB
    public double Width { get; set; } = 3;
    public List<InkPoint> Points { get; set; } = new();

    /// <summary>Snap loại (line/circle/ellipse/rect) nếu nét đã được straighten; null = freehand.</summary>
    public string? Snapped { get; set; }

    public Stroke Clone() => new()
    {
        Id = Id,
        Tool = Tool,
        Color = Color,
        Width = Width,
        Points = Points.Select(p => p).ToList(),
        Snapped = Snapped,
    };

    /// <summary>Bản sao đã dời.</summary>
    public Stroke Moved(double dx, double dy) => Mapped(p => p with { X = p.X + dx, Y = p.Y + dy });

    /// <summary>Bản sao co giãn đều quanh (<paramref name="x"/>, <paramref name="y"/>), độ dày nét theo cùng tỉ lệ.</summary>
    public Stroke Scaled(double factor, double x, double y)
    {
        var s = Mapped(p => p with { X = x + (p.X - x) * factor, Y = y + (p.Y - y) * factor });
        s.Width *= factor;
        return s;
    }

    private Stroke Mapped(Func<InkPoint, InkPoint> map)
    {
        var s = Clone();
        s.Points = s.Points.Select(map).ToList();
        return s;
    }
}
