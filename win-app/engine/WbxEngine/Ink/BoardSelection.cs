using WbxEngine.Board;

namespace WbxEngine.Ink;

/// <summary>
/// Một nét có phần được chọn: <see cref="Taken"/> là các đoạn còn thấy được chọn, <see cref="Left"/> là các đoạn
/// ở lại. Nét chưa bị tẩy thì Taken là chính nó và Left rỗng.
/// </summary>
public sealed record StrokePick(Stroke Source, IReadOnlyList<Stroke> Taken, IReadOnlyList<Stroke> Left);

/// <summary>Vùng chọn của công cụ Select: nét bút, nét dạ quang và object (không chọn nét tẩy, ảnh đã khoá).</summary>
public sealed record BoardSelection(IReadOnlyList<StrokePick> Picks, IReadOnlyList<string> ObjectIds, Rect2 Bounds)
{
    /// <summary>Đoạn nét và công thức nằm trong vùng ít nhất một nửa. null nếu không có gì.</summary>
    public static BoardSelection? InRect(IReadOnlyList<Stroke> strokes, IReadOnlyList<ObjectJson> objects, Rect2 area)
    {
        var picks = new List<StrokePick>();
        foreach (var (stroke, pieces) in VisibleInk(strokes, area))
        {
            var taken = pieces.Where(p => StrokeSelection.InsideFraction(p, area) >= 0.5).ToList();
            if (taken.Count > 0) picks.Add(new(stroke, taken, pieces.Except(taken).ToList()));
        }
        var ids = objects.Where(o => !BoardObjects.IsBackground(o) && BoardObjects.Bounds(o) is { } r && CoveredFraction(r, area) >= 0.5)
            .Select(o => o.Id).ToList();
        return Create(picks, ids, objects);
    }

    /// <summary>Thứ trên cùng tại điểm: công thức (vẽ trên nét), đoạn nét, rồi ảnh chưa khoá. null nếu chỗ trống.</summary>
    public static BoardSelection? At(
        IReadOnlyList<Stroke> strokes, IReadOnlyList<ObjectJson> objects, double x, double y, double tolerance)
    {
        if (BoardObjects.HitTest(objects, x, y) is { } obj) return Create([], [obj.Id], objects);
        var point = new InkPoint(x, y);
        foreach (var (stroke, pieces) in VisibleInk(strokes, new Rect2(x, y, x, y).Inflate(tolerance)))
            foreach (var piece in pieces)
            {
                bool pressure = InkTools.HasPressure(piece);
                var path = Erasure.Flatten(piece, 2);
                if (Enumerable.Range(0, path.Count).Any(i => Erasure.Distance(point, path[Math.Max(0, i - 1)], path[i])
                        <= Erasure.HalfWidth(piece, path[i], pressure) + tolerance))
                    return Create([new(stroke, [piece], pieces.Where(p => p != piece).ToList())], [], objects);
            }
        return BoardObjects.HitImage(objects, x, y, locked: false) is { } image ? Create([], [image.Id], objects) : null;
    }

    /// <summary>Vùng chọn gồm đúng một object; null nếu không còn.</summary>
    public static BoardSelection? Of(IReadOnlyList<ObjectJson> objects, string id) => Create([], [id], objects);

    /// <summary>Vùng chọn gồm trọn các nét và công thức đã cho (dùng sau khi di chuyển).</summary>
    internal static BoardSelection? Create(
        IReadOnlyList<StrokePick> picks, IReadOnlyList<string> objectIds, IReadOnlyList<ObjectJson> objects)
    {
        var areas = picks.SelectMany(p => p.Taken)
            .Select(s => Rect2.Of(s).Inflate(InkTools.Thickness(s.Tool, s.Width) / 2))
            .Concat(objects.Where(o => objectIds.Contains(o.Id)).Select(BoardObjects.Bounds).OfType<Rect2>())
            .ToList();
        return areas.Count == 0 ? null : new(picks, objectIds, areas.Aggregate((a, b) => a.Union(b)));
    }

    /// <summary>Danh sách nét ở lại: nét được chọn thay bằng các đoạn không chọn, giữ nguyên chỗ.</summary>
    public IEnumerable<Stroke> Remaining(IEnumerable<Stroke> strokes)
    {
        var picked = Picks.ToDictionary(p => p.Source);
        return strokes.SelectMany(s => picked.TryGetValue(s, out var p) ? p.Left : [s]);
    }

    /// <summary>Các đoạn được chọn theo thứ tự vẽ; khi di chuyển chúng lên trên cùng.</summary>
    public IEnumerable<Stroke> Lifted(IEnumerable<Stroke> strokes)
    {
        var picked = Picks.ToDictionary(p => p.Source);
        return strokes.SelectMany(s => picked.TryGetValue(s, out var p) ? p.Taken : []);
    }

    /// <summary>
    /// Nét bút và dạ quang có thể chạm vùng, kèm các đoạn còn thấy; đi từ nét trên cùng xuống.
    /// shortcut: tính lại phần bị tẩy ở mỗi lần chọn — lưu đệm theo nét khi bảng có hàng nghìn nét tẩy.
    /// </summary>
    private static IEnumerable<(Stroke Stroke, IReadOnlyList<Stroke> Pieces)> VisibleInk(
        IReadOnlyList<Stroke> strokes, Rect2 area)
    {
        var erasers = new List<Stroke>();
        for (int i = strokes.Count - 1; i >= 0; i--)
        {
            var s = strokes[i];
            if (s.Points.Count == 0) continue;
            if (s.Tool == InkTool.Eraser) erasers.Add(s);
            else if (Rect2.Of(s).Inflate(InkTools.Thickness(s.Tool, s.Width)).Intersects(area))
                yield return (s, Erasure.Visible(s, erasers));
        }
    }

    private static double CoveredFraction(Rect2 r, Rect2 area)
    {
        double w = Math.Min(r.X1, area.X1) - Math.Max(r.X0, area.X0);
        double h = Math.Min(r.Y1, area.Y1) - Math.Max(r.Y0, area.Y0);
        return w > 0 && h > 0 && r.Width * r.Height > 0 ? w * h / (r.Width * r.Height) : 0;
    }
}
