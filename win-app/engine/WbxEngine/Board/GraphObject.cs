using System.Text.Json;
using System.Text.Json.Serialization;
using WbxEngine.Graph;
using WbxEngine.Ink;

namespace WbxEngine.Board;

/// <summary>props của object <c>type:"graph2d"</c>: đồ thị là khối riêng trên board, kéo đi độc lập với công thức.</summary>
public sealed class GraphProps
{
    public GraphData Graph { get; set; } = new();
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    /// <summary>Công thức đã vẽ ra đồ thị: phím G trên công thức đó cập nhật khối này thay vì tạo khối mới.</summary>
    public string? SourceId { get; set; }
}

public static class GraphObject
{
    public const string Type = "graph2d";
    public const double MaxSide = 100_000;

    private static readonly JsonSerializerOptions Camel = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static ObjectJson Create(string id, GraphProps props) => new()
    {
        Id = id,
        Type = Type,
        Props = JsonSerializer.SerializeToElement(props, Camel).EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.Clone()),
    };

    public static Rect2 Bounds(GraphProps p) => new(p.X, p.Y, p.X + p.Width, p.Y + p.Height);

    public static ObjectJson Moved(ObjectJson obj, double dx, double dy)
    {
        var p = Read(obj)!;
        p.X += dx;
        p.Y += dy;
        return Create(obj.Id, p);
    }

    /// <summary>
    /// null nếu không phải graph2d hoặc props hỏng (file sửa tay). Chỉ kiểm khung và hình dạng; cây biểu thức do
    /// <see cref="GraphPlot.Build"/> kiểm khi vẽ (sai thì khung trống).
    /// </summary>
    public static GraphProps? Read(ObjectJson obj)
    {
        if (obj.Type != Type) return null;
        try
        {
            var p = JsonSerializer.SerializeToElement(obj.Props).Deserialize<GraphProps>(Camel);
            bool ok = p is { Graph: { Curves: not null, Params: not null, Points: not null, Values: not null, Names: not null, Tangents: not null, Fills: not null } }
                && double.IsFinite(p.X) && double.IsFinite(p.Y)
                && p.Width is > 0 and <= MaxSide && p.Height is > 0 and <= MaxSide
                && p.Graph.Curves.All(c => c is not null) && p.Graph.Points.All(q => q is not null)
                && p.Graph.Names.All(n => n is not null) && p.Graph.Tangents.All(t => t is not null) && p.Graph.Fills.All(f => f is not null);
            return ok ? p : null;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>
    /// File cũ lưu đồ thị bên trong công thức (<c>latex.graph</c>): tách thành khối graph2d đặt đúng chỗ cũ, ngay sau
    /// công thức. Id cố định theo công thức nên mở lại file cũ nhiều lần vẫn ra cùng kết quả.
    /// </summary>
    public static List<ObjectJson> Split(IEnumerable<ObjectJson> objects)
    {
        var list = new List<ObjectJson>();
        foreach (var obj in objects)
        {
            if (LatexObject.Read(obj) is not { Graph: { } graph } p || LatexObject.GraphArea(p) is not { } area)
            {
                list.Add(obj);
                continue;
            }
            (p.Graph, p.GraphWidth, p.GraphHeight) = (null, 0, 0);
            list.Add(LatexObject.Create(obj.Id, p));
            list.Add(Create(obj.Id + "-graph", new GraphProps
            {
                Graph = graph, X = area.X0, Y = area.Y0, Width = area.Width, Height = area.Height, SourceId = obj.Id,
            }));
        }
        return list;
    }
}
