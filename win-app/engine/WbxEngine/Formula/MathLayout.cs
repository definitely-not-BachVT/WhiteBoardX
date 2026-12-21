using System.Text;

namespace WbxEngine.Formula;

/// <summary>Kích thước một chuỗi: bề rộng tiến, phần mực trên và dưới đường cơ sở.</summary>
public readonly record struct GlyphSize(double Width, double Ascent, double Descent);

/// <summary>App cài đặt bằng font thật; test dùng bản giả.</summary>
public interface ITextMeasurer
{
    GlyphSize Measure(string text, double size);
}

/// <summary>Lệnh vẽ, tọa độ so với đầu trái đường cơ sở của hộp (y dương hướng xuống).</summary>
public abstract record DrawOp;
/// <summary>Chữ đặt tại (X, Baseline); ScaleY kéo dọc dấu ngoặc, tính quanh đường cơ sở.</summary>
public sealed record TextOp(string Text, double X, double Baseline, double Size, double ScaleY = 1) : DrawOp;
public sealed record LineOp(double X0, double Y0, double X1, double Y1, double Thickness) : DrawOp;

public sealed record MathBox(double Width, double Ascent, double Descent, IReadOnlyList<DrawOp> Ops)
{
    public double Height => Ascent + Descent;
}

/// <summary>Dàn trang công thức thành danh sách lệnh vẽ, không phụ thuộc Win2D.</summary>
public static class MathLayout
{
    private const double Axis = 0.27;     // trục toán (giữa dấu +, vạch phân số) trên đường cơ sở, theo em
    private const double MinScale = 0.5;  // chữ lồng sâu không nhỏ hơn nửa cỡ gốc

    /// <summary>
    /// Chuỗi không parse được thì hộp chứa nguyên chuỗi. Hộp luôn cao tối thiểu một dòng,
    /// để công thức thấp (vd chỉ có dấu trừ) không bị phóng to khi co giãn vào khung.
    /// </summary>
    public static MathBox Layout(string latex, double size, ITextMeasurer measurer)
    {
        MathBox box;
        if (LatexParser.TryParse(latex) is { } node) box = new Builder(measurer, size).Box(node, size);
        else
        {
            var raw = measurer.Measure(latex, size);
            box = new MathBox(raw.Width, raw.Ascent, raw.Descent, [new TextOp(latex, 0, 0, size)]);
        }
        return box with { Ascent = Math.Max(box.Ascent, 0.7 * size), Descent = Math.Max(box.Descent, 0.1 * size) };
    }

    private sealed class Builder(ITextMeasurer measurer, double rootSize)
    {
        private double Smaller(double size, double factor) => Math.Max(size * factor, rootSize * MinScale);

        public MathBox Box(Node node, double size) => node switch
        {
            Symbol s => SymbolBox(s, size),
            Row r => RowBox(r.Items, size),
            Fraction f => FractionBox(f, size),
            Script s => ScriptBox(s, size),
            Radical r => RadicalBox(r, size),
            Fenced f => FencedBox(f, size),
            Lines l => LinesBox(l, size),
            Space s => new MathBox(s.Em * size, 0, 0, []),
            _ => throw new ArgumentOutOfRangeException(nameof(node)),
        };

        private MathBox Text(string text, double size)
        {
            var m = measurer.Measure(text, size);
            return new MathBox(m.Width, m.Ascent, m.Descent, [new TextOp(text, 0, 0, size)]);
        }

        private MathBox SymbolBox(Symbol s, double size)
        {
            if (s.Kind == Atom.BigOperator)
            {
                var big = Text(s.Text, size * 1.35);
                // Canh giữa toán tử lớn quanh trục toán.
                return Place(big.Width, [(big, 0, (big.Ascent - big.Descent) / 2 - Axis * size)]);
            }
            // Biến một chữ cái in nghiêng toán học; tên hàm và \text giữ thẳng.
            return Text(s.Kind == Atom.Ordinary && s.Text.Length == 1 ? Italic(s.Text[0]) : s.Text, size);
        }

        private MathBox RowBox(IReadOnlyList<Node> items, double size)
        {
            var placed = new List<(MathBox, double, double)>();
            double x = 0;
            for (int i = 0; i < items.Count; i++)
            {
                var kind = KindOf(items[i]);
                Atom? before = i > 0 ? KindOf(items[i - 1]) : null;
                // Dấu +/− đứng đầu hoặc sau phép toán là dấu một ngôi: không chừa khoảng.
                if (kind == Atom.Binary && before is null or Atom.Binary or Atom.Relation or Atom.Open or Atom.Punct)
                    kind = Atom.Ordinary;
                double pad = kind switch { Atom.Binary => 0.22, Atom.Relation => 0.28, _ => 0 } * size;
                if (kind == Atom.BigOperator && i > 0) pad = 0.1 * size;
                if (size < 0.75 * rootSize) pad = 0; // trong chỉ số, cận: viết sát (như TeX)
                x += pad;
                var box = Box(items[i], size);
                placed.Add((box, x, 0));
                x += box.Width + pad;
                if (i + 1 >= items.Count) continue;
                var next = KindOf(items[i + 1]);
                if (kind == Atom.Function && next != Atom.Open) x += 0.17 * size;
                else if (kind == Atom.BigOperator) x += 0.1 * size;
                // "4,75" là số thập phân: dấu phẩy giữa hai chữ số không chừa khoảng.
                else if (kind == Atom.Punct && !(i > 0 && IsDigit(items[i - 1]) && IsDigit(items[i + 1]))) x += 0.17 * size;
            }
            return Place(x, placed);
        }

        private static Atom KindOf(Node node) => node switch
        {
            Symbol s => s.Kind,
            Script s => KindOf(s.Base),
            _ => Atom.Ordinary,
        };

        private static bool IsDigit(Node node) => node switch
        {
            Symbol { Text.Length: 1 } s => char.IsAsciiDigit(s.Text[0]),
            Script s => IsDigit(s.Base),
            _ => false,
        };

        private MathBox FractionBox(Fraction f, double size)
        {
            var top = Box(f.Top, Smaller(size, 0.9));
            var bottom = Box(f.Bottom, Smaller(size, 0.9));
            double line = 0.06 * size, gap = 0.15 * size, pad = 0.1 * size;
            double width = Math.Max(top.Width, bottom.Width) + 2 * pad;
            double bar = -Axis * size;
            var box = Place(width,
            [
                (top, (width - top.Width) / 2, bar - line / 2 - gap - top.Descent),
                (bottom, (width - bottom.Width) / 2, bar + line / 2 + gap + bottom.Ascent),
            ]);
            return box with { Ops = [.. box.Ops, new LineOp(0, bar, width, bar, line)] };
        }

        private MathBox ScriptBox(Script s, double size)
        {
            // Dấu phẩy trên (f′) đã nằm cao sẵn trong font: đặt liền như chữ thường.
            if (s.Sub is null && s.Sup is Symbol { Text: "′" } prime)
                return RowBox([s.Base, prime], size);

            var nucleus = Box(s.Base, size);
            double small = Smaller(size, 0.7);
            var sup = s.Sup is null ? null : Box(s.Sup, small);
            var sub = s.Sub is null ? null : Box(s.Sub, small);
            var parts = new List<(MathBox, double, double)>();

            if (s.Base is Symbol { Kind: Atom.BigOperator, Text: not "∫" }) // ∑ ∏: cận trên/dưới toán tử
            {
                double width = Math.Max(nucleus.Width, Math.Max(sup?.Width ?? 0, sub?.Width ?? 0)), gap = 0.08 * size;
                parts.Add((nucleus, (width - nucleus.Width) / 2, 0));
                if (sup is not null) parts.Add((sup, (width - sup.Width) / 2, -nucleus.Ascent - gap - sup.Descent));
                if (sub is not null) parts.Add((sub, (width - sub.Width) / 2, nucleus.Descent + gap + sub.Ascent));
                return Place(width, parts);
            }

            double x = nucleus.Width + 0.04 * size;
            double up = Math.Max(0.45 * size, nucleus.Ascent - 0.35 * small);
            double down = Math.Max(0.2 * size, nucleus.Descent + 0.15 * small);
            if (sup is not null && sub is not null) // không để hai chỉ số đè nhau
                down = Math.Max(down, sup.Descent - up + sub.Ascent + 0.1 * size);
            parts.Add((nucleus, 0, 0));
            if (sup is not null) parts.Add((sup, x, -up));
            if (sub is not null) parts.Add((sub, x, down));
            return Place(x + Math.Max(sup?.Width ?? 0, sub?.Width ?? 0), parts);
        }

        private MathBox RadicalBox(Radical r, double size)
        {
            var body = Box(r.Body, size);
            var index = r.Index is null ? null : Box(r.Index, Smaller(size, 0.55));
            double line = 0.055 * size, gap = 0.12 * size, hook = 0.55 * size;
            double top = -(Math.Max(body.Ascent, 0.65 * size) + gap);
            double bottom = Math.Max(body.Descent, 0.05 * size);
            double left = index is null ? 0 : Math.Max(0, index.Width - 0.3 * hook);
            double mid = bottom - (bottom - top) * 0.45;
            double width = left + hook + body.Width + 0.12 * size;

            var parts = new List<(MathBox, double, double)> { (body, left + hook + 0.04 * size, 0) };
            if (index is not null) parts.Add((index, 0, mid - 0.1 * size - index.Descent));
            var box = Place(width, parts);
            DrawOp[] sign =
            [
                new LineOp(left, mid + 0.08 * size, left + 0.15 * size, mid, line),
                new LineOp(left + 0.15 * size, mid, left + 0.3 * size, bottom, line * 1.6),
                new LineOp(left + 0.3 * size, bottom, left + hook, top, line),
                new LineOp(left + hook, top, width, top, line),
            ];
            return new MathBox(width, Math.Max(box.Ascent, -top + line), Math.Max(box.Descent, bottom), [.. box.Ops, .. sign]);
        }

        /// <summary>Các dòng canh trái, cách đều; tâm khối nằm trên trục toán để ngoặc kéo dọc cân đối.</summary>
        private MathBox LinesBox(Lines l, double size)
        {
            var cells = l.Rows.Select(r => r is Cells c ? (Left: Box(c.Left, size), Right: Box(c.Right, size)) : (Left: Box(r, size), Right: null)).ToList();
            double column = cells.Where(c => c.Right is not null).Select(c => c.Left.Width).DefaultIfEmpty(0).Max() + size; // cột điều kiện thẳng hàng
            var rows = cells.Select(c => c.Right is null ? c.Left : Place(column + c.Right.Width, [(c.Left, 0, 0), (c.Right, column, 0)])).ToList();
            double gap = 0.35 * size, y = 0, width = rows.Max(r => r.Width), top = 0, bottom = 0, desc0 = 0;
            var baselines = new List<double>();
            for (int i = 0; i < rows.Count; i++)
            {
                double asc = Math.Max(rows[i].Ascent, 0.7 * size), desc = Math.Max(rows[i].Descent, 0.2 * size);
                if (i == 0) { y = 0; top = -asc; } else y += gap + desc0 + asc;
                baselines.Add(y);
                desc0 = desc;
                bottom = y + desc;
            }
            double shift = -Axis * size - (top + bottom) / 2;
            return Place(width, rows.Select((r, i) => (r, 0.0, baselines[i] + shift)).ToList());
        }

        private MathBox FencedBox(Fenced f, double size)
        {
            var body = Box(f.Body, size);
            var parts = new List<(MathBox, double, double)>();
            double x = 0;
            void Add(string delimiter)
            {
                if (delimiter.Length == 0) return;
                var glyph = Stretched(delimiter, size, body);
                parts.Add((glyph, x, 0));
                x += glyph.Width;
            }
            Add(f.Left);
            parts.Add((body, x, 0));
            x += body.Width;
            Add(f.Right);
            return Place(x, parts);
        }

        /// <summary>Dấu ngoặc kéo dọc cho cao bằng nội dung (không thu nhỏ hơn cỡ tự nhiên).</summary>
        private MathBox Stretched(string text, double size, MathBox body)
        {
            var m = measurer.Measure(text, size);
            double natural = m.Ascent + m.Descent;
            if (natural <= 0 || body.Height <= natural) return Text(text, size);
            double scale = body.Height / natural;
            double baseline = body.Descent - m.Descent * scale;
            return new MathBox(m.Width, body.Ascent, body.Descent, [new TextOp(text, 0, baseline, size, scale)]);
        }

        /// <summary>Ghép các hộp con đặt tại (dx, dy) thành một hộp.</summary>
        private static MathBox Place(double width, IReadOnlyList<(MathBox Box, double X, double Y)> parts)
        {
            double ascent = 0, descent = 0;
            var ops = new List<DrawOp>();
            foreach (var (box, dx, dy) in parts)
            {
                ascent = Math.Max(ascent, box.Ascent - dy);
                descent = Math.Max(descent, box.Descent + dy);
                foreach (var op in box.Ops)
                    ops.Add(op switch
                    {
                        TextOp t => t with { X = t.X + dx, Baseline = t.Baseline + dy },
                        LineOp l => new LineOp(l.X0 + dx, l.Y0 + dy, l.X1 + dx, l.Y1 + dy, l.Thickness),
                        _ => op,
                    });
            }
            return new MathBox(width, ascent, descent, ops);
        }

        /// <summary>Chữ La-tinh và Hy Lạp thường → khối "Mathematical Italic" (Cambria Math có sẵn).</summary>
        private static string Italic(char c)
        {
            int code = c switch
            {
                'h' => 0x210E, // ô trống trong khối Unicode: dùng hằng số Planck
                >= 'a' and <= 'z' => 0x1D44E + (c - 'a'),
                >= 'A' and <= 'Z' => 0x1D434 + (c - 'A'),
                >= 'α' and <= 'ω' => 0x1D6FC + (c - 'α'),
                _ => c,
            };
            return new Rune(code).ToString();
        }
    }
}
