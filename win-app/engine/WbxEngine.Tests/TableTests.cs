using WbxEngine.Board;
using WbxEngine.Formula;
using WbxEngine.Table;
using Xunit;
using static WbxEngine.Table.TableLayout.Level;

namespace WbxEngine.Tests;

public class TableTests
{
    private sealed class Fake : ITextMeasurer
    {
        public GlyphSize Measure(string text, double size) =>
            new(0.5 * size * text.EnumerateRunes().Count(), 0.7 * size, 0.2 * size);
    }

    private const string Inf = @"\infty";

    private static TableColumn End(string x, string y) => new() { X = x, Y = y };
    private static TableColumn Zero(string x, string y) => new() { X = x, D = "0", Y = y };
    private static TableColumn Pole(string x, string left, string right) => new() { X = x, D = "||", Left = left, Right = right };

    // Đúng như solver.table() trả về (tools/hwr_bench/solver.py TABLES).
    private static TableData Cubic() => new()
    {
        Derivative = "3 x^{2} - 3",
        Columns = [End("-" + Inf, "-" + Inf), Zero("-1", "2"), Zero("1", "-2"), End("+" + Inf, "+" + Inf)],
        Signs = ["+", "-", "+"],
    };

    private static TableData Hyperbola() => new()
    {
        Derivative = @"\frac{x^{2} - 1}{x^{2}}",
        Columns = [End("-" + Inf, "-" + Inf), Zero("-1", "-2"), Pole("0", "-" + Inf, "+" + Inf), Zero("1", "2"), End("+" + Inf, "+" + Inf)],
        Signs = ["+", "-", "-", "+"],
    };

    [Fact]
    public void Levels_FollowArrows()
    {
        // x³ − 3x: −∞ thấp, cực đại 2 cao, cực tiểu −2 thấp, +∞ cao.
        Assert.Equal([Low, High, Low, High], TableLayout.Levels(Cubic()));
        // (x² + 1)/x: tại 0 hai giá trị, −∞ (cuối mũi tên đi xuống) thấp, +∞ (đầu mũi tên đi xuống) cao.
        Assert.Equal([Low, High, Low, High, Low, High], TableLayout.Levels(Hyperbola()));
        // x³: y' = 0 tại 0 mà không đổi dấu, giá trị nằm giữa.
        var cube = new TableData { Columns = [End("-" + Inf, "-" + Inf), Zero("0", "0"), End("+" + Inf, "+" + Inf)], Signs = ["+", "+"] };
        Assert.Equal([Low, Middle, High], TableLayout.Levels(cube));
    }

    [Fact]
    public void Layout_DrawsOneArrowPerInterval_AndPlacesValues()
    {
        // Số riêng biệt để tìm lại trong lệnh vẽ: cực đại 7, cực tiểu 8.
        var data = new TableData
        {
            Derivative = "1",
            Columns = [End("-" + Inf, "-" + Inf), Zero("5", "7"), Zero("6", "8"), End("+" + Inf, "+" + Inf)],
            Signs = ["+", "-", "+"],
        };
        var box = TableLayout.Layout(data, 100, new Fake())!;
        Assert.True(box.Width > 0 && box.Height > 0 && box.Ascent == 0);
        var texts = box.Ops.OfType<TextOp>().ToList();
        TextOp At(string text) => texts.Single(t => t.Text == text);
        Assert.True(At("7").Baseline < At("8").Baseline - 50, "cực đại nằm cao, cực tiểu nằm thấp (y hướng xuống)");
        Assert.True(At("5").X < At("7").X + 1 && At("7").X < At("6").X, "cột đi từ trái sang phải");

        // Mỗi mũi tên = thân + hai nét đầu, đều xiên; đường kẻ bảng chỉ ngang hoặc dọc.
        static int Slanted(MathBox b) => b.Ops.OfType<LineOp>().Count(l => l.X0 != l.X1 && l.Y0 != l.Y1);
        Assert.Equal(3 * 3, Slanted(box));
        var pole = TableLayout.Layout(Hyperbola(), 100, new Fake())!;
        Assert.Equal(4 * 3, Slanted(pole));

        // Vạch dọc: hai cạnh khung, một vạch sau cột tiêu đề, cộng hai vạch "||" mỗi điểm không xác định.
        static int Vertical(MathBox b) => b.Ops.OfType<LineOp>().Count(l => l.X0 == l.X1 && l.Y0 != l.Y1);
        Assert.Equal(3, Vertical(box));
        Assert.Equal(3 + 2, Vertical(pole));
    }

    // √(x² − 1): hai mút khoảng gạch chéo có giá trị nhưng không có y'.
    private static TableData RootGap() => new()
    {
        Derivative = "1",
        Columns = [End("-" + Inf, "7"), new() { X = "-1", D = "||", Y = "5" }, new() { X = "1", D = "||", Y = "6" }, End("+" + Inf, "8")],
        Signs = ["-", "/", "+"],
    };

    // ln x: mút trái hữu hạn, không xác định tại đó.
    private static TableData Log() => new()
    {
        Derivative = "1",
        Columns = [new() { X = "0", D = "||", Right = "7" }, End("+" + Inf, "8")],
        Signs = ["+"],
    };

    [Fact]
    public void FiniteDomain_GapIsHatched_ValuesStayOnTheDefinedSide()
    {
        Assert.Equal([High, Low, Low, High], TableLayout.Levels(RootGap()));
        Assert.Equal([Low, High], TableLayout.Levels(Log()));
        // |x|: y' không tồn tại ở giữa mà y vẫn có giá trị.
        var cusp = new TableData { Derivative = "1", Columns = [End("a", "b"), new() { X = "0", D = "||", Y = "5" }, End("c", "d")], Signs = ["-", "+"] };
        Assert.Equal([High, Low, High], TableLayout.Levels(cusp));
        Assert.NotNull(TableLayout.Layout(cusp, 100, new Fake()));

        var box = TableLayout.Layout(RootGap(), 100, new Fake())!;
        double X(string text) => box.Ops.OfType<TextOp>().Single(t => t.Text == text).X;
        var hatch = box.Ops.OfType<LineOp>().Where(l => l.Thickness < 3 && l.X0 != l.X1 && l.Y0 != l.Y1).ToList();
        Assert.True(hatch.Count > 5);
        Assert.True(X("5") + 50 < hatch.Min(l => l.X0) && X("6") > hatch.Max(l => l.X1), "giá trị không nằm trên vùng gạch chéo");
        Assert.True(hatch.All(l => l.Y0 <= box.Height && l.Y1 >= 0));

        var log = TableLayout.Layout(Log(), 100, new Fake())!;
        double bar = log.Ops.OfType<LineOp>().Where(l => l.X0 == l.X1).Select(l => l.X0).Order().ElementAt(3); // khung, tiêu đề, rồi "||"
        Assert.True(log.Ops.OfType<TextOp>().Single(t => t.Text == "7").X > bar);
    }

    // (x − 1)/(x + 2), đúng như solver.table() trả về (SIGN_TABLES).
    private static TableData Signs() => new()
    {
        Variable = "x",
        Columns = [new() { X = "-" + Inf }, new() { X = "-2" }, new() { X = "1" }, new() { X = "+" + Inf }],
        Rows =
        [
            new() { Label = "x - 1", Marks = ["", "", "0", ""], Signs = ["-", "-", "+"] },
            new() { Label = "x + 2", Marks = ["", "0", "", ""], Signs = ["-", "+", "+"] },
            new() { Label = @"\frac{x-1}{x+2}", Marks = ["", "||", "0", ""], Signs = ["+", "-", "+"] },
        ],
    };

    [Fact]
    public void SignTable_DrawsZerosBarsAndGuides_InsideTheBox()
    {
        var box = TableLayout.Layout(Signs(), 100, new Fake())!;
        var texts = box.Ops.OfType<TextOp>().ToList();
        Assert.Equal(3, texts.Count(o => o.Text == "0"));
        var lines = box.Ops.OfType<LineOp>().Where(l => l.X0 == l.X1).ToList();
        // 3 cạnh dọc của khung, 2 vạch "||", 2 vạch mảnh dóng cột (x − 1 tại −2, x + 2 tại 1).
        Assert.Equal(3 + 2 + 2, lines.Count);
        Assert.All(lines, l => Assert.InRange(l.X0, 0, box.Width));
        // Số 0 của hàng x + 2 thẳng cột với tâm vạch "||" của hàng cuối.
        double bars = lines.Where(l => l.X0 > 0 && l.X0 < box.Width).GroupBy(l => (l.Y0, l.Y1)).Single(g => g.Count() == 2).Average(l => l.X0);
        Assert.Contains(texts, o => o.Text == "0" && Math.Abs(o.X + 25 - bars) < 1e-6);
    }

    [Fact]
    public void SignTable_Validation_AndRoundTrip()
    {
        TableData Broken(Action<TableData> change) { var t = Signs(); change(t); return t; }
        Assert.True(Signs().IsValid());
        Assert.False(Broken(t => t.Rows!.Clear()).IsValid());
        Assert.False(Broken(t => t.Variable = null).IsValid());
        Assert.False(Broken(t => t.Rows![0].Marks.RemoveAt(0)).IsValid());
        Assert.False(Broken(t => t.Rows![0].Signs[0] = "/").IsValid());
        Assert.False(Broken(t => t.Rows![0] = null!).IsValid());
        Assert.False(Broken(t => t.Columns[1] = null!).IsValid());
        var read = LatexObject.Read(LatexObject.Create("f", new LatexProps { Latex = "x>1", Width = 10, Height = 10, Table = Signs(), TableWidth = 5, TableHeight = 5 }))!;
        Assert.True(read.Table!.IsValid());
        Assert.Equal("||", read.Table.Rows![2].Marks[1]);
    }

    [Theory]
    [InlineData(@"x^2-3x+2 \geq 0", true)]
    [InlineData("x ≤ 1", true)]
    [InlineData("x<1", true)]
    [InlineData(@"\left(x-1\right)=0", false)] // \left không phải \le
    [InlineData(@"y=x^2", false)]
    [InlineData(@"y=\begin{cases}x & x<0\\ 1 & x \geq 0\end{cases}", false)]
    public void IsInequality_PicksTheTableKind(string latex, bool expected) => Assert.Equal(expected, LatexObject.IsInequality(latex));

    [Fact]
    public void Validation_RejectsBrokenData()
    {
        Assert.True(Cubic().IsValid());
        Assert.True(Hyperbola().IsValid());
        var bad = new List<TableData>
        {
            new(), // không có cột
            new() { Derivative = "1", Columns = Cubic().Columns, Signs = ["+", "-"] },                 // thiếu dấu
            new() { Derivative = "1", Columns = Cubic().Columns, Signs = ["+", "x", "+"] },            // dấu lạ
            new() { Derivative = "", Columns = Cubic().Columns, Signs = Cubic().Signs },               // thiếu y'
            new() { Derivative = new string('x', 301), Columns = Cubic().Columns, Signs = Cubic().Signs },
            new() { Derivative = "1", Columns = [End("a", "b"), Pole("0", "1", "2")], Signs = ["+"] }, // mút là "||"
            new() { Derivative = "1", Columns = [End("a", "b"), new TableColumn { X = "0", D = "?", Y = "1" }, End("c", "d")], Signs = ["+", "+"] },
            new() { Derivative = "1", Columns = [End("a", "b"), new TableColumn { X = "0", D = "||", Y = "1", Left = "1", Right = "1" }, End("c", "d")], Signs = ["+", "+"] },
            new() { Derivative = "1", Columns = Enumerable.Repeat(End("a", "b"), 9).ToList(), Signs = Enumerable.Repeat("+", 8).ToList() },
            new() { Derivative = "1", Columns = [End("a", "b"), null!], Signs = ["+"] },
            new() { Derivative = "1", Columns = [End("a", "b"), End("c", "d")], Signs = ["/"] },                  // không xác định ở đâu cả
            new() { Derivative = "1", Columns = [End("a", "b"), End("0", "1"), End("c", "d")], Signs = ["+", "+"] }, // cột giữa thiếu y'
            new() { Derivative = "1", Columns = [Pole("0", "1", "2"), End("c", "d")], Signs = ["+"] },             // giới hạn ở phía không có
            new() { Derivative = "1", Columns = [new() { X = "0", D = "||" }, End("c", "d")], Signs = ["+"] },
        };
        foreach (var t in bad)
        {
            Assert.False(t.IsValid());
            Assert.Null(TableLayout.Layout(t, 100, new Fake()));
        }
    }

    [Fact]
    public void Table_RoundTripsThroughBoardProps_AndSitsBelowResult()
    {
        var props = new LatexProps
        {
            Latex = "y=x^3-3x", X = 10, Y = 20, Width = 100, Height = 40,
            Result = "= 1", ResultWidth = 50, ResultHeight = 20,
            Table = Hyperbola(), TableWidth = 400, TableHeight = 150,
        };
        var read = LatexObject.Read(LatexObject.Create("o1", props))!;
        Assert.True(read.Table!.IsValid());
        Assert.Equal("||", read.Table.Columns[2].D);
        Assert.Equal("+" + Inf, read.Table.Columns[2].Right);
        var area = LatexObject.TableArea(read)!.Value;
        Assert.True(area.Y0 >= LatexObject.ResultArea(read)!.Value.Y1);
        var bounds = LatexObject.Bounds(read);
        Assert.Equal(10 + 400, bounds.X1, 9);
        Assert.Equal(area.Y1, bounds.Y1, 9);

        read.Result = null;
        Assert.Equal(20 + 40 + LatexObject.TableGap, LatexObject.TableArea(read)!.Value.Y0, 9);
        Assert.Null(LatexObject.TableArea(new LatexProps { Latex = "x" }));
    }
}
