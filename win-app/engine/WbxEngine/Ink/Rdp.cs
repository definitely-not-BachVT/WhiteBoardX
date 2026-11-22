using System.Globalization;

namespace WbxEngine.Ink;

/// <summary>Ramer–Douglas–Peucker: rút gọn stroke, giữ các "góc" (tương đương engine JS đã test).</summary>
public static class Rdp
{
    /// <param name="eps">Khoảng cách cho phép (px).</param>
    public static IReadOnlyList<InkPoint> Simplify(IReadOnlyList<InkPoint> points, double eps = 1.5)
    {
        if (points.Count < 3) return points;
        var keep = new bool[points.Count];
        Recursive(points, eps, 0, points.Count - 1, keep);
        var outPts = new List<InkPoint>();
        for (int i = 0; i < points.Count; i++) if (keep[i]) outPts.Add(points[i]);
        return outPts;
    }

    private static void Recursive(IReadOnlyList<InkPoint> pts, double eps, int s, int e, bool[] keep)
    {
        var a = pts[s];
        var b = pts[e];
        double ax = a.X, ay = a.Y, bx = b.X, by = b.Y;
        double dx = bx - ax, dy = by - ay;
        double len2 = dx * dx + dy * dy;
        double eps2 = eps * eps;

        double maxD2 = 0;
        int maxI = -1;
        for (int i = s + 1; i < e; i++)
        {
            double d2;
            if (len2 == 0)
            {
                double ex = pts[i].X - ax, ey = pts[i].Y - ay;
                d2 = ex * ex + ey * ey;
            }
            else
            {
                double t = ((pts[i].X - ax) * dx + (pts[i].Y - ay) * dy) / len2;
                t = Math.Clamp(t, 0, 1);
                double px = ax + t * dx, py = ay + t * dy;
                double ex = pts[i].X - px, ey = pts[i].Y - py;
                d2 = ex * ex + ey * ey;
            }
            if (d2 > maxD2)
            {
                maxD2 = d2;
                maxI = i;
            }
        }

        if (maxD2 > eps2 && maxI != -1)
        {
            keep[maxI] = true;
            Recursive(pts, eps, s, maxI, keep);
            Recursive(pts, eps, maxI, e, keep);
        }

        keep[s] = true;
        keep[e] = true;
    }
}
