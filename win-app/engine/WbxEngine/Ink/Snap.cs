namespace WbxEngine.Ink;

public enum SnapType { Free, Line, Circle, Ellipse, Rect }

public readonly record struct SnapResult(SnapType Type, IReadOnlyList<InkPoint> Points, string? Source = null);

/// <summary>
/// Snap / straighten ("tính năng thần"): nhận stroke thô (đã RDP) → phát hiện
/// đường thẳng / tròn / elip / chữ nhật → trả hình chuẩn thay thế.
/// Ngưỡng tự quy theo kích thước (tol ≈ 2% đường chéo bounding box).
/// </summary>
public static class Snap
{
    public static SnapResult Detect(IReadOnlyList<InkPoint> points, double? tolOverride = null)
    {
        if (points is null || points.Count < 2)
            return new SnapResult(SnapType.Free, points ?? Array.Empty<InkPoint>());

        // 2 điểm = đường thẳng theo định nghĩa (RDP co nét thẳng về 2 đầu).
        if (points.Count == 2)
            return new SnapResult(SnapType.Line, new[] { points[0], points[1] }, "line");

        var bb = BBox(points);
        double diag = Math.Max(1, Math.Sqrt(bb.W * bb.W + bb.H * bb.H));
        double tol = tolOverride ?? diag * 0.02;
        double endDist2 = InkPoint.Dist2(points[0], points[^1]);
        bool closed = endDist2 < Math.Pow(tol * 3, 2);
        double aspect = Math.Abs(bb.W - bb.H) / Math.Max(1, Math.Max(bb.W, bb.H));

        // 1) Đường thẳng (nét hở, gần thẳng).
        if (!closed)
        {
            double lr = LineResidual(points);
            if (lr < tol)
                return new SnapResult(SnapType.Line, InterpLine(points[0], points[^1]), "line");
        }

        if (closed)
        {
            // 2) Vòng tròn: khớp Kåsa khá (residual < 6% bán kính) VÀ gần vuông.
            var cf = CircleFit(points);
            if (cf is { } cfv && cfv.Residual < Math.Max(tol, cfv.R * 0.06) && aspect < 0.12)
                return new SnapResult(SnapType.Circle, CircleArc(cfv.Cx, cfv.Cy, cfv.R, points), "circle");

            // 3) Elip: khớp theo trục bounding box (dải ±22% cho nét vẽ tay).
            if (bb.W > 4 && bb.H > 4 && aspect >= 0.12)
            {
                double ex = bb.W / 2, ey = bb.H / 2;
                double cx = bb.X0 + ex, cy = bb.Y0 + ey;
                int bad = 0;
                foreach (var p in points)
                {
                    double nx = (p.X - cx) / ex;
                    double ny = (p.Y - cy) / ey;
                    double v = nx * nx + ny * ny;
                    if (Math.Abs(v - 1) > 0.22) bad++;
                }
                if (bad < points.Count * 0.15)
                    return new SnapResult(SnapType.Ellipse, EllipseFull(cx, cy, ex, ey), "ellipse");
            }

            // 4) Hình chữ nhật: 4 "góc" bounding box đều có điểm stroke gần chúng.
            var rr = RectFit(points, tol);
            if (rr is { } rv) return rv;
        }

        return new SnapResult(SnapType.Free, points);
    }

    // ---------------- helpers ----------------

    public static (double X0, double Y0, double X1, double Y1, double W, double H) BBox(IReadOnlyList<InkPoint> points)
    {
        double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
        foreach (var p in points)
        {
            if (p.X < x0) x0 = p.X;
            if (p.Y < y0) y0 = p.Y;
            if (p.X > x1) x1 = p.X;
            if (p.Y > y1) y1 = p.Y;
        }
        return (x0, y0, x1, y1, x1 - x0, y1 - y0);
    }

    /// <summary>Dư sai lớn nhất so với đường thẳng least-squares (nét càng "thẳng" càng nhỏ).</summary>
    public static double LineResidual(IReadOnlyList<InkPoint> points)
    {
        int n = points.Count;
        if (n < 2) return 0;
        double sx = 0, sy = 0, sxx = 0, syy = 0, sxy = 0;
        foreach (var p in points)
        {
            sx += p.X; sy += p.Y; sxx += p.X * p.X; syy += p.Y * p.Y; sxy += p.X * p.Y;
        }
        double denom = n * sxx - sx * sx;
        double m = denom != 0 ? (n * sxy - sx * sy) / denom : 0;
        double b = (sy - m * sx) / n;
        double maxR = 0;
        foreach (var p in points)
            maxR = Math.Max(maxR, Math.Abs(p.Y - (m * p.X + b)));
        return maxR;
    }

    /// <summary>Phù vòng tròn (Kåsa least-squares, dịch centroid để ổn định số học).</summary>
    public static (double Cx, double Cy, double R, double Residual)? CircleFit(IReadOnlyList<InkPoint> points)
    {
        int n = points.Count;
        if (n < 3) return null;
        double ox = 0, oy = 0;
        foreach (var p in points) { ox += p.X; oy += p.Y; }
        ox /= n; oy /= n;

        double sxx = 0, syy = 0, sxy = 0, sxr = 0, syr = 0, sr = 0;
        foreach (var p in points)
        {
            double x = p.X - ox, y = p.Y - oy;
            double rr2 = x * x + y * y;
            sxx += x * x; syy += y * y; sxy += x * y;
            sxr += x * rr2; syr += y * rr2; sr += rr2;
        }

        // (x,y) đã dịch về centroid → Σx = Σy = 0; hệ 3×3 phân ly:
        //   a·Sxx + b·Sxy = sxr ;  a·Sxy + b·Syy = syr ;  c·n = sr
        double det = sxx * syy - sxy * sxy;
        if (Math.Abs(det) < 1e-9) return null;
        double a = sxr * syy / det;
        double b = syr * sxx / det;
        double c = sr / n;

        double cx = ox + a / 2, cy = oy + b / 2;
        double r2 = a * a / 4 + b * b / 4 + c;
        if (r2 <= 0) return null;
        double r = Math.Sqrt(r2);

        double maxR = 0;
        foreach (var p in points)
            maxR = Math.Max(maxR, Math.Abs(Math.Sqrt((p.X - cx) * (p.X - cx) + (p.Y - cy) * (p.Y - cy)) - r));
        return (cx, cy, r, maxR);
    }

    static IReadOnlyList<InkPoint> InterpLine(InkPoint a, InkPoint b, int steps = 4)
    {
        var outPts = new InkPoint[steps + 1];
        for (int i = 0; i <= steps; i++) outPts[i] = InkPoint.At(a, b, i / (double)steps);
        return outPts;
    }

    /// <summary>
    /// Đủ một vòng tròn, bắt đầu ở điểm đặt bút và đi theo chiều vẽ. Chỉ gọi cho nét đã coi là kín (hở tới ~6% đường
    /// chéo): đi theo góc đầu/cuối thì nét hở vài px thành cung ngắn, vòng tròn còn một gạch.
    /// </summary>
    static IReadOnlyList<InkPoint> CircleArc(double cx, double cy, double r, IReadOnlyList<InkPoint> points)
    {
        double a0 = Math.Atan2(points[0].Y - cy, points[0].X - cx);
        double area = 0; // diện tích có hướng: dấu cho chiều vẽ
        for (int i = 0; i < points.Count; i++)
        {
            var (p, q) = (points[i], points[(i + 1) % points.Count]);
            area += p.X * q.Y - q.X * p.Y;
        }
        double delta = area >= 0 ? 2 * Math.PI : -2 * Math.PI;
        const int steps = 64;
        var outPts = new List<InkPoint>(steps + 1);
        for (int i = 0; i <= steps; i++)
        {
            double a = a0 + delta * (i / (double)steps);
            outPts.Add(new InkPoint(cx + r * Math.Cos(a), cy + r * Math.Sin(a)));
        }
        return outPts;
    }

    static IReadOnlyList<InkPoint> EllipseFull(double cx, double cy, double rx, double ry)
    {
        const int steps = 32;
        var outPts = new List<InkPoint>(steps + 1);
        for (int i = 0; i <= steps; i++)
        {
            double a = i / (double)steps * 2 * Math.PI;
            outPts.Add(new InkPoint(cx + rx * Math.Cos(a), cy + ry * Math.Sin(a)));
        }
        return outPts;
    }

    static SnapResult? RectFit(IReadOnlyList<InkPoint> points, double tol)
    {
        var bb = BBox(points);
        var corners = new[]
        {
            new InkPoint(bb.X0, bb.Y0), new InkPoint(bb.X1, bb.Y0),
            new InkPoint(bb.X1, bb.Y1), new InkPoint(bb.X0, bb.Y1),
        };
        foreach (var c in corners)
        {
            double minD = double.MaxValue;
            foreach (var p in points)
                minD = Math.Min(minD, Math.Sqrt(InkPoint.Dist2(p, c)));
            if (minD > tol) return null; // thiếu một góc → không phải chữ nhật
        }
        return new SnapResult(SnapType.Rect, new[]
        {
            corners[0], corners[1], corners[2], corners[3], corners[0],
        }, "rect");
    }
}
