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

    /// <summary>Bút có áp lực thay đổi thật (chuột luôn 0.5 → nét đều): bề dày đi theo từng điểm.</summary>
    public static bool HasPressure(Stroke s) =>
        s.Tool == InkTool.Pen && s.Points.Count >= 3 && s.Points.Any(p => Math.Abs(p.P - s.Points[0].P) > 0.05);

    /// <summary>P 0.5 (chuột/mặc định) → ×1; P 0 → ×0.4; P 1 → ×1.6.</summary>
    public static double PressureFactor(double p) => 0.4 + 1.2 * Math.Clamp(p, 0, 1);
}
