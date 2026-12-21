using WbxEngine.Board;
using WbxEngine.Formula;
using Xunit;

namespace WbxEngine.Tests;

public class PasteTextTests
{
    [Theory]
    [InlineData("$x^2+1$", "x^2+1")]
    [InlineData(@"\(y=\frac{x+1}{x-1}\)", @"y=\frac{x+1}{x-1}")]
    [InlineData("$$ y = x^3 - 3x $$", "y = x^3 - 3x")]
    [InlineData("y=2x+3", "y=2x+3")]
    [InlineData("2x + 3 = 7", "2x + 3 = 7")]
    [InlineData("3 * 4 >= 5", @"3 \cdot 4 \ge 5")]
    [InlineData("  x_1 + x_2  ", "x_1 + x_2")]
    [InlineData("y=\\begin{cases}x+1 & x<0\\\\ x^2 & x\\ge 0\\end{cases}", "y=\\begin{cases}x+1 & x<0\\\\ x^2 & x\\ge 0\\end{cases}")]
    [InlineData("x^2\r\ny=1", null)] // nhiều dòng không phải môi trường LaTeX
    public void Formula(string text, string? expected)
    {
        var r = PasteText.Classify(text);
        if (expected is null) Assert.Equal(PasteKind.NotFormula, r.Kind);
        else
        {
            Assert.Equal(PasteKind.Formula, r.Kind);
            Assert.Equal(expected, r.Latex);
        }
    }

    [Theory]
    [InlineData("Tìm m để hàm số có cực trị")]
    [InlineData("Find the value of x")]
    [InlineData("x")]
    [InlineData("42")]
    [InlineData("Bài 1.\nTính tích phân")]
    public void NotFormula(string text) => Assert.Equal(PasteKind.NotFormula, PasteText.Classify(text).Kind);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \r\n ")]
    [InlineData("$$")]
    public void Empty(string? text) => Assert.Equal(PasteKind.Empty, PasteText.Classify(text).Kind);

    [Fact]
    public void TooLong() => Assert.Equal(PasteKind.TooLong, PasteText.Classify("x^" + new string('2', 600)).Kind);

    [Theory]
    [InlineData("3 * 4 >= 5")]
    [InlineData("y=2x+3")]
    public void ConvertedLatex_Parses(string text) =>
        Assert.NotNull(LatexParser.TryParse(PasteText.Classify(text).Latex));
}
