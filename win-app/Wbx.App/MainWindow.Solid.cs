using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using WbxEngine.Board;
using WbxEngine.Ink;
using WbxEngine.Solid;

namespace Wbx.App;

/// <summary>
/// Khối 3D (phím K, Thêm › Khối 3D): chèn khối có sẵn vào giữa khung nhìn, xoay bằng tay nắm góc dưới-phải,
/// nút trên thanh nổi hoặc phím mũi tên (mỗi lần 15°), nút Góc SGK. Select (V) di chuyển như công thức.
/// </summary>
public sealed partial class MainWindow
{
    private sealed record SolidPreset(string Key, string Kind, string Base, int Foot, double Height, string[]? Labels = null);

    private static readonly SolidPreset[] SolidPresetList =
    [
        new("sPyrTri", SolidPresets.Pyramid, "triangle", -1, 1.2),
        new("sPyrTriSa", SolidPresets.Pyramid, "rightTriangle", 0, 1.2),
        new("sPyrTriReg", SolidPresets.Pyramid, "equilateral", -1, 1.2),
        new("sTetraReg", SolidPresets.Pyramid, "equilateral", -1, Math.Sqrt(2.0 / 3), ["D", "A", "B", "C"]),
        new("sTetraRight", SolidPresets.Pyramid, "rightTriangle", 1, 1, ["C", "A", "O", "B"]),
        new("sPyrSqReg", SolidPresets.Pyramid, "square", -1, 1.2),
        new("sPyrSqSa", SolidPresets.Pyramid, "square", 0, 1.2),
        new("sPyrRectSa", SolidPresets.Pyramid, "rectangle", 0, 1.2),
        new("sPyrRhombus", SolidPresets.Pyramid, "rhombus", -1, 1.2),
        new("sPyrTrapSa", SolidPresets.Pyramid, "trapezoid", 0, 1.2),
        new("sPrismTriReg", SolidPresets.Prism, "equilateral", -1, 1.3),
        new("sPrismTri", SolidPresets.Prism, "triangle", -1, 1.3),
        new("sCube", SolidPresets.Prism, "square", -1, 1),
        new("sBox", SolidPresets.Prism, "rectangle", -1, 0.9),
    ];

    private const double SolidStep = 15;      // độ, mỗi lần bấm nút / phím mũi tên
    private const double SolidDegPerPx = 0.5; // độ mỗi DIP khi kéo tay nắm
    private const double HandleRadius = 22;   // DIP: vùng chạm 44 × 44
    private Point? _turnFrom;                 // tọa độ màn hình, đang kéo tay nắm xoay
    private (double Yaw, double Pitch) _turnStart;

    private SolidProps? SelectedSolid() =>
        _engine.Objects.FirstOrDefault(o => o.Id == _selectedId) is { } obj ? SolidObject.Read(obj) : null;

    private void OpenSolidMenu()
    {
        CloseFlyouts();
        var p = new StackPanel();
        p.Children.Add(MenuHeader(L.T("solid")));
        foreach (var preset in SolidPresetList)
            p.Children.Add(MenuItem(Ico.Solid3D, L.T(preset.Key), "", Tok.Ink, () => InsertSolid(preset)));
        _moreMenu.Width = 380; // tên khối dài hơn menu Thêm; RenderMoreMenu trả về 288
        _moreMenu.Child = new ScrollViewer { Content = p, MaxHeight = Math.Max(200, _overlay.ActualHeight - 120) };
        _moreMenu.Visibility = Visibility.Visible;
        _moreBtn.Background = Tok.ChromeHi;
        WakeToolbar();
        p.Loaded += (_, _) => (p.Children[1] as Control)?.Focus(FocusState.Keyboard);
    }

    private void InsertSolid(SolidPreset preset)
    {
        var center = ToBoard(new Point(_overlay.ActualWidth / 2, _overlay.ActualHeight / 2), _scale, _offsetX, _offsetY);
        var props = new SolidProps
        {
            Kind = preset.Kind, Base = preset.Base, Foot = preset.Foot, Height = preset.Height,
            Labels = preset.Labels?.ToList() ?? SolidPresets.DefaultLabels(preset.Kind, preset.Base),
            X = center.X, Y = center.Y, Size = Math.Clamp(140 / _scale, 10, 2000), // cạnh AB khoảng 140 DIP trên màn
        };
        var id = Guid.NewGuid().ToString("n");
        if (!_engine.AddObject(SolidObject.Create(id, props))) return;
        ClearPick();
        _selectedId = id;
        if (_mode == Mode.Select) _pick = HitAt(center);
        ScheduleSave();
        MarkFrame();
    }

    private void RotateSelected(double dYaw, double dPitch) => UpdateSelectedSolid(p => SolidObject.Rotated(p, dYaw, dPitch));

    private void ResetSolidView() => UpdateSelectedSolid(p =>
    {
        (p.Yaw, p.Pitch) = (SolidView.DefaultYaw, SolidView.DefaultPitch);
        return p;
    });

    private void UpdateSelectedSolid(Func<SolidProps, SolidProps> change)
    {
        if (_selectedId is not { } id || SelectedSolid() is not { } p) return;
        if (_engine.UpdateObject(SolidObject.Create(id, change(p)))) ScheduleSave();
        if (_pick is not null) _pick = HitAt(new Point(p.X, p.Y)); // khung chọn theo hình mới
        MarkFrame();
    }

    // ---------------- Tay nắm xoay ----------------

    private Point? HandleCenter() =>
        _dragInk is null && SelectedSolid() is { } p && ToScreen(SolidObject.Bounds(p)) is var r
            ? new Point(r.Right, r.Bottom) : null;

    private bool StartSolidTurn(Point screen, Pointer pointer)
    {
        if (HandleCenter() is not { } c || SelectedSolid() is not { } p) return false;
        double dx = screen.X - c.X, dy = screen.Y - c.Y;
        if (dx * dx + dy * dy > HandleRadius * HandleRadius) return false;
        (_turnFrom, _turnStart) = (screen, (p.Yaw, p.Pitch));
        _overlay.CapturePointer(pointer);
        return true;
    }

    private void MoveSolidTurn(Point screen)
    {
        if (_turnFrom is not { } from || _selectedId is not { } id) return;
        var turned = SolidObject.Rotated(new SolidProps { Yaw = _turnStart.Yaw, Pitch = _turnStart.Pitch },
            (screen.X - from.X) * SolidDegPerPx, (screen.Y - from.Y) * SolidDegPerPx);
        SolidRenderer.Preview[id] = (turned.Yaw, turned.Pitch);
        _committed.Invalidate();
    }

    /// <summary>Thả tay: ghi góc mới một lần (một bước hoàn tác).</summary>
    private void EndSolidTurn(bool commit)
    {
        if (_turnFrom is null) return;
        _turnFrom = null;
        if (_selectedId is { } id && SolidRenderer.Preview.Remove(id, out var turn) && commit)
            UpdateSelectedSolid(p => { (p.Yaw, p.Pitch) = turn; return p; });
        MarkFrame();
    }

    private void DrawSolidHandle(CanvasDrawingSession s)
    {
        if (HandleCenter() is not { } c) return;
        s.Transform = Matrix3x2.Identity;
        var v = new Vector2((float)c.X, (float)c.Y);
        var white = Tok.C(0xFFFFFFFF);
        s.FillCircle(v, 16, Tok.C(0xFF1D5BD6));
        s.DrawCircle(v, 16, white, 2);
        using var arc = new CanvasPathBuilder(s); // mũi tên vòng 270°
        arc.BeginFigure(v + new Vector2(7, 0));
        arc.AddArc(v, 7, 7, 0, 4.7f);
        arc.EndFigure(CanvasFigureLoop.Open);
        using var geo = CanvasGeometry.CreatePath(arc);
        s.DrawGeometry(geo, white, 2);
        s.DrawLine(v + new Vector2(7, 0), v + new Vector2(10, -4), white, 2);
        s.DrawLine(v + new Vector2(7, 0), v + new Vector2(3.5f, -3.5f), white, 2);
    }

    // ---------------- Thanh nổi, trình đọc màn hình ----------------

    private void RenderSolidBar(SolidProps p)
    {
        var tag = string.Join('|', "solid", _selectedId, L.Vi, p.Yaw, p.Pitch);
        bool changed = _objectBar.Tag as string != tag;
        if (changed)
        {
            _objectBar.Tag = tag;
            _objectBar.Child = Row(
                CardButton("←", () => RotateSelected(-SolidStep, 0), tip: L.T("solidLeft") + " · ←"),
                CardButton("→", () => RotateSelected(SolidStep, 0), tip: L.T("solidRight") + " · →"),
                CardButton("↑", () => RotateSelected(0, -SolidStep), tip: L.T("solidUp") + " · ↑"),
                CardButton("↓", () => RotateSelected(0, SolidStep), tip: L.T("solidDown") + " · ↓"),
                CardButton(L.T("solidResetBtn"), ResetSolidView, tip: L.T("solidReset")),
                CardButton(L.T("deleteObj"), DeleteSelected, tip: L.T("deleteObj") + " · Del"));
            AutomationProperties.SetName(_objectBar, DescribeSolid(p));
        }
        _objectBar.Visibility = Visibility.Visible;
        if (changed && FrameworkElementAutomationPeer.FromElement(_objectBar) is { } peer)
            peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    /// <summary>Hình vẽ không đọc được: tên khối, đáy, chân đường cao và các cạnh khuất ở góc nhìn hiện tại.</summary>
    private static string DescribeSolid(SolidProps p)
    {
        var l = p.Labels;
        int n = SolidPresets.Bases[p.Base].Length;
        bool pyramid = p.Kind == SolidPresets.Pyramid;
        string name = pyramid
            ? l[0] + "." + string.Concat(l.Skip(1))
            : string.Concat(l.Take(n)) + "." + string.Concat(l.Skip(n));
        var parts = new List<string> { L.T(pyramid ? "solidPyramid" : "solidPrism", name, L.T("base_" + p.Base)) };
        if (pyramid) parts.Add(p.Foot < 0 ? L.T("solidFootCenter", l[0]) : L.T("solidFootVertex", l[0], l[1 + p.Foot]));
        var hidden = SolidObject.View(p).Edges.Where(e => e.Hidden).Select(e => l[e.A] + l[e.B]).ToList();
        parts.Add(hidden.Count > 0 ? L.T("solidHidden", string.Join(", ", hidden)) : L.T("solidNoHidden"));
        return string.Join(". ", parts) + ".";
    }
}
