using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using WbxEngine.Graph;
using WbxEngine.Ink;
using WbxEngine.Table;

namespace WbxEngine.Board;

/// <summary>props của object <c>type:"latex"</c> (docs/AI-SERVICE.md mục 2), khóa camelCase, tọa độ board.</summary>
public sealed class LatexProps
{
    /// <summary>Chuỗi hiển thị, giữ kiểu viết của người dùng.</summary>
    public string Latex { get; set; } = "";
    /// <summary>Chuỗi để tính ('.' là nhân, ',' là thập phân).</summary>
    public string LatexCompute { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public List<string> SourceStrokeIds { get; set; } = new();
    /// <summary>true khi người dùng đã sửa tay.</summary>
    public bool Edited { get; set; }
    public string? Model { get; set; }
    /// <summary>Kết quả giải (LaTeX) từ phím S; null khi chưa giải.</summary>
    public string? Result { get; set; }
    /// <summary>Khung vẽ kết quả, nằm ngay dưới công thức; 0 khi chưa có.</summary>
    public double ResultWidth { get; set; }
    public double ResultHeight { get; set; }
    /// <summary>Chỉ còn ở file cũ: đồ thị nay là object graph2d riêng (<see cref="GraphObject.Split"/> tách khi mở).</summary>
    public GraphData? Graph { get; set; }
    public double GraphWidth { get; set; }
    public double GraphHeight { get; set; }
    /// <summary>Bảng biến thiên từ phím B; null khi chưa có. Khung đặt dưới công thức (và dưới kết quả giải).</summary>
    public TableData? Table { get; set; }
    public double TableWidth { get; set; }
    public double TableHeight { get; set; }
    /// <summary>Người dùng kéo to, nhỏ bảng; giữ cả khi bảng bị xoá rồi vẽ lại. null = cỡ tự nhiên.</summary>
    public double? TableZoom { get; set; }
}

public static class LatexObject
{
    public const string Type = "latex";

    private static readonly JsonSerializerOptions Camel = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static ObjectJson Create(string id, LatexProps props) => new()
    {
        Id = id,
        Type = Type,
        Props = JsonSerializer.SerializeToElement(props, Camel).EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.Clone()),
    };

    private static readonly (string Open, string Close)[] Delimiters =
        [(@"\[", @"\]"), (@"\(", @"\)"), ("$$", "$$"), ("$", "$")];

    /// <summary>Bỏ cặp dấu toán bao ngoài — model luôn bọc đầu ra; board chỉ lưu phần trong.</summary>
    public static string StripDelimiters(string latex)
    {
        string s = latex.Trim();
        foreach (var (open, close) in Delimiters)
            if (s.Length >= open.Length + close.Length && s.StartsWith(open, StringComparison.Ordinal)
                && s.EndsWith(close, StringComparison.Ordinal))
                return s[open.Length..^close.Length].Trim();
        return s;
    }

    private static readonly Regex Inequality = new(@"[<>≤≥]|\\(?:leqslant|geqslant|leq|geq|le|ge|lt|gt)(?![a-zA-Z])");

    /// <summary>Bất phương trình thì phím B lập bảng xét dấu; dấu so sánh trong hệ hoặc hàm từng khúc (cases) không tính.</summary>
    public static bool IsInequality(string latex) => Inequality.IsMatch(latex) && !latex.Contains(@"\begin{cases}", StringComparison.Ordinal);

    /// <summary>Khung cả object: công thức, kết quả và bảng biến thiên (nếu có).</summary>
    public static Rect2 Bounds(LatexProps p)
    {
        var formula = new Rect2(p.X, p.Y, p.X + p.Width, p.Y + p.Height);
        if (ResultArea(p) is { } result) formula = formula.Union(result);
        return TableArea(p) is { } table ? formula.Union(table) : formula;
    }

    /// <summary>Chỗ vẽ bảng biến thiên: dưới công thức, dưới cả kết quả giải nếu có; hoặc null khi chưa có.</summary>
    public static Rect2? TableArea(LatexProps p)
    {
        if (p.Table is null || !(p.TableWidth > 0) || !(p.TableHeight > 0)) return null;
        double top = (ResultArea(p)?.Y1 ?? p.Y + p.Height) + TableGap;
        return new Rect2(p.X, top, p.X + p.TableWidth, top + p.TableHeight);
    }

    public const double TableGap = 16;

    /// <summary>Chỗ đồ thị đã nằm trong file cũ (bên phải công thức, canh trên), hoặc null khi không có.</summary>
    public static Rect2? GraphArea(LatexProps p)
    {
        if (p.Graph is null || !(p.GraphWidth > 0) || !(p.GraphHeight > 0)) return null;
        double left = p.X + p.Width + GraphGap;
        return new Rect2(left, p.Y, left + p.GraphWidth, p.Y + p.GraphHeight);
    }

    public const double GraphGap = 24;

    /// <summary>Chỗ vẽ kết quả giải, hoặc null khi chưa có.</summary>
    public static Rect2? ResultArea(LatexProps p)
    {
        if (p.Result is null || !(p.ResultWidth > 0) || !(p.ResultHeight > 0)) return null;
        double top = p.Y + p.Height + Math.Min(0.15 * p.ResultHeight, 0.3 * p.Height); // lời giải nhiều dòng vẫn sát đề
        return new Rect2(p.X, top, p.X + p.ResultWidth, top + p.ResultHeight);
    }

    /// <summary>Bản sao object latex đã dời đi; kết quả giải đi theo vì nằm theo X/Y.</summary>
    public static ObjectJson Moved(ObjectJson obj, double dx, double dy)
    {
        var p = Read(obj)!;
        p.X += dx;
        p.Y += dy;
        return Create(obj.Id, p);
    }

    /// <summary>Lượng nội dung để chọn bản thắng khi lưu xung đột: công thức tính bằng số nét nó đã thay.</summary>
    public static int ContentWeight(int strokeCount, IEnumerable<ObjectJson> objects) =>
        strokeCount + objects.Sum(o => Math.Max(1, Read(o)?.SourceStrokeIds?.Count ?? 0));

    /// <summary>Object latex trên cùng chứa điểm (tọa độ board), hoặc null.</summary>
    public static ObjectJson? HitTest(IReadOnlyList<ObjectJson> objects, double x, double y)
    {
        for (int i = objects.Count - 1; i >= 0; i--)
            if (Read(objects[i]) is { } p && Bounds(p).Contains(x, y))
                return objects[i];
        return null;
    }

    /// <summary>null nếu không phải object latex hoặc props hỏng (file board sửa tay).</summary>
    public static LatexProps? Read(ObjectJson obj)
    {
        if (obj.Type != Type) return null;
        try
        {
            var props = JsonSerializer.SerializeToElement(obj.Props).Deserialize<LatexProps>(Camel);
            return props?.Latex is null ? null : props;
        }
        catch (JsonException) { return null; }
    }
}
