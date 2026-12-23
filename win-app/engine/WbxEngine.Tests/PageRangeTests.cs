using WbxEngine.Export;
using WbxEngine.Ink;
using Xunit;

namespace WbxEngine.Tests;

public class PageRangeTests
{
    [Theory]
    [InlineData("1-5, 8", "1,2,3,4,5,8")]
    [InlineData("8;1 – 3", "1,2,3,8")]
    [InlineData("2,2,1-3,", "1,2,3")]
    [InlineData("10", "10")]
    [InlineData("4-4", "4")]
    public void Reads(string text, string pages) => Assert.Equal(pages, string.Join(",", PageRange.Parse(text, 10)!));

    [Theory]
    [InlineData("")]
    [InlineData(" , ")]
    [InlineData("0")]
    [InlineData("11")]
    [InlineData("5-1")]
    [InlineData("1-")]
    [InlineData("-3")]
    [InlineData("1-2-3")]
    [InlineData("1 2")]
    [InlineData("hai")]
    [InlineData("1-99999999999")]
    public void Rejects(string text) => Assert.Null(PageRange.Parse(text, 10));

    [Theory]
    [InlineData(595, 842)]  // A4 dọc
    [InlineData(842, 595)]  // A4 ngang
    [InlineData(960, 720)]  // slide 4:3
    [InlineData(1280, 720)] // slide 16:9
    [InlineData(612, 1008)] // legal
    [InlineData(500, 500)]
    public void ImportedPage_ExportsBackAsOneSheet(double width, double height)
    {
        var (w, h) = PdfPages.FitSheet(width, height);
        Assert.Equal(width / height, w / h, 6);
        Assert.Single(PdfPages.Split([new Rect2(0, 0, w, h)])!.Areas);
        Assert.Single(PdfPages.Split([new Rect2(-5, -5, w + 5, h + 5)])!.Areas); // viết lấn mép một chút
    }
}
