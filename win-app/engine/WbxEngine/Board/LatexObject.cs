using System.Text.Json;
using System.Text.Json.Serialization;

namespace WbxEngine.Board;

/// <summary>props của object <c>type:"latex"</c> (docs/KE-HOACH-NHOM.md §3.2), khóa camelCase, tọa độ board.</summary>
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

    /// <summary>null nếu không phải object latex hoặc props hỏng (file board sửa tay).</summary>
    public static LatexProps? Read(ObjectJson obj)
    {
        if (obj.Type != Type) return null;
        try { return JsonSerializer.SerializeToElement(obj.Props).Deserialize<LatexProps>(Camel); }
        catch (JsonException) { return null; }
    }
}
