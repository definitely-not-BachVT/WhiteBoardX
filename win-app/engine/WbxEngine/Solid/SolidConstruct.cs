namespace WbxEngine.Solid;

/// <summary>
/// Điểm dựng thêm: chia đoạn từ điểm A đến điểm B theo tỉ lệ T (0 = A, 1 = B, 0,5 = trung điểm). A, B là chỉ số
/// trong danh sách đỉnh của khối nối tiếp các điểm dựng trước nó.
/// </summary>
public sealed class SolidPoint
{
    public string Label { get; set; } = "";
    public int A { get; set; }
    public int B { get; set; }
    public double T { get; set; } = 0.5;
}

/// <summary>Đoạn hoặc đa giác thiết diện đã chiếu; Hidden[i] là cạnh từ đỉnh i sang đỉnh kế tiếp.</summary>
public sealed record ViewPath(IReadOnlyList<(double X, double Y)> Points, IReadOnlyList<bool> Hidden);

/// <summary>Điểm, đoạn và thiết diện dựng trên khối đa diện lồi.</summary>
public static class SolidConstruct
{
    private const double Eps = 1e-9;

    /// <summary>Đỉnh của khối nối tiếp các điểm dựng (mọi điểm đều nằm trong hoặc trên khối).</summary>
    public static List<Vec3> AllPoints(SolidModel m, IEnumerable<SolidPoint> points)
    {
        var all = m.Vertices.ToList();
        foreach (var p in points) all.Add(all[p.A] + (all[p.B] - all[p.A]) * p.T);
        return all;
    }

    /// <summary>Đoạn nét đứt khi không nằm trên mặt nào thấy được (đi xuyên trong khối thì luôn khuất).</summary>
    public static bool Hidden(SolidModel m, IReadOnlyList<bool> faceVisible, Vec3 p, Vec3 q) =>
        !Enumerable.Range(0, m.Faces.Count).Any(f => faceVisible[f] && OnFace(m, f, p) && OnFace(m, f, q));

    private static bool OnFace(SolidModel m, int f, Vec3 p)
    {
        var n = m.Normal(f);
        double len = Math.Sqrt(n.Dot(n));
        return Math.Abs(n.Dot(p - m.Vertices[m.Faces[f][0]])) / len < 1e-7; // khối lồi: trên mặt phẳng của mặt và trong khối = trên mặt
    }

    /// <summary>
    /// Thiết diện của mặt phẳng qua a, b, c với khối: đa giác lồi theo thứ tự vòng, hoặc null nếu ba điểm thẳng hàng
    /// hay mặt phẳng chỉ chạm khối tại một điểm/cạnh.
    /// </summary>
    public static List<Vec3>? Section(SolidModel m, Vec3 a, Vec3 b, Vec3 c)
    {
        var n = (b - a).Cross(c - a);
        double len = Math.Sqrt(n.Dot(n));
        if (len < 1e-9) return null;
        n *= 1 / len;
        double Dist(Vec3 v) => n.Dot(v - a);
        var hits = new List<Vec3>();
        void Add(Vec3 v) { if (!hits.Any(h => (h - v).Dot(h - v) < 1e-14)) hits.Add(v); }
        foreach (var v in m.Vertices.Where(v => Math.Abs(Dist(v)) < Eps)) Add(v);
        foreach (var (i, j, _, _) in m.Edges())
        {
            double di = Dist(m.Vertices[i]), dj = Dist(m.Vertices[j]);
            if (di > Eps && dj < -Eps || di < -Eps && dj > Eps)
                Add(m.Vertices[i] + (m.Vertices[j] - m.Vertices[i]) * (di / (di - dj)));
        }
        if (hits.Count < 3) return null;
        // Xếp vòng quanh trọng tâm trong mặt phẳng cắt.
        var o = Vec3.Mean(hits);
        var u = hits.Select(h => h - o).First(d => d.Dot(d) > 1e-18);
        u *= 1 / Math.Sqrt(u.Dot(u));
        var w = n.Cross(u);
        return hits.OrderBy(h => Math.Atan2((h - o).Dot(w), (h - o).Dot(u))).ToList();
    }
}
