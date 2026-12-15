using WbxEngine.Ink;

namespace WbxEngine.Board;

/// <summary>Thao tác chung trên mọi kiểu object của board (công thức, khối 3D, đồ thị).</summary>
public static class BoardObjects
{
    /// <summary>Khung object, hoặc null nếu kiểu lạ hay props hỏng.</summary>
    public static Rect2? Bounds(ObjectJson obj) =>
        LatexObject.Read(obj) is { } latex ? LatexObject.Bounds(latex)
        : SolidObject.Read(obj) is { } solid ? SolidObject.Bounds(solid)
        : GraphObject.Read(obj) is { } graph ? GraphObject.Bounds(graph)
        : null;

    /// <summary>Bản sao đã dời; object không đọc được thì giữ nguyên.</summary>
    public static ObjectJson Moved(ObjectJson obj, double dx, double dy) =>
        LatexObject.Read(obj) is not null ? LatexObject.Moved(obj, dx, dy)
        : SolidObject.Read(obj) is not null ? SolidObject.Moved(obj, dx, dy)
        : GraphObject.Read(obj) is not null ? GraphObject.Moved(obj, dx, dy)
        : obj;

    public const double MinGraphSide = 120, MinTableZoom = 0.5, MaxTableZoom = 4;

    /// <summary>Phần đổi cỡ được: cả khối đồ thị, hoặc riêng bảng biến thiên của công thức; null nếu không có.</summary>
    public static Rect2? ResizeFrame(ObjectJson obj) =>
        GraphObject.Read(obj) is { } graph ? GraphObject.Bounds(graph)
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
        if (LatexObject.Read(obj) is { } p && LatexObject.TableArea(p) is not null)
        {
            double zoom = p.TableZoom is > 0 and var z ? z : 1;
            double next = Math.Clamp(zoom * factor, Math.Min(zoom, MinTableZoom), Math.Max(zoom, MaxTableZoom));
            (p.TableWidth, p.TableHeight, p.TableZoom) = (p.TableWidth * next / zoom, p.TableHeight * next / zoom, next);
            return LatexObject.Create(obj.Id, p);
        }
        return obj;
    }

    /// <summary>Object trên cùng chứa điểm (tọa độ board), hoặc null.</summary>
    public static ObjectJson? HitTest(IReadOnlyList<ObjectJson> objects, double x, double y)
    {
        for (int i = objects.Count - 1; i >= 0; i--)
            if (Bounds(objects[i]) is { } r && r.Contains(x, y))
                return objects[i];
        return null;
    }
}
