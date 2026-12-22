using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using WbxEngine.Board;
using WbxEngine.Export;
using WbxEngine.Ink;
using Xunit;

namespace WbxEngine.Tests;

public class ClipAndPdfTests
{
    private static Stroke S(double x, double y, InkTool tool = InkTool.Pen) =>
        new() { Tool = tool, Points = [new(x, y), new(x + 100, y + 10), new(x + 50, y + 40)] };

    private static ObjectJson Formula(string id, double x = 0, double y = 0) =>
        LatexObject.Create(id, new LatexProps { Latex = "y=x", X = x, Y = y, Width = 100, Height = 40 });

    private static ObjectJson Graph(string id, string? source) => GraphObject.Create(id, new GraphProps
    {
        Graph = new() { Curves = [new() { Y = JsonDocument.Parse("""{"v":"x"}""").RootElement }] },
        X = 200, Width = 360, Height = 240, SourceId = source,
    });

    private static InkEngine Engine(IReadOnlyList<Stroke> strokes, params ObjectJson[] objects)
    {
        var e = new InkEngine { SnapEnabled = false };
        e.Load(strokes, objects);
        return e;
    }

    private static readonly Rect2 Everything = new(-1000, -1000, 2000, 2000);

    [Fact]
    public void Copy_RoundTrips_WithNewIds_AndOneUndo()
    {
        var e = Engine([S(0, 100)], Formula("f"), Graph("g", "f"));
        var pick = BoardSelection.InRect(e.Strokes, e.Objects, Everything)!;
        var clip = BoardClip.TryParse(BoardClip.Of("b1", pick, e.Strokes, e.Objects).Serialize())!;
        Assert.Equal("b1", clip.BoardId);
        var added = e.Insert(clip.Copy(10, 20))!;
        Assert.Equal((2, 4), (e.Strokes.Count, e.Objects.Count));
        Assert.Equal(4, e.Objects.Select(o => o.Id).Distinct().Count());
        Assert.NotEqual(e.Strokes[0].Id, e.Strokes[1].Id);
        Assert.Equal((10, 120), (e.Strokes[1].Points[0].X, e.Strokes[1].Points[0].Y));
        Assert.Equal(e.Objects[2].Id, GraphObject.Read(e.Objects[3])!.SourceId); // đồ thị theo bản sao công thức
        Assert.Equal((1, 2), (added.Picks.Count, added.ObjectIds.Count));
        Assert.NotNull(e.Move(added, 5, 5)); // vùng chọn dùng tiếp được
        e.Undo(); e.Undo();
        Assert.Equal((1, 2), (e.Strokes.Count, e.Objects.Count));
    }

    [Fact]
    public void Copy_GraphAlone_IsDetachedFromItsFormula()
    {
        var clip = new BoardClip("b", [], [Graph("g", "f")]).Copy(0, 0);
        Assert.Null(GraphObject.Read(clip.Objects[0])!.SourceId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("hello")]
    [InlineData("{}")]
    [InlineData("""{"Strokes":null,"Objects":null}""")]
    [InlineData("""{"Strokes":[null],"Objects":[null]}""")]
    [InlineData("""{"Strokes":[{"Color":"red","Points":[[1,2]]}],"Objects":[]}""")]
    [InlineData("""{"Strokes":[{"Points":[[1]]},{"Points":[[1e300,2]]},{"Points":[]},{"Points":null},{"Width":-1,"Points":[[1,2]]}],"Objects":[]}""")]
    [InlineData("""{"Strokes":[{"Tool":"Eraser","Points":[[1,2]]}],"Objects":[{"Id":"a","Type":"weird","Props":{}}]}""")]
    public void TryParse_RejectsBadClipboard(string? json) => Assert.Null(BoardClip.TryParse(json));

    [Fact]
    public void TryParse_ReadsUtf8AndUtf16Bytes_WithTrailingZeros()
    {
        var json = new BoardClip("bảng", [S(1, 2)], []).Serialize();
        foreach (var bytes in new[] { Encoding.UTF8.GetBytes(json), Encoding.Unicode.GetBytes(json + "\0"), [.. Encoding.UTF8.GetBytes(json), 0, 0, 0] })
            Assert.Equal("bảng", BoardClip.TryParse(bytes)!.BoardId);
        Assert.Null(BoardClip.TryParse([]));
        Assert.Null(BoardClip.TryParse([1, 0, 255]));
    }

    [Fact]
    public void ChangeInk_RecolorsAndScales_OnlyPickedStrokes()
    {
        var e = Engine([S(0, 0), S(0, 500)], Formula("f", 0, 100));
        var pick = BoardSelection.InRect(e.Strokes, e.Objects, new Rect2(-10, -10, 300, 200))!;
        var next = e.ChangeInk(pick, s => { var c = s.Scaled(2, 0, 0); c.Color = "#FF0000"; return c; })!;
        var changed = Assert.Single(next.Picks).Source;
        Assert.Equal(("#FF0000", 6.0, 200.0), (changed.Color, changed.Width, changed.Points[1].X));
        Assert.Equal("#1F2328", e.Strokes[0].Color);
        Assert.Equal(100, LatexObject.Read(e.Objects[0])!.Y);
        e.Undo();
        Assert.All(e.Strokes, s => Assert.Equal("#1F2328", s.Color));
    }

    [Fact]
    public void Pages_CutBetweenItems_NotThroughThem()
    {
        var items = Enumerable.Range(0, 30).Select(i => new Rect2(0, i * 100, 600, i * 100 + 80)).ToList();
        var p = PdfPages.Split(items)!;
        Assert.False(p.Landscape);
        Assert.True(p.Areas.Count >= 3);
        foreach (var item in items) Assert.Single(p.Areas, a => a.Y0 <= item.Y0 && a.Y1 >= item.Y1);
        Assert.All(p.Areas, a => Assert.True(a.Height * p.PointsPerUnit <= p.PaperHeight - 2 * PdfPages.Margin + 0.01));
    }

    [Fact]
    public void Pages_WideBoardBecomesColumns_TallItemIsSliced_SmallStaysOne()
    {
        var wide = PdfPages.Split([new(0, 0, 900, 300), new(1500, 0, 2400, 300), new(3000, 0, 3900, 300)])!;
        Assert.True(wide.Landscape);
        Assert.True(wide.Areas.Count >= 2);
        Assert.True(wide.Areas.Zip(wide.Areas.Skip(1)).All(z => z.First.X1 <= z.Second.X0));

        var tall = PdfPages.Split([new(0, 0, 500, 5000)])!;
        Assert.True(tall.Areas.Count > 3);
        Assert.Equal(5000, tall.Areas.Sum(a => a.Height), 6);

        var one = PdfPages.Split([new(0, 0, 50, 0)])!; // một nét ngang
        Assert.Single(one.Areas);
        Assert.Equal(0.75, one.PointsPerUnit);
        Assert.Null(PdfPages.Split([]));
    }

    [Fact]
    public void Pages_ContentScaledToFitPage_NeverSpillsASliver()
    {
        // Bảng thu vừa khít bề ngang trang: sai số làm tròn không được sinh thêm trang trắng.
        for (double w = 760; w < 1300; w += 0.37)
            Assert.Single(PdfPages.Split([new(3.3, 0, 3.3 + w, w * 1.2)])!.Areas);
    }

    [Fact]
    public void Writer_OffsetsPointAtObjects()
    {
        using var ms = new MemoryStream();
        PdfWriter.Write(ms, [new([1, 2, 3], 10, 20, 75, 150, 595.28, 841.89), new([4, 5], 10, 20, 75, 150, 841.89, 595.28)]);
        var text = Encoding.Latin1.GetString(ms.ToArray());
        Assert.StartsWith("%PDF-1.4", text);
        int xref = int.Parse(Regex.Match(text, @"startxref\n(\d+)").Groups[1].Value);
        Assert.Equal("xref", text.Substring(xref, 4));
        var offsets = Regex.Matches(text, @"(\d{10}) 00000 n \n").Select(m => int.Parse(m.Groups[1].Value)).ToList();
        Assert.Equal(8, offsets.Count);
        for (int i = 0; i < offsets.Count; i++) Assert.StartsWith($"{i + 1} 0 obj", text[offsets[i]..]);
        Assert.Contains("/Count 2 /Kids [3 0 R 6 0 R]", text);
        Assert.Contains("/MediaBox [0 0 595.28 841.89] /Contents 4 0 R", text);
        Assert.Contains("/MediaBox [0 0 841.89 595.28] /Contents 7 0 R", text); // tờ dọc và tờ ngang trong cùng một file
    }

    [Fact]
    public void Sheet_CoversPrintableA4_FromAreaCorner()
    {
        var layout = PdfPages.Split([new Rect2(100, 50, 200, 400)])!;
        var sheet = layout.Sheet(layout.Areas[0]);
        Assert.Equal((100, 50), (sheet.X0, sheet.Y0));
        Assert.Equal(layout.PaperWidth - 2 * PdfPages.Margin, sheet.Width * layout.PointsPerUnit, 6);
        Assert.Equal(layout.PaperHeight - 2 * PdfPages.Margin, sheet.Height * layout.PointsPerUnit, 6);
    }
}
