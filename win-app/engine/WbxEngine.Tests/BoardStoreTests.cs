using Xunit;
using WbxEngine.Board;
using WbxEngine.Ink;
using WbxEngine.Storage;

namespace WbxEngine.Tests;

public class BoardStoreTests : IDisposable
{
    private readonly string _dir;
    private readonly BoardStore _store;

    public BoardStoreTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "wbx-test-" + Guid.NewGuid().ToString("n"));
        _store = new BoardStore(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best-effort */ }
    }

    [Fact]
    public void Create_Get_Roundtrip()
    {
        var doc = _store.Create("Toán 11");
        doc.Strokes.Add(StrokeJson.FromEngine(new Stroke
        {
            Id = "s1",
            Color = "#FF0000",
            Width = 3,
            Points = [new InkPoint(0, 0), new InkPoint(10, 10, 8, 0.9)],
        }));
        var saved = _store.Save(doc, 1);
        Assert.Equal(2, saved.Revision);

        var got = _store.Get(doc.Id);
        Assert.NotNull(got);
        Assert.Single(got!.Strokes);
        Assert.Equal("#FF0000", got.Strokes[0].Color);
        Assert.Equal(2, got.Revision);
    }

    [Fact]
    public void Save_RejectsStaleRevision()
    {
        var doc = _store.Create("a");
        _store.Save(doc, 1); // → revision 2
        Assert.Throws<BoardConflictException>(() => _store.Save(doc, 1));
    }

    [Fact]
    public void List_SortsNewestFirst_AndSkipsCorrupt()
    {
        var a = _store.Create("a");
        var b = _store.Create("b");
        Thread.Sleep(5);
        var c = _store.Create("c");
        File.WriteAllText(Path.Combine(_dir, "00000000-0000-4000-8000-000000000000.json"), "{{{");

        var list = _store.List();
        Assert.Equal(3, list.Count);
        Assert.Equal(c.Id, list[0].Id); // mới nhất đầu
    }

    [Fact]
    public void List_CountsObjects()
    {
        var doc = _store.Create("chỉ có công thức");
        doc.Objects.Add(LatexObject.Create("f1", new LatexProps { Latex = "x=1", Width = 10, Height = 10 }));
        _store.Save(doc, 1);
        var summary = Assert.Single(_store.List());
        Assert.Equal((0, 1), (summary.StrokeCount, summary.ObjectCount));
    }

    [Fact]
    public void Delete_Idempotent()
    {
        var a = _store.Create("a");
        Assert.True(_store.Delete(a.Id));
        Assert.False(_store.Delete(a.Id));
        Assert.Null(_store.Get(a.Id));
    }

    [Fact]
    public void InvalidId_NoTraversal()
    {
        Assert.Null(_store.Get(".."));
        Assert.Null(_store.Get("../secret"));
        Assert.False(_store.Delete("a/b"));
    }
}
