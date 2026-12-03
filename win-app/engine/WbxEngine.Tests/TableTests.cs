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
            new() { Derivative = "1", Columns = [End("a", "b"), new TableColumn { X = "0", D = "||", Y = "1" }, End("c", "d")], Signs = ["+", "+"] },
            new() { Derivative = "1", Columns = Enumerable.Repeat(End("a", "b"), 9).ToList(), Signs = Enumerable.Repeat("+", 8).ToList() },
            new() { Derivative = "1", Columns = [End("a", "b"), null!], Signs = ["+"] },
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
