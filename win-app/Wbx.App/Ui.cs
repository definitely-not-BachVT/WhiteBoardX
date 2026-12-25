using System.Numerics;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;

namespace Wbx.App;

/// <summary>
/// Design tokens — "WhiteBoardX Design System" v0.1 (Claude Design). Tên khớp CSS --token
/// của web (server/public/styles.css); token MỚI đánh dấu trong design được thêm ở đây.
/// </summary>
internal static class Tok
{
    public static Color C(uint argb) =>
        Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    private static SolidColorBrush B(uint argb) => new(C(argb));

    // Canvas & mực
    public static readonly Color Paper = C(0xFFFAFAF7);
    public static readonly Color PaperDot = C(0x1A1F2328);   // rgba(31,35,40,.10)
    public static readonly Color PaperRule = C(0x593B78B5);  // dòng kẻ xanh vở
    public static readonly SolidColorBrush PaperB = B(0xFFFAFAF7);
    public static readonly SolidColorBrush Ink = B(0xFF1F2328);
    public static readonly SolidColorBrush InkSoft = B(0xFF5B6570);

    // Chrome (thanh công cụ nổi)
    public static readonly SolidColorBrush Chrome = B(0xFF262B33);
    public static readonly SolidColorBrush ChromeHi = B(0xFF454D59);
    public static readonly SolidColorBrush ChromeText = B(0xFFE8EBEF);
    public static readonly SolidColorBrush ChromeLine = B(0x1FFFFFFF);   // rgba(255,255,255,.12)
    public static readonly SolidColorBrush FocusOnChrome = B(0xFF7AA2FF);

    // Nhấn
    public static readonly SolidColorBrush Accent = B(0xFF1D5BD6);
    public static readonly SolidColorBrush AccentSoft = B(0x241D5BD6);   // .14
    public static readonly SolidColorBrush AccentStrong = B(0xFF1748AB);
    public static readonly SolidColorBrush OnAccent = B(0xFFFFFFFF);

    // Gợi ý AI (design "07 · AI pattern")
    public static readonly SolidColorBrush Ghost = B(0xFF4A6FC2);
    public static readonly SolidColorBrush GhostBg = B(0x0F1D5BD6);       // .06
    public static readonly SolidColorBrush GhostLine = B(0x731D5BD6);     // .45

    // Trạng thái
    public static readonly SolidColorBrush Ok = B(0xFF0A7A4A);
    public static readonly SolidColorBrush OkSoft = B(0xFFE7F3EC);
    public static readonly SolidColorBrush Warn = B(0xFFB45309);
    public static readonly SolidColorBrush Danger = B(0xFFC6363B);
    public static readonly SolidColorBrush DangerSoft = B(0xFFFBE9EA);
    public static readonly SolidColorBrush InfoSoft = B(0xFFE9EEF9);

    // Bề mặt sáng
    public static readonly SolidColorBrush Surface = B(0xFFFFFFFF);
    public static readonly SolidColorBrush LinePaper = B(0xFFE3E5E8);
    public static readonly SolidColorBrush LineInput = B(0xFFC9CDD2);
    public static readonly SolidColorBrush RowLine = B(0xFFF0F1F2);
    public static readonly SolidColorBrush Subtle = B(0xFFF2F3F1);
    public static readonly SolidColorBrush FooterBg = B(0xFFF7F8F6);
    public static readonly SolidColorBrush Scrim = B(0x7A0F1216);         // rgba(15,18,22,.48)
    public static readonly SolidColorBrush Transparent = B(0x00000000);

    // Toast (nền tối)
    public static readonly SolidColorBrush ToastBg = B(0xFF1F2328);
    public static readonly SolidColorBrush ToastBtn = B(0x1AFFFFFF);       // .10
    public static readonly SolidColorBrush ToastBtnHover = B(0x33FFFFFF);
    public static readonly SolidColorBrush ToastOk = B(0xFF3FB37F);
    public static readonly SolidColorBrush ToastErr = B(0xFFF0686C);
    public static readonly SolidColorBrush ToastInfo = B(0xFF7AA2FF);
    public static readonly SolidColorBrush PresentPill = B(0xE01F2328);    // .88

    public static readonly FontFamily Mono = new("Cascadia Code, Consolas");

    /// <summary>6 màu mực cố định (khớp web + design §Colors).</summary>
    public static readonly (string Hex, string Key)[] Inks =
    {
        ("#1F2328", "cBlack"), ("#C6363B", "cRed"), ("#1D5BD6", "cBlue"),
        ("#0A7A4A", "cGreen"), ("#D97706", "cOrange"), ("#7C3AED", "cPurple"),
    };

    /// <summary>Cỡ nét (pt): Sizes = 4 ô của bảng chọn cỡ; Steps = thang của [ ] / Ctrl ± (vượt 8).</summary>
    public static readonly double[] Sizes = { 1, 3, 5, 8 };            // ô chọn trong bảng (design)
    public static readonly double[] Steps = { 1, 3, 5, 8, 12, 16, 24, 32, 48 }; // [ ] và Ctrl ±
    public static readonly double[] EraserSizes = { 8, 16, 32, 48 };    // tẩy có cỡ riêng, to hơn bút
    public static readonly double[] EraserSteps = [.. Steps, 64, 80]; // vùng xoá tối đa 80 × 2.5 = 200
}

/// <summary>Bộ icon 24×24, nét 1.75, bo tròn (design §04). Một path mỗi icon.</summary>
internal static class Ico
{
    public const string Select = "M5 3.5l6.5 16 2.3-6.7 6.7-2.3z";
    public const string Hand = "M8 13V5.5a1.5 1.5 0 0 1 3 0V11 M11 11V4.5a1.5 1.5 0 0 1 3 0V11 M14 11V6.5a1.5 1.5 0 0 1 3 0V13 M17 9.5a1.5 1.5 0 0 1 3 0V15a6 6 0 0 1-6 6h-2c-2 0-3.5-.8-4.7-2.3L4.2 15a1.5 1.5 0 0 1 2.3-1.9L8 14.5V13";
    public const string Laser = "M4 20l9-9 M16.5 7.5h.01 M16.5 2.5v1.5 M16.5 11v1.5 M11.5 7.5H13 M20 7.5h1.5 M13 4l1 1 M20 4l-1 1 M20 11l-1-1";
    public const string Cover = "M4 6h16v12H4z M4 6l16 12 M9.5 6L20 14 M4 10.5L14 18";
    public const string Ruled = "M5 3.5h14v17H5z M8 8.5h8 M8 12h8 M8 15.5h8";
    public const string Snap = "M4 17c2-6 4 2 6-3 M13 12h3 M14.5 10.5L16 12l-1.5 1.5 M18 7v10";
    public const string Pen = "M4 20l1-4L15.5 5.5a2.1 2.1 0 0 1 3 3L8 19l-4 1z M13.5 7.5l3 3";
    public const string Highlighter = "M14.5 4.5l5 5L11 18H6v-5z M6 18l-2 2 M11.5 7.5l5 5 M13 21h7";
    public const string Eraser = "M8 20h12 M5.4 13.6l8.2-8.2a2 2 0 0 1 2.8 0l2.2 2.2a2 2 0 0 1 0 2.8L10 19H8.4l-3-3a1.7 1.7 0 0 1 0-2.4z M9.5 9.5l5 5";
    public const string Undo = "M9 14L4 9l5-5 M4 9h10.5a5.5 5.5 0 0 1 0 11H11";
    public const string Redo = "M15 14l5-5-5-5 M20 9H9.5a5.5 5.5 0 0 0 0 11H13";
    public const string Clear = "M4 7h16 M10 11v6 M14 11v6 M6 7l1 12a2 2 0 0 0 2 2h6a2 2 0 0 0 2-2l1-12 M9 7V4h6v3";
    public const string Export = "M12 3v11 M7.5 9.5L12 14l4.5-4.5 M4 15v3a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2v-3";
    public const string Import = "M12 14V3 M7.5 7.5L12 3l4.5 4.5 M4 15v3a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2v-3";
    public const string Pdf = "M6 3h8l5 5v13H6z M14 3v5h5 M9 13h7 M9 17h5";
    public const string Copy = "M9 9h11v11H9z M15 9V4H4v11h5";
    public const string Duplicate = "M9 9h11v11H9z M15 9V4H4v11h5 M14.5 12v5 M12 14.5h5";
    public const string Record = "M12 3a9 9 0 1 0 0 18a9 9 0 1 0 0-18z M12 9a3 3 0 1 0 0 6a3 3 0 1 0 0-6z";
    public const string Page = "M6 3h8l5 5v13H6z M14 3v5h5 M12.5 11.5v6 M9.5 14.5h6";
    public const string Left = "M14.5 6l-6 6 6 6";
    public const string Right = "M9.5 6l6 6-6 6";
    public const string Up = "M6 14.5l6-6 6 6";
    public const string Down = "M6 9.5l6 6 6-6";
    public const string Boards = "M5.5 4h13a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2h-13a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2z M9 4v16 M12.5 9h4.5 M12.5 13h4.5";
    public const string Plus = "M12 5v14 M5 12h14";
    public const string Shortcuts = "M4.5 6h15a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2h-15a2 2 0 0 1-2-2V8a2 2 0 0 1 2-2z M6.5 10h1 M10.5 10h1 M14.5 10h1 M17 10h.5 M8 14h8";
    public const string Fullscreen = "M4 9V4h5 M20 9V4h-5 M4 15v5h5 M20 15v5h-5";
    public const string ExitFullscreen = "M9 4v5H4 M15 4v5h5 M9 20v-5H4 M15 20v-5h5";
    public const string Fit = "M8 8h8a1 1 0 0 1 1 1v6a1 1 0 0 1-1 1H8a1 1 0 0 1-1-1V9a1 1 0 0 1 1-1z M3 7V4h3 M21 7V4h-3 M3 17v3h3 M21 17v3h-3";
    public const string Rename = "M4 20h4L19 9a2.1 2.1 0 0 0-3-3L5 17z M13 20h7";
    public const string Text = "M5 7V5h14v2 M12 5v14 M9 19h6 M5 12h4 M15 12h4";
    public const string TypeFormula = "M4 5h16 M12 5v14 M8.5 19h7";
    public const string Paste = "M9 4h6v3H9z M7 5.5H6a2 2 0 0 0-2 2V19a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V7.5a2 2 0 0 0-2-2h-1 M8.5 12h7 M8.5 16h5";
    public const string Recognize = "M16 5H7l5 7-5 7h9 M19 3v4 M17 5h4";
    public const string Solve = "M4 4v16h16 M7 16c3-9 6-9 10-2";
    public const string Graph = "M4 4v16h16 M7.5 7c1.5 9 7.5 9 9.5 0";
    public const string Table = "M4 5h16v14H4z M4 10h16 M9 5v14 M12 17l2.5-4 M14.5 13l3 0";
    public const string Solid3D = "M12 3l8 4.5v9L12 21l-8-4.5v-9z M4 7.5l8 4.5 8-4.5 M12 12v9";
    public const string Done = "M5 12.5l4.5 4.5L19 7.5";
    public const string Close = "M6 6l12 12 M18 6L6 18";
    public const string Search = "M10.5 4a6.5 6.5 0 1 0 0 13 6.5 6.5 0 0 0 0-13z M15.5 15.5L20 20";
    public const string More ="M5 6.5h14 M5 12h14 M5 17.5h14";
}

internal static class Ui
{
    /// <summary>Icon nét (stroke) — không dùng PathIcon vì PathIcon tô fill.</summary>
    public static FrameworkElement Icon(string d, double size, Brush stroke, double thickness = 1.75)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };
        canvas.Children.Add(StrokePath(d, stroke, thickness));
        return new Viewbox { Width = size, Height = size, Child = canvas, IsHitTestVisible = false };
    }

    public static Microsoft.UI.Xaml.Shapes.Path StrokePath(string d, Brush stroke, double thickness) => new()
    {
        Data = (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), d),
        Stroke = stroke,
        StrokeThickness = thickness,
        StrokeStartLineCap = PenLineCap.Round,
        StrokeEndLineCap = PenLineCap.Round,
        StrokeLineJoin = PenLineJoin.Round,
    };

    /// <summary>Đổi màu nét của icon tạo bởi <see cref="Icon"/>.</summary>
    public static void SetIconStroke(FrameworkElement icon, Brush stroke) =>
        ((Microsoft.UI.Xaml.Shapes.Path)((Canvas)((Viewbox)icon).Child).Children[0]).Stroke = stroke;

    /// <summary>
    /// Nút "trần": lightweight styling ghi đè nền theo trạng thái của template Fluent.
    /// Trạng thái bật/tắt vẽ bằng Border con (xem ToolChip) để không phụ thuộc resource động.
    /// </summary>
    public static Button Btn(object content, double w, double h, double radius,
        Brush bg, Brush hover, Brush fg, Brush? pressed = null)
    {
        var b = new Button
        {
            Content = content,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(radius),
            BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        if (w > 0) b.Width = w;
        if (h > 0) b.Height = h;
        Style(b, bg, hover, fg, pressed ?? hover);
        return b;
    }

    public static void Style(Button b, Brush bg, Brush hover, Brush fg, Brush pressed)
    {
        b.Background = bg;
        b.Foreground = fg;
        var r = b.Resources;
        r["ButtonBackground"] = bg;
        r["ButtonBackgroundPointerOver"] = hover;
        r["ButtonBackgroundPressed"] = pressed;
        r["ButtonBackgroundDisabled"] = bg;
        r["ButtonForeground"] = fg;
        r["ButtonForegroundPointerOver"] = fg;
        r["ButtonForegroundPressed"] = fg;
        r["ButtonForegroundDisabled"] = fg;
        r["ButtonBorderBrush"] = Tok.Transparent;
        r["ButtonBorderBrushPointerOver"] = Tok.Transparent;
        r["ButtonBorderBrushPressed"] = Tok.Transparent;
        r["ButtonBorderBrushDisabled"] = Tok.Transparent;
    }

    public static TextBlock Text(string text, double size, Brush fg, Windows.UI.Text.FontWeight? weight = null, FontFamily? font = null) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = fg,
        FontWeight = weight ?? FontWeights.Normal,
        FontFamily = font ?? FontFamily.XamlAutoFontFamily,
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>Phím dạng &lt;kbd&gt; (design §Shortcuts): viền dưới 2px, bo 6.</summary>
    public static Border Kbd(string key, Brush? border = null, Brush? bg = null, Brush? fg = null) => new()
    {
        BorderBrush = border ?? Tok.LineInput,
        BorderThickness = new Thickness(1, 1, 1, 2),
        CornerRadius = new CornerRadius(6),
        Background = bg ?? Tok.Surface,
        Padding = new Thickness(6, 1, 6, 1),
        MinWidth = 26,
        VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock
        {
            Text = key, FontSize = 12, FontFamily = Tok.Mono, Foreground = fg ?? Tok.Ink,
            HorizontalAlignment = HorizontalAlignment.Center,
        },
    };

    /// <summary>Đường kẻ dọc 1×24 giữa các nhóm trong thanh công cụ.</summary>
    public static Border Separator() => new()
    {
        Width = 1, Height = 24, Margin = new Thickness(3, 0, 3, 0), Background = Tok.ChromeLine,
    };

    /// <summary>Độ nổi elev-1/elev-2 (design §03): ThemeShadow theo độ cao Z.</summary>
    public static void Elevate(UIElement e, float z)
    {
        e.Shadow = new ThemeShadow();
        e.Translation = new Vector3(0, 0, z);
    }

    public static Color ParseHex(string hex)
    {
        if (hex is { Length: 7 } && hex[0] == '#' &&
            uint.TryParse(hex.AsSpan(1), System.Globalization.NumberStyles.HexNumber, null, out var rgb))
            return Tok.C(0xFF000000 | rgb);
        return Tok.C(0xFF1F2328);
    }
}

/// <summary>Xếp ngang như <see cref="StackPanel"/>, hết bề rộng thì xuống hàng.</summary>
internal sealed partial class WrapRow : Panel
{
    public double Spacing { get; set; } = 8;

    protected override Size MeasureOverride(Size available)
    {
        foreach (var c in Children) c.Measure(new Size(available.Width, double.PositiveInfinity));
        double width = 0, height = 0;
        foreach (var (_, r, _) in Slots(available.Width)) (width, height) = (Math.Max(width, r.Right), Math.Max(height, r.Bottom));
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        foreach (var (c, r, line) in Slots(final.Width)) c.Arrange(new Rect(r.X, r.Y, r.Width, line)); // cao bằng hàng: VerticalAlignment canh giữa được
        return final;
    }

    /// <summary>Chỗ của từng phần tử và chiều cao hàng chứa nó.</summary>
    private List<(UIElement Item, Rect Slot, double Line)> Slots(double width)
    {
        var slots = new List<(UIElement, Rect, double)>();
        double x = 0, y = 0, line = 0;
        var row = new List<(UIElement Item, double X)>();
        void Close()
        {
            foreach (var (item, left) in row) slots.Add((item, new Rect(left, y, item.DesiredSize.Width, item.DesiredSize.Height), line));
            (x, y, line) = (0, y + line + Spacing, 0);
            row.Clear();
        }
        foreach (var c in Children)
        {
            if (row.Count > 0 && x + c.DesiredSize.Width > width + 0.5) Close();
            row.Add((c, x));
            x += c.DesiredSize.Width + Spacing;
            line = Math.Max(line, c.DesiredSize.Height);
        }
        if (row.Count > 0) Close();
        return slots;
    }
}
