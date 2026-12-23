using System.Text.Json;
using WbxEngine.Graph;
using WbxEngine.Ink;
using Xunit;

namespace WbxEngine.Tests;

public class GraphTeachingTests
{
    private const string X = """{"v":"x"}""", One = """{"n":1.0}""";
    private const string Square = """{"op":"pow","args":[{"v":"x"},{"n":2.0}]}""";
    private const string Minus = """{"op":"mul","args":[{"n":-1.0},{"v":"x"}]}""";
    private const string Exp = """{"op":"exp","args":[{"v":"x"}]}""";

    private static JsonElement J(string json) => JsonDocument.Parse(json).RootElement.Clone();
    private static GraphCurve C(string tree, int row = 0, double? from = null, double? to = null, bool fromOpen = false, bool toOpen = false) =>
        new() { Row = row, Y = J(tree), From = from, To = to, FromOpen = fromOpen, ToOpen = toOpen };
    private static GraphData G(params GraphCurve[] curves) => new() { Curves = [.. curves] };
    private static Plot P(GraphData g) => GraphPlot.Build(g, 1.5)!;

    [Fact]
    public void Piecewise_marks_jump_but_not_joined_ends()
    {
        // x² (x ≥ 0) và −x (x < 0) nối liền tại 0; 1 (x > 2 hở) và x (x ≤ 2) nhảy tại 2.
        Assert.Empty(P(G(C(Square, from: 0), C(Minus, to: 0, toOpen: true))).Marks);
        var marks = P(G(C(One, from: 2, fromOpen: true), C(X, to: 2))).Marks;
        Assert.Equal([new PlotMark(0, new Pt(2, 1), true), new PlotMark(0, new Pt(2, 2), false)], marks);
    }

    [Fact]
    public void Punctured_function_has_one_hole_and_removable_value_fills_it()
    {
        const string sinc = """{"op":"mul","args":[{"op":"sin","args":[{"v":"x"}]},{"op":"pow","args":[{"v":"x"},{"n":-1.0}]}]}""";
        GraphCurve[] both = [C(sinc, to: 0, toOpen: true), C(sinc, from: 0, fromOpen: true)];
        var hole = Assert.Single(P(G(both)).Marks);
        Assert.True(hole.Open);
        Assert.Equal(1, hole.At.Y, 6);
        Assert.Empty(P(G([.. both, C(One, from: 0, to: 0)])).Marks);
        Assert.False(Assert.Single(P(G(C(One, from: 3, to: 3))).Marks).Open);
    }

    [Theory]
    [InlineData("""{"op":"ln","args":[{"v":"x"}]}""")]
    [InlineData("""{"op":"pow","args":[{"v":"x"},{"p":-1,"q":2}]}""")]
    public void Asymptote_at_open_end_is_not_a_hole(string tree) => Assert.Empty(P(G(C(tree, from: 0, fromOpen: true))).Marks);

    [Theory]
    [InlineData("1,5", 1.5)]
    [InlineData("1.5", 1.5)]
    [InlineData(" −2 ", -2.0)]
    [InlineData("1/4", 0.25)]
    [InlineData("1/0", null)]
    [InlineData("1/2/3", null)]
    [InlineData("", null)]
    [InlineData("abc", null)]
    [InlineData("1.234,5", null)]
    public void ParseNumber_reads_both_decimal_marks(string text, double? want) => Assert.Equal(want, GraphEdit.ParseNumber(text));

    [Fact]
    public void Including_only_grows_when_needed()
    {
        var v = new Rect2(-3, -2, 3, 2);
        Assert.Equal(v, GraphEdit.Including(v, [new(1, 1)]));
        var w = GraphEdit.Including(v, [new(6, 0)]);
        Assert.True(w.X1 > 6);
        Assert.Equal(1.5, w.Width / w.Height, 9);
    }

    [Fact]
    public void Piece_stops_at_its_domain()
    {
        var line = Assert.Single(P(G(C(X, from: 1, to: 4))).Lines);
        var piece = Assert.Single(line.Pieces);
        Assert.Equal(1, piece[0].X, 6);
        Assert.Equal(4, piece[^1].X, 6);
    }

    [Fact]
    public void Exponential_frame_shows_its_shape()
    {
        var v = P(G(C(Exp))).View;
        Assert.True(v.X0 <= -4 && v.X1 >= 3, v.ToString());
        Assert.True(v.Y1 >= 3 && v.Y0 < 0, v.ToString());
    }

    [Fact]
    public void Tangent_of_parabola_circle_and_none_at_corner()
    {
        var t = Assert.Single(GraphPlot.TangentsAt(G(C(Square)), 0, 2));
        Assert.Equal((4, -4), (t.Slope, t.Intercept));
        Assert.Empty(GraphPlot.TangentsAt(G(C("""{"op":"abs","args":[{"v":"x"}]}""")), 0, 0));
        Assert.Empty(GraphPlot.TangentsAt(G(C("""{"op":"pow","args":[{"v":"x"},{"p":1,"q":3}]}""")), 0, 0)); // thẳng đứng
        Assert.Empty(GraphPlot.TangentsAt(G(C("""{"op":"ln","args":[{"v":"x"}]}""")), 0, -1));
        Assert.Empty(GraphPlot.TangentsAt(G(C(One, from: 2, fromOpen: true), C(X, to: 2)), 0, 2)); // nhảy
        Assert.Equal(0, Assert.Single(GraphPlot.TangentsAt(G(C(Square, from: 0), C("""{"n":0.0}""", to: 0, toOpen: true)), 0, 0)).Slope, 3);
        Assert.Empty(GraphPlot.TangentsAt(G(C(Square)), 3, 2)); // dòng không có
    }

    [Fact]
    public void Fill_area_between_curves_and_axis()
    {
        var g = G(C(Square), C(X, row: 1));
        Assert.Equal(1.0 / 6, GraphPlot.Fill(g, new() { Row = 0, Other = 1, A = 0, B = 1 })!.Area, 5);
        Assert.Equal(9, GraphPlot.Fill(g, new() { Row = 0, A = 0, B = 3 })!.Area, 6);
        Assert.Equal(1, GraphPlot.Fill(g, new() { Row = 1, A = -1, B = 1 })!.Area, 5); // |x|, không triệt tiêu
        Assert.Null(GraphPlot.Fill(g, new() { Row = 0, A = 1, B = 1 }));
        Assert.Null(GraphPlot.Fill(G(C(X), C(Minus)), new() { Row = 0, A = 0, B = 1 })); // hai nhánh cùng dòng, như đường tròn
        foreach (var (a, b) in new[] { (-1.0, 1.0), (-1.0, 1.0001), (0.0, 1.0) }) // 1/x không hội tụ qua 0
            Assert.Null(GraphPlot.Fill(G(C("""{"op":"pow","args":[{"v":"x"},{"n":-1.0}]}""")), new() { A = a, B = b }));
    }

    [Fact]
    public void Add_shifts_rows_and_limits()
    {
        var g = G(C(Square));
        g.Names = ["y=x^2"];
        var two = GraphEdit.Add(g, new() { Curves = [C("""{"v":"a"}""")], Params = ["a"] }, "y=a")!;
        Assert.Equal([0, 1], two.Curves.Select(c => c.Row));
        Assert.Equal(["y=x^2", "y=a"], two.Names);
        Assert.Equal(["a"], two.Params);
        Assert.Equal(1, two.OwnRows);
        Assert.Single(g.Curves); // bản cũ không đổi (hoàn tác)
        var four = GraphEdit.Add(GraphEdit.Add(two, G(C(X)), "")!, G(C(X)), "")!;
        Assert.Null(GraphEdit.Add(four, G(C(X)), ""));
        Assert.Null(GraphEdit.Add(g, G(C(X), C(X, row: 1)), "")); // hệ
        Assert.Null(GraphEdit.Add(g, new() { Curves = [C(X)], Params = ["a", "b", "c", "d", "m"] }, ""));
    }

    [Fact]
    public void Redraw_keeps_added_parts_and_original_drops_them()
    {
        var g = GraphEdit.Add(G(C(Square)), new() { Curves = [C("""{"v":"a"}""")], Params = ["a"] }, "y=a")!;
        g.Values["a"] = 3;
        g.Tangents.Add(new() { Row = 0, X0 = 1 });
        g.Fills.Add(new() { Row = 0, Other = 1, A = 0, B = 1 });
        var r = GraphEdit.Redraw(g, G(C(X), C(One, row: 1))); // công thức gốc giờ là hệ hai dòng
        Assert.Equal([0, 1, 2], r.Curves.Select(c => c.Row));
        Assert.Equal(["a"], r.Params);
        Assert.Equal(3, r.Values["a"]);
        Assert.Equal(["", "", "y=a"], r.Names);
        Assert.Equal((0, 2), (r.Fills[0].Row, r.Fills[0].Other!.Value));
        Assert.Single(r.Tangents);
        Assert.NotNull(GraphPlot.Build(r, 1.5));

        var o = GraphEdit.Original(r);
        Assert.False(GraphEdit.HasExtras(o));
        Assert.Equal(2, o.Curves.Count);
        Assert.Empty(o.Params);
        Assert.True(GraphEdit.HasExtras(r));
    }

    [Fact]
    public void Broken_rows_in_file_do_not_crash()
    {
        var g = G(C(Square));
        g.Tangents = [new() { Row = 9, X0 = double.NaN }, new() { Row = -1, X0 = 0 }];
        g.Fills = [new() { Row = 5, Other = -3, A = 0, B = 1 }];
        var p = P(g);
        Assert.Empty(p.Tangents);
        Assert.Empty(p.Fills);
        Assert.Null(GraphPlot.Build(G(new GraphCurve { X = double.NaN }), 1.5));
    }

    // ---------------- Hệ có tham số: giao điểm tính theo giá trị thanh kéo ----------------

    private const string Line = """{"op":"add","args":[{"op":"mul","args":[{"v":"m"},{"v":"x"}]},{"v":"n"}]}"""; // y = mx + n
    private const string Half = """{"op":"pow","args":[{"op":"add","args":[{"n":25.0},{"op":"mul","args":[{"n":-1.0},{"op":"pow","args":[{"v":"x"},{"n":2.0}]}]}]},{"p":1,"q":2}]}""";
    private const string LowHalf = """{"op":"mul","args":[{"n":-1.0},""" + Half + "]}";
    private static GraphData Cross(double m, double n, params GraphCurve[] other) => new()
    {
        Curves = [C(Line), .. other], Params = ["m", "n"], Values = new() { ["m"] = m, ["n"] = n }, Cross = true,
    };
    private static void Same(GraphData g, params (double X, double Y)[] want)
    {
        var got = P(g).Points;
        Assert.True(got.Count == want.Length && got.Zip(want).All(p => Math.Abs(p.First.X - p.Second.X) < 1e-6 && Math.Abs(p.First.Y - p.Second.Y) < 1e-5),
            string.Join(" ", got));
    }

    [Fact]
    public void Crossings_follow_parameters()
    {
        Same(Cross(1, 2, C(Square, 1)), (-1, 1), (2, 4));
        Same(Cross(2, -1, C(Square, 1)), (1, 1));   // tiếp xúc
        Same(Cross(2, -1.1, C(Square, 1)));         // vừa rời ra
        Same(Cross(0, 1e-6, C(Square, 1)), (-1e-3, 0), (1e-3, 0)); // hai điểm lọt giữa hai mẫu
        Same(Cross(1, 1, new GraphCurve { Row = 1, X = 3 }), (3, 4));
        Same(Cross(0, 0, C("""{"op":"pow","args":[{"v":"x"},{"n":-1.0}]}""", 1))); // đổi dấu qua tiệm cận không phải giao điểm
        Same(Cross(1, 0, C(X, 1)));                 // trùng nhau
    }

    [Fact]
    public void Crossings_with_circle_reach_domain_ends()
    {
        GraphCurve[] circle = [C(LowHalf, 1), C(Half, 1)];
        Same(Cross(1, -5, circle), (0, -5), (5, 0));
        Same(Cross(0, 0, circle), (-5, 0), (5, 0));
        Same(Cross(0, 5, circle), (0, 5));
        Same(Cross(0, 6, circle));
    }

    [Fact]
    public void Crossings_survive_adding_and_redrawing_and_plain_graph_has_no_flag()
    {
        var g = Cross(1, 2, C(Square, 1));
        var more = GraphEdit.Add(g, G(C(One)), "y=1")!;
        Assert.Equal(2, P(more).Points.Count); // hàm thêm vào không sinh giao điểm, như hệ không tham số
        Assert.Equal(2, P(GraphEdit.Redraw(more, g)).Points.Count);
        Assert.DoesNotContain("Cross", JsonSerializer.Serialize(G(C(X))));
    }

    [Theory]
    [InlineData(0, 10), InlineData(-10, 10), InlineData(10.5, 20), InlineData(-25, 50), InlineData(100, 100), InlineData(1e6, 1e6)]
    public void Slider_limit_fits_value(double value, double limit) => Assert.Equal(limit, GraphEdit.SliderLimit(value), 6);

    // ---------------- Đường đứng theo tham số ----------------

    /// <summary>x + my = 2: nhánh y = (2 − x)/m, và x = 2 khi m = 0.</summary>
    private static List<GraphCurve> SlantOrVertical() =>
    [
        C("""{"op":"mul","args":[{"op":"pow","args":[{"v":"m"},{"n":-1.0}]},{"op":"add","args":[{"n":2.0},{"op":"mul","args":[{"n":-1.0},{"v":"x"}]}]}]}"""),
        new GraphCurve { At = J("""{"n":2.0}"""), Zero = J("""{"v":"m"}""") },
    ];

    [Theory]
    [InlineData(0, true)]
    [InlineData(0.1, false)]
    [InlineData(-3, false)]
    public void Line_turns_vertical_when_its_y_coefficient_vanishes(double m, bool vertical)
    {
        var g = new GraphData { Curves = [.. SlantOrVertical(), C(Square, 1)], Params = ["m"], Values = new() { ["m"] = m }, Cross = true };
        var plot = GraphPlot.Build(g, 1.5)!;
        Assert.Equal(vertical ? [(0, 2.0)] : [], plot.Verticals);
        Assert.Equal(!vertical, plot.Lines[0].Pieces.Count > 0);
        if (vertical) Assert.Equal(new Pt(2, 4), Assert.Single(plot.Points)); // giao điểm vẫn có khi đường đã đứng
    }

    [Fact]
    public void Vertical_line_follows_parameter_and_is_not_a_function()
    {
        GraphData At(double m) => new()
        {
            Curves = [new() { At = J("""{"op":"pow","args":[{"v":"m"},{"n":-1.0}]}""") }, C(Square, 1)], Params = ["m"], Values = new() { ["m"] = m }, Cross = true,
        };
        Assert.Equal((0, 0.5), Assert.Single(GraphPlot.Build(At(2), 1.5)!.Verticals));
        Assert.Empty(GraphPlot.Build(At(0), 1.5)!.Verticals); // x = 1/m khi m = 0
        Assert.Equal([1], GraphEdit.FunctionRows(At(2)));
        var saved = JsonSerializer.Deserialize<GraphData>(JsonSerializer.Serialize(At(2)))!;
        Assert.Equal((0, 0.5), Assert.Single(GraphPlot.Build(saved, 1.5)!.Verticals));
        saved.Curves[0].At = J("""{"op":"hack","args":[]}""");
        Assert.Null(GraphPlot.Build(saved, 1.5)); // file sửa tay
    }

    [Fact]
    public void Adding_and_removing_keeps_parameters_of_vertical_lines()
    {
        var line = new GraphData { Curves = [new() { At = J("""{"v":"m"}""") }], Params = ["m"] };
        var g = GraphEdit.Add(new() { Curves = [C(Square)] }, line, "x=m")!;
        g.Values["m"] = 3;
        Assert.Equal((1, 3.0), Assert.Single(GraphPlot.Build(g, 1.5)!.Verticals));
        Assert.Equal(["m"], GraphEdit.Redraw(g, new() { Curves = [C(X)] }).Params);
        Assert.Empty(GraphEdit.Original(g).Params);
        Assert.Equal(["m"], GraphEdit.Original(GraphEdit.Add(line, new() { Curves = [C(Square)] }, "y=x^2")!).Params);
    }
}
