using Xunit;
using WbxEngine.Board;
using WbxEngine.Ink;
using WbxEngine.Storage;

namespace WbxEngine.Tests;

public sealed class ImageObjectTests : IDisposable
{
    private static readonly string Name = new string('a', 64) + ".png";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wbx-img-" + Guid.NewGuid().ToString("n"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best-effort */ }
    }

    private static ObjectJson Image(string id = "i", bool locked = false, double x = 0, double w = 200, double h = 100, string? file = null) =>
        ImageObject.Create(id, new() { File = file ?? Name, X = x, Width = w, Height = h, Locked = locked });

    private static ObjectJson Text(string id) =>
        TextObject.Create(id, new() { Text = "a", X = 10, Y = 10, Width = 80, Height = 30 });

    private static Stroke Line(double y) => new() { Id = "s", Width = 3, Points = [new InkPoint(20, y), new InkPoint(120, y)] };

    [Theory]
    [InlineData("..\\..\\x.png")]
    [InlineData("a.png")]
    [InlineData("")]
    public void Read_rejects_foreign_file_names(string file) => Assert.Null(ImageObject.Read(Image(file: file)));

    [Fact]
    public void Read_rejects_bad_extension_and_size()
    {
        Assert.Null(ImageObject.Read(Image(file: new string('a', 64) + ".exe")));
        Assert.Null(ImageObject.Read(Image(file: "../" + new string('a', 61) + ".png")));
        Assert.Null(ImageObject.Read(Image(w: 0)));
        Assert.Null(ImageObject.Read(Image(h: 1e9)));
        Assert.NotNull(ImageObject.Read(Image()));
    }

    [Fact]
    public void Hit_order_is_text_then_ink_then_image_even_when_image_is_newest()
    {
        ObjectJson[] objects = [Text("t"), Image()];
        Stroke[] ink = [Line(70)];
        Assert.Equal(["t"], BoardSelection.At(ink, objects, 20, 20, 4)!.ObjectIds);
        Assert.Single(BoardSelection.At(ink, objects, 60, 70, 4)!.Picks);
        Assert.Equal(["i"], BoardSelection.At(ink, objects, 180, 90, 4)!.ObjectIds);
        Assert.Null(BoardObjects.HitTest(objects, 180, 90)); // chạm bút lên ảnh là viết
    }

    [Fact]
    public void Locked_image_is_not_picked_dragged_or_resized()
    {
        ObjectJson[] objects = [Image(locked: true)];
        Assert.Null(BoardSelection.At([], objects, 50, 50, 4));
        Assert.Null(BoardSelection.InRect([], objects, new Rect2(-10, -10, 300, 300)));
        Assert.Null(BoardObjects.ResizeFrame(objects[0]));
        Assert.Same(objects[0], BoardObjects.Resized(objects[0], 2));
        Assert.NotNull(BoardObjects.HitImage(objects, 50, 50, locked: true)); // vẫn chạm được để mở khoá
    }

    [Fact]
    public void Resize_keeps_ratio_and_limits()
    {
        var p = ImageObject.Read(BoardObjects.Resized(Image(), 1.5))!;
        Assert.Equal((300, 150), (p.Width, p.Height));
        p = ImageObject.Read(BoardObjects.Resized(Image(), 0.0001))!;
        Assert.Equal((48, 24), (p.Width, p.Height));
        p = ImageObject.Read(BoardObjects.Resized(Image(), 1e6))!;
        Assert.Equal((20_000, 10_000), (p.Width, p.Height));
    }

    [Fact]
    public void Image_moves_with_selection_and_undoes()
    {
        var engine = new InkEngine();
        engine.AddObject(Image());
        var pick = BoardSelection.At(engine.Strokes, engine.Objects, 50, 50, 4)!;
        Assert.NotNull(engine.Move(pick, 30, 5));
        Assert.Equal(30, ImageObject.Read(engine.Objects[0])!.X);
        engine.Undo();
        Assert.Equal(0, ImageObject.Read(engine.Objects[0])!.X);
    }

    [Fact]
    public void Store_saves_once_reopens_and_deletes_only_own_images()
    {
        var store = new BoardStore(_dir);
        var (a, b) = (store.Create("a"), store.Create("b"));
        var name = store.SaveImage(a.Id, [1, 2, 3], ".png");
        Assert.Equal(name, store.SaveImage(a.Id, [1, 2, 3], ".png"));
        store.SaveImage(b.Id, [1, 2, 3], ".png");
        a.Objects.Add(Image(file: name));
        store.Save(a, 1);

        var reopened = new BoardStore(_dir);
        var file = ImageObject.Read(reopened.Get(a.Id)!.Objects[0])!.File;
        Assert.Equal([1, 2, 3], File.ReadAllBytes(reopened.ImagePath(a.Id, file)!));
        Assert.Equal(2, reopened.List().Count);

        Assert.True(reopened.Delete(a.Id));
        Assert.Null(reopened.ImagePath(a.Id, name));
        Assert.NotNull(reopened.ImagePath(b.Id, name));
        Assert.Null(reopened.ImagePath("..", name));
        Assert.Null(reopened.ImagePath(b.Id, "../x.png"));
        Assert.Throws<ArgumentException>(() => reopened.SaveImage(b.Id, [1], ".exe"));
    }

    [Theory]
    [InlineData(-300)] // công thức nằm trên mép trang: chính ảnh nền cũng không được dời
    [InlineData(100)]
    public void GrowingResult_OnLockedPage_LeavesNotesOnThePrintedText(double y)
    {
        Stroke At(double top) => new() { Points = [new(50, top), new(200, top + 10)] };
        var page = ImageObject.Create("p", new ImageProps { File = new string('a', 64) + ".png", Width = 700, Height = 990, Locked = true });
        var (before, after) = (new Rect2(40, y, 240, y + 40), new Rect2(40, y, 240, 200));
        var (strokes, objects) = BoardObjects.MakeRoom(before, after, [At(150), At(800)], [page], new HashSet<string>());
        Assert.Empty(strokes);
        Assert.Empty(objects);
    }
}
