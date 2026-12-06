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

    /// <summary>Object trên cùng chứa điểm (tọa độ board), hoặc null.</summary>
    public static ObjectJson? HitTest(IReadOnlyList<ObjectJson> objects, double x, double y)
    {
        for (int i = objects.Count - 1; i >= 0; i--)
            if (Bounds(objects[i]) is { } r && r.Contains(x, y))
                return objects[i];
        return null;
    }
}
