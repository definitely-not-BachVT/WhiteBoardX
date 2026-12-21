using System.Text;
using WbxEngine.Ink;

namespace WbxEngine.Board;

/// <summary>
/// Phần bảng được sao chép: nét, object và bảng gốc (để chép kèm file ảnh sang bảng khác). Chuỗi từ clipboard là dữ
/// liệu ngoài: <see cref="TryParse"/> bỏ mọi thứ hỏng.
/// </summary>
public sealed record BoardClip(string BoardId, IReadOnlyList<Stroke> Strokes, IReadOnlyList<ObjectJson> Objects)
{
    private const int MaxChars = 50_000_000, MaxItems = 20_000;
    private const double MaxCoordinate = 1e7;

    public static BoardClip Of(string boardId, BoardSelection selection, IReadOnlyList<Stroke> strokes, IReadOnlyList<ObjectJson> objects) =>
        new(boardId, selection.Lifted(strokes).ToList(), objects.Where(o => selection.ObjectIds.Contains(o.Id)).ToList());

    public string Serialize() => BoardJson.Serialize(new BoardDocument
    {
        Id = BoardId, Strokes = Strokes.Select(StrokeJson.FromEngine).ToList(), Objects = Objects.ToList(),
    });

    /// <summary>Byte lấy từ clipboard: UTF-8 (app ghi) hoặc UTF-16 (Windows tự đổi chuỗi), có thể thừa byte 0 ở cuối.</summary>
    public static BoardClip? TryParse(byte[] data)
    {
        if (data.Length > 2L * MaxChars) return null;
        bool wide = data.Length >= 2 && data[1] == 0; // JSON mở đầu bằng '{' nên byte thứ hai chỉ bằng 0 ở UTF-16
        return TryParse((wide ? Encoding.Unicode : Encoding.UTF8).GetString(data).TrimEnd('\0'));
    }

    public static BoardClip? TryParse(string? json)
    {
        if (json is null || json.Length > MaxChars || BoardJson.Deserialize(json) is not { Strokes: not null, Objects: not null } doc) return null;
        if (doc.Strokes.Count + doc.Objects.Count > MaxItems) return null;
        var strokes = doc.Strokes.Where(Valid).Select(s => s.ToEngine()).ToList();
        var objects = doc.Objects.Where(o => o is { Props: not null } && BoardObjects.Bounds(o) is { } b
            && new[] { b.X0, b.Y0, b.X1, b.Y1 }.All(v => Math.Abs(v) <= MaxCoordinate)).ToList();
        return strokes.Count + objects.Count == 0 ? null : new(doc.Id ?? "", strokes, objects);
    }

    private static bool Valid(StrokeJson s) =>
        s is { Points.Count: > 0, Color: { Length: 7 } color, Width: > 0 and <= 1000 } && s.Tool != InkTool.Eraser
        && color[0] == '#' && color.Skip(1).All(char.IsAsciiHexDigit)
        && s.Points.All(p => p is { Length: >= 2 } && p.All(v => Math.Abs(v) <= 1e15) && Math.Abs(p[0]) <= MaxCoordinate && Math.Abs(p[1]) <= MaxCoordinate);

    /// <summary>
    /// Bản sao đã dời, mọi Id mới. Đồ thị chép kèm công thức thì theo bản sao công thức; chép riêng thì đứng một mình
    /// (nếu không, bấm G trên công thức gốc có thể sửa nhầm bản sao).
    /// </summary>
    public BoardClip Copy(double dx, double dy)
    {
        var ids = Objects.Select(o => o.Id).Distinct().ToDictionary(id => id, _ => NewId());
        return this with
        {
            Strokes = Strokes.Select(s => { var c = s.Moved(dx, dy); c.Id = NewId(); return c; }).ToList(),
            Objects = Objects.Select(o =>
            {
                var moved = BoardObjects.Moved(o, dx, dy);
                if (GraphObject.Read(moved) is not { } g) return new ObjectJson { Id = ids[o.Id], Type = moved.Type, Props = moved.Props };
                g.SourceId = g.SourceId is { } source ? ids.GetValueOrDefault(source) : null;
                return GraphObject.Create(ids[o.Id], g);
            }).ToList(),
        };
    }

    public Rect2 Bounds => Strokes.Select(Rect2.Of).Concat(Objects.Select(BoardObjects.Bounds).OfType<Rect2>()).Aggregate((a, b) => a.Union(b));

    private static string NewId() => Guid.NewGuid().ToString("n");
}
