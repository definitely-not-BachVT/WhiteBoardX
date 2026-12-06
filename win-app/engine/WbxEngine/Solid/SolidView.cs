using WbxEngine.Ink;

namespace WbxEngine.Solid;

/// <summary>Một cạnh đã chiếu lên board; Hidden = vẽ nét đứt.</summary>
public readonly record struct ViewEdge(int A, int B, bool Hidden);

/// <summary>
/// Hình biểu diễn của khối: phép chiếu song song (giữ song song và tỉ lệ trung điểm như SGK), xoay quanh tâm khối.
/// Tọa độ ra là tọa độ board.
/// </summary>
public sealed record SolidView(IReadOnlyList<(double X, double Y)> Points, IReadOnlyList<ViewEdge> Edges,
    IReadOnlyList<bool> FaceVisible, Func<Vec3, (double X, double Y)> Project)
{
    /// <summary>Góc nhìn mặc định (độ): đáy thành hình bình hành, chiều sâu lùi lên trên-phải như hình SGK.</summary>
    public const double DefaultYaw = -25, DefaultPitch = 20;

    /// <summary>
    /// Xoay khối <paramref name="yaw"/> độ quanh trục đứng rồi nhìn từ trên xuống <paramref name="pitch"/> độ;
    /// tâm khối đặt tại (cx, cy), 1 đơn vị = <paramref name="scale"/> px.
    /// </summary>
    public static SolidView Of(SolidModel m, double yaw, double pitch, double cx, double cy, double scale)
    {
        double ya = yaw * Math.PI / 180, pa = pitch * Math.PI / 180;
        double cyw = Math.Cos(ya), syw = Math.Sin(ya), cp = Math.Cos(pa), sp = Math.Sin(pa);
        Vec3 Turn(Vec3 v) => new(v.X * cyw - v.Y * syw, v.X * syw + v.Y * cyw, v.Z);
        var center = m.Center;
        (double X, double Y) Project(Vec3 v)
        {
            var r = Turn(v - center);
            return (cx + scale * r.X, cy - scale * (r.Z * cp + r.Y * sp)); // xa hơn (y lớn) thì cao hơn trên màn
        }
        var points = m.Vertices.Select(Project).ToList();
        var toViewer = new Vec3(0, -cp, sp);
        var visible = Enumerable.Range(0, m.Faces.Count).Select(f => Turn(m.Normal(f)).Dot(toViewer) > 1e-9).ToList();
        var edges = m.Edges().Select(e => new ViewEdge(e.A, e.B, !visible[e.F1] && !visible[e.F2])).ToList();
        return new(points, edges, visible, Project);
    }

    public Rect2 Bounds() => new(Points.Min(p => p.X), Points.Min(p => p.Y), Points.Max(p => p.X), Points.Max(p => p.Y));

    /// <summary>Chỗ đặt nhãn đỉnh i: lệch <paramref name="gap"/> px ra xa tâm hình.</summary>
    public (double X, double Y) LabelAnchor(int i, double gap) => LabelAnchor(Points[i], gap);

    /// <summary>Chỗ đặt nhãn cho một điểm đã chiếu bất kỳ (điểm dựng): lệch ra xa tâm hình.</summary>
    public (double X, double Y) LabelAnchor((double X, double Y) pt, double gap)
    {
        double mx = Points.Average(p => p.X), my = Points.Average(p => p.Y);
        double dx = pt.X - mx, dy = pt.Y - my, len = Math.Sqrt(dx * dx + dy * dy);
        return len < 1e-9 ? (pt.X, pt.Y - gap) : (pt.X + gap * dx / len, pt.Y + gap * dy / len);
    }
}
