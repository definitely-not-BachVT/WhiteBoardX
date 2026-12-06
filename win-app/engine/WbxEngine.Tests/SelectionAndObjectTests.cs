using WbxEngine.Board;
using WbxEngine.Ink;
using Xunit;

namespace WbxEngine.Tests;

public class SelectionAndObjectTests
{
    private static Stroke S(string id, InkTool tool, params double[] xy)
    {
        var s = new Stroke { Id = id, Tool = tool, Width = 3 };
        for (int i = 0; i < xy.Length; i += 2) s.Points.Add(new InkPoint(xy[i], xy[i + 1]));
        return s;
    }

    private static readonly Rect2 Area = Rect2.FromCorners(100, 100, 0, 0); // kéo từ dưới-phải lên

    private static ObjectJson Latex(string id, string latex = "x", double x = 0) =>
        LatexObject.Create(id, new LatexProps { Latex = latex, X = x, Y = 0, Width = 50, Height = 20 });

    [Fact]
    public void Bounds_IncludeResultBelowFormula()
    {
        var props = new LatexProps { Latex = "x+2=5", X = 10, Y = 20, Width = 50, Height = 20 };
        Assert.Null(LatexObject.ResultArea(props));
        (props.Result, props.ResultWidth, props.ResultHeight) = ("x = 3", 80, 20);
        Assert.Equal(new Rect2(10, 43, 90, 63), LatexObject.ResultArea(props));
        var obj = LatexObject.Create("f", props);
        Assert.Equal(new Rect2(10, 20, 90, 63), LatexObject.Bounds(LatexObject.Read(obj)!)); // qua cả JSON
        Assert.Equal("f", LatexObject.HitTest([obj], 80, 60)!.Id);                           // chạm vào kết quả
    }

    [Fact]
    public void ContentWeight_IsUnchangedWhenInkBecomesFormula()
    {
        var formula = LatexObject.Create("f", new LatexProps { Latex = "1+2", SourceStrokeIds = ["a", "b", "c", "d"] });
        Assert.Equal(6, LatexObject.ContentWeight(6, []));
        Assert.Equal(6, LatexObject.ContentWeight(2, [formula]));
        Assert.Equal(3, LatexObject.ContentWeight(2, [Latex("g")])); // không có nét nguồn vẫn tính 1
    }

    [Fact]
    public void InRect_PicksMostlyInsidePenStrokes()
    {
        Stroke[] strokes =
        [
            S("in", InkTool.Pen, 10, 10, 40, 40),
            S("barSticksOut", InkTool.Pen, 40, 50, 120, 50),   // 75% trong
            S("axis", InkTool.Pen, -500, 60, 500, 60),         // cắt ngang, phần lớn ngoài
            S("frame", InkTool.Pen, -10, -10, 110, -10, 110, 110, -10, 110, -10, -10), // bao quanh vùng
            S("dot", InkTool.Pen, 20, 20),
            S("far", InkTool.Pen, 300, 300, 320, 320),
            S("hl", InkTool.Highlighter, 10, 10, 40, 40),
        ];
        var sel = StrokeSelection.InRect(strokes, Area)!;
        Assert.Equal(["in", "barSticksOut", "dot"], sel.InkIds);
        Assert.Equal(new Rect2(10, 10, 120, 50), sel.Bounds);
    }

    [Fact]
    public void InRect_KeepsTouchingErasersInDrawOrder()
    {
        Stroke[] strokes =
        [
            S("a", InkTool.Pen, 10, 10, 40, 40),
            S("e", InkTool.Eraser, 20, 0, 20, 60),
            S("eFar", InkTool.Eraser, 300, 0, 300, 60),
            S("b", InkTool.Pen, 50, 10, 60, 40),
        ];
        var sel = StrokeSelection.InRect(strokes, Area)!;
        Assert.Equal(["a", "e", "b"], sel.Strokes.Select(s => s.Id));
        Assert.Equal(["a", "b"], sel.InkIds);
    }

    [Fact]
    public void InRect_NoPenInk_ReturnsNull() =>
        Assert.Null(StrokeSelection.InRect(
            [S("hl", InkTool.Highlighter, 10, 10, 40, 40), S("e", InkTool.Eraser, 1, 1, 5, 5)], Area));

    private static InkEngine Loaded()
    {
        var engine = new InkEngine();
        engine.Load([S("a", InkTool.Pen, 0, 0, 1, 1), S("e", InkTool.Eraser, 0, 0, 1, 1),
            S("b", InkTool.Pen, 2, 2, 3, 3), S("c", InkTool.Pen, 4, 4, 5, 5)]);
        return engine;
    }

    private static string Ids(InkEngine e) => string.Join(",", e.Strokes.Select(s => s.Id));

    [Fact]
    public void ReplaceStrokes_IsOneUndoStepAndRestoresOrder()
    {
        var engine = Loaded();
        Assert.True(engine.ReplaceStrokes(["a", "b"], Latex("o1")));
        Assert.Equal("e,c", Ids(engine));
        Assert.Equal("o1", Assert.Single(engine.Objects).Id);

        Assert.True(engine.Undo());
        Assert.Equal("a,e,b,c", Ids(engine));
        Assert.Empty(engine.Objects);
        Assert.False(engine.CanUndo);

        Assert.True(engine.Redo());
        Assert.Equal("e,c", Ids(engine));
        Assert.Single(engine.Objects);
    }

    [Theory]
    [InlineData("a", "gone")] // một nét đã bị hoàn tác
    [InlineData("a", "e")]    // không bao giờ gỡ nét tẩy
    public void ReplaceStrokes_RefusesWhenInkIsNotAllThere(string first, string second)
    {
        var engine = Loaded();
        Assert.False(engine.ReplaceStrokes([first, second], Latex("o1")));
        Assert.Equal("a,e,b,c", Ids(engine));
        Assert.False(engine.CanUndo);
    }

    [Fact]
    public void ReplaceStrokes_RefusesWhileDrawing()
    {
        var engine = Loaded();
        engine.BeginStroke("live");
        Assert.False(engine.ReplaceStrokes(["a"], Latex("o1")));
    }

    [Fact]
    public void UpdateAndRemoveObject_Undo()
    {
        var engine = new InkEngine();
        engine.Load([], [Latex("o1", "x"), Latex("o2", "y")]);
        Assert.True(engine.UpdateObject(Latex("o1", "z")));
        Assert.True(engine.RemoveObject("o1"));
        Assert.False(engine.RemoveObject("o1"));
        Assert.Equal("o2", Assert.Single(engine.Objects).Id);

        engine.Undo();
        Assert.Equal(["o1", "o2"], engine.Objects.Select(o => o.Id));
        Assert.Equal("z", LatexObject.Read(engine.Objects[0])!.Latex);
        engine.Undo();
        Assert.Equal("x", LatexObject.Read(engine.Objects[0])!.Latex);
        engine.Redo();
        engine.Redo();
        Assert.Single(engine.Objects);
    }

    [Fact]
    public void UpdateObjects_OneUndoStep_KeepsLiveStroke()
    {
        var engine = Loaded();
        engine.Load(engine.Strokes.ToList(), [Latex("o1", "x"), Latex("o2", "y"), Latex("o3", "w")]);
        var live = engine.BeginStroke("live");
        Assert.False(engine.UpdateObjects([Latex("o1", "z"), Latex("nope")])); // thiếu một: không đổi gì
        Assert.False(engine.CanUndo);

        Assert.True(engine.UpdateObjects([Latex("o3", "v"), Latex("o1", "z")]));
        Assert.Equal("z,y,v", string.Join(",", engine.Objects.Select(o => LatexObject.Read(o)!.Latex)));
        Assert.Same(live, engine.Strokes[^1]);
        Assert.Single(engine.Strokes, s => s.Id == "live");
        engine.CancelStroke();

        engine.Undo();
        Assert.Equal("x,y,w", string.Join(",", engine.Objects.Select(o => LatexObject.Read(o)!.Latex)));
        Assert.DoesNotContain(engine.Strokes, s => s.Id == "live");
        Assert.False(engine.CanUndo);
        engine.Redo();
        Assert.Equal("z,y,v", string.Join(",", engine.Objects.Select(o => LatexObject.Read(o)!.Latex)));
    }

    [Fact]
    public void ClearAll_ClearsLoadedContentAndUndoes()
    {
        var engine = Loaded();
        engine.ReplaceStrokes(["a"], Latex("o1"));
        Assert.True(engine.ClearAll());
        Assert.Empty(engine.Strokes);
        Assert.Empty(engine.Objects);
        Assert.False(engine.ClearAll());
        engine.Undo();
        Assert.Equal("e,b,c", Ids(engine));
        Assert.Single(engine.Objects);
        engine.Redo();
        Assert.Empty(engine.Strokes);
        Assert.Empty(engine.Objects);
    }

    [Theory]
    [InlineData(@"\[x^{2}\]", "x^{2}")]
    [InlineData(@" \( a+b \) ", "a+b")]
    [InlineData("$$1$$", "1")]
    [InlineData("$1$", "1")]
    [InlineData(@"\left[1\right]", @"\left[1\right]")]
    [InlineData("$", "$")]
    [InlineData(@"\[\]", "")]
    public void StripDelimiters(string input, string expected) =>
        Assert.Equal(expected, LatexObject.StripDelimiters(input));

    [Fact]
    public void HitTest_ReturnsTopmostLatex()
    {
        ObjectJson[] objects = [Latex("under"), Latex("over", x: 40), new() { Id = "shape", Type = "shape" }];
        Assert.Equal("over", LatexObject.HitTest(objects, 45, 10)!.Id);
        Assert.Equal("under", LatexObject.HitTest(objects, 5, 10)!.Id);
        Assert.Null(LatexObject.HitTest(objects, 200, 10));
    }
}
