namespace WbxEngine.Solid;

public readonly record struct Vec3(double X, double Y, double Z)
{
    public static Vec3 operator +(Vec3 a, Vec3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vec3 operator -(Vec3 a, Vec3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static Vec3 operator *(Vec3 a, double k) => new(a.X * k, a.Y * k, a.Z * k);
    public double Dot(Vec3 o) => X * o.X + Y * o.Y + Z * o.Z;
    public Vec3 Cross(Vec3 o) => new(Y * o.Z - Z * o.Y, Z * o.X - X * o.Z, X * o.Y - Y * o.X);
    public static Vec3 Mean(IEnumerable<Vec3> ps)
    {
        var list = ps.ToList();
        return list.Aggregate(new Vec3(), (a, b) => a + b) * (1.0 / list.Count);
    }
}

/// <summary>
/// Khối đa diện lồi: đỉnh (x phải, y vào sâu, z lên; đáy nằm ở z = 0) và mặt. Mỗi mặt là danh sách chỉ số đỉnh,
/// xếp sao cho pháp tuyến (theo quy tắc bàn tay phải) hướng ra ngoài khối.
/// </summary>
public sealed record SolidModel(IReadOnlyList<Vec3> Vertices, IReadOnlyList<int[]> Faces)
{
    private (IReadOnlyList<int[]> Of, IReadOnlyList<(int A, int B, int F1, int F2)> Edges)? _edges; // `with` sao chép trường: so theo Faces

    public Vec3 Center => Vec3.Mean(Vertices);

    public Vec3 Normal(int face)
    {
        var f = Faces[face];
        return (Vertices[f[1]] - Vertices[f[0]]).Cross(Vertices[f[2]] - Vertices[f[0]]);
    }

    /// <summary>Mỗi cạnh một lần (đỉnh nhỏ trước), kèm hai mặt kề.</summary>
    public IReadOnlyList<(int A, int B, int F1, int F2)> Edges()
    {
        if (_edges is not { } e || e.Of != Faces) _edges = e = (Faces, FindEdges());
        return e.Edges;
    }

    private IReadOnlyList<(int A, int B, int F1, int F2)> FindEdges()
    {
        var seen = new Dictionary<(int, int), int>();
        var edges = new List<(int, int, int, int)>();
        for (int f = 0; f < Faces.Count; f++)
            for (int i = 0; i < Faces[f].Length; i++)
            {
                int a = Faces[f][i], b = Faces[f][(i + 1) % Faces[f].Length];
                var key = (Math.Min(a, b), Math.Max(a, b));
                if (seen.TryGetValue(key, out int other)) edges.Add((key.Item1, key.Item2, other, f));
                else seen[key] = f;
            }
        return edges;
    }

    /// <summary>Đa diện từ đáy (z = 0) và các đỉnh trên; mặt được xoay chiều cho pháp tuyến hướng ra xa tâm.</summary>
    internal static SolidModel Build(IReadOnlyList<Vec3> vertices, IEnumerable<int[]> faces)
    {
        var center = Vec3.Mean(vertices);
        var oriented = faces.Select(f =>
        {
            var n = (vertices[f[1]] - vertices[f[0]]).Cross(vertices[f[2]] - vertices[f[0]]);
            return n.Dot(Vec3.Mean(f.Select(i => vertices[i])) - center) >= 0 ? f : f.Reverse().ToArray();
        }).ToList();
        return new(vertices, oriented);
    }
}

/// <summary>
/// Các khối có sẵn: hình chóp và lăng trụ đứng trên một đáy trong <see cref="Bases"/>; khối tròn xoay (nón, trụ,
/// nón cụt, cầu) dựng thành đa diện nhiều mặt để dùng chung phép chiếu và quy tắc nét khuất.
/// </summary>
public static class SolidPresets
{
    public const string Pyramid = "pyramid";
    public const string Prism = "prism";
    public const string Cone = "cone", Cylinder = "cylinder", Frustum = "frustum", Sphere = "sphere";

    /// <summary>Bán kính đáy (cầu: bán kính cầu) và số cạnh của đa giác xấp xỉ đường tròn.</summary>
    public const double Radius = 0.6;
    public const int Segments = 72, SphereBands = 24;

    public static bool IsCurved(string kind) => kind is Cone or Cylinder or Frustum or Sphere;

    /// <summary>Số mặt đáy đứng đầu danh sách mặt (nón 1, trụ và nón cụt 2, cầu 0); còn lại là mặt xung quanh.</summary>
    public static int CapCount(string kind) => kind switch { Cone => 1, Cylinder or Frustum => 2, _ => 0 };

    /// <summary>
    /// Đáy, đỉnh theo thứ tự A, B, C, … (y lớn là xa). Như hình SGK: tam giác có B ở trước và AC ở sau; tứ giác có
    /// AB ở trước, D ở sau-trái.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, (double X, double Y)[]> Bases =
        new Dictionary<string, (double, double)[]>
        {
            ["triangle"] = Turn15([(0, 0), (0.35, -0.8), (1.2, 0)]),
            ["equilateral"] = Turn15([(0, 0), (0.5, -Math.Sqrt(3) / 2), (1, 0)]),
            ["rightTriangle"] = Turn15([(-0.7, 0.7), (0, 0), (0.7, 0.7)]), // vuông tại B
            ["square"] = [(0, 0), (1, 0), (1, 1), (0, 1)],
            ["rectangle"] = [(0, 0), (1, 0), (1, 1.6), (0, 1.6)],
            ["rhombus"] = [(0, 0), (1, 0), (1.5, 0.866), (0.5, 0.866)], // góc A = 60°
            ["trapezoid"] = [(0, 0), (2, 0), (1.5, 0.8), (0.5, 0.8)],   // đáy lớn AB = 2 lần đáy nhỏ CD
        };

    /// <summary>Xoay 15° ngược chiều góc nhìn mặc định: ở góc nhìn đó B nằm trước, hơi lệch trái, không che A.</summary>
    private static (double X, double Y)[] Turn15((double X, double Y)[] pts)
    {
        double a = 15 * Math.PI / 180;
        return pts.Select(p => (p.X * Math.Cos(a) - p.Y * Math.Sin(a), p.X * Math.Sin(a) + p.Y * Math.Cos(a))).ToArray();
    }

    /// <summary>
    /// Số tên điểm của khối: đa diện thì bằng số đỉnh; khối tròn xoay thì là các tâm và đỉnh nón (đáy phải để trống).
    /// 0 nếu kind/base không hợp lệ.
    /// </summary>
    public static int LabelCount(string kind, string baseName) =>
        IsCurved(kind) ? (baseName != "" ? 0 : kind == Sphere ? 1 : 2) : VertexCount(kind, baseName);

    /// <summary>Điểm mang tên của khối tròn xoay: đỉnh và tâm đáy (nón), tâm hai đáy (trụ, nón cụt), tâm (cầu).</summary>
    public static List<Vec3> Centers(string kind, SolidModel m) => kind switch
    {
        Cone => [m.Vertices[0], Vec3.Mean(m.Vertices.Skip(1))],
        Cylinder or Frustum => [Vec3.Mean(m.Vertices.Take(Segments)), Vec3.Mean(m.Vertices.Skip(Segments))],
        _ => [m.Center],
    };

    /// <summary>Số đỉnh của khối, hoặc 0 nếu kind/base không hợp lệ.</summary>
    public static int VertexCount(string kind, string baseName) =>
        !Bases.TryGetValue(baseName, out var b) ? 0 : kind switch { Pyramid => b.Length + 1, Prism => 2 * b.Length, _ => 0 };

    /// <summary>Tên đỉnh mặc định: S.ABCD cho chóp, ABC.A'B'C' cho lăng trụ.</summary>
    public static List<string> DefaultLabels(string kind, string baseName)
    {
        if (IsCurved(kind)) return kind switch { Cone => ["S", "O"], Sphere => ["O"], _ => ["O", "O'"] };
        int n = Bases[baseName].Length;
        var names = Enumerable.Range(0, n).Select(i => ((char)('A' + i)).ToString()).ToList();
        return kind == Pyramid ? ["S", .. names] : [.. names, .. names.Select(s => s + "'")];
    }

    /// <summary>
    /// Dựng khối. Chóp: đỉnh S (chỉ số 0) ở độ cao <paramref name="height"/> trên tâm đáy (foot = -1) hoặc trên
    /// đỉnh đáy thứ foot (SA ⊥ đáy khi foot = 0). Lăng trụ: đứng, A' trên A.
    /// </summary>
    public static SolidModel Build(string kind, string baseName, int foot, double height) =>
        // Mỗi khung hình vẽ lại mọi khối; khối tròn xoay có hàng nghìn mặt nên giữ lại bản đã dựng (mô hình bất biến).
        // shortcut: bộ nhớ đệm không giới hạn (chiều cao chỉ lấy từ khối có sẵn), giới hạn nó khi cho kéo sửa kích thước.
        Cache.GetOrAdd((kind, baseName, foot, height), k => Create(k.Kind, k.Base, k.Foot, k.Height));

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string Kind, string Base, int Foot, double Height), SolidModel> Cache = new();

    private static SolidModel Create(string kind, string baseName, int foot, double height)
    {
        if (kind == Sphere) return UvSphere();
        if (IsCurved(kind))
        {
            var circle = Enumerable.Range(0, Segments).Select(i => 2 * Math.PI * i / Segments)
                .Select(a => new Vec3(Radius * Math.Cos(a), Radius * Math.Sin(a), 0)).ToList();
            return kind == Cone ? BuildPyramid(circle, -1, height)
                : BuildPrism(circle, circle.Select(p => (kind == Frustum ? p * 0.5 : p) with { Z = height }).ToList());
        }
        var b = Bases[baseName].Select(p => new Vec3(p.X, p.Y, 0)).ToList();
        return kind == Pyramid ? BuildPyramid(b, foot, height) : BuildPrism(b, b.Select(p => p with { Z = height }).ToList());
    }

    private static SolidModel BuildPyramid(List<Vec3> b, int foot, double height)
    {
        int n = b.Count;
        var under = foot >= 0 ? b[foot] : Vec3.Mean(b);
        var vertices = new List<Vec3> { under with { Z = height } };
        vertices.AddRange(b);
        var faces = new List<int[]> { Enumerable.Range(1, n).ToArray() };
        faces.AddRange(Enumerable.Range(0, n).Select(i => new[] { 0, 1 + i, 1 + (i + 1) % n }));
        return SolidModel.Build(vertices, faces);
    }

    /// <summary>Lăng trụ (hoặc nón cụt) từ đáy dưới và đáy trên cùng số đỉnh; mặt 0, 1 là hai đáy.</summary>
    private static SolidModel BuildPrism(List<Vec3> b, List<Vec3> top)
    {
        int n = b.Count;
        var prism = b.Concat(top).ToList();
        var prismFaces = new List<int[]> { Enumerable.Range(0, n).ToArray(), Enumerable.Range(n, n).ToArray() };
        prismFaces.AddRange(Enumerable.Range(0, n).Select(i => new[] { i, (i + 1) % n, n + (i + 1) % n, n + i }));
        return SolidModel.Build(prism, prismFaces);
    }

    /// <summary>Cầu bán kính <see cref="Radius"/>: hai cực và các vòng vĩ tuyến, vòng giữa là xích đạo (z = Radius).</summary>
    private static SolidModel UvSphere()
    {
        int n = Segments, rings = SphereBands - 1;
        var v = new List<Vec3> { new(0, 0, 0), new(0, 0, 2 * Radius) };
        for (int i = 1; i <= rings; i++)
        {
            double lat = -Math.PI / 2 + Math.PI * i / SphereBands;
            for (int j = 0; j < n; j++)
            {
                double lon = 2 * Math.PI * j / n;
                v.Add(new(Radius * Math.Cos(lat) * Math.Cos(lon), Radius * Math.Cos(lat) * Math.Sin(lon), Radius * (1 + Math.Sin(lat))));
            }
        }
        int At(int ring, int j) => 2 + (ring - 1) * n + (j % n);
        var faces = new List<int[]>();
        for (int j = 0; j < n; j++)
        {
            faces.Add([0, At(1, j), At(1, j + 1)]);
            faces.Add([1, At(rings, j), At(rings, j + 1)]);
            for (int i = 1; i < rings; i++) faces.Add([At(i, j), At(i, j + 1), At(i + 1, j + 1), At(i + 1, j)]);
        }
        return SolidModel.Build(v, faces);
    }
}
