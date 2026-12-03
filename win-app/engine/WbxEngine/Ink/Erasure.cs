namespace WbxEngine.Ink;

/// <summary>
/// Tẩy chỉ "khoét" hình lúc vẽ, dữ liệu nét vẫn nguyên. Lớp này tính phần còn nhìn thấy của một nét, để công cụ
/// Select chọn và di chuyển đúng thứ người dùng thấy.
/// shortcut: đầu đoạn bị cắt là đầu tròn thay cho mép tẩy; nét chỉ bị tẩy sượt (tâm nét còn lại) được giữ nguyên
/// bề dày — muốn đúng từng điểm ảnh thì phải đổi cách lưu nét tẩy.
/// </summary>
public static class Erasure
{
    private const double Spacing = 2;   // khoảng cách điểm của đoạn cắt ra (đơn vị board)
    private const int MaxPoints = 3000; // server giới hạn 4000 điểm mỗi nét

    /// <summary>
    /// Các đoạn còn thấy của nét sau những nét tẩy vẽ sau nó. Không bị tẩy → trả về chính nét đó;
    /// bị tẩy sạch → rỗng.
    /// </summary>
    public static IReadOnlyList<Stroke> Visible(Stroke stroke, IReadOnlyList<Stroke> laterErasers)
    {
        if (stroke.Points.Count == 0) return [];
        var area = Rect2.Of(stroke); // đường cong làm mượt nằm trong bao lồi các điểm
        var cuts = new List<(InkPoint A, InkPoint B, double Radius, Rect2 Box)>();
        foreach (var eraser in laterErasers)
        {
            double radius = InkTools.Thickness(eraser.Tool, eraser.Width) / 2;
            if (eraser.Points.Count == 0 || !Rect2.Of(eraser).Inflate(radius).Intersects(area)) continue;
            var path = Flatten(eraser, Math.Max(1, radius / 4));
            for (int i = 0; i < path.Count; i++)
            {
                var (a, b) = (path[Math.Max(0, i - 1)], path[i]);
                var box = Rect2.FromCorners(a.X, a.Y, b.X, b.Y).Inflate(radius);
                if (box.Intersects(area)) cuts.Add((a, b, radius, box));
            }
        }
        if (cuts.Count == 0) return [stroke];

        var samples = Flatten(stroke, 1);
        var erased = samples.Select(p => cuts.Any(c => c.Box.Contains(p.X, p.Y) && Distance(p, c.A, c.B) <= c.Radius))
            .ToArray();
        if (!erased.Contains(true)) return [stroke];

        var along = new double[samples.Count]; // chiều dài dọc nét tới từng mẫu
        for (int i = 1; i < samples.Count; i++)
            along[i] = along[i - 1] + Math.Sqrt(InkPoint.Dist2(samples[i - 1], samples[i]));

        bool pressure = InkTools.HasPressure(stroke);
        var pieces = new List<Stroke>();
        for (int i = 0; i < samples.Count; i++)
        {
            if (erased[i]) continue;
            int j = i;
            while (j + 1 < samples.Count && !erased[j + 1]) j++;
            bool cutStart = i > 0, cutEnd = j < samples.Count - 1;
            // Lùi đầu bị cắt nửa bề dày, để đầu tròn dừng đúng mép tẩy.
            double from = along[i] + (cutStart ? HalfWidth(stroke, samples[i], pressure) : 0);
            double to = along[j] - (cutEnd ? HalfWidth(stroke, samples[j], pressure) : 0);
            if (to < from) // đoạn ngắn hơn đầu tròn: còn một chấm, hoặc mảnh quá nhỏ thì bỏ
            {
                if (cutStart && cutEnd && along[j] - along[i] < HalfWidth(stroke, samples[i], pressure)) { i = j; continue; }
                from = to = !cutStart ? along[i] : !cutEnd ? along[j] : (along[i] + along[j]) / 2;
            }
            pieces.Add(Piece(stroke, samples, along, from, to, pressure));
            i = j;
        }
        return pieces;
    }

    /// <summary>Lấy mẫu đúng đường mà app vẽ: bezier bậc hai qua trung điểm các đoạn (DrawStrokeCore).</summary>
    internal static List<InkPoint> Flatten(Stroke s, double step)
    {
        var p = s.Points;
        var path = new List<InkPoint> { p[0] };
        var from = p[0];
        for (int i = 1; i < p.Count; i++)
        {
            bool last = i == p.Count - 1;
            var to = last ? p[i] : InkPoint.At(p[i], p[i + 1], 0.5);
            var control = last ? InkPoint.At(from, to, 0.5) : p[i]; // đoạn cuối là đoạn thẳng
            double length = Math.Sqrt(InkPoint.Dist2(from, control)) + Math.Sqrt(InkPoint.Dist2(control, to));
            int steps = Math.Max(1, (int)Math.Ceiling(length / step));
            for (int k = 1; k <= steps; k++)
            {
                double t = (double)k / steps;
                var point = InkPoint.At(InkPoint.At(from, control, t), InkPoint.At(control, to, t), t);
                path.Add(point with { P = p[i].P });
            }
            from = to;
        }
        return path;
    }

    internal static double HalfWidth(Stroke s, InkPoint at, bool pressure) =>
        InkTools.Thickness(s.Tool, s.Width) / 2 * (pressure ? InkTools.PressureFactor(at.P) : 1);

    /// <summary>Khoảng cách từ điểm tới đoạn thẳng ab.</summary>
    internal static double Distance(InkPoint p, InkPoint a, InkPoint b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, len2 = dx * dx + dy * dy;
        double t = len2 > 0 ? Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2, 0, 1) : 0;
        return Math.Sqrt(InkPoint.Dist2(p, InkPoint.At(a, b, t)));
    }

    private static Stroke Piece(Stroke source, List<InkPoint> samples, double[] along, double from, double to, bool pressure)
    {
        InkPoint At(double d)
        {
            int k = 0;
            while (k < along.Length - 2 && along[k + 1] < d) k++;
            double span = along[k + 1] - along[k];
            var next = samples[k + 1];
            return InkPoint.At(samples[k], next, span > 0 ? Math.Clamp((d - along[k]) / span, 0, 1) : 0) with { P = next.P };
        }

        var points = new List<InkPoint> { samples.Count > 1 ? At(from) : samples[0] };
        double spacing = Math.Max(Spacing, (to - from) / MaxPoints), last = from;
        for (int k = 0; k < samples.Count; k++)
        {
            if (along[k] <= last || along[k] >= to || along[k] - last < spacing) continue;
            points.Add(samples[k]);
            last = along[k];
        }
        if (to > from) points.Add(At(to));

        var piece = new Stroke { Tool = source.Tool, Color = source.Color, Width = source.Width, Points = points };
        // Đoạn có áp lực gần như không đổi sẽ được vẽ đều: đưa hệ số áp lực vào độ rộng để không đổi bề dày.
        if (pressure && !InkTools.HasPressure(piece))
            piece.Width = Math.Max(0.5, source.Width * InkTools.PressureFactor(points[0].P));
        return piece;
    }
}
