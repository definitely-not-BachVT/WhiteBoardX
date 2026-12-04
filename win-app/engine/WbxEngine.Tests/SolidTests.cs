using System.Text.Json;
using WbxEngine.Board;
using WbxEngine.Ink;
using WbxEngine.Solid;
using Xunit;

namespace WbxEngine.Tests;

public class SolidTests
{
    public static TheoryData<string, string, int> AllPresets()
    {
        var data = new TheoryData<string, string, int>();
        foreach (var b in SolidPresets.Bases.Keys)
        {
            data.Add(SolidPresets.Pyramid, b, -1);
            data.Add(SolidPresets.Pyramid, b, 0);
            data.Add(SolidPresets.Prism, b, -1);
        }
        return data;
    }

    private static SolidProps Props(string kind = SolidPresets.Prism, string baseName = "square", double height = 1) => new()
    {
        Kind = kind, Base = baseName, Height = height, X = 500, Y = 400,
        Labels = SolidPresets.DefaultLabels(kind, baseName),
    };

    private static string Name(SolidProps p, ViewEdge e) =>
        string.Join("", new[] { p.Labels[e.A], p.Labels[e.B] }.Order(StringComparer.Ordinal));

    [Theory]
    [MemberData(nameof(AllPresets))]
    public void Presets_AreClosedConvexWithOutwardFaces(string kind, string baseName, int foot)
    {
        var m = SolidPresets.Build(kind, baseName, foot, 1.2);
        Assert.Equal(SolidPresets.VertexCount(kind, baseName), m.Vertices.Count);
        Assert.Equal(2, m.Vertices.Count - m.Edges().Count + m.Faces.Count); // Euler
        Assert.Equal(m.Faces.Sum(f => f.Length), 2 * m.Edges().Count);        // mỗi cạnh đúng hai mặt
        for (int f = 0; f < m.Faces.Count; f++)
        {
            var n = m.Normal(f);
            var p0 = m.Vertices[m.Faces[f][0]];
            Assert.All(m.Faces[f], i => Assert.True(Math.Abs(n.Dot(m.Vertices[i] - p0)) < 1e-9)); // mặt phẳng
            Assert.All(Enumerable.Range(0, m.Vertices.Count).Except(m.Faces[f]),
                i => Assert.True(n.Dot(m.Vertices[i] - p0) < -1e-9)); // lồi, pháp tuyến ra ngoài
        }
    }

    [Fact]
    public void Cube_DefaultView_HidesThreeEdgesAtTheBackBottomCorner()
    {
        var p = Props();
        var hidden = SolidObject.View(p).Edges.Where(e => e.Hidden).ToList();
        Assert.Equal(3, hidden.Count);
        var corner = hidden.SelectMany(e => new[] { e.A, e.B }).GroupBy(i => i).Single(g => g.Count() == 3).Key;
        Assert.Equal("D", p.Labels[corner]);
    }

    [Fact]
    public void SquarePyramid_DefaultView_LikeTextbook()
    {
        var p = Props(SolidPresets.Pyramid, height: 1.2);
        var view = SolidObject.View(p);
        Assert.Equal(["AD", "CD", "DS"], view.Edges.Where(e => e.Hidden).Select(e => Name(p, e)).Order());
        Assert.True(view.Points[0].Y < view.Points.Skip(1).Min(q => q.Y)); // S trên cùng
    }

    [Fact]
    public void Pyramid_FromAbove_HasNoHiddenEdges()
    {
        var p = Props(SolidPresets.Pyramid);
        p.Pitch = SolidObject.MaxPitch;
        Assert.DoesNotContain(SolidObject.View(p).Edges, e => e.Hidden);
    }

    [Fact]
    public void Projection_IsParallel_KeepsMidpoints()
    {
        var m = SolidPresets.Build(SolidPresets.Prism, "triangle", -1, 1.5);
        var mid = m with { Vertices = [.. m.Vertices, (m.Vertices[0] + m.Vertices[4]) * 0.5] };
        var v = SolidView.Of(mid, 37, 52, 0, 0, 100);
        var (a, b, c) = (v.Points[0], v.Points[4], v.Points[^1]);
        Assert.Equal((a.X + b.X) / 2, c.X, 9);
        Assert.Equal((a.Y + b.Y) / 2, c.Y, 9);
    }

    [Fact]
    public void Rotated_WrapsYawAndClampsPitch()
    {
        var p = SolidObject.Rotated(Props(), 250, 100);
        Assert.Equal(SolidView.DefaultYaw + 250 - 360, p.Yaw, 9);
        Assert.Equal(SolidObject.MaxPitch, p.Pitch);
    }

    [Fact]
    public void Json_RoundTrips()
    {
        var p = Props(SolidPresets.Pyramid, "trapezoid", 2);
        p.Foot = 0;
        p.Labels[0] = "O";
        var doc = new BoardDocument { Objects = [SolidObject.Create("s1", p)] };
        var back = SolidObject.Read(BoardJson.Deserialize(BoardJson.Serialize(doc))!.Objects[0])!;
        Assert.Equal(JsonSerializer.Serialize(p), JsonSerializer.Serialize(back));
    }

    [Theory]
    [InlineData("yaw", "\"NaN\"")]
    [InlineData("x", "\"1e400\"")]
    [InlineData("size", "1e12")]
    [InlineData("height", "0")]
    [InlineData("foot", "4")]
    [InlineData("pitch", "90")]
    [InlineData("base", "\"hexagon\"")]
    [InlineData("kind", "null")]
    [InlineData("labels", "[\"S\",\"A\"]")]
    [InlineData("labels", "[\"S\",\"A\",\"B\",\"C\",\"\"]")]
    public void Read_RejectsBrokenProps(string key, string json)
    {
        var obj = SolidObject.Create("s1", Props(SolidPresets.Pyramid));
        obj.Props[key] = JsonDocument.Parse(json).RootElement.Clone();
        Assert.Null(SolidObject.Read(obj));
        Assert.Null(BoardObjects.Bounds(obj));
    }

    [Fact]
    public void Select_HitsAndMovesSolid()
    {
        var engine = new InkEngine();
        var p = Props();
        engine.Load([], [SolidObject.Create("s1", p)]);
        var sel = BoardSelection.At(engine.Strokes, engine.Objects, p.X, p.Y, 4)!;
        Assert.Equal(["s1"], sel.ObjectIds);
        engine.Move(sel, 30, -20);
        var moved = SolidObject.Read(engine.Objects[0])!;
        Assert.Equal((530.0, 380.0), (moved.X, moved.Y));
        Assert.Equal(p.Yaw, moved.Yaw);
    }

    [Fact]
    public void AddObject_IsOneUndoStep()
    {
        var engine = new InkEngine();
        Assert.True(engine.AddObject(SolidObject.Create("s1", Props())));
        Assert.Single(engine.Objects);
        Assert.True(engine.Undo());
        Assert.Empty(engine.Objects);
    }

    private static SolidPoint Mid(string label, int a, int b, double t = 0.5) => new() { Label = label, A = a, B = b, T = t };

    private static double Dist(Vec3 a, Vec3 b) => Math.Sqrt((a - b).Dot(a - b));

    [Fact]
    public void Cube_SectionThroughThreeMidpoints_IsRegularHexagon()
    {
        var m = SolidPresets.Build(SolidPresets.Prism, "square", -1, 1); // A B C D A' B' C' D' = 0..7
        var all = SolidConstruct.AllPoints(m, [Mid("M", 0, 1), Mid("N", 2, 6), Mid("P", 7, 4)]);
        var hex = SolidConstruct.Section(m, all[8], all[9], all[10])!;
        Assert.Equal(6, hex.Count);
        var sides = hex.Select((v, i) => Dist(v, hex[(i + 1) % 6])).ToList();
        Assert.All(sides, d => Assert.Equal(Math.Sqrt(2) / 2, d, 9));
    }

    [Fact]
    public void Pyramid_SectionThroughMidpointsOfLateralEdges_IsParallelToBase()
    {
        var m = SolidPresets.Build(SolidPresets.Pyramid, "square", -1, 1.2); // S A B C D = 0..4
        var all = SolidConstruct.AllPoints(m, [Mid("M", 0, 1), Mid("N", 0, 2), Mid("P", 0, 3)]);
        var quad = SolidConstruct.Section(m, all[5], all[6], all[7])!;
        Assert.Equal(4, quad.Count);
        Assert.All(quad, v => Assert.Equal(0.6, v.Z, 9));
    }

    [Fact]
    public void Section_CollinearOrTouching_IsNull()
    {
        var m = SolidPresets.Build(SolidPresets.Prism, "square", -1, 1);
        var all = SolidConstruct.AllPoints(m, [Mid("M", 0, 1)]);
        Assert.Null(SolidConstruct.Section(m, all[0], all[1], all[8]));               // A, B, trung điểm AB
        Assert.Null(SolidConstruct.Section(m, all[0], new Vec3(-1, 1, 0), new Vec3(-1, 0, 1))); // chỉ chạm tại A
    }

    [Fact]
    public void Segments_OnVisibleFaceSolid_ThroughInsideDashed()
    {
        var p = Props(SolidPresets.Pyramid, height: 1.2); // S A B C D = 0..4
        p.Points = [Mid("M", 1, 2), Mid("O", 1, 3)];       // M trung điểm AB, O tâm đáy
        p.Segments = [[0, 5], [0, 6], [1, 3]];              // SM trên mặt SAB, SO trong khối, AC trên đáy khuất
        var extras = SolidObject.Extras(p, SolidObject.View(p));
        Assert.Equal([false, true, true], extras.Segments.Select(s => s.Hidden[0]));
    }

    [Fact]
    public void Extras_SectionEdgesFollowFaces()
    {
        var p = Props(); // lập phương, D khuất
        p.Points = [Mid("M", 0, 1), Mid("N", 2, 6), Mid("P", 7, 4)];
        p.Sections = [[8, 9, 10], [0, 1, 8]];
        var extras = SolidObject.Extras(p, SolidObject.View(p));
        var hex = extras.Sections[0]!;
        Assert.Equal(6, hex.Points.Count);
        Assert.Contains(true, hex.Hidden);  // cạnh trên mặt đáy / mặt sau khuất
        Assert.Contains(false, hex.Hidden);
        Assert.Null(extras.Sections[1]);   // A, B, trung điểm AB thẳng hàng
    }

    [Fact]
    public void Json_RoundTripsConstructions()
    {
        var p = Props(SolidPresets.Pyramid);
        p.Points = [Mid("M", 0, 1), Mid("N", 5, 2, 1.0 / 3)];
        p.Segments = [[5, 6]];
        p.Sections = [[5, 6, 3]];
        var back = SolidObject.Read(SolidObject.Create("s1", p))!;
        Assert.Equal(JsonSerializer.Serialize(p), JsonSerializer.Serialize(back));
    }

    [Theory]
    [InlineData("points", "[{\"label\":\"M\",\"a\":0,\"b\":5,\"t\":0.5}]")]   // trỏ tới chính nó
    [InlineData("points", "[{\"label\":\"M\",\"a\":0,\"b\":1,\"t\":1.5}]")]
    [InlineData("points", "[{\"label\":\"\",\"a\":0,\"b\":1,\"t\":0.5}]")]
    [InlineData("points", "null")]
    [InlineData("segments", "[[0,5]]")]
    [InlineData("segments", "[[0]]")]
    [InlineData("sections", "[[0,1]]")]
    [InlineData("sections", "[null]")]
    public void Read_RejectsBrokenConstructions(string key, string json)
    {
        var obj = SolidObject.Create("s1", Props(SolidPresets.Pyramid));
        obj.Props[key] = JsonDocument.Parse(json).RootElement.Clone();
        Assert.Null(SolidObject.Read(obj));
    }

    private static SolidProps Curved(string kind, double height = 1.2) => new()
    {
        Kind = kind, Base = "", Height = height, X = 500, Y = 400, Labels = SolidPresets.DefaultLabels(kind, ""),
    };

    [Theory]
    [InlineData(SolidPresets.Cone)]
    [InlineData(SolidPresets.Cylinder)]
    [InlineData(SolidPresets.Frustum)]
    [InlineData(SolidPresets.Sphere)]
    public void CurvedSolids_AreClosedConvexWithOutwardFaces(string kind)
    {
        var m = SolidPresets.Build(kind, "", -1, 1.2);
        Assert.Equal(2, m.Vertices.Count - m.Edges().Count + m.Faces.Count);
        Assert.Equal(m.Faces.Sum(f => f.Length), 2 * m.Edges().Count);
        for (int f = 0; f < m.Faces.Count; f++)
        {
            var n = m.Normal(f);
            var p0 = m.Vertices[m.Faces[f][0]];
            Assert.All(m.Faces[f], i => Assert.True(Math.Abs(n.Dot(m.Vertices[i] - p0)) < 1e-9));
            Assert.True(n.Dot(m.Center - p0) < 0);
        }
        Assert.NotNull(SolidObject.Read(SolidObject.Create("s1", Curved(kind))));
    }

    [Theory]
    [InlineData(SolidPresets.Cylinder, 2)]
    [InlineData(SolidPresets.Frustum, 2)]
    [InlineData(SolidPresets.Cone, 2)]
    public void Curved_DefaultView_TwoGeneratorsTopRimSolidBottomRimHalfDashed(string kind, int generators)
    {
        var p = Curved(kind);
        var m = SolidObject.Model(p);
        var edges = SolidObject.Outline(p, SolidObject.View(p)).ToList();
        bool Bottom(ViewEdge e) => m.Vertices[e.A].Z < 1e-9 && m.Vertices[e.B].Z < 1e-9;
        bool Top(ViewEdge e) => m.Vertices[e.A].Z > 1e-9 && m.Vertices[e.B].Z > 1e-9;
        var bottom = edges.Where(Bottom).ToList();
        Assert.Equal(SolidPresets.Segments, bottom.Count);
        // Trụ: đúng nửa sau khuất; nón: ít hơn nửa vì hai đường sinh biên tiếp xúc đáy lùi về phía sau.
        Assert.InRange(bottom.Count(e => e.Hidden), SolidPresets.Segments / 4, SolidPresets.Segments / 2 + 2);
        Assert.Equal(generators, edges.Count(e => !Bottom(e) && !Top(e)));
        Assert.All(edges.Where(Top), e => Assert.False(e.Hidden));
    }

    [Fact]
    public void Sphere_DrawsOnlyEquatorHalfDashed()
    {
        var p = Curved(SolidPresets.Sphere);
        var edges = SolidObject.Outline(p, SolidObject.View(p)).ToList();
        Assert.Equal(SolidPresets.Segments, edges.Count);
        Assert.Contains(edges, e => e.Hidden);
        Assert.Contains(edges, e => !e.Hidden);
        Assert.Single(SolidObject.LabelPoints(p, SolidObject.View(p)));
    }

    [Theory]
    [InlineData("base", "\"square\"")]
    [InlineData("labels", "[\"S\"]")]
    [InlineData("points", "[{\"label\":\"M\",\"a\":0,\"b\":1,\"t\":0.5}]")] // chưa dựng hình trên khối tròn xoay
    public void Read_RejectsBrokenCurved(string key, string json)
    {
        var obj = SolidObject.Create("s1", Curved(SolidPresets.Cone));
        obj.Props[key] = JsonDocument.Parse(json).RootElement.Clone();
        Assert.Null(SolidObject.Read(obj));
    }

    [Fact]
    public void Chains_CylinderRimIsOneDashedArcAndCubeKeepsThreeHiddenEdges()
    {
        var cyl = Curved(SolidPresets.Cylinder);
        var m = SolidObject.Model(cyl);
        var chains = SolidObject.Chains(SolidObject.Outline(cyl, SolidObject.View(cyl)));
        var hidden = chains.Where(c => c.Hidden).ToList();
        Assert.Single(hidden);                                              // nửa sau đáy dưới: một đường liền mạch
        Assert.All(hidden[0].Path, v => Assert.True(m.Vertices[v].Z < 1e-9));
        Assert.Equal(SolidPresets.Segments / 2 + 1, hidden[0].Path.Count);
        // Nét thấy: đáy trên tách ở hai chân đường sinh biên (điểm ba cạnh) thành 2 cung; hai đường sinh nối liền nửa trước đáy dưới.
        Assert.Equal(3, chains.Count(c => !c.Hidden));
        int drawn = chains.Sum(c => c.Path.Count - 1);
        Assert.Equal(SolidObject.Outline(cyl, SolidObject.View(cyl)).Count(), drawn); // không mất, không lặp cạnh

        var cube = Props();
        var cubeChains = SolidObject.Chains(SolidObject.View(cube).Edges);
        Assert.Equal(3, cubeChains.Where(c => c.Hidden).Sum(c => c.Path.Count - 1));
        Assert.Equal(12, cubeChains.Sum(c => c.Path.Count - 1));
    }

    [Fact]
    public void Bounds_PaddingGrowsWithSize()
    {
        var small = Props();
        var big = Props();
        big.Size = small.Size * 5;
        double Pad(SolidProps p) => SolidObject.View(p).Bounds().X0 - SolidObject.Bounds(p).X0;
        Assert.Equal(5 * Pad(small), Pad(big), 9);
    }
}
