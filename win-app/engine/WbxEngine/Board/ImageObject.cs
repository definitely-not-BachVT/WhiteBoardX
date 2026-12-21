using System.Text.Json;
using System.Text.Json.Serialization;
using WbxEngine.Ink;

namespace WbxEngine.Board;

/// <summary>props của object <c>type:"image"</c>: ảnh đề bài, tọa độ board. Điểm ảnh nằm ở file riêng cạnh bảng.</summary>
public sealed class ImageProps
{
    /// <summary>Tên file trong thư mục ảnh của bảng: <c>{sha256}.png|jpg</c> (xem <see cref="ImageObject.IsValidFile"/>).</summary>
    public string File { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    /// <summary>Khoá làm nền: khoanh chọn và kéo bỏ qua ảnh, không đổi cỡ được.</summary>
    public bool Locked { get; set; }
}

/// <summary>Ảnh luôn vẽ dưới mọi nét mực, nên khi chạm cũng xét sau cùng.</summary>
public static class ImageObject
{
    public const string Type = "image";
    public const double MinSide = 24, MaxSide = 20_000;

    private static readonly JsonSerializerOptions Camel = new(JsonSerializerDefaults.Web);

    public static ObjectJson Create(string id, ImageProps props) => new()
    {
        Id = id,
        Type = Type,
        Props = JsonSerializer.SerializeToElement(props, Camel).EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.Clone()),
    };

    public static Rect2 Bounds(ImageProps p) => new(p.X, p.Y, p.X + p.Width, p.Y + p.Height);

    public static ObjectJson Moved(ObjectJson obj, double dx, double dy)
    {
        var p = Read(obj)!;
        p.X += dx;
        p.Y += dy;
        return Create(obj.Id, p);
    }

    /// <summary>Tên do app đặt: 64 chữ số hex thường và đuôi .png/.jpg. Tên khác (đường dẫn, "..") bị từ chối.</summary>
    public static bool IsValidFile(string? name) =>
        name is { Length: 68 } && (name.EndsWith(".png", StringComparison.Ordinal) || name.EndsWith(".jpg", StringComparison.Ordinal))
        && name.AsSpan(0, 64).IndexOfAnyExcept("0123456789abcdef") < 0;

    /// <summary>null nếu không phải image hoặc props hỏng (file sửa tay).</summary>
    public static ImageProps? Read(ObjectJson obj)
    {
        if (obj.Type != Type) return null;
        try
        {
            var p = JsonSerializer.SerializeToElement(obj.Props).Deserialize<ImageProps>(Camel);
            return p is not null && IsValidFile(p.File) && double.IsFinite(p.X) && double.IsFinite(p.Y)
                && p.Width is > 0 and <= MaxSide && p.Height is > 0 and <= MaxSide ? p : null;
        }
        catch (JsonException) { return null; }
    }
}
