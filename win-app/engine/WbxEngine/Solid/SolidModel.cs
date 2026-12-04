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
    public Vec3 Center => Vec3.Mean(Vertices);

    public Vec3 Normal(int face)
    {
        var f = Faces[face];
        return (Vertices[f[1]] - Vertices[f[0]]).Cross(Vertices[f[2]] - Vertices[f[0]]);
    }

    /// <summary>Mỗi cạnh một lần (đỉnh nhỏ trước), kèm hai mặt kề.</summary>
    public IReadOnlyList<(int A, int B, int F1, int F2)> Edges()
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

/// <summary>Các khối có sẵn: hình chóp và lăng trụ đứng trên một đáy trong <see cref="Bases"/>.</summary>
public static class SolidPresets
{
    public const string Pyramid = "pyramid";
    public const string Prism = "prism";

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

    /// <summary>Số đỉnh của khối, hoặc 0 nếu kind/base không hợp lệ.</summary>
    public static int VertexCount(string kind, string baseName) =>
        !Bases.TryGetValue(baseName, out var b) ? 0 : kind switch { Pyramid => b.Length + 1, Prism => 2 * b.Length, _ => 0 };

    /// <summary>Tên đỉnh mặc định: S.ABCD cho chóp, ABC.A'B'C' cho lăng trụ.</summary>
    public static List<string> DefaultLabels(string kind, string baseName)
    {
        int n = Bases[baseName].Length;
        var names = Enumerable.Range(0, n).Select(i => ((char)('A' + i)).ToString()).ToList();
        return kind == Pyramid ? ["S", .. names] : [.. names, .. names.Select(s => s + "'")];
    }

    /// <summary>
    /// Dựng khối. Chóp: đỉnh S (chỉ số 0) ở độ cao <paramref name="height"/> trên tâm đáy (foot = -1) hoặc trên
    /// đỉnh đáy thứ foot (SA ⊥ đáy khi foot = 0). Lăng trụ: đứng, A' trên A.
    /// </summary>
    public static SolidModel Build(string kind, string baseName, int foot, double height)
    {
        var b = Bases[baseName].Select(p => new Vec3(p.X, p.Y, 0)).ToList();
        int n = b.Count;
        if (kind == Pyramid)
        {
            var under = foot >= 0 ? b[foot] : Vec3.Mean(b);
            var vertices = new List<Vec3> { under with { Z = height } };
            vertices.AddRange(b);
            var faces = new List<int[]> { Enumerable.Range(1, n).ToArray() };
            faces.AddRange(Enumerable.Range(0, n).Select(i => new[] { 0, 1 + i, 1 + (i + 1) % n }));
            return SolidModel.Build(vertices, faces);
        }
        var prism = b.Concat(b.Select(p => p with { Z = height })).ToList();
        var prismFaces = new List<int[]> { Enumerable.Range(0, n).ToArray(), Enumerable.Range(n, n).ToArray() };
        prismFaces.AddRange(Enumerable.Range(0, n).Select(i => new[] { i, (i + 1) % n, n + (i + 1) % n, n + i }));
        return SolidModel.Build(prism, prismFaces);
    }
}
