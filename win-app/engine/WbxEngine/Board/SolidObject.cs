using System.Text.Json;
using WbxEngine.Ink;
using WbxEngine.Solid;

namespace WbxEngine.Board;

/// <summary>props của object <c>type:"geometry3d"</c>, khóa camelCase, tọa độ board.</summary>
public sealed class SolidProps
{
    /// <summary><see cref="SolidPresets.Pyramid"/> hoặc <see cref="SolidPresets.Prism"/>.</summary>
    public string Kind { get; set; } = SolidPresets.Pyramid;
    /// <summary>Khóa trong <see cref="SolidPresets.Bases"/>.</summary>
    public string Base { get; set; } = "square";
    /// <summary>Chóp: chân đường cao, -1 = tâm đáy, i = đỉnh đáy thứ i (0 là A). Lăng trụ bỏ qua.</summary>
    public int Foot { get; set; } = -1;
    /// <summary>Chiều cao, đơn vị là cạnh AB.</summary>
    public double Height { get; set; } = 1.2;
    /// <summary>Tên đỉnh theo thứ tự đỉnh của khối (chóp: S trước).</summary>
    public List<string> Labels { get; set; } = new();
    /// <summary>Tâm khối trên board.</summary>
    public double X { get; set; }
    public double Y { get; set; }
    /// <summary>Số px của một đơn vị.</summary>
    public double Size { get; set; } = 140;
    public double Yaw { get; set; } = SolidView.DefaultYaw;
    public double Pitch { get; set; } = SolidView.DefaultPitch;
}

public static class SolidObject
{
    public const string Type = "geometry3d";

    /// <summary>Khoảng trống quanh hình cho nhãn đỉnh (px).</summary>
    public const double LabelGap = 14, Padding = 28;
    public const double MaxPitch = 89;

    private static readonly JsonSerializerOptions Camel = new(JsonSerializerDefaults.Web);

    public static ObjectJson Create(string id, SolidProps props) => new()
    {
        Id = id,
        Type = Type,
        Props = JsonSerializer.SerializeToElement(props, Camel).EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.Clone()),
    };

    public static SolidModel Model(SolidProps p) => SolidPresets.Build(p.Kind, p.Base, p.Foot, p.Height);

    public static SolidView View(SolidProps p) => SolidView.Of(Model(p), p.Yaw, p.Pitch, p.X, p.Y, p.Size);

    public static Rect2 Bounds(SolidProps p) => View(p).Bounds().Inflate(Padding);

    public static ObjectJson Moved(ObjectJson obj, double dx, double dy)
    {
        var p = Read(obj)!;
        p.X += dx;
        p.Y += dy;
        return Create(obj.Id, p);
    }

    /// <summary>Xoay thêm (độ); yaw quay vòng trong [-180, 180), pitch kẹp trong ±<see cref="MaxPitch"/>.</summary>
    public static SolidProps Rotated(SolidProps p, double dYaw, double dPitch)
    {
        double yaw = (p.Yaw + dYaw) % 360;
        p.Yaw = yaw >= 180 ? yaw - 360 : yaw < -180 ? yaw + 360 : yaw;
        p.Pitch = Math.Clamp(p.Pitch + dPitch, -MaxPitch, MaxPitch);
        return p;
    }

    /// <summary>null nếu không phải khối hoặc props hỏng/ngoài khoảng (file board sửa tay).</summary>
    public static SolidProps? Read(ObjectJson obj)
    {
        if (obj.Type != Type) return null;
        SolidProps? p;
        try { p = JsonSerializer.SerializeToElement(obj.Props).Deserialize<SolidProps>(Camel); }
        catch (JsonException) { return null; }
        if (p?.Labels is null || p.Kind is null || p.Base is null) return null;
        int n = SolidPresets.VertexCount(p.Kind, p.Base);
        bool ok = n > 0
            && p.Foot >= -1 && p.Foot < SolidPresets.Bases[p.Base].Length
            && p.Height is >= 0.1 and <= 10
            && p.Size is >= 10 and <= 2000
            && Math.Abs(p.X) < 1e7 && Math.Abs(p.Y) < 1e7 // cũng loại NaN
            && Math.Abs(p.Yaw) <= 360 && Math.Abs(p.Pitch) <= MaxPitch
            && p.Labels.Count == n && p.Labels.All(l => l is { Length: > 0 and <= 4 });
        return ok ? p : null;
    }
}
