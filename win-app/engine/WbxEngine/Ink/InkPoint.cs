namespace WbxEngine.Ink;

/// <summary>Điểm nét vẽ: (x, y) + t (ms kể từ đầu stroke, tuỳ chọn) + p (pressure 0–1, tuỳ chọn).</summary>
public readonly record struct InkPoint(double X, double Y, long T = 0, double P = 0.5)
{
    public static double Dist2(InkPoint a, InkPoint b) =>
        (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y);

    public static InkPoint At(InkPoint a, InkPoint b, double t) =>
        new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
}
