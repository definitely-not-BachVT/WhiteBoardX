using System.Text.Json;
using System.Text.Json.Serialization;
using WbxEngine.Ink;

namespace WbxEngine.Board;

/// <summary>props của object <c>type:"text"</c>: hộp chữ tự xuống dòng (đề bài, ghi chú), tọa độ board.</summary>
public sealed class TextProps
{
    public string Text { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    /// <summary>Bề rộng xuống dòng. Kéo góc đổi cái này, cỡ chữ giữ nguyên.</summary>
    public double Width { get; set; }
    /// <summary>Chiều cao do app đo khi vẽ chữ; lưu lại để khung chọn và HitTest không cần đo chữ.</summary>
    public double Height { get; set; }
    public double FontSize { get; set; } = TextObject.DefaultFontSize;
    /// <summary>#RRGGBB.</summary>
    public string Color { get; set; } = "#1F2328";
}

public static class TextObject
{
    public const string Type = "text";
    public const int MaxChars = 5000;
    public const double MinWidth = 80, MaxSide = 100_000, DefaultFontSize = 24, MinFontSize = 8, MaxFontSize = 400;

    private static readonly JsonSerializerOptions Camel = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static ObjectJson Create(string id, TextProps props) => new()
    {
        Id = id,
        Type = Type,
        Props = JsonSerializer.SerializeToElement(props, Camel).EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.Clone()),
    };

    public static Rect2 Bounds(TextProps p) => new(p.X, p.Y, p.X + p.Width, p.Y + p.Height);

    public static ObjectJson Moved(ObjectJson obj, double dx, double dy)
    {
        var p = Read(obj)!;
        p.X += dx;
        p.Y += dy;
        return Create(obj.Id, p);
    }

    /// <summary>Xuống dòng kiểu Unix, bỏ khoảng trắng thừa cuối dòng và cuối chữ; tab thành bốn dấu cách.</summary>
    public static string Normalize(string text) =>
        string.Join('\n', text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\t", "    ")
            .Split('\n').Select(l => l.TrimEnd())).Trim('\n', ' ');

    /// <summary>null nếu không phải text hoặc props hỏng (file sửa tay): chữ quá dài, số không hữu hạn, khung ngoài giới hạn.</summary>
    public static TextProps? Read(ObjectJson obj)
    {
        if (obj.Type != Type) return null;
        try
        {
            var p = JsonSerializer.SerializeToElement(obj.Props).Deserialize<TextProps>(Camel);
            bool ok = p is { Text: not null, Color: not null } && p.Text.Length is > 0 and <= MaxChars
                && double.IsFinite(p.X) && double.IsFinite(p.Y)
                && p.Width is >= MinWidth and <= MaxSide && p.Height is > 0 and <= MaxSide
                && p.FontSize is >= MinFontSize and <= MaxFontSize
                && p.Color.Length == 7 && p.Color[0] == '#' && p.Color.Skip(1).All(Uri.IsHexDigit);
            return ok ? p : null;
        }
        catch (JsonException) { return null; }
    }
}
