using WbxEngine.Board;
using WbxEngine.Ink;
using Xunit;

namespace WbxEngine.Tests;

// Khung công thức lớn xuống (bảng biến thiên): nội dung bên dưới dời xuống như chèn dòng, một bước hoàn tác.
public class MakeRoomTests
{
    private static Stroke Line(string id, double x0, double y0, double x1, double y1) =>
        new() { Id = id, Points = [new InkPoint(x0, y0), new InkPoint(x1, y1)] };

    private static ObjectJson F(string id, double y) =>
        LatexObject.Create(id, new LatexProps { Latex = "x", X = 0, Y = y, Width = 100, Height = 40 });

    private static readonly Rect2 Before = new(0, 0, 200, 50), After = new(0, 0, 300, 400);

    [Fact]
    public void PushesEverythingBelowInColumn_KeepsLayout()
    {
        Stroke[] strokes = [Line("hit", 10, 100, 90, 120), Line("far", 10, 900, 90, 910), Line("side", 500, 100, 600, 110),
            Line("above", 10, 20, 90, 30)];
        ObjectJson[] objects = [F("g", 300)];
        var (moved, pushed) = BoardObjects.MakeRoom(Before, After, strokes, objects, new HashSet<string>());
        double dy = 400 + BoardObjects.RoomGap - 100; // nét cao nhất bị đè bắt đầu ở y = 100
        Assert.Equal(["hit", "far"], moved.Select(s => s.Id));
        Assert.Equal(100 + dy, moved[0].Points[0].Y, 6);
        Assert.Equal(900 + dy, moved[1].Points[0].Y, 6); // không đè vẫn dời: giữ khoảng cách giữa các dòng
        Assert.Equal(300 + dy, LatexObject.Read(pushed.Single())!.Y, 6);
        Assert.Equal(100, strokes[0].Points[0].Y); // bản gốc không đổi
    }

    [Fact]
    public void NothingCovered_NoMove()
    {
        var (moved, pushed) = BoardObjects.MakeRoom(Before, After, [Line("low", 10, 500, 90, 510)], [F("g", 600)],
            new HashSet<string>());
        Assert.Empty(moved);
        Assert.Empty(pushed);
    }

    [Fact]
    public void SkipsGivenObjects_AndStrokesStartingAboveOldBottom()
    {
        var (moved, pushed) = BoardObjects.MakeRoom(Before, After, [Line("cross", 10, 40, 90, 200)], [F("own", 100)],
            new HashSet<string> { "own" });
        Assert.Empty(moved);
        Assert.Empty(pushed);
    }

    [Fact]
    public void UpdateObjects_WithStrokes_IsOneUndoStep()
    {
        var engine = new InkEngine { SnapEnabled = false };
        engine.Load([Line("a", 0, 100, 10, 110)], [F("f", 0)]);
        var moved = Line("a", 0, 500, 10, 510);
        var f = LatexObject.Read(engine.Objects[0])!;
        f.Height = 300;
        Assert.True(engine.UpdateObjects([LatexObject.Create("f", f)], [moved]));
        Assert.Equal(500, engine.Strokes.Single().Points[0].Y);
        Assert.Equal(300, LatexObject.Read(engine.Objects[0])!.Height);
        Assert.True(engine.Undo());
        Assert.Equal(100, engine.Strokes.Single().Points[0].Y);
        Assert.Equal(40, LatexObject.Read(engine.Objects[0])!.Height);
        Assert.False(engine.UpdateObjects([LatexObject.Create("f", f)], [Line("missing", 0, 0, 1, 1)]));
    }
}
