using System.Text.Json;
using WbxEngine.Board;
using WbxEngine.Ink;
using Xunit;

namespace WbxEngine.Tests;

public class BoardJsonTests
{
    [Fact]
    public void StrokeJson_Roundtrip_PreservesShape()
    {
        var s = new Stroke
        {
            Id = "s1",
            Tool = InkTool.Highlighter,
            Color = "#FF6600",
            Width = 5,
            Points =
            [
                new InkPoint(1, 2),
                new InkPoint(3, 4, 12, 0.8),
            ],
        };
        string json = JsonSerializer.Serialize(StrokeJson.FromEngine(s));
        var back = JsonSerializer.Deserialize<StrokeJson>(json);
        Assert.NotNull(back);
        Assert.Equal("s1", back!.Id);
        Assert.Equal(InkTool.Highlighter, back.Tool);
        Assert.Equal(5, back.Width);
        Assert.Equal(2, back.Points.Count);
        Assert.Equal(0.8, back.Points[1][3]); // pressure giữ lại
    }

    [Fact]
    public void BoardDocument_Roundtrip()
    {
        var doc = new BoardDocument
        {
            Id = "id1",
            Name = "Toán 11",
            Revision = 3,
            Strokes =
            [
                StrokeJson.FromEngine(new Stroke { Id = "a", Points = [new InkPoint(0, 0), new InkPoint(1, 1)] }),
            ],
        };
        var back = BoardJson.Deserialize(BoardJson.Serialize(doc));
        Assert.NotNull(back);
        Assert.Equal(3, back!.Revision);
        Assert.Equal("Toán 11", back.Name);
        Assert.Single(back.Strokes);
        Assert.Equal(2, back.Strokes[0].Points.Count);
    }

    [Fact]
    public void Ruled_RoundTrips_AndUnknownPaperIsDots()
    {
        var doc = new BoardDocument { Ruled = true };
        Assert.True(BoardJson.Deserialize(BoardJson.Serialize(doc))!.Ruled);
        doc.Ruled = false;
        Assert.Equal(BoardJson.Serialize(new BoardDocument()), BoardJson.Serialize(doc)); // file như trước khi có nền kẻ
        foreach (var meta in new[] { "null", "{}", "{\"paper\":1}", "{\"paper\":\"grid\"}" })
        {
            var old = BoardJson.Deserialize($"{{\"Meta\":{meta}}}")!;
            Assert.False(old.Ruled);
            old.Ruled = true;
            Assert.True(old.Ruled);
        }
    }

    [Fact]
    public void BoardDocument_BadJson_ReturnsNull()
    {
        Assert.Null(BoardJson.Deserialize("{{{"));
    }
}
