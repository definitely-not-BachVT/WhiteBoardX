using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Text;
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
        new("sCylinder", SolidPresets.Cylinder, "", -1, 1.2),
        new("sCone", SolidPresets.Cone, "", -1, 1.3),
        new("sFrustum", SolidPresets.Frustum, "", -1, 0.9),
        new("sSphere", SolidPresets.Sphere, "", -1, 1.2),
    ];

    private const double SolidStep = 15;      // độ, mỗi lần bấm nút / phím mũi tên
    private const double SolidDegPerPx = 0.5; // độ mỗi DIP khi kéo tay nắm
    private const double HandleRadius = 22;   // DIP: vùng chạm 44 × 44
    private Point? _turnFrom;                 // tọa độ màn hình, đang kéo tay nắm xoay
    private (double Yaw, double Pitch) _turnStart;

    private SolidProps? SelectedSolid() =>
        _engine.Objects.FirstOrDefault(o => o.Id == _selectedId) is { } obj ? SolidObject.Read(obj) : null;

    private void OpenSolidMenu(bool animate = false)
    {
        CloseFlyouts();
        var p = new StackPanel();
        p.Children.Add(MenuHeader(L.T("solid")));
        foreach (var preset in SolidPresetList)
            p.Children.Add(MenuItem(SolidIcon(preset), L.T(preset.Key), "", Tok.Ink, () => InsertSolid(preset)));
        _moreMenu.Width = 404; // tên khối dài hơn menu Thêm; RenderMoreMenu trả về 296
        _moreMenu.Child = MenuScroll(p);
        ShowFlyout(_moreMenu, _moreBtn, animate);
        p.Loaded += (_, _) => (p.Children[1] as Control)?.Focus(FocusState.Keyboard);
    }

    /// <summary>Icon thu nhỏ từ chính khối sẽ chèn (góc nhìn mặc định): cạnh thấy nét liền, cạnh khuất nét đứt nhạt.</summary>
    private static FrameworkElement SolidIcon(SolidPreset preset)
    {
        const double size = 36, stroke = 1.5;
        var props = PropsOf(preset);
        var view = SolidObject.View(props);
        var b = view.Bounds();
        double k = (size - 2 * stroke) / Math.Max(b.Width, b.Height);
        string At(double x, double y) => FormattableString.Invariant(
            $"{size / 2 + k * (x - (b.X0 + b.X1) / 2):0.##},{size / 2 + k * (y - (b.Y0 + b.Y1) / 2):0.##}");

        var canvas = new Canvas { Width = size, Height = size, IsHitTestVisible = false };
        foreach (var group in SolidObject.Chains(SolidObject.Outline(props, view)).GroupBy(c => c.Hidden).OrderByDescending(g => g.Key))
        {
            string data = string.Join(" ", group.Select(c => "M" + string.Join(" L", c.Path.Select(i => At(view.Points[i].X, view.Points[i].Y)))));
            var path = Ui.StrokePath(data, group.Key ? Tok.InkSoft : Tok.Ink, group.Key ? 1 : stroke);
            if (group.Key) path.StrokeDashArray = [2, 2.5];
            canvas.Children.Add(path);
        }
        if (preset.Kind == SolidPresets.Sphere) // Outline chỉ có xích đạo; viền cầu là đường tròn
            canvas.Children.Add(new Microsoft.UI.Xaml.Shapes.Ellipse { Width = size - stroke, Height = size - stroke, Stroke = Tok.Ink, StrokeThickness = stroke, Margin = new Thickness(stroke / 2) });
        return canvas;
    }

    private static SolidProps PropsOf(SolidPreset preset) => new()
    {
        Kind = preset.Kind, Base = preset.Base, Foot = preset.Foot, Height = preset.Height,
        Labels = preset.Labels?.ToList() ?? SolidPresets.DefaultLabels(preset.Kind, preset.Base),
        Size = SolidObject.RefSize,
    };

    /// <summary>
    /// Giữa màn đã có object thì dời từng nửa vật ra xung quanh (gần trước, ngang trước dọc) trong phạm vi màn hình.
    /// Kín hết (cửa sổ nhỏ) thì chọn chỗ đè ít nhất; vật lớn hơn cả màn hình thì đặt giữa. Trả về độ dời (0, 0) = giữa.
    /// </summary>
    private (double Dx, double Dy) ClearSpot(Rect2 box, bool avoidInk = false)
    {
        var (tl, br) = (ToBoard(new Point(0, 0), _scale, _offsetX, _offsetY),
            ToBoard(new Point(_overlay.ActualWidth, _overlay.ActualHeight), _scale, _offsetX, _offsetY));
        var view = new Rect2(tl.X, tl.Y, br.X, br.Y);
        double gap = 24 / _scale;
        var taken = Taken(avoidInk).Select(r => r.Inflate(gap / 2)).ToList(); // chừa khe giữa các vật
        var free = (from ky in Enumerable.Range(-2, 5) from kx in Enumerable.Range(-4, 9)
                    orderby Math.Abs(kx) + Math.Abs(ky), Math.Abs(ky), -kx
                    select (dx: kx * (box.Width / 2 + gap), dy: ky * (box.Height / 2 + gap)))
            .Select(o => (o.dx, o.dy, r: new Rect2(box.X0 + o.dx, box.Y0 + o.dy, box.X1 + o.dx, box.Y1 + o.dy)))
            .Where(o => o.r.X0 >= view.X0 && o.r.Y0 >= view.Y0 && o.r.X1 <= view.X1 && o.r.Y1 <= view.Y1)
            .Select(o => (o.dx, o.dy, overlap: taken.Sum(t => Overlap(t, o.r))))
            .DefaultIfEmpty() // không ô nào lọt màn hình (vật lớn hơn màn): MinBy trên rỗng sẽ ném lỗi
            .MinBy(o => o.overlap); // MinBy giữ chỗ đầu tiên khi bằng nhau: thứ tự gần trước vẫn đúng
        return (free.dx, free.dy); // không ô nào lọt màn hình → (0, 0) = giữa
    }

    /// <summary>Khung các vật đang chiếm chỗ; ảnh khoá làm nền không tính.</summary>
    private IEnumerable<Rect2> Taken(bool withInk) =>
        _engine.Objects.Where(o => !BoardObjects.IsBackground(o)).Select(BoardObjects.Bounds).OfType<Rect2>()
            .Concat(withInk ? _engine.Strokes.Where(s => s.Tool != InkTool.Eraser && s.Points.Count > 0).Select(Rect2.Of) : []);

    private void InsertSolid(SolidPreset preset)
    {
        var center = ToBoard(new Point(_overlay.ActualWidth / 2, _overlay.ActualHeight / 2), _scale, _offsetX, _offsetY);
        var props = PropsOf(preset);
        (props.X, props.Y) = (center.X, center.Y);
        props.Size = Math.Clamp(SolidObject.RefSize / _scale, 10, 2000); // cạnh AB khoảng 140 DIP trên màn, nét như ở 100%
        var box = SolidObject.Bounds(props);
        var (dx, dy) = ClearSpot(box);
        (props.X, props.Y) = (props.X + dx, props.Y + dy);
        var id = Guid.NewGuid().ToString("n");
        if (!_engine.AddObject(SolidObject.Create(id, props))) return;
        ClearPick();
        _selectedId = id;
        if (_mode == Mode.Select) _pick = HitAt(new Point(props.X, props.Y));
        ScheduleSave();
        MarkFrame();
    }

    private static double Overlap(Rect2 a, Rect2 b) =>
        Math.Max(0, Math.Min(a.X1, b.X1) - Math.Max(a.X0, b.X0)) * Math.Max(0, Math.Min(a.Y1, b.Y1) - Math.Max(a.Y0, b.Y0));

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
        var tag = string.Join('|', "solid", _selectedId, L.Vi, p.Yaw, p.Pitch, p.Points.Count, p.Segments.Count, p.Sections.Count);
        bool changed = _objectBar.Tag as string != tag;
        if (changed)
        {
            _objectBar.Tag = tag;
            var delete = CardButton(L.T("deleteObj"), DeleteSelected, tip: L.T("deleteObj") + " · Del");
            var turn = Row(CardButton("←", () => RotateSelected(-SolidStep, 0), tip: L.T("solidLeft") + " · ←"),
                CardButton("→", () => RotateSelected(SolidStep, 0), tip: L.T("solidRight") + " · →"),
                CardButton("↑", () => RotateSelected(0, -SolidStep), tip: L.T("solidUp") + " · ↑"),
                CardButton("↓", () => RotateSelected(0, SolidStep), tip: L.T("solidDown") + " · ↓"),
                CardButton(L.T("solidResetBtn"), ResetSolidView, tip: L.T("solidReset")));
            var rows = new StackPanel { Spacing = 8, Children = { turn } };
            if (SolidPresets.IsCurved(p.Kind)) turn.Children.Add(delete); // chưa dựng điểm/thiết diện trên khối tròn xoay
            else
                rows.Children.Add(Row(
                    CardButton(L.T("solidPointBtn"), () => OpenSolidForm(SolidForm.Point), tip: L.T("solidPointTitle")),
                    CardButton(L.T("solidSegmentBtn"), () => OpenSolidForm(SolidForm.Segment), tip: L.T("solidSegmentTitle")),
                    CardButton(L.T("solidSectionBtn"), () => OpenSolidForm(SolidForm.Section), tip: L.T("solidSectionTitle")),
                    delete));
            _objectBar.Child = rows;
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
        if (SolidPresets.IsCurved(p.Kind)) return L.T("solid_" + p.Kind, [.. l]) + ". " + L.T("solidCurvedHidden") + ".";
        int n = SolidPresets.Bases[p.Base].Length;
        bool pyramid = p.Kind == SolidPresets.Pyramid;
        string name = pyramid
            ? l[0] + "." + string.Concat(l.Skip(1))
            : string.Concat(l.Take(n)) + "." + string.Concat(l.Skip(n));
        var parts = new List<string> { L.T(pyramid ? "solidPyramid" : "solidPrism", name, L.T("base_" + p.Base)) };
        if (pyramid) parts.Add(p.Foot < 0 ? L.T("solidFootCenter", l[0]) : L.T("solidFootVertex", l[0], l[1 + p.Foot]));
        var hidden = SolidObject.View(p).Edges.Where(e => e.Hidden).Select(e => l[e.A] + l[e.B]).ToList();
        parts.Add(hidden.Count > 0 ? L.T("solidHidden", string.Join(", ", hidden)) : L.T("solidNoHidden"));
        var all = SolidObject.AllLabels(p);
        foreach (var q in p.Points)
            parts.Add(L.T("solidPointDesc", q.Label, all[q.A], all[q.B], RatioText(q.T)));
        if (p.Segments.Count > 0) parts.Add(L.T("solidSegmentsDesc", string.Join(", ", p.Segments.Select(s => all[s[0]] + all[s[1]]))));
        var cuts = SolidObject.Extras(p, SolidObject.View(p)).Sections;
        for (int i = 0; i < cuts.Count; i++)
        {
            string through = string.Join(", ", p.Sections[i].Select(k => all[k]));
            parts.Add(cuts[i] is { } cut ? L.T("solidSectionDesc", through, PolygonName(cut.Points.Count)) : L.T("solidSectionNone", through));
        }
        return string.Join(". ", parts) + ".";
    }

    private static string PolygonName(int n) => n is >= 3 and <= 6 ? L.T("poly" + n) : L.T("polyN", n);

    // ---------------- Dựng điểm, đoạn, thiết diện ----------------

    private enum SolidForm { Point, Segment, Section }

    private static readonly (string Text, double T)[] Ratios = [("1/2", 0.5), ("1/3", 1.0 / 3), ("2/3", 2.0 / 3), ("1/4", 0.25), ("3/4", 0.75)];

    private static string RatioText(double t) =>
        Ratios.FirstOrDefault(r => Math.Abs(r.T - t) < 1e-9).Text ?? t.ToString("0.###", System.Globalization.CultureInfo.CurrentCulture);

    private static string NextLabel(List<string> used) =>
        "MNPQRIJKEFGHOTUV".Select(c => c.ToString()).FirstOrDefault(c => !used.Contains(c)) ?? "X" + used.Count;

    /// <summary>Thẻ dựng hình cạnh khối: ô chọn điểm theo tên (có nhãn nhìn thấy), Enter để thêm, Esc để đóng.</summary>
    private void OpenSolidForm(SolidForm form)
    {
        if (_selectedId is not { } id || SelectedSolid() is not { } p) return;
        var labels = SolidObject.AllLabels(p);
        ComboBox Pick(int index) => new() { ItemsSource = labels, SelectedIndex = Math.Min(index, labels.Count - 1), MinWidth = 76 };
        StackPanel Field(string label, Control c)
        {
            AutomationProperties.SetName(c, label);
            return new StackPanel { Spacing = 4, Children = { Ui.Text(label, 13, Tok.InkSoft), c } };
        }
        var name = new TextBox { Text = NextLabel(labels), Width = 64, MaxLength = 4 };
        var ratio = new ComboBox { ItemsSource = Ratios.Select(r => r.Text).ToList(), SelectedIndex = 0, MinWidth = 76 };
        var picks = Enumerable.Range(0, form == SolidForm.Section ? 3 : 2).Select(i => Pick(i)).ToList();
        var fields = form switch
        {
            SolidForm.Point => Row(Field(L.T("fName"), name), Field(L.T("fFrom"), picks[0]), Field(L.T("fTo"), picks[1]),
                Field(L.T("fRatio"), ratio)),
            SolidForm.Segment => Row(Field(L.T("fFrom"), picks[0]), Field(L.T("fTo"), picks[1])),
            _ => Row(picks.Select((c, i) => (UIElement)Field(L.T("fPoint", i + 1), c)).ToArray()),
        };
        var error = InlineError();
        void Fail(string key) => ShowInlineError(error, L.T(key), Tok.Danger);
        void Clear() => ShowInlineError(error, null, Tok.Danger); // sửa ô là lỗi cũ không còn đúng
        name.TextChanged += (_, _) => Clear();
        foreach (var c in picks.Append(ratio)) c.SelectionChanged += (_, _) => Clear();
        void Submit()
        {
            var ids = picks.Select(c => c.SelectedIndex).ToArray();
            if (ids.Distinct().Count() != ids.Length) { Fail("solidErrSame"); return; }
            switch (form)
            {
                case SolidForm.Point:
                    var label = name.Text.Trim();
                    if (label.Length == 0 || labels.Contains(label)) { Fail("solidErrName"); return; }
                    if (p.Points.Count >= SolidObject.MaxPoints) { Fail("solidErrFull"); return; }
                    p.Points.Add(new SolidPoint { Label = label, A = ids[0], B = ids[1], T = Ratios[Math.Max(0, ratio.SelectedIndex)].T });
                    break;
                case SolidForm.Segment:
                    if (p.Segments.Count >= SolidObject.MaxSegments) { Fail("solidErrFull"); return; }
                    p.Segments.Add(ids);
                    break;
                default:
                    var all = SolidConstruct.AllPoints(SolidObject.Model(p), p.Points);
                    if (SolidConstruct.Section(SolidObject.Model(p), all[ids[0]], all[ids[1]], all[ids[2]]) is null)
                    { Fail("solidErrSection"); return; }
                    if (p.Sections.Count >= SolidObject.MaxSections) { Fail("solidErrFull"); return; }
                    p.Sections.Add(ids);
                    break;
            }
            CloseEditor();
            if (_engine.UpdateObject(SolidObject.Create(id, p))) ScheduleSave();
            MarkFrame();
        }
        string title = L.T(form switch { SolidForm.Point => "solidPointTitle", SolidForm.Segment => "solidSegmentTitle", _ => "solidSectionTitle" });
        var card = new StackPanel
        {
            Spacing = 12,
            Children =
            {
                Ui.Text(title, 13, Tok.InkSoft, FontWeights.SemiBold),
                fields,
                error,
                Row(CardButton(L.T("add") + "  ↵", Submit, primary: true, tip: L.T("add") + " · Enter"),
                    CardButton(L.T("cancel"), CloseEditor, tip: L.T("cancel") + " · Esc")),
            },
        };
        card.KeyDown += (_, e) =>
        {
            if (e.Key != Windows.System.VirtualKey.Enter) return;
            e.Handled = true;
            Submit();
        };
        AutomationProperties.SetName(card, title);
        _editorSave = null;
        _editorAnchor = SolidObject.Bounds(p);
        _editor.Child = card;
        _editor.Visibility = Visibility.Visible;
        _aiCard.Visibility = _objectBar.Visibility = Visibility.Collapsed;
        card.Loaded += (_, _) => ((Control)(form == SolidForm.Point ? name : picks[0])).Focus(FocusState.Programmatic);
        PositionAiLayer();
    }
}
