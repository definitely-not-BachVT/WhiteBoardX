using System.Diagnostics;
using System.Numerics;
using System.Text.Json;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.UI.Xaml.Media;
using WbxEngine.Board;
using WbxEngine.Ink;
using Windows.Foundation;

namespace Wbx.App;

/// <summary>Lựa chọn của người dạy, nhớ giữa các lần mở app (Documents\WhiteBoardX\settings.json).</summary>
internal sealed class Prefs
{
    public bool Snap { get; set; } = true;
    public bool CoverResults { get; set; }
    public bool Ruled { get; set; } // nền của bảng tạo mới; bảng đang có giữ nền riêng

    private static string? _file;
    public static Prefs Current { get; private set; } = new();

    public static void Init(string dir)
    {
        _file = Path.Combine(dir, "settings.json");
        try { if (File.Exists(_file)) Current = JsonSerializer.Deserialize<Prefs>(File.ReadAllText(_file)) ?? new(); }
        catch { /* hỏng file → giữ mặc định */ }
    }

    public void Save()
    {
        try { if (_file is not null) File.WriteAllText(_file, JsonSerializer.Serialize(this)); }
        catch { /* không lưu được lựa chọn — vẫn đổi trong phiên */ }
    }
}

/// <summary>Dạy trực tiếp và online: bút laser (L), đậy đáp án (D), bật/tắt tự nắn hình (N).</summary>
public sealed partial class MainWindow
{
    // ---------------- Bút laser: chỉ trên màn hình, không vào bảng, không hoàn tác ----------------

    private const double LaserSeconds = 1;
    private static readonly Windows.UI.Color LaserColor = Tok.C(0xFFE5202B);
    private readonly List<(Vector2 At, long Time, bool Start)> _laser = new(); // tọa độ board: cuộn bảng thì vệt đi theo
    private bool _laserDown, _laserTicking;

    private void LaserPoint(Point board, bool start)
    {
        _laser.Add((new Vector2((float)board.X, (float)board.Y), Stopwatch.GetTimestamp(), start));
        _overlay.Invalidate();
        if (_laserTicking) return;
        _laserTicking = true;
        CompositionTarget.Rendering += LaserTick;
    }

    private void LaserTick(object? sender, object e)
    {
        _laser.RemoveAll(p => Stopwatch.GetElapsedTime(p.Time).TotalSeconds > LaserSeconds);
        _overlay.Invalidate();
        if (_laser.Count > 0) return;
        _laserTicking = false;
        CompositionTarget.Rendering -= LaserTick;
    }

    /// <summary>Vệt thon dần theo tuổi, chấm đỏ ở con trỏ.</summary>
    private void DrawLaser(CanvasDrawingSession s)
    {
        if (_laser.Count > 1)
        {
            ApplyView(s);
            using var round = new CanvasStrokeStyle { StartCap = CanvasCapStyle.Round, EndCap = CanvasCapStyle.Round };
            for (int i = 1; i < _laser.Count; i++)
            {
                if (_laser[i].Start) continue;
                double left = 1 - Stopwatch.GetElapsedTime(_laser[i - 1].Time).TotalSeconds / LaserSeconds;
                if (left > 0) s.DrawLine(_laser[i - 1].At, _laser[i].At, LaserColor, (float)(7 * left / _scale), round);
            }
        }
        if (_mode != Mode.Laser || _hover is not { } h) return;
        s.Transform = Matrix3x2.Identity;
        var at = new Vector2((float)h.X, (float)h.Y);
        s.FillCircle(at, 9, Tok.C(0x40E5202B));
        s.FillCircle(at, 5, LaserColor);
        s.DrawCircle(at, 5.5f, Tok.C(0xFFFFFFFF), 1);
    }

    // ---------------- Đậy đáp án ----------------

    private readonly HashSet<string> _revealed = new(); // đáp án (id) và bảng (TableKey) đã mở; không lưu, mở lại bảng thì đậy lại

    private static string TableKey(string id) => id + "|table";

    private bool Covered(string id, LatexProps p) =>
        Prefs.Current.CoverResults && !_revealed.Contains(id) && LatexObject.ResultArea(p) is not null;

    /// <summary>Bảng biến thiên, bảng xét dấu có tấm che riêng: mở bảng để giảng mà chưa lộ đáp án.</summary>
    private bool TableCovered(string id, LatexProps p) =>
        Prefs.Current.CoverResults && !_revealed.Contains(TableKey(id)) && LatexObject.TableArea(p) is not null;

    private void ToggleCover()
    {
        Prefs.Current.CoverResults = !Prefs.Current.CoverResults;
        foreach (var page in _pages) page.Thumb = null; // hình cũ có thể còn lộ đáp án
        Prefs.Current.Save();
        _revealed.Clear();
        ShowToast(L.T(Prefs.Current.CoverResults ? "coverOn" : "coverOff"), ToastKind.Info, duration: TimeSpan.FromSeconds(4));
        MarkFrame();
    }

    private void Reveal(bool open, params string[] keys)
    {
        foreach (var key in keys)
            if (open) _revealed.Add(key); else _revealed.Remove(key);
        MarkFrame();
    }

    /// <summary>Chạm tấm che nào thì mở đúng phần đó (đáp án hoặc bảng) của công thức.</summary>
    private void RevealAt(string id, double x, double y)
    {
        if (_engine.Objects.FirstOrDefault(o => o.Id == id) is not { } obj || LatexObject.Read(obj) is not { } p) return;
        if (Covered(id, p) && LatexObject.ResultArea(p)!.Value.Contains(x, y)) Reveal(true, id);
        else if (TableCovered(id, p) && LatexObject.TableArea(p)!.Value.Contains(x, y)) Reveal(true, TableKey(id));
    }

    private static void DrawCover(CanvasDrawingSession s, Rect2 area, double maxText = 200)
    {
        var r = new Rect(area.X0, area.Y0, area.Width, area.Height);
        float radius = (float)Math.Min(10, r.Height / 4), size = (float)Math.Max(8, Math.Min(r.Height * 0.4, maxText));
        s.FillRoundedRectangle(r, radius, radius, Tok.C(0xFFE9EEF9));
        s.DrawRoundedRectangle(r, radius, radius, Tok.C(0xFF1D5BD6), Math.Max(1, size / 14));
        using var format = new CanvasTextFormat
        {
            FontFamily = "Segoe UI", FontSize = size, WordWrapping = CanvasWordWrapping.NoWrap,
            HorizontalAlignment = CanvasHorizontalAlignment.Center, VerticalAlignment = CanvasVerticalAlignment.Center,
        };
        var text = L.T("coverTap");
        using (var layout = new CanvasTextLayout(s, text, format, 0, 0))
            if (layout.LayoutBounds.Width > r.Width - size) text = "?"; // đáp án ngắn: tấm che hẹp
        s.DrawText(text, r, Tok.C(0xFF1D5BD6), format);
    }

    // ---------------- Dòng kẻ ----------------

    /// <summary>Đổi nền của bảng đang mở (mọi trang); bảng tạo sau dùng theo.</summary>
    private void ToggleRuled()
    {
        if (_board is null) return;
        _board.Ruled = Prefs.Current.Ruled = !_board.Ruled;
        Prefs.Current.Save();
        ScheduleSave();
        MarkFrame();
    }

    // ---------------- Tự nắn hình ----------------

    private void ToggleSnap()
    {
        _engine.SnapEnabled = Prefs.Current.Snap = !Prefs.Current.Snap;
        Prefs.Current.Save();
        ShowToast(L.T(Prefs.Current.Snap ? "snapOn" : "snapOff"), ToastKind.Info, duration: TimeSpan.FromSeconds(4));
    }
}
