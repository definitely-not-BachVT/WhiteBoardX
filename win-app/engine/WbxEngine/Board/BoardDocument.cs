using System.Text.Json;
using System.Text.Json.Serialization;
using WbxEngine.Ink;

namespace WbxEngine.Board;

/// <summary>
/// Board document = schema JSON của backend /api/v1 (khớp docs/DESIGN.md §2):
/// strokes + objects + revision. Client (WinUI) gọi backend và lưu đúng shape này.
/// </summary>
public sealed class BoardDocument
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "Untitled";
    public string CreatedAt { get; set; } = "";
    public string UpdatedAt { get; set; } = "";
    public int Revision { get; set; }
    public Dictionary<string, JsonElement> Meta { get; set; } = new();
    public List<StrokeJson> Strokes { get; set; } = new();
    public List<ObjectJson> Objects { get; set; } = new();

    /// <summary>Nền kẻ dòng (<c>Meta.paper = "ruled"</c>) cho mọi trang; thiếu hoặc giá trị lạ là lưới chấm.</summary>
    [JsonIgnore]
    public bool Ruled
    {
        get => Meta is not null && Meta.TryGetValue("paper", out var v) && v.ValueKind == JsonValueKind.String && v.GetString() == "ruled";
        set
        {
            Meta ??= new();
            if (value) Meta["paper"] = JsonSerializer.SerializeToElement("ruled");
            else Meta.Remove("paper");
        }
    }

    /// <summary>Trang 2 trở đi; trang 1 nằm ở <see cref="Strokes"/>, <see cref="Objects"/>. null: bảng một trang, file như trước.</summary>
    public List<PageJson?>? Pages { get; set; }

    /// <summary>Mọi trang theo thứ tự, luôn có ít nhất một. Phần hỏng trong file (null) đọc thành trang trống.</summary>
    public List<PageJson> ReadPages() =>
        new PageJson?[] { new() { Strokes = Strokes, Objects = Objects } }.Concat(Pages ?? [])
            .Select(p => new PageJson
            {
                Strokes = p?.Strokes?.Where(s => s?.Points is not null).ToList() ?? [],
                Objects = p?.Objects?.Where(o => o?.Props is not null).ToList() ?? [],
            }).ToList();

    public void WritePages(IReadOnlyList<PageJson> pages)
    {
        (Strokes, Objects) = (pages[0].Strokes, pages[0].Objects);
        Pages = pages.Count > 1 ? [.. pages.Skip(1)] : null;
    }
}

public sealed class PageJson
{
    public List<StrokeJson> Strokes { get; set; } = new();
    public List<ObjectJson> Objects { get; set; } = new();
}

public sealed class StrokeJson
{
    public string Id { get; set; } = "";
    [JsonConverter(typeof(JsonStringEnumConverter<InkTool>))]
    public InkTool Tool { get; set; }
    public string Color { get; set; } = "#1F2328";
    public double Width { get; set; } = 3;
    /// <summary>Mỗi điểm: [x, y] hoặc [x, y, t, p].</summary>
    public List<double[]> Points { get; set; } = new();
    public string? Snapped { get; set; }

    public Stroke ToEngine()
    {
        var stroke = new Stroke
        {
            Id = Id,
            Tool = Tool,
            Color = Color,
            Width = Width,
            Snapped = Snapped,
        };
        foreach (var p in Points)
        {
            double x = p[0], y = p[1];
            long t = p.Length > 2 ? (long)p[2] : 0;
            double pr = p.Length > 3 ? p[3] : 0.5;
            stroke.Points.Add(new InkPoint(x, y, t, pr));
        }
        return stroke;
    }

    public static StrokeJson FromEngine(Stroke s) => new()
    {
        Id = s.Id,
        Tool = s.Tool,
        Color = s.Color,
        Width = s.Width,
        Snapped = s.Snapped,
        Points = s.Points.Select(p =>
            p.T > 0 || p.P > 0 ? new[] { p.X, p.Y, (double)p.T, p.P } : new[] { p.X, p.Y }).ToList(),
    };
}

public sealed class ObjectJson
{
    public string Id { get; set; } = "";
    public string Type { get; set; } = "";
    public Dictionary<string, JsonElement> Props { get; set; } = new();
}

/// <summary>Serialize helpers (System.Text.Json — deterministic cho save/load).</summary>
public static class BoardJson
{
    private static readonly JsonSerializerOptions Opts = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string Serialize(BoardDocument doc) => JsonSerializer.Serialize(doc, Opts);

    public static BoardDocument? Deserialize(string json)
    {
        try { return JsonSerializer.Deserialize<BoardDocument>(json, Opts); }
        catch { return null; }
    }
}
