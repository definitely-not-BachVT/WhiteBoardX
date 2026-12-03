using System.Text.Json;
using WbxEngine.Board;
using WbxEngine.Graph;
using Xunit;

namespace WbxEngine.Tests;

public class GraphTests
{
    // Cây đúng như solver.graph() trả về (xem tools/hwr_bench/solver.py GRAPHS).
    private const string X = """{"v":"x"}""";
    private static string Half(int sign) => $$"""
        {"op":"mul","args":[{"p":{{sign}},"q":2},{"op":"pow","args":[{"op":"add","args":[{"n":100.0},
         {"op":"mul","args":[{"n":-4.0},{"op":"pow","args":[{"v":"x"},{"n":2.0}]}]}]},{"p":1,"q":2}]}]}
        """; // ±√(100 − 4x²)/2: hai nửa đường tròn x² + y² = 25
    private const string Inverse = """{"op":"pow","args":[{"v":"x"},{"n":-1.0}]}""";
    private const string CubeRoot = """{"op":"pow","args":[{"v":"x"},{"p":1,"q":3}]}""";
    private const string Sqrt = """{"op":"pow","args":[{"v":"x"},{"p":1,"q":2}]}""";

    private static JsonElement J(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static double Eval(string json, double x, Dictionary<string, double>? values = null) =>
        GraphExpr.Eval(GraphExpr.TryParse(J(json))!, x, values ?? new());

    private static GraphData Data(params string[] trees) =>
        new() { Curves = trees.Select(t => new GraphCurve { Y = J(t) }).ToList() };

    [Fact]
    public void Eval_MatchesSolverValue()
    {
        Assert.Equal(4, Eval(Half(1), 3), 9);
        Assert.Equal(-4, Eval(Half(-1), 3), 9);
        Assert.True(double.IsNaN(Eval(Half(1), 6)));
        Assert.Equal(-2, Eval(CubeRoot, -8), 9);
        Assert.Equal(4, Eval("""{"op":"pow","args":[{"v":"x"},{"p":2,"q":3}]}""", -8), 9);
        Assert.True(double.IsNaN(Eval(Sqrt, -1)));
        Assert.Equal(1, Eval("""{"op":"ln","args":[{"op":"abs","args":[{"v":"x"}]}]}""", -Math.E), 9);
        Assert.Equal(1, Eval("""{"op":"cot","args":[{"v":"x"}]}""", Math.PI / 4), 9);
        var ax2 = """{"op":"mul","args":[{"v":"a"},{"op":"pow","args":[{"v":"x"},{"n":2}]}]}""";
        Assert.Equal(12, Eval(ax2, 2, new() { ["a"] = 3 }), 9);
        Assert.True(double.IsNaN(Eval(ax2, 2)), "tham số thiếu là NaN");
    }

    [Theory]
    [InlineData("""{"op":"eval","args":[{"v":"x"}]}""")]
    [InlineData("""{"op":"sin","args":[]}""")]
    [InlineData("""{"op":"add","args":[{"v":"x"}]}""")]
    [InlineData("""{"op":"pow","args":[{"v":"x"},{"n":1},{"n":2}]}""")]
    [InlineData("""{"v":"__import__"}""")]
    [InlineData("""{"v":""}""")]
    [InlineData("""{"p":1,"q":0}""")]
    [InlineData("""{"n":"1"}""")]
    [InlineData("""[1]""")]
    [InlineData("""{}""")]
    public void TryParse_RejectsAnythingOutsideTheGrammar(string json) => Assert.Null(GraphExpr.TryParse(J(json)));

    [Fact]
    public void TryParse_RejectsDeepOrHugeTrees()
    {
        string deep = X;
        for (int i = 0; i < 100; i++) deep = $$"""{"op":"sin","args":[{{deep}}]}""";
        Assert.Null(GraphExpr.TryParse(JsonDocument.Parse(deep, new JsonDocumentOptions { MaxDepth = 1000 }).RootElement));
        string wide = $$"""{"op":"add","args":[{{string.Join(",", Enumerable.Repeat(X, 500))}}]}""";
        Assert.Null(GraphExpr.TryParse(J(wide)));
    }

    [Fact]
    public void Pieces_BreakAtAsymptote()
    {
        var plot = GraphPlot.Build(Data(Inverse), 1.5)!;
        var pieces = Assert.Single(plot.Lines).Pieces;
        Assert.Equal(2, pieces.Count);
        Assert.True(pieces[0].All(p => p.X < 0) && pieces[1].All(p => p.X > 0), "không nối qua x = 0");
    }

    [Fact]
    public void Pieces_ReachDomainEdge()
    {
        var sqrt = Assert.Single(Assert.Single(GraphPlot.Build(Data(Sqrt), 1.5)!.Lines).Pieces);
        Assert.InRange(sqrt[0].X, 0, 1e-6);

        var circle = GraphPlot.Build(Data(Half(1), Half(-1)), 1.5)!;
        foreach (var line in circle.Lines)
        {
            var piece = Assert.Single(line.Pieces);
            Assert.Equal(-5, piece[0].X, 5);
            Assert.Equal(5, piece[^1].X, 5);
            Assert.InRange(Math.Abs(piece[0].Y), 0, 0.01); // hai nửa gặp nhau ở y = 0
        }
    }

    [Fact]
    public void View_IsSquareWhenItFits_AndCoversPoints()
    {
        var circle = GraphPlot.Build(Data(Half(1), Half(-1)), 1.5)!.View;
        Assert.Equal(circle.Width / 1.5, circle.Height, 6);
        Assert.True(circle.Y0 <= -5 && circle.Y1 >= 5);

        // Đường tròn cắt đường thẳng y = x − 1: khoảng y vượt khung 1:1 → nới trục x, vẫn 1:1.
        var withLine = GraphPlot.Build(Data(Half(1), Half(-1), """{"op":"add","args":[{"v":"x"},{"n":-1}]}"""), 1.5)!.View;
        Assert.True(withLine.Width > 20);
        Assert.Equal(withLine.Width / 1.5, withLine.Height, 6);

        var cube = GraphPlot.Build(Data("""{"op":"pow","args":[{"v":"x"},{"n":3}]}"""), 1.5)!.View;
        Assert.True(cube.Height > cube.Width / 1.5, "x³ cao hơn khung 1:1: tự co trục y");

        var data = Data(X);
        data.Points.Add([30, 30]);
        data.Curves.Add(new GraphCurve { Row = 1, X = -12 });
        var wide = GraphPlot.Build(data, 1.5)!;
        Assert.True(wide.View.X0 < -12 && wide.View.X1 > 30 && wide.View.Y1 > 30);
        Assert.Equal((1, -12.0), Assert.Single(wide.Verticals));
    }

    [Fact]
    public void Build_UsesParamValues_AndRejectsBrokenTrees()
    {
        var data = Data("""{"op":"mul","args":[{"v":"a"},{"v":"x"}]}""");
        data.Params.Add("a");
        var defaultA = GraphPlot.Build(data, 1.5)!.Lines[0].Pieces[0];
        Assert.Equal(defaultA[0].X, defaultA[0].Y, 9); // thanh kéo chưa đặt: a = 1
        data.Values["a"] = -2;
        var moved = GraphPlot.Build(data, 1.5)!.Lines[0].Pieces[0];
        Assert.Equal(-2 * moved[^1].X, moved[^1].Y, 9);

        data.View = [-1, -2, 3, 4]; // khung đã chốt: tham số đổi không làm khung nhảy
        Assert.Equal(new Ink.Rect2(-1, -2, 3, 4), GraphPlot.Build(data, 1.5)!.View);
        data.View = [0, 0, 0, 0]; // khung hỏng: tự chọn lại
        Assert.True(GraphPlot.Build(data, 1.5)!.View.Width > 0);

        Assert.Null(GraphPlot.Build(Data("""{"op":"bad"}"""), 1.5));
        Assert.Null(GraphPlot.Build(new GraphData { Curves = [new GraphCurve()] }, 1.5));

        // File board bị sửa: row âm bị từ chối; khung khổng lồ bị bỏ qua, tự chọn lại khung.
        Assert.Null(GraphPlot.Build(new GraphData { Curves = [new GraphCurve { Row = -1, X = 1 }] }, 1.5));
        data.View = [-1e308, 0, 1e308, 1];
        var fallback = GraphPlot.Build(data, 1.5)!.View;
        Assert.True(double.IsFinite(fallback.Width) && fallback.Width < 1e9);
    }

    [Theory]
    [InlineData(0.7, 1)]
    [InlineData(1.3, 2)]
    [InlineData(2.5, 5)]
    [InlineData(6, 10)]
    [InlineData(0.03, 0.05)]
    [InlineData(0, 1)]
    public void NiceStep_Is125(double raw, double want) => Assert.Equal(want, GraphPlot.NiceStep(raw), 9);

    [Fact]
    public void Graph_RoundTripsThroughBoardProps_AndExtendsBounds()
    {
        var props = new LatexProps
        {
            Latex = "y=ax", X = 10, Y = 20, Width = 100, Height = 40,
            Graph = new GraphData { Curves = [new GraphCurve { Y = J(Inverse) }, new GraphCurve { Row = 1, X = 2 }],
                                    Params = ["a"], Points = [[1, 2]], Values = { ["a"] = 3 } },
            GraphWidth = 300, GraphHeight = 200,
        };
        var read = LatexObject.Read(LatexObject.Create("o1", props))!;
        Assert.NotNull(GraphExpr.TryParse(read.Graph!.Curves[0].Y));
        Assert.Equal(2, read.Graph.Curves[1].X);
        Assert.Equal(3, read.Graph.ValueOf("a"));
        Assert.Equal([1.0, 2.0], read.Graph.Points[0]);
        var bounds = LatexObject.Bounds(read);
        Assert.Equal(10 + 100 + LatexObject.GraphGap + 300, bounds.X1, 9);
        Assert.Equal(220, bounds.Y1, 9);
        Assert.Null(LatexObject.GraphArea(new LatexProps { Latex = "x" }));
    }
}
