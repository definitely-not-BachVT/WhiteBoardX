using System.Text.Json;
using WbxEngine.Board;
using WbxEngine.Graph;
using WbxEngine.Ink;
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
    public void View_TallCurve_FocusesOnRootsAndExtrema()
    {
        // y = x³ − 3x: nghiệm 0, ±√3; cực trị (−1; 2), (1; −2). Trước đây khung y tới ±800.
        var cubic = GraphPlot.Build(Data("""{"op":"add","args":[{"op":"pow","args":[{"v":"x"},{"n":3}]},{"op":"mul","args":[{"n":-3},{"v":"x"}]}]}"""), 1.5)!.View;
        Assert.InRange(cubic.X0, -6, -2.5);
        Assert.InRange(cubic.X1, 2.5, 6);
        Assert.True(cubic.Y0 < -2 && cubic.Y1 > 2 && cubic.Y1 < 6, $"y {cubic.Y0}..{cubic.Y1}");

        // y = x⁴ − 2x²: cực tiểu (±1; −1), cực đại (0; 0).
        var quartic = GraphPlot.Build(Data("""{"op":"add","args":[{"op":"pow","args":[{"v":"x"},{"n":4}]},{"op":"mul","args":[{"n":-2},{"op":"pow","args":[{"v":"x"},{"n":2}]}]}]}"""), 1.5)!.View;
        Assert.InRange(quartic.X1, 2, 6);
        Assert.True(quartic.Y0 < -1 && quartic.Y1 < 6, $"y {quartic.Y0}..{quartic.Y1}");

        // y = eˣ: không nghiệm, không cực trị → quanh giao trục tung (0; 1).
        var exp = GraphPlot.Build(Data("""{"op":"exp","args":[{"v":"x"}]}"""), 1.5)!.View;
        Assert.True(exp.X0 <= -2 && exp.X1 >= 2 && exp.X1 < 6 && exp.Y1 > 1 && exp.Y1 < 10, $"{exp}");

        // Phân thức vừa khung: giữ cách cũ (không bị co quanh nghiệm x = −1).
        var frac = GraphPlot.Build(Data(Inverse), 1.5)!.View;
        Assert.Equal(-10, frac.X0, 6);
        Assert.Equal(10, frac.X1, 6);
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

    private static GraphData Sample() => new()
    {
        Curves = [new GraphCurve { Y = J(Inverse) }, new GraphCurve { Row = 1, X = 2 }],
        Params = ["a"], Points = [[1, 2]], Values = { ["a"] = 3 },
    };

    [Fact]
    public void GraphObject_RoundTripsThroughBoardJson()
    {
        var props = new GraphProps { Graph = Sample(), X = 10, Y = 20, Width = 300, Height = 200, SourceId = "f1" };
        var doc = new BoardDocument { Objects = [GraphObject.Create("g1", props)] };
        var read = GraphObject.Read(BoardJson.Deserialize(BoardJson.Serialize(doc))!.Objects[0])!;
        Assert.NotNull(GraphExpr.TryParse(read.Graph.Curves[0].Y));
        Assert.Equal(2, read.Graph.Curves[1].X);
        Assert.Equal(3, read.Graph.ValueOf("a"));
        Assert.Equal([1.0, 2.0], read.Graph.Points[0]);
        Assert.Equal("f1", read.SourceId);
        Assert.Equal(new Rect2(10, 20, 310, 220), GraphObject.Bounds(read));
    }

    [Theory]
    [InlineData("width", "0")]
    [InlineData("height", "1e9")]
    [InlineData("x", "\"NaN\"")]
    [InlineData("graph", "null")]
    [InlineData("graph", "{\"curves\":null}")]
    [InlineData("graph", "{\"curves\":[null]}")]
    public void GraphObject_RejectsBrokenProps(string key, string json)
    {
        var obj = GraphObject.Create("g1", new GraphProps { Graph = Sample(), Width = 300, Height = 200 });
        obj.Props[key] = JsonDocument.Parse(json).RootElement.Clone();
        Assert.Null(GraphObject.Read(obj));
        Assert.Null(BoardObjects.Bounds(obj));
    }

    [Fact]
    public void Split_MovesOldEmbeddedGraphIntoOwnObjectAtSamePlace()
    {
        var old = new LatexProps
        {
            Latex = "y=ax", X = 10, Y = 20, Width = 100, Height = 40, Graph = Sample(), GraphWidth = 300, GraphHeight = 200,
        };
        var other = GraphObject.Create("g0", new GraphProps { Graph = Sample(), Width = 1, Height = 1 });
        var split = GraphObject.Split([LatexObject.Create("f1", old), other]);
        Assert.Equal(["f1", "f1-graph", "g0"], split.Select(o => o.Id));
        var formula = LatexObject.Read(split[0])!;
        Assert.Null(formula.Graph);
        Assert.Equal(new Rect2(10, 20, 110, 60), LatexObject.Bounds(formula)); // công thức không còn ôm đồ thị
        var graph = GraphObject.Read(split[1])!;
        Assert.Equal(new Rect2(10 + 100 + LatexObject.GraphGap, 20, 10 + 100 + LatexObject.GraphGap + 300, 220), GraphObject.Bounds(graph));
        Assert.Equal("f1", graph.SourceId);
        Assert.Equal(3, graph.Graph.ValueOf("a"));
        Assert.Equal(split.Select(o => o.Id), GraphObject.Split(split).Select(o => o.Id)); // tách lần nữa không đổi gì
    }

    [Fact]
    public void View_PanAndZoom_KeepThePointUnderTheCursor()
    {
        var v = new Rect2(-10, -6, 10, 6);
        Assert.Equal(new Rect2(-15, -3, 5, 9), GraphPlot.Panned(v, 0.25, 0.25)); // kéo sang phải, xuống
        var z = GraphPlot.Zoomed(v, 2, 0.75, 0.25); // con trỏ ở toán (5; 3)
        Assert.Equal(new Rect2(-2.5, -1.5, 7.5, 4.5), z);
        Assert.Equal((5.0, 3.0), (z.X0 + z.Width * 0.75, z.Y1 - z.Height * 0.25));
    }

    [Fact]
    public void View_PanAndZoom_AreClamped()
    {
        var v = new Rect2(-10, -6, 10, 6);
        var deep = GraphPlot.Zoomed(v, 1e12, 0.5, 0.5);
        Assert.Equal(GraphPlot.MinSpan, deep.Height, 9);
        var far = GraphPlot.Zoomed(v, 1e-12, 0.5, 0.5);
        Assert.Equal(GraphPlot.MaxSpan, far.Width, 3);
        Assert.Equal(v, GraphPlot.Panned(v, 1e9, 0));
        // Khung tự chọn đã lớn hơn giới hạn thì không bị giật về giới hạn khi phóng ra.
        var huge = new Rect2(0, -1e8, 10, 1e8);
        Assert.Equal(huge, GraphPlot.Zoomed(huge, 0.5, 0.5, 0.5));
    }

    [Fact]
    public void Resize_GraphFrame_KeepsRatioAndStaysReadable()
    {
        var obj = GraphObject.Create("g", new GraphProps { Graph = Sample(), X = 10, Y = 20, Width = 360, Height = 240 });
        var frame = BoardObjects.ResizeFrame(obj)!.Value;
        Assert.Equal(1.5, BoardObjects.CornerFactor(frame, 180, 120), 9);
        var big = GraphObject.Read(BoardObjects.Resized(obj, 1.5))!;
        Assert.Equal((10.0, 20.0, 540.0, 360.0), (big.X, big.Y, big.Width, big.Height));
        Assert.Equal(BoardObjects.MinGraphSide, GraphObject.Read(BoardObjects.Resized(obj, -3))!.Height, 9);
        Assert.Equal(GraphObject.MaxSide, GraphObject.Read(BoardObjects.Resized(obj, 1e9))!.Width, 6);
    }

    [Fact]
    public void Resize_Table_RemembersZoom_AndLeavesFormulaAlone()
    {
        var obj = LatexObject.Create("f", new LatexProps
        {
            Latex = "y=x", Width = 100, Height = 40, Table = new(), TableWidth = 300, TableHeight = 120,
        });
        var twice = LatexObject.Read(BoardObjects.Resized(obj, 2))!;
        Assert.Equal((600.0, 240.0, 2.0, 100.0), (twice.TableWidth, twice.TableHeight, twice.TableZoom!.Value, twice.Width));
        var huge = LatexObject.Read(BoardObjects.Resized(BoardObjects.Resized(obj, 2), 100))!;
        Assert.Equal((BoardObjects.MaxTableZoom, 1200.0), (huge.TableZoom!.Value, huge.TableWidth));
        var plain = LatexObject.Create("p", new LatexProps { Latex = "y=x", Width = 100, Height = 40 });
        Assert.Null(BoardObjects.ResizeFrame(plain));
        Assert.Same(plain, BoardObjects.Resized(plain, 2));
    }

    [Fact]
    public void GraphObject_MovesWithoutItsFormula_OneUndoStep()
    {
        var engine = new InkEngine();
        var formula = LatexObject.Create("f1", new LatexProps { Latex = "y=x", X = 0, Y = 0, Width = 100, Height = 40 });
        engine.Load([], [formula]);
        Assert.True(engine.AddObject(GraphObject.Create("g1", new GraphProps { Graph = Sample(), X = 200, Y = 0, Width = 300, Height = 200, SourceId = "f1" })));
        var sel = BoardSelection.At(engine.Strokes, engine.Objects, 350, 100, 4)!;
        Assert.Equal(["g1"], sel.ObjectIds);
        engine.Move(sel, 40, 60);
        Assert.Equal((240.0, 60.0), (GraphObject.Read(engine.Objects[1])!.X, GraphObject.Read(engine.Objects[1])!.Y));
        Assert.Equal(0, LatexObject.Read(engine.Objects[0])!.X);
        Assert.True(engine.Undo());
        Assert.True(engine.Undo());
        Assert.Single(engine.Objects);
    }
}
