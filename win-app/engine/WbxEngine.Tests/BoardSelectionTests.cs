using WbxEngine.Board;
using WbxEngine.Ink;
using Xunit;

namespace WbxEngine.Tests;

public class BoardSelectionTests
{
    private static Stroke S(string id, InkTool tool, double width, params double[] xy)
    {
        var s = new Stroke { Id = id, Tool = tool, Width = width };
        for (int i = 0; i < xy.Length; i += 2) s.Points.Add(new InkPoint(xy[i], xy[i + 1]));
        return s;
    }

    private static Stroke Line(string id = "line") => S(id, InkTool.Pen, 4, 0, 0, 100, 0);

    /// <summary>Nét tẩy dọc cắt ngang trục x tại <paramref name="x"/>; bán kính = width × 1.25.</summary>
    private static Stroke Cut(double x, double width = 8) => S("cut" + x, InkTool.Eraser, width, x, -20, x, 20);

    private static ObjectJson Formula(double x = 0, double y = 50) =>
        LatexObject.Create("f", new LatexProps { Latex = "x", X = x, Y = y, Width = 40, Height = 20 });

    private static InkEngine Engine(IReadOnlyList<Stroke> strokes, params ObjectJson[] objects)
    {
        var engine = new InkEngine();
        engine.Load(strokes, objects);
        return engine;
    }

    private static Rect2 Box(double x0, double y0, double x1, double y1) => new(x0, y0, x1, y1);

    [Fact]
    public void Visible_UntouchedStrokeIsItself()
    {
        var line = Line();
        Assert.Same(line, Assert.Single(Erasure.Visible(line, [])));
        Assert.Same(line, Assert.Single(Erasure.Visible(line, [Cut(500)])));
    }

    [Fact]
    public void Visible_SplitsAtEraserEdge_AndStaysStable()
    {
        Stroke[] erasers = [Cut(50)]; // bán kính 10: xoá x trong 40..60
        var pieces = Erasure.Visible(Line(), erasers);
        Assert.Equal(2, pieces.Count);
        // Đầu tròn bán kính 2 dừng đúng mép tẩy: tâm nét kết thúc ở khoảng 38 và 62.
        Assert.Equal(0, pieces[0].Points[0].X, 1.5);
        Assert.Equal(38, pieces[0].Points[^1].X, 1.5);
        Assert.Equal(62, pieces[1].Points[0].X, 1.5);
        Assert.Equal(100, pieces[1].Points[^1].X, 1.5);
        foreach (var piece in pieces) // tính lại với cùng nét tẩy không gọt thêm
            Assert.Same(piece, Assert.Single(Erasure.Visible(piece, erasers)));
    }

    [Fact]
    public void Visible_FullyErasedIsEmpty()
    {
        var eraser = S("e", InkTool.Eraser, 20, -10, 0, 110, 0);
        Assert.Empty(Erasure.Visible(Line(), [eraser]));
        Assert.Empty(Erasure.Visible(S("dot", InkTool.Pen, 3, 5, 0), [eraser]));
    }

    [Fact]
    public void Visible_FollowsSmoothedCurve()
    {
        // Đường vẽ làm mượt không đi qua đỉnh (50,100): đỉnh cong cao nhất khoảng y = 62.
        var bend = S("bend", InkTool.Pen, 2, 0, 0, 50, 100, 100, 0);
        Assert.Same(bend, Assert.Single(Erasure.Visible(bend, [S("e", InkTool.Eraser, 4, 50, 100)])));
        Assert.Equal(2, Erasure.Visible(bend, [S("e", InkTool.Eraser, 8, 50, 62)]).Count);
    }

    [Fact]
    public void Visible_ConstantPressurePieceKeepsThickness()
    {
        var s = new Stroke { Tool = InkTool.Pen, Width = 4 };
        for (int x = 0; x <= 100; x += 10) s.Points.Add(new InkPoint(x, 0, 0, x < 50 ? 1.0 : 0.2));
        var pieces = Erasure.Visible(s, [Cut(50)]);
        Assert.Equal(2, pieces.Count);
        Assert.Equal(4 * InkTools.PressureFactor(1.0), pieces[0].Width, 6);
        Assert.Equal(4 * InkTools.PressureFactor(0.2), pieces[1].Width, 6);
    }

    [Fact]
    public void InRect_SelectsOnlyWhatIsVisible()
    {
        Stroke[] strokes = [Line(), Cut(50), S("gone", InkTool.Pen, 3, 0, 200, 30, 200),
            S("wipe", InkTool.Eraser, 20, -10, 200, 40, 200)];
        Assert.Null(BoardSelection.InRect(strokes, [], Box(-20, 180, 60, 220))); // nét đã tẩy sạch
        var left = BoardSelection.InRect(strokes, [], Box(-10, -10, 45, 10))!;
        var pick = Assert.Single(left.Picks);
        Assert.Single(pick.Taken);
        Assert.Single(pick.Left);
        Assert.True(left.Bounds.X1 < 45);
    }

    [Fact]
    public void InRect_IgnoresEraserDrawnBeforeStroke_AndNeedsHalfOfFormula()
    {
        Stroke[] strokes = [Cut(50), Line()];
        var all = BoardSelection.InRect(strokes, [Formula()], Box(-10, -10, 110, 61))!;
        Assert.Same(strokes[1], Assert.Single(Assert.Single(all.Picks).Taken));
        Assert.Equal(["f"], all.ObjectIds);
        Assert.Empty(BoardSelection.InRect(strokes, [Formula()], Box(-10, -10, 110, 55))!.ObjectIds);
    }

    [Fact]
    public void At_PicksTopmostVisibleThing()
    {
        Stroke[] strokes = [Line("under"), Line("over"), Cut(50)];
        Assert.Equal("over", BoardSelection.At(strokes, [], 10, 3, 4)!.Picks[0].Source.Id);
        Assert.Null(BoardSelection.At(strokes, [], 50, 0, 4));   // chỗ đã tẩy
        Assert.Null(BoardSelection.At(strokes, [], 10, 30, 4));  // chỗ trống
        Assert.Equal(["f"], BoardSelection.At(strokes, [Formula()], 20, 60, 4)!.ObjectIds);
    }

    [Fact]
    public void Move_LiftsPieces_KeepsErasedInkErased_AndUndoes()
    {
        // Nét "near" bị tẩy một phần ở x=50; ở chỗ đến (y=300) đã có nét tẩy cũ.
        Stroke[] start = [Line(), Line("near"), Cut(50), S("old", InkTool.Eraser, 20, -10, 300, 110, 300)];
        var engine = Engine(start, Formula());
        var selection = BoardSelection.At(engine.Strokes, engine.Objects, 10, 0, 4)!; // đoạn trái của "near"
        Assert.Equal("near", selection.Picks[0].Source.Id);
        selection = BoardSelection.InRect([.. engine.Strokes], engine.Objects, Box(-10, -10, 45, 71))!;
        Assert.Equal(["f"], selection.ObjectIds);

        var moved = engine.Move(selection, 0, 300)!;

        // Đoạn được chọn nằm cuối danh sách, sau mọi nét tẩy, nên còn thấy nguyên vẹn ở chỗ mới.
        Assert.Equal(2, moved.Picks.Count);
        Assert.All(moved.Picks, p => Assert.Equal(300, p.Source.Points[0].Y, 6));
        Assert.Equal(moved.Picks.Select(p => p.Source), engine.Strokes.TakeLast(2));
        Assert.Contains(start[2], engine.Strokes); // nét tẩy ở nguyên chỗ
        Assert.Equal(6, engine.Strokes.Count);     // 2 đoạn ở lại + 2 tẩy + 2 đoạn đã dời
        Assert.Equal(350, LatexObject.Read(engine.Objects[0])!.Y);

        Assert.True(engine.Undo());
        Assert.Equal(start, engine.Strokes);
        Assert.Equal(0, start[0].Points[0].Y); // nét gốc không bị sửa tại chỗ
        Assert.Equal(50, LatexObject.Read(engine.Objects[0])!.Y);
        Assert.True(engine.Redo());
        Assert.Equal(6, engine.Strokes.Count);
        Assert.Equal(350, LatexObject.Read(engine.Objects[0])!.Y);
    }

    [Fact]
    public void Move_MixedWithDrawing_UndoesInOrder()
    {
        var engine = Engine([], Formula());
        var added = engine.AddStroke(S("a", InkTool.Pen, 3, 0, 0, 40, 30, 80, 0));
        var selection = BoardSelection.InRect(engine.Strokes, engine.Objects, Box(-10, -10, 100, 100))!;
        Assert.NotNull(engine.Move(selection, 5, 7));
        Assert.True(engine.Undo());
        Assert.Same(added, Assert.Single(engine.Strokes));
        Assert.Equal(0, added.Points[0].X);
        Assert.Equal(0, LatexObject.Read(engine.Objects[0])!.X);
        Assert.True(engine.Undo());
        Assert.Empty(engine.Strokes);
        Assert.Single(engine.Objects);
    }

    [Fact]
    public void Remove_LeavesErasers_AndRestoresOrder()
    {
        Stroke[] start = [Line("a"), S("b", InkTool.Pen, 3, 0, 100, 40, 100), Cut(50), S("c", InkTool.Highlighter, 3, 0, 200, 40, 200)];
        var engine = Engine(start, Formula());
        var selection = BoardSelection.InRect(engine.Strokes, engine.Objects, Box(-10, 40, 120, 220))!;
        Assert.True(engine.Remove(selection));
        Assert.Equal([start[0], start[2]], engine.Strokes);
        Assert.Empty(engine.Objects);
        Assert.False(engine.Remove(selection));      // vùng chọn đã cũ
        Assert.Null(engine.Move(selection, 1, 1));
        Assert.True(engine.Undo());
        Assert.Equal(start, engine.Strokes);
        Assert.Single(engine.Objects);
    }

    [Fact]
    public void MoveAndRemove_RefuseWhileDrawing()
    {
        var engine = Engine([Line()]);
        var selection = BoardSelection.At(engine.Strokes, [], 10, 0, 4)!;
        engine.BeginStroke();
        Assert.Null(engine.Move(selection, 1, 1));
        Assert.False(engine.Remove(selection));
    }
}
