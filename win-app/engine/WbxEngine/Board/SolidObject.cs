using System.Text.Json;
using WbxEngine.Ink;
using WbxEngine.Solid;

namespace WbxEngine.Board;

/// <summary>props của object <c>type:"geometry3d"</c>, khóa camelCase, tọa độ board.</summary>
public sealed class SolidProps
{
    /// <summary><see cref="SolidPresets.Pyramid"/> hoặc <see cref="SolidPresets.Prism"/>.</summary>
    public string Kind { get; set; } = SolidPresets.Pyramid;
    /// <summary>Khóa trong <see cref="SolidPresets.Bases"/>.</summary>
    public string Base { get; set; } = "square";
    /// <summary>Chóp: chân đường cao, -1 = tâm đáy, i = đỉnh đáy thứ i (0 là A). Lăng trụ bỏ qua.</summary>
    public int Foot { get; set; } = -1;
    /// <summary>Chiều cao, đơn vị là cạnh AB.</summary>
    public double Height { get; set; } = 1.2;
    /// <summary>Tên đỉnh theo thứ tự đỉnh của khối (chóp: S trước).</summary>
    public List<string> Labels { get; set; } = new();
    /// <summary>Tâm khối trên board.</summary>
    public double X { get; set; }
    public double Y { get; set; }
    /// <summary>Số px của một đơn vị.</summary>
    public double Size { get; set; } = 140;
    public double Yaw { get; set; } = SolidView.DefaultYaw;
    public double Pitch { get; set; } = SolidView.DefaultPitch;
    /// <summary>Điểm dựng thêm; chỉ số điểm i trong danh sách chung là số đỉnh + i.</summary>
    public List<SolidPoint> Points { get; set; } = new();
    /// <summary>Đoạn nối hai điểm (chỉ số trong danh sách đỉnh + điểm).</summary>
    public List<int[]> Segments { get; set; } = new();
    /// <summary>Thiết diện: mặt phẳng qua ba điểm (chỉ số trong danh sách đỉnh + điểm).</summary>
    public List<int[]> Sections { get; set; } = new();
}

/// <summary>
/// Phần dựng thêm đã chiếu: mọi điểm (đỉnh rồi điểm dựng), đoạn, và thiết diện (null nếu mặt phẳng không cắt ra
/// đa giác).
/// </summary>
public sealed record SolidExtras(IReadOnlyList<(double X, double Y)> Points, IReadOnlyList<ViewPath> Segments,
    IReadOnlyList<ViewPath?> Sections);

public static class SolidObject
{
    public const string Type = "geometry3d";

    /// <summary>
    /// Cỡ chuẩn (px mỗi đơn vị) mà mọi kích thước nét và nhãn được đặt theo; khối lớn hơn thì nét, nhãn, khoảng trống
    /// to theo, để khối chèn ở mức zoom nào cũng có nét như nhau trên màn và thu phóng cùng bảng.
    /// </summary>
    public const double RefSize = 140;

    /// <summary>Khoảng trống quanh hình cho nhãn đỉnh (px ở cỡ chuẩn).</summary>
    public const double LabelGap = 14, Padding = 28;

    /// <summary>Hệ số nhân kích thước nét và nhãn của khối.</summary>
    public static double Unit(SolidProps p) => p.Size / RefSize;
    public const double MaxPitch = 89;

    private static readonly JsonSerializerOptions Camel = new(JsonSerializerDefaults.Web);

    public static ObjectJson Create(string id, SolidProps props) => new()
    {
        Id = id,
        Type = Type,
        Props = JsonSerializer.SerializeToElement(props, Camel).EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.Clone()),
    };

    public static SolidModel Model(SolidProps p) => SolidPresets.Build(p.Kind, p.Base, p.Foot, p.Height);

    public static SolidView View(SolidProps p) => SolidView.Of(Model(p), p.Yaw, p.Pitch, p.X, p.Y, p.Size);

    public const int MaxPoints = 26, MaxSegments = 40, MaxSections = 4;

    /// <summary>Tên đỉnh nối tiếp tên điểm dựng, theo chỉ số chung.</summary>
    public static List<string> AllLabels(SolidProps p) => [.. p.Labels, .. p.Points.Select(q => q.Label)];

    /// <summary>
    /// Cạnh cần vẽ. Đa diện: mọi cạnh. Khối tròn xoay (đa diện nhiều mặt): chỉ viền đáy, đường sinh biên (một mặt
    /// kề thấy, một khuất) và xích đạo của cầu; viền đáy và xích đạo nửa sau tự thành nét đứt.
    /// </summary>
    public static IEnumerable<ViewEdge> Outline(SolidProps p, SolidView view)
    {
        if (!SolidPresets.IsCurved(p.Kind)) return view.Edges;
        var m = Model(p);
        int caps = SolidPresets.CapCount(p.Kind);
        double equator = SolidPresets.Radius;
        bool Equator(int a, int b) => p.Kind == SolidPresets.Sphere
            && Math.Abs(m.Vertices[a].Z - equator) < 1e-9 && Math.Abs(m.Vertices[b].Z - equator) < 1e-9;
        return m.Edges().Zip(view.Edges, (e, v) =>
                e.F1 < caps || e.F2 < caps || Equator(e.A, e.B) ? v
                : view.FaceVisible[e.F1] != view.FaceVisible[e.F2] && p.Kind != SolidPresets.Sphere ? v with { Hidden = false }
                : (ViewEdge?)null)
            .OfType<ViewEdge>();
    }

    /// <summary>Điểm mang tên trên board: đỉnh khối đa diện, hoặc đỉnh nón và các tâm của khối tròn xoay.</summary>
    public static List<(double X, double Y)> LabelPoints(SolidProps p, SolidView view) =>
        SolidPresets.IsCurved(p.Kind) ? SolidPresets.Centers(p.Kind, Model(p)).Select(view.Project).ToList() : [.. view.Points];

    public static SolidExtras Extras(SolidProps p, SolidView view)
    {
        var model = Model(p);
        var all = SolidConstruct.AllPoints(model, p.Points);
        ViewPath Path(IReadOnlyList<Vec3> pts, bool closed)
        {
            int edges = closed ? pts.Count : pts.Count - 1;
            return new(pts.Select(view.Project).ToList(), Enumerable.Range(0, edges)
                .Select(i => SolidConstruct.Hidden(model, view.FaceVisible, pts[i], pts[(i + 1) % pts.Count])).ToList());
        }
        return new(all.Select(view.Project).ToList(),
            p.Segments.Select(s => Path([all[s[0]], all[s[1]]], closed: false)).ToList(),
            p.Sections.Select(s => SolidConstruct.Section(model, all[s[0]], all[s[1]], all[s[2]]) is { } poly
                ? Path(poly, closed: true) : null).ToList());
    }

    public static Rect2 Bounds(SolidProps p) => View(p).Bounds().Inflate(Padding * Unit(p));

    /// <summary>
    /// Nối các cạnh liền nhau cùng kiểu (thấy/khuất) thành đường gấp khúc, dừng ở điểm có ba cạnh trở lên. Vẽ cả
    /// đường một lần thì mẫu nét đứt chạy liên tục, không bắt đầu lại ở từng đoạn ngắn của viền tròn. Đường khép kín
    /// có đỉnh cuối trùng đỉnh đầu.
    /// </summary>
    public static List<(List<int> Path, bool Hidden)> Chains(IEnumerable<ViewEdge> edges)
    {
        var result = new List<(List<int>, bool)>();
        foreach (var group in edges.GroupBy(e => e.Hidden))
        {
            var list = group.ToList();
            var used = new bool[list.Count];
            var at = new Dictionary<int, List<int>>();
            for (int i = 0; i < list.Count; i++)
                foreach (int v in new[] { list[i].A, list[i].B })
                    (at.TryGetValue(v, out var l) ? l : at[v] = new()).Add(i);
            void Grow(List<int> path)
            {
                while (path[^1] != path[0] && at[path[^1]] is { Count: 2 } next && next.FirstOrDefault(i => !used[i], -1) is var i and >= 0)
                {
                    used[i] = true;
                    path.Add(list[i].A == path[^1] ? list[i].B : list[i].A);
                }
            }
            for (int s = 0; s < list.Count; s++)
            {
                if (used[s]) continue;
                used[s] = true;
                var path = new List<int> { list[s].A, list[s].B };
                Grow(path);
                if (path[^1] != path[0]) { path.Reverse(); Grow(path); }
                result.Add((path, group.Key));
            }
        }
        return result;
    }

    public static ObjectJson Moved(ObjectJson obj, double dx, double dy)
    {
        var p = Read(obj)!;
        p.X += dx;
        p.Y += dy;
        return Create(obj.Id, p);
    }

    /// <summary>Xoay thêm (độ); yaw quay vòng trong [-180, 180), pitch kẹp trong ±<see cref="MaxPitch"/>.</summary>
    public static SolidProps Rotated(SolidProps p, double dYaw, double dPitch)
    {
        double yaw = (p.Yaw + dYaw) % 360;
        p.Yaw = yaw >= 180 ? yaw - 360 : yaw < -180 ? yaw + 360 : yaw;
        p.Pitch = Math.Clamp(p.Pitch + dPitch, -MaxPitch, MaxPitch);
        return p;
    }

    /// <summary>null nếu không phải khối hoặc props hỏng/ngoài khoảng (file board sửa tay).</summary>
    public static SolidProps? Read(ObjectJson obj)
    {
        if (obj.Type != Type) return null;
        SolidProps? p;
        try { p = JsonSerializer.SerializeToElement(obj.Props).Deserialize<SolidProps>(Camel); }
        catch (JsonException) { return null; }
        if (p?.Labels is null || p.Kind is null || p.Base is null) return null;
        int n = SolidPresets.LabelCount(p.Kind, p.Base);
        bool curved = SolidPresets.IsCurved(p.Kind);
        bool ok = n > 0
            && (curved || p.Foot >= -1 && p.Foot < SolidPresets.Bases[p.Base].Length)
            && p.Height is >= 0.1 and <= 10
            && p.Size is >= 10 and <= 2000
            && Math.Abs(p.X) < 1e7 && Math.Abs(p.Y) < 1e7 // cũng loại NaN
            && Math.Abs(p.Yaw) <= 360 && Math.Abs(p.Pitch) <= MaxPitch
            && p.Labels.Count == n && p.Labels.All(l => l is { Length: > 0 and <= 4 })
            && p.Points is { Count: <= MaxPoints } && p.Segments is { Count: <= MaxSegments }
            && p.Sections is { Count: <= MaxSections }
            && !(curved && p.Points.Count + p.Segments.Count + p.Sections.Count > 0); // chưa dựng hình trên khối tròn xoay
        if (!ok) return null;
        for (int i = 0; i < p.Points.Count; i++) // điểm chỉ dựa trên đỉnh và điểm dựng trước nó
            if (p.Points[i] is not { Label: { Length: > 0 and <= 4 }, T: >= 0 and <= 1 } q
                || q.A < 0 || q.B < 0 || q.A >= n + i || q.B >= n + i)
                return null;
        int total = n + p.Points.Count;
        bool Refs(List<int[]> list, int size) => list.All(r => r is not null && r.Length == size && r.All(k => k >= 0 && k < total));
        return Refs(p.Segments, 2) && Refs(p.Sections, 3) ? p : null;
    }
}
