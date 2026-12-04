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
}
