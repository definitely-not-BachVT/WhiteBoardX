using WbxEngine.Ink;
using Xunit;

namespace WbxEngine.Tests;

public class InkEngineTests
{
    static IReadOnlyList<InkPoint> WobblyLine() =>
        Enumerable.Range(0, 20).Select(i => new InkPoint(i * 5, Math.Sin(i) * 1.2)).ToList();

    static IReadOnlyList<InkPoint> Circle(int cx = 100, int cy = 100, int r = 40, bool noise = true)
    {
        var pts = new List<InkPoint>();
        for (int i = 0; i <= 24; i++)
        {
            double a = i / 24.0 * 2 * Math.PI;
            double nx = noise ? (i % 3) * 0.5 : 0;
            pts.Add(new InkPoint(cx + r * Math.Cos(a) + nx, cy + r * Math.Sin(a)));
        }
        return pts;
    }

    [Fact]
    public void Snap_WobblyLine_IsLine()
    {
        var r = Snap.Detect(Rdp.Simplify(WobblyLine()));
        Assert.Equal(SnapType.Line, r.Type);
    }

    [Fact]
    public void Snap_TwoPoints_IsLine()
    {
        var r = Snap.Detect(Rdp.Simplify(new[] { new InkPoint(0, 0), new InkPoint(50, 100) }));
        Assert.Equal(SnapType.Line, r.Type);
    }

    [Fact]
    public void Snap_HandDrawnCircle_IsCircle()
    {
        var r = Snap.Detect(Rdp.Simplify(Circle()));
        Assert.Equal(SnapType.Circle, r.Type);
    }

    [Fact]
    public void Snap_PureCircle_IsCircle()
    {
        var r = Snap.Detect(Circle(noise: false));
        Assert.Equal(SnapType.Circle, r.Type);
    }

    // Vòng tròn vẽ tay hiếm khi kín hẳn: hở vài px vẫn phải ra đủ vòng, không thành cung ngắn (chữ O thành một gạch).
    [Theory]
    [InlineData(0.98, 1)]   // hở ~5 px (ngưỡng kín ~6,8 px)
    [InlineData(0.98, -1)]  // vẽ ngược chiều
    [InlineData(0.99, 1)]
    [InlineData(1.0, 1)]    // kín hẳn
    public void Snap_NearlyClosedCircle_IsFullCircle(double turn, int dir)
    {
        var pts = new List<InkPoint>();
        for (int i = 0; i <= 40; i++)
        {
            double a = dir * i / 40.0 * 2 * Math.PI * turn;
            pts.Add(new InkPoint(100 + 40 * Math.Sin(a), 100 - 40 * Math.Cos(a)));
        }
        var r = Snap.Detect(Rdp.Simplify(pts));
        Assert.Equal(SnapType.Circle, r.Type);
        var bb = Snap.BBox(r.Points);
        Assert.InRange(bb.W, 78, 82);
        Assert.InRange(bb.H, 78, 82);
        Assert.Equal(pts[0].X, r.Points[0].X, 1); // bắt đầu ở điểm đặt bút
        Assert.Equal(pts[0].Y, r.Points[0].Y, 1);
        // Đi theo chiều vẽ: điểm thứ hai lệch cùng phía với nét gốc.
        Assert.Equal(Math.Sign(pts[1].X - pts[0].X), Math.Sign(r.Points[1].X - r.Points[0].X));
    }

    [Fact]
    public void Snap_Ellipse_IsEllipse()
    {
        var pts = new List<InkPoint>();
        for (int i = 0; i <= 24; i++)
        {
            double a = i / 24.0 * 2 * Math.PI;
            pts.Add(new InkPoint(50 + 60 * Math.Cos(a), 50 + 30 * Math.Sin(a) + (i % 4) * 0.5));
        }
        var r = Snap.Detect(Rdp.Simplify(pts));
        Assert.Equal(SnapType.Ellipse, r.Type);
    }

    [Fact]
    public void Snap_Rect_IsRect()
    {
        var rect = new[]
        {
            new InkPoint(10, 10), new InkPoint(110, 10),
            new InkPoint(110, 60), new InkPoint(10, 60), new InkPoint(10, 10),
        };
        var r = Snap.Detect(Rdp.Simplify(rect));
        Assert.Equal(SnapType.Rect, r.Type);
    }

    [Fact]
    public void Snap_Freehand_StaysFree()
    {
        var free = new[]
        {
            new InkPoint(0, 0), new InkPoint(20, 40), new InkPoint(80, 10),
            new InkPoint(40, 80), new InkPoint(90, 90), new InkPoint(5, 5),
        };
        var r = Snap.Detect(Rdp.Simplify(free));
        Assert.Equal(SnapType.Free, r.Type);
    }

    [Fact]
    public void Rdp_ReducesWigglyStroke()
    {
        var wiggle = Enumerable.Range(0, 60).Select(i => new InkPoint(i * 3, Math.Sin(i / 2.0) * 2)).ToList();
        Assert.True(Rdp.Simplify(wiggle).Count < 60);
    }

    [Fact]
    public void Engine_AddSnapUndoRedo()
    {
        var eng = new InkEngine();
        eng.AddStroke(new Stroke { Id = "a", Tool = InkTool.Pen, Color = "#000000", Width = 2,
            Points = WobblyLine().ToList() });
        Assert.Single(eng.Strokes);
        Assert.Equal("line", eng.Strokes[0].Snapped);

        Assert.True(eng.CanUndo);
        eng.Undo();
        Assert.Empty(eng.Strokes);

        Assert.True(eng.CanRedo);
        eng.Redo();
        Assert.Single(eng.Strokes);
    }

    [Fact]
    public void Engine_Removal()
    {
        var eng = new InkEngine();
        eng.AddStroke(new Stroke { Id = "a", Points = WobblyLine().ToList() });
        eng.AddStroke(new Stroke { Id = "b", Points = WobblyLine().ToList() });
        Assert.Equal(2, eng.Strokes.Count);
        Assert.NotNull(eng.RemoveLast());
        Assert.Single(eng.Strokes);
        eng.Undo(); // undo the RemoveLast
        Assert.Equal(2, eng.Strokes.Count);
    }

    [Fact]
    public void Engine_LoadClear()
    {
        var eng = new InkEngine();
        eng.Load(new[] { new Stroke { Id = "x", Points = WobblyLine().ToList() } });
        Assert.Single(eng.Strokes);
        Assert.False(eng.CanUndo); // load không push undo
        eng.Clear();
        Assert.Empty(eng.Strokes);
    }
    [Fact]
    public void SnapOff_KeepsShapeButStillDropsExtraPoints()
    {
        var wobble = Enumerable.Range(0, 101).Select(i => new InkPoint(i * 3, 3 * Math.Sin(i / 16.0))).ToList(); // gần thẳng
        Stroke Draw(bool snap) => new InkEngine { SnapEnabled = snap }.AddStroke(new Stroke { Points = [.. wobble] });
        Assert.Equal("line", Draw(true).Snapped);
        var free = Draw(false);
        Assert.Null(free.Snapped);
        Assert.InRange(free.Points.Count, 3, 60);
    }
}
