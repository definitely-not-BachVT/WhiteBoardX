using System.Text;
using WbxEngine.Formula;
using Xunit;

namespace WbxEngine.Tests;

public class FormulaTests
{
    /// <summary>Mỗi ký tự (rune) rộng 0,5 em, cao 0,7 em, sâu 0,2 em.</summary>
    private sealed class Fake : ITextMeasurer
    {
        public GlyphSize Measure(string text, double size) =>
            new(0.5 * size * text.EnumerateRunes().Count(), 0.7 * size, 0.2 * size);
    }

    private static MathBox Layout(string latex) => MathLayout.Layout(latex, 100, new Fake());

    private static TextOp Glyph(MathBox box, string text) => box.Ops.OfType<TextOp>().Single(o => o.Text == text);

    private static string Italic(int offset) => new Rune(0x1D44E + offset).ToString();

    // Lấy từ đầu ra thật của model trên bộ mẫu.
    [Theory]
    [InlineData(@"\int \frac{1}{x}dx=ln|x|+C")]
    [InlineData(@"(12+3) \cdot(16-3)")]
    [InlineData(@"\sqrt{6+3x}= \frac{9}{x^{2}}")]
    [InlineData(@"x= \frac{-b \pm \sqrt{b^{2}-4ac}}{2a}")]
    [InlineData(@"d \left( A, \left( P \right) \right)= \frac{ \left| ax_{0}+by_{0}+cz_{0}+d \right|}{ \sqrt{a^{2}+b^{2}+c^{2}}}")]
    [InlineData(@"\int_{0}^{1}x^{2}dx= \frac{1}{3}")]
    [InlineData(@"\sum_{x=1}^{12}4x^{2}3y+\prod_{x=10}^{40}4x5y")]
    [InlineData(@"\sin^{2}x+\cos^{2}x=1")]
    [InlineData(@"5^3-8^2 \geq 37,35 \times 11,35")]
    [InlineData(@"\sqrt[3]{x}\neq f'(x)^{\prime}+\log_2 8 \{ \Delta \ast \gamma \wedge \exists \div")]
    [InlineData(@"\left.\frac{1}{2}\right|_0^1 \, \mathrm{cm}")]
    // Dạng kết quả của solver.py
    [InlineData(@"x = \frac{2}{3} \approx 0,6667")]
    [InlineData(@"y \in \left\{- \frac{7 \sqrt{3}}{3}; \frac{7 \sqrt{3}}{3}\right\}")]
    [InlineData(@"x \in \mathbb{R}")]
    [InlineData(@"\begin{aligned}D: \; x \neq 1\\ \Rightarrow x^{2} - 1 = 2 x - 2\\ \Delta = \left(-2\right)^{2} - 4 \cdot 1 \cdot 1 = 0\\ x_{1} = x_{2} = \frac{2}{2 \cdot 1} = 1\\ x = 1 \notin D\\ \Rightarrow x \in \emptyset\end{aligned}")]
    [InlineData(@"\left\{\begin{aligned} & 8x+y=75\end{aligned}\right.")]
    [InlineData(@"\begin{gathered}a=b\\ c=d\end{gathered}")]
    [InlineData(@"x \in \left\{0\right\} \cup \left[3; +\infty\right) \cup \left(-\infty; - \frac{3}{2}\right]")]
    [InlineData(@"x \leqslant 1 \lt 2 \geqslant 0 \gt -1")]
    [InlineData(@"x \neq 0, \; x \neq 1")]
    [InlineData(@"= \left|{x}\right| + \sqrt[3]{x} + \operatorname{sign}{\left(x \right)} \approx 1,2 \cdot 10^{954}")]
    [InlineData("")]
    public void ParsesModelOutput_AndAllOpsAreFinite(string latex)
    {
        Assert.NotNull(LatexParser.TryParse(latex));
        var box = Layout(latex);
        Assert.True(double.IsFinite(box.Width) && double.IsFinite(box.Height));
        foreach (var op in box.Ops)
        {
            double[] values = op switch
            {
                TextOp t => [t.X, t.Baseline, t.Size, t.ScaleY],
                LineOp l => [l.X0, l.Y0, l.X1, l.Y1, l.Thickness],
                _ => [],
            };
            Assert.All(values, v => Assert.True(double.IsFinite(v)));
        }
    }

    [Theory]
    [InlineData(@"\begin{matrix}a\\ b\end{matrix}")]
    [InlineData(@"\begin{aligned}x=1\end{cases}")]
    [InlineData(@"\begin{cases}x=1\\ y=2")]
    [InlineData(@"\begin{cases}x=1 & y & z\end{cases}")]
    [InlineData(@"\begin{cases}\frac{x & y}{2}\end{cases}")]
    [InlineData(@"\begin{cases}\end{cases}")]
    [InlineData(@"\begin{cases}x\end{matrix}")]
    [InlineData(@"x\\y")]
    [InlineData(@"\unknown{1}")]
    [InlineData(@"\frac{1}")]
    [InlineData("x^")]
    [InlineData("x^2^3")]
    [InlineData("{a")]
    [InlineData("a}")]
    [InlineData(@"\left( a")]
    [InlineData(@"a \right)")]
    [InlineData(@"\")]
    public void Unsupported_FallsBackToRawText(string latex)
    {
        Assert.Null(LatexParser.TryParse(latex));
        var op = Assert.IsType<TextOp>(Assert.Single(Layout(latex).Ops));
        Assert.Equal(latex, op.Text);
    }

    [Fact]
    public void DeepNesting_DoesNotOverflowStack()
    {
        var deep = new string('{', 900) + "x" + new string('}', 900);
        Assert.Null(LatexParser.TryParse(deep));
        Assert.Null(LatexParser.TryParse(new string('x', 5000)));
    }

    [Fact]
    public void LowContent_KeepsMinimumLineHeight()
    {
        var empty = Layout("");
        Assert.Equal(70, empty.Ascent, 6);
        Assert.Equal(10, empty.Descent, 6);
    }

    [Fact]
    public void Fraction_StacksAroundBar()
    {
        var box = Layout(@"\frac{1}{23}");
        var bar = Assert.Single(box.Ops.OfType<LineOp>());
        var one = Glyph(box, "1");
        var two = Glyph(box, "2");
        Assert.True(one.Baseline + 0.2 * one.Size < bar.Y0);   // đáy tử trên vạch
        Assert.True(two.Baseline - 0.7 * two.Size > bar.Y0);   // đỉnh mẫu dưới vạch
        Assert.True(one.X > two.X);                            // tử ngắn hơn được canh giữa
        Assert.Equal(box.Width, bar.X1 - bar.X0, 6);
    }

    [Fact]
    public void Scripts_RaiseLowerAndShrink_WithoutOverlap()
    {
        var box = Layout("x_0^2");
        var x = Glyph(box, Italic('x' - 'a'));
        var sup = Glyph(box, "2");
        var sub = Glyph(box, "0");
        Assert.True(sup.Baseline < x.Baseline && sub.Baseline > x.Baseline);
        Assert.True(sup.Size < x.Size);
        Assert.True(sup.Baseline + 0.2 * sup.Size <= sub.Baseline - 0.7 * sub.Size);
    }

    [Fact]
    public void Spacing_BinaryUnaryAndDecimalComma()
    {
        Assert.True(Layout("1-2").Width > 150);        // phép trừ có khoảng hai bên
        Assert.Equal(100, Layout("-2").Width, 6);      // dấu âm không có
        Assert.Equal(150, Layout("4,5").Width, 6);     // thập phân dính liền
        Assert.True(Layout("a,b").Width > 150);        // liệt kê có khoảng
        var script = Layout("a^{1-2}");                 // trong chỉ số: không chừa khoảng (cỡ 70)
        Assert.Equal(70, Glyph(script, "2").X - Glyph(script, "1").X, 6);
    }

    [Fact]
    public void Radical_OverlineCoversBody()
    {
        var box = Layout(@"\sqrt{12}");
        var top = box.Ops.OfType<LineOp>().Single(l => l.Y0 == l.Y1);
        var two = Glyph(box, "2");
        Assert.True(top.X1 >= two.X + 50);
        Assert.True(top.Y0 < two.Baseline - 70);
    }

    [Fact]
    public void Fenced_StretchesToContent_AndSumPutsLimitsAboveBelow()
    {
        var fenced = Layout(@"\left(\frac{1}{2}\right)");
        var paren = Glyph(fenced, "(");
        Assert.True(paren.ScaleY > 1.5);
        Assert.Equal(fenced.Descent, paren.Baseline + 20 * paren.ScaleY, 6); // đáy ngoặc = đáy nội dung

        var sum = Layout(@"\sum_{1}^{2}");
        var sigma = Glyph(sum, "∑");
        Assert.True(Glyph(sum, "2").Baseline < sigma.Baseline - 80);
        Assert.True(Glyph(sum, "1").Baseline > sigma.Baseline);
    }

    [Fact]
    public void Cases_StacksLeftAligned_AndBraceStretches()
    {
        var box = Layout(@"\begin{cases} & x+1=3 \\ y-2 & =4 \\ \end{cases}");
        var x = Glyph(box, Italic('x' - 'a')); var y = Glyph(box, Italic('y' - 'a'));
        Assert.Equal(x.X, y.X, 6);
        Assert.True(y.Baseline > x.Baseline + 40);
        Assert.True(Glyph(box, "{").ScaleY > 1.5);
    }

    [Fact]
    public void Cases_ConditionColumnIsAligned()
    {
        var box = Layout(@"y=\begin{cases}x^2+1 & a\ge 0\\ 2 & b<0\end{cases}");
        var a = Glyph(box, Italic(0)); var b = Glyph(box, Italic(1));
        Assert.Equal(a.X, b.X, 6);
        Assert.True(a.X > Glyph(box, "1").X + 100);
    }
}
