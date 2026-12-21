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
    public void Save_MissingOrCorruptFile_IsNotFound()
    {
        var doc = _store.Create("a");
        File.WriteAllText(Path.Combine(_dir, doc.Id + ".json"), "{{{");
        Assert.Throws<BoardNotFoundException>(() => _store.Save(doc, 1));
        _store.Delete(doc.Id);
        Assert.Throws<BoardNotFoundException>(() => _store.Save(doc, 1));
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

    private static PageJson Page(params string[] ids) => new()
    {
        Strokes = ids.Select(id => new StrokeJson { Id = id, Points = [[1, 2]] }).ToList(),
        Objects = [LatexObject.Create("f" + string.Concat(ids), new LatexProps { Latex = "x=1", Width = 10, Height = 10 })],
    };

    [Fact]
    public void Pages_RoundTrip_InOrder_AndCountTogether()
    {
        var doc = _store.Create("ba trang");
        doc.WritePages([Page("a"), new PageJson(), Page("b", "c")]);
        _store.Save(doc, 1);
        var pages = _store.Get(doc.Id)!.ReadPages();
        Assert.Equal(["a", "", "b,c"], pages.Select(p => string.Join(",", p.Strokes.Select(s => s.Id))));
        Assert.Equal("fbc", pages[2].Objects[0].Id);
        var summary = Assert.Single(_store.List());
        Assert.Equal((3, 2), (summary.StrokeCount, summary.ObjectCount));
    }

    [Fact]
    public void Pages_SinglePage_FileHasNoPagesField()
    {
        var doc = _store.Create("một trang");
        doc.WritePages([Page("a"), Page("b")]);
        doc.WritePages([Page("a")]); // xoá bớt còn một trang
        _store.Save(doc, 1);
        Assert.DoesNotContain("\"Pages\"", File.ReadAllText(Path.Combine(_dir, doc.Id + ".json")));
        Assert.Single(_store.Get(doc.Id)!.ReadPages());
    }

    [Theory]
    [InlineData("\"Strokes\":[],\"Objects\":[]", 1)] // file cũ, không có Pages
    [InlineData("\"Strokes\":null,\"Objects\":null,\"Pages\":null", 1)]
    [InlineData("\"Pages\":[null,{\"Strokes\":null},{\"Strokes\":[null,{\"Points\":null}],\"Objects\":[null,{\"Props\":null}]}]", 4)]
    public void Pages_BrokenParts_ReadAsEmpty(string fields, int count)
    {
        var id = Guid.NewGuid().ToString();
        File.WriteAllText(Path.Combine(_dir, id + ".json"), $"{{\"Id\":\"{id}\",{fields}}}");
        var pages = _store.Get(id)!.ReadPages();
        Assert.Equal(count, pages.Count);
        Assert.All(pages, p => Assert.Equal((0, 0), (p.Strokes.Count, p.Objects.Count)));
        Assert.Equal(0, Assert.Single(_store.List()).StrokeCount);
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
