namespace WbxEngine.Ink;

public static class InkTools
{
    /// <summary>Độ dày thực của nét theo công cụ: dạ quang ×4, tẩy ×2.5 (khớp web + design).</summary>
    public static double Thickness(InkTool tool, double width) => tool switch
    {
        InkTool.Highlighter => width * 4,
        InkTool.Eraser => width * 2.5,
        _ => width,
    };
}
