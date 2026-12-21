using System.Text.Json;
using WbxEngine.Board;
using WbxEngine.Ink;
using Xunit;

namespace WbxEngine.Tests;

public class TextObjectTests
{
    private static TextProps P() => new() { Text = "Bài 1. Tìm x", X = 10, Y = 20, Width = 300, Height = 60 };

    [Fact]
    public void RoundTrip_ThroughBoardJson()
    {
        var doc = new BoardDocument { Id = "b", Name = "n" };
        doc.Objects.Add(TextObject.Create("t", P()));
        var back = BoardJson.Deserialize(BoardJson.Serialize(doc))!;
        var p = TextObject.Read(back.Objects.Single())!;
        Assert.Equal("Bài 1. Tìm x", p.Text);
        Assert.Equal(300, p.Width);
        Assert.Equal(TextObject.DefaultFontSize, p.FontSize);
        Assert.Equal("#1F2328", p.Color);
    }

    [Fact]
    public void Bounds_Moved_HitTest_ViaBoardObjects()
    {
        var obj = TextObject.Create("t", P());
        Assert.Equal(new Rect2(10, 20, 310, 80), BoardObjects.Bounds(obj));
        Assert.Equal(new Rect2(15, 18, 315, 78), BoardObjects.Bounds(BoardObjects.Moved(obj, 5, -2)));
        Assert.Same(obj, BoardObjects.HitTest([obj], 100, 50));
        Assert.Null(BoardObjects.HitTest([obj], 400, 50));
    }

    [Fact]
    public void Resized_ChangesOnlyWidth_WithinLimits()
    {
        var obj = TextObject.Create("t", P());
        var wider = TextObject.Read(BoardObjects.Resized(obj, 1.5))!;
        Assert.Equal(450, wider.Width, 6);
        Assert.Equal(60, wider.Height);
        Assert.Equal(TextObject.MinWidth, TextObject.Read(BoardObjects.Resized(obj, 0.01))!.Width, 6);
        Assert.Equal(BoardObjects.Bounds(obj), BoardObjects.ResizeFrame(obj));
    }

    [Theory]
    [InlineData("text", "")]                       // chữ trống
    [InlineData("width", 5.0)]                      // hẹp hơn MinWidth
    [InlineData("height", 0.0)]
    [InlineData("fontSize", 2.0)]
    [InlineData("fontSize", 1000.0)]
    [InlineData("color", "red")]
    [InlineData("color", "#12345G")]
    public void Read_RejectsBadProps(string key, object value)
    {
        var obj = TextObject.Create("t", P());
        obj.Props[key] = JsonSerializer.SerializeToElement(value);
        Assert.Null(TextObject.Read(obj));
        Assert.Null(BoardObjects.Bounds(obj)); // hỏng thì không có khung, không chặn mở file
    }

    [Fact]
    public void Read_RejectsTooLongText_AndOtherTypes()
    {
        var p = P();
        p.Text = new string('a', TextObject.MaxChars + 1);
        Assert.Null(TextObject.Read(TextObject.Create("t", p)));
        Assert.Null(TextObject.Read(new ObjectJson { Id = "x", Type = "latex" }));
    }

    [Fact]
    public void Normalize_KeepsLineBreaks_TrimsEdges()
    {
        Assert.Equal("a\nb\n\nc", TextObject.Normalize("\r\n a  \r\nb\t\r\n\r\nc \n\n"));
    }

    [Fact]
    public void MakeRoom_PushesTextBox()
    {
        var obj = TextObject.Create("t", new TextProps { Text = "x", X = 0, Y = 100, Width = 200, Height = 40 });
        var (_, pushed) = BoardObjects.MakeRoom(new Rect2(0, 0, 200, 50), new Rect2(0, 0, 300, 400), [], [obj], new HashSet<string>());
        Assert.Equal(400 + BoardObjects.RoomGap, TextObject.Read(pushed.Single())!.Y, 6);
    }
}
