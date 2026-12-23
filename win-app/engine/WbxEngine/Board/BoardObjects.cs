using WbxEngine.Ink;

namespace WbxEngine.Board;

/// <summary>Thao tác chung trên mọi kiểu object của board (công thức, khối 3D, đồ thị, hộp chữ, ảnh).</summary>
public static class BoardObjects
{
    /// <summary>Khung object, hoặc null nếu kiểu lạ hay props hỏng.</summary>
    public static Rect2? Bounds(ObjectJson obj) =>
        LatexObject.Read(obj) is { } latex ? LatexObject.Bounds(latex)
        : SolidObject.Read(obj) is { } solid ? SolidObject.Bounds(solid)
        : GraphObject.Read(obj) is { } graph ? GraphObject.Bounds(graph)
        : TextObject.Read(obj) is { } text ? TextObject.Bounds(text)
        : ImageObject.Read(obj) is { } image ? ImageObject.Bounds(image)
        : null;

    /// <summary>Ảnh đã khoá làm nền: khoanh chọn bỏ qua, vật mới được đặt đè lên.</summary>
    public static bool IsBackground(ObjectJson obj) => ImageObject.Read(obj) is { Locked: true };

    /// <summary>Bản sao đã dời; object không đọc được thì giữ nguyên.</summary>
    public static ObjectJson Moved(ObjectJson obj, double dx, double dy) =>
        LatexObject.Read(obj) is not null ? LatexObject.Moved(obj, dx, dy)
        : SolidObject.Read(obj) is not null ? SolidObject.Moved(obj, dx, dy)
        : GraphObject.Read(obj) is not null ? GraphObject.Moved(obj, dx, dy)
        : TextObject.Read(obj) is not null ? TextObject.Moved(obj, dx, dy)
        : ImageObject.Read(obj) is not null ? ImageObject.Moved(obj, dx, dy)
        : obj;

    public const double MinGraphSide = 120, MinTableZoom = 0.5, MaxTableZoom = 4;

    /// <summary>Phần đổi cỡ được: cả khối đồ thị, hộp chữ, ảnh chưa khoá, hoặc riêng bảng biến thiên của công thức; null nếu không có.</summary>
    public static Rect2? ResizeFrame(ObjectJson obj) =>
        GraphObject.Read(obj) is { } graph ? GraphObject.Bounds(graph)
        : TextObject.Read(obj) is { } text ? TextObject.Bounds(text)
        : ImageObject.Read(obj) is { Locked: false } image ? ImageObject.Bounds(image)
        : LatexObject.Read(obj) is { } latex ? LatexObject.TableArea(latex)
        : null;

    /// <summary>
    /// Hệ số co giãn khi kéo góc dưới-phải đi (<paramref name="dx"/>, <paramref name="dy"/>): hình chiếu lên đường
    /// chéo nên giữ tỉ lệ.
    /// </summary>
    public static double CornerFactor(Rect2 frame, double dx, double dy) =>
        1 + (dx * frame.Width + dy * frame.Height) / (frame.Width * frame.Width + frame.Height * frame.Height);

    /// <summary>
    /// Bản sao đã co giãn đều phần <see cref="ResizeFrame"/> (góc trên-trái đứng yên), có giới hạn nhỏ nhất và lớn
    /// nhất; khung đang nằm ngoài giới hạn không bị giật về. Không có gì để đổi cỡ thì giữ nguyên.
    /// </summary>
    public static ObjectJson Resized(ObjectJson obj, double factor)
    {
        if (!double.IsFinite(factor)) return obj;
        if (GraphObject.Read(obj) is { } g)
        {
            double min = MinGraphSide / Math.Min(g.Width, g.Height), max = GraphObject.MaxSide / Math.Max(g.Width, g.Height);
            double f = Math.Clamp(factor, Math.Min(1, min), Math.Max(1, max));
            (g.Width, g.Height) = (Math.Min(g.Width * f, GraphObject.MaxSide), Math.Min(g.Height * f, GraphObject.MaxSide));
            return GraphObject.Create(obj.Id, g);
        }
        if (TextObject.Read(obj) is { } t) // chỉ bề rộng; chiều cao do app đo lại sau khi xuống dòng khác đi
        {
            t.Width = Math.Clamp(t.Width * factor, Math.Min(t.Width, TextObject.MinWidth), Math.Max(t.Width, 4000));
            return TextObject.Create(obj.Id, t);
        }
        if (ImageObject.Read(obj) is { Locked: false } i)
        {
            double min = ImageObject.MinSide / Math.Min(i.Width, i.Height), max = ImageObject.MaxSide / Math.Max(i.Width, i.Height);
            double f = Math.Clamp(factor, Math.Min(1, min), Math.Max(1, max));
            (i.Width, i.Height) = (Math.Min(i.Width * f, ImageObject.MaxSide), Math.Min(i.Height * f, ImageObject.MaxSide));
            return ImageObject.Create(obj.Id, i);
        }
        if (LatexObject.Read(obj) is { } p && LatexObject.TableArea(p) is not null)
        {
            double zoom = p.TableZoom is > 0 and var z ? z : 1;
            double next = Math.Clamp(zoom * factor, Math.Min(zoom, MinTableZoom), Math.Max(zoom, MaxTableZoom));
            (p.TableWidth, p.TableHeight, p.TableZoom) = (p.TableWidth * next / zoom, p.TableHeight * next / zoom, next);
            return LatexObject.Create(obj.Id, p);
        }
        return obj;
    }

    /// <summary>
    /// Object trên cùng chứa điểm (tọa độ board), hoặc null. Không tính ảnh: ảnh nằm dưới mực nên chạm bút lên ảnh là
    /// viết (dấu chấm, dấu phẩy); tìm ảnh bằng <see cref="HitImage"/>.
    /// </summary>
    public static ObjectJson? HitTest(IReadOnlyList<ObjectJson> objects, double x, double y) =>
        objects.LastOrDefault(o => o.Type != ImageObject.Type && Bounds(o)?.Contains(x, y) == true);

    /// <summary>Ảnh trên cùng chứa điểm (đã khoá hay chưa theo <paramref name="locked"/>), hoặc null.</summary>
    public static ObjectJson? HitImage(IReadOnlyList<ObjectJson> objects, double x, double y, bool locked) =>
        objects.LastOrDefault(o => ImageObject.Read(o) is { } p && p.Locked == locked && ImageObject.Bounds(p).Contains(x, y));

    public const double RoomGap = 24;

    /// <summary>
    /// Khung một vật lớn xuống từ <paramref name="before"/> thành <paramref name="after"/> (bảng biến thiên, kết quả):
    /// như chèn dòng, mọi nét và object nằm hẳn dưới đáy cũ, chồng theo chiều ngang với khung mới, cùng dời xuống
    /// vừa đủ để không còn cái nào bị đè. Nét chỉ nằm một phần dưới đáy cũ thì giữ nguyên. Không đè gì thì trả về rỗng.
    /// Trên ảnh khoá làm nền (trang đề) cũng rỗng: dời nét khoanh, gạch chân sẽ lệch khỏi chữ in.
    /// </summary>
    public static (List<Stroke> Strokes, List<ObjectJson> Objects) MakeRoom(Rect2 before, Rect2 after,
        IEnumerable<Stroke> strokes, IEnumerable<ObjectJson> objects, IReadOnlySet<string> skipIds)
    {
        if (objects.Any(o => IsBackground(o) && Bounds(o) is { } page && page.Intersects(after))) return ([], []);
        bool Below(Rect2 r) => r.Y0 >= before.Y1 && r.X0 <= after.X1 && after.X0 <= r.X1;
        var lowStrokes = strokes.Where(s => s.Points.Count > 0 && Below(Rect2.Of(s))).ToList();
        var lowObjects = objects.Where(o => !skipIds.Contains(o.Id) && Bounds(o) is { } r && Below(r)).ToList();
        var tops = lowStrokes.Where(s => Rect2.Of(s).Intersects(after)).Select(s => Rect2.Of(s).Y0)
            .Concat(lowObjects.Select(o => Bounds(o)!.Value).Where(r => r.Intersects(after)).Select(r => r.Y0)).ToList();
        if (tops.Count == 0) return ([], []);
        double dy = after.Y1 + RoomGap - tops.Min();
        return (lowStrokes.Select(s =>
            {
                var c = s.Clone();
                c.Points = c.Points.Select(p => p with { Y = p.Y + dy }).ToList();
                return c;
            }).ToList(),
            lowObjects.Select(o => Moved(o, 0, dy)).ToList());
    }
}
