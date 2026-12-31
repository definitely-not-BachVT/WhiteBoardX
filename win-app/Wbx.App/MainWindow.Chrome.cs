using System.Numerics;
using Microsoft.UI.Dispatching;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using WbxEngine.Ink;

namespace Wbx.App;

internal enum SaveState { Editing, Saved, Error, Reloaded }
internal enum ToastKind { None, Ok, Error, Info }

/// <summary>Chrome theo design: topbar sáng, chip lưu, thanh công cụ nổi dưới-giữa, bảng màu/cỡ, menu Thêm, toast.</summary>
public sealed partial class MainWindow
{
    private Grid _root = null!;
    private Grid _topbar = null!;
    private TextBlock _title = null!;
    private Border _chip = null!;
    private Grid _chipIcon = null!;
    private TextBlock _chipText = null!;
    private SaveState _saveState = SaveState.Saved;
    private TextBlock _zoomLabel = null!;
    private readonly List<(Button Btn, bool Vi)> _langButtons = new();

    private Grid _dock = null!;
    private Border _toolbar = null!;
    private readonly Dictionary<(Mode, InkTool), (Button Btn, Border Chip, FrameworkElement Icon)> _tools = new();
    private CanvasHost _canvasHost = null!;
    private Button _styleBtn = null!;
    private Ellipse _styleDot = null!;
    private Button _undoBtn = null!, _redoBtn = null!, _moreBtn = null!, _exitBtn = null!;
    private Border _sepMore = null!;
    private Border _styleFlyout = null!, _moreMenu = null!;
    private DispatcherQueueTimer _idleTimer = null!;
    private bool _toolbarHot;

    private Border _toast = null!;
    private Ellipse _toastDot = null!;
    private TextBlock _toastText = null!;
    private Button _toastAction = null!;
    private Action? _toastHandler;
    private ToastKind _toastKind;
    private DispatcherQueueTimer _toastTimer = null!;

    private readonly List<Action> _relabel = new();

    /// <summary>Gán chuỗi ngay + đăng ký để gán lại khi đổi ngôn ngữ.</summary>
    private void Loc(Action relabel)
    {
        relabel();
        _relabel.Add(relabel);
    }

    private static void Tip(UIElement e, string text)
    {
        ToolTipService.SetToolTip(e, text);
        AutomationProperties.SetName(e, text);
    }

    private UIElement BuildUi()
    {
        // Design: chỉ giao diện sáng trong MVP (máy chiếu). Không khoá → Windows dark mode làm
        // TextBox/tooltip dùng chữ trắng trên nền trắng của sidebar.
        _root = new Grid { Background = Tok.PaperB, RequestedTheme = ElementTheme.Light };
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition());

        _topbar = BuildTopbar();
        _root.Children.Add(_topbar);

        var host = _canvasHost = new CanvasHost { Background = Tok.PaperB };
        Grid.SetRow(host, 1);
        host.Children.Add(_committed);
        host.Children.Add(BuildEmptyHint()); // dưới lớp nét đang vẽ: nét đầu tiên đè lên gợi ý
        host.Children.Add(_overlay);
        host.Children.Add(BuildAiLayer());
        host.SizeChanged += (_, _) => { RenderObjectBar(); PositionAiLayer(); PlaceDock(); };
        host.Children.Add(BuildZoomSlider());
        host.Children.Add(BuildRecordPill());
        host.Children.Add(BuildSidebar());
        host.Children.Add(BuildPageList());
        host.Children.Add(BuildToast()); // trên danh sách trang: nút Hoàn tác xoá trang không bị che
        host.Children.Add(BuildPresentPill());
        host.Children.Add(BuildDock());
        _root.Children.Add(host);

        var modal = BuildShortcutsLayer();
        Grid.SetRowSpan(modal, 2);
        _root.Children.Add(modal);
        return _root;
    }

    // ---------------- Gợi ý bảng trống ----------------

    private StackPanel _emptyHint = null!;

    /// <summary>
    /// Bảng trống: một câu bắt đầu và ba phím dẫn tới tính năng khó tự khám phá (nhận diện, khối 3D, phím tắt).
    /// Không nhận chạm (bút vẽ xuyên qua), ẩn ngay khi bảng có nội dung.
    /// </summary>
    private StackPanel BuildEmptyHint()
    {
        var title = Ui.Text("", 20, Tok.InkSoft);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        var keys = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 20, HorizontalAlignment = HorizontalAlignment.Center };
        _emptyHint = new StackPanel
        {
            Spacing = 16, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false, Children = { title, keys },
        };
        Loc(() =>
        {
            title.Text = L.T("emptyTitle");
            keys.Children.Clear();
            foreach (var (k, t) in new[] { ("R", "emptyRecognize"), ("K", "emptySolid"), ("F1", "emptyHelp") })
                keys.Children.Add(new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 8,
                    Children = { Ui.Kbd(k), Ui.Text(L.T(t), 15, Tok.InkSoft) },
                });
            AutomationProperties.SetName(_emptyHint, $"{L.T("emptyTitle")}. R: {L.T("emptyRecognize")}, K: {L.T("emptySolid")}, F1: {L.T("emptyHelp")}");
        });
        return _emptyHint;
    }

    private void UpdateEmptyHint() =>
        _emptyHint.Visibility = !_presenting && _engine.Strokes.Count == 0 && _engine.Objects.Count == 0
            ? Visibility.Visible : Visibility.Collapsed;

    // ---------------- Thanh trượt zoom (góc dưới-phải) ----------------

    private Slider _zoomSlider = null!;
    private Border _zoomBox = null!;
    private TextBlock _zoomSliderLabel = null!;
    private bool _syncingSlider;

    /// <summary>Thang log2: 10% … 800% (khớp clamp của ZoomAt), 100% ở giữa-phải; zoom quanh tâm canvas.</summary>
    private Border BuildZoomSlider()
    {
        _zoomSlider = new Slider
        {
            Width = 140, Minimum = Math.Log2(0.1), Maximum = Math.Log2(8), StepFrequency = 0.01,
            IsThumbToolTipEnabled = false, VerticalAlignment = VerticalAlignment.Center,
        };
        _zoomSlider.ValueChanged += (_, e) =>
        {
            if (!_syncingSlider) ZoomBy(Math.Pow(2, e.NewValue) / _scale);
        };
        _zoomSliderLabel = new TextBlock
        {
            Width = 44, FontSize = 12, FontFamily = Tok.Mono, Foreground = Tok.InkSoft,
            TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
        };
        Loc(() => AutomationProperties.SetName(_zoomSlider, L.T("zoom")));
        var box = _zoomBox = new Border
        {
            Background = Tok.Surface, BorderBrush = Tok.LinePaper, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 0, 12, 0), Height = 40,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 16, 16),
            Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _zoomSlider, _zoomSliderLabel } },
        };
        Ui.Elevate(box, 8);
        return box;
    }

    // ---------------- Topbar ----------------

    private Grid BuildTopbar()
    {
        var bar = new Grid
        {
            Height = 52,
            Background = Tok.Surface,
            BorderBrush = Tok.LinePaper,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(20, 0, 8, 0),
            ColumnSpacing = 12,
        };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition());
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _title = Ui.Text("", 18, Tok.Ink, FontWeights.SemiBold);
        _title.TextTrimming = TextTrimming.CharacterEllipsis;
        _title.TextWrapping = TextWrapping.NoWrap;
        bar.Children.Add(_title);

        _chipIcon = new Grid { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center };
        _chipText = Ui.Text("", 13, Tok.Ink);
        _chip = new Border
        {
            Height = 28,
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(10, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { _chipIcon, _chipText } },
        };
        AutomationProperties.SetLiveSetting(_chip, AutomationLiveSetting.Polite);
        Grid.SetColumn(_chip, 1);
        bar.Children.Add(_chip);

        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(right, 3);

        _zoomLabel = new TextBlock
        {
            Width = 52, FontSize = 14, FontFamily = Tok.Mono, Foreground = Tok.Ink,
            TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        var zoomOut = Ui.Btn(Ui.Text("−", 18, Tok.Ink), 44, 44, 9, Tok.Transparent, Tok.Subtle, Tok.Ink);
        var zoomIn = Ui.Btn(Ui.Text("+", 18, Tok.Ink), 44, 44, 9, Tok.Transparent, Tok.Subtle, Tok.Ink);
        zoomOut.Click += (_, _) => ZoomBy(1 / 1.25);
        zoomIn.Click += (_, _) => ZoomBy(1.25);
        Loc(() => { Tip(zoomOut, L.T("zoomOut")); Tip(zoomIn, L.T("zoomIn")); });
        right.Children.Add(BuildPageNav());
        right.Children.Add(new Border
        {
            BorderBrush = Tok.LinePaper, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { zoomOut, _zoomLabel, zoomIn } },
        });

        var fit = Ui.Btn(Ui.Icon(Ico.Fit, 22, Tok.Ink), 44, 44, 10, Tok.Transparent, Tok.Subtle, Tok.Ink);
        fit.Click += (_, _) => ViewFit();
        Loc(() => Tip(fit, L.T("fitTip")));
        right.Children.Add(fit);

        var lang = LangGroup(44, 44); // 44 = cỡ chạm tối thiểu, cả với ngón tay trên màn tương tác
        lang.Margin = new Thickness(4, 0, 0, 0);
        Loc(() => AutomationProperties.SetName(lang, L.T("lang")));
        right.Children.Add(lang);
        bar.Children.Add(right);

        // Cửa sổ hẹp (màn hình phóng 125–150%): ẩn nút có lối khác — ngôn ngữ (F1), vừa khung (Shift+1), thêm trang (menu Thêm).
        // Tên bảng dài: cắt "…" thay vì đẩy cụm nút bên phải ra ngoài.
        void Arrange()
        {
            lang.Visibility = bar.ActualWidth >= 760 ? Visibility.Visible : Visibility.Collapsed;
            fit.Visibility = _addPage.Visibility = bar.ActualWidth >= 620 ? Visibility.Visible : Visibility.Collapsed;
            _title.MaxWidth = Math.Max(40, bar.ActualWidth - 28 - _chip.ActualWidth - 24 - right.ActualWidth - 24);
        }
        bar.SizeChanged += (_, _) => Arrange();
        right.SizeChanged += (_, _) => Arrange();
        return bar;
    }

    /// <summary>Nút chuyển VI / EN dạng segmented (topbar + modal phím tắt).</summary>
    private Border LangGroup(double h, double minW)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var vi in new[] { true, false })
        {
            var b = Ui.Btn(Ui.Text(vi ? "VI" : "EN", 13, Tok.Ink), 0, h, 8, Tok.Transparent, Tok.Surface, Tok.Ink);
            b.MinWidth = minW;
            b.Click += (_, _) => SetLanguage(vi);
            AutomationProperties.SetName(b, vi ? "Tiếng Việt" : "English");
            _langButtons.Add((b, vi));
            panel.Children.Add(b);
        }
        var group = new Border
        {
            Background = Tok.Subtle, CornerRadius = new CornerRadius(10), Padding = new Thickness(3),
            VerticalAlignment = VerticalAlignment.Center, Child = panel,
        };
        AutomationProperties.SetName(group, L.T("lang"));
        UpdateLangButtons();
        return group;
    }

    private void UpdateLangButtons()
    {
        foreach (var (b, vi) in _langButtons)
        {
            bool on = vi == L.Vi;
            b.Background = on ? Tok.Surface : Tok.Transparent;
            var t = (TextBlock)b.Content;
            t.FontWeight = FontWeights.SemiBold; // đang chọn: nền trắng + chữ đậm màu, không cần thêm Bold
            t.Foreground = on ? Tok.Ink : Tok.InkSoft;
            AutomationProperties.SetItemStatus(b, on ? L.T("selected") : "");
        }
    }

    private void SetLanguage(bool vi)
    {
        if (vi == L.Vi) return;
        L.Set(vi);
        foreach (var relabel in _relabel) relabel();
        UpdateLangButtons();
        SetSaveState(_saveState);
        SetTool(_tool);
        RenderAiCard();
        RenderObjectBar();
        if (_styleFlyout.Visibility == Visibility.Visible) RenderStyleFlyout();
        if (_moreMenu.Visibility == Visibility.Visible) RenderMoreMenu();
        if (_pagesFlyout.Visibility == Visibility.Visible) RenderPageList();
        if (_sidebar.Visibility == Visibility.Visible) RenderBoardList();
        if (_modalLayer.Visibility == Visibility.Visible) RenderShortcuts();
    }

    private void SetSaveState(SaveState state)
    {
        _saveState = state;
        var (bg, fg, key) = state switch
        {
            SaveState.Editing => (Tok.Subtle, Tok.Ink, "editing"),
            SaveState.Error => (Tok.DangerSoft, Tok.Danger, "saveErrChip"),
            SaveState.Reloaded => (Tok.InfoSoft, Tok.Accent, "reloadedChip"),
            _ => (Tok.OkSoft, Tok.Ok, "saved"),
        };
        _chip.Background = bg;
        _chipText.Text = L.T(key);
        _chipText.Foreground = fg;
        _chipText.FontWeight = state == SaveState.Editing ? FontWeights.Normal : FontWeights.SemiBold;

        _chipIcon.Children.Clear();
        _chipIcon.Children.Add(state switch
        {
            SaveState.Saved => Ui.Icon(Ico.Done, 14, Tok.Ok, 2.5),
            SaveState.Reloaded => new Ellipse { Width = 8, Height = 8, Stroke = Tok.Accent, StrokeThickness = 2 },
            SaveState.Editing => new Ellipse { Width = 8, Height = 8, Fill = Tok.Warn },
            _ => new Ellipse { Width = 8, Height = 8, Fill = Tok.Danger },
        });
    }

    // ---------------- Thanh công cụ nổi ----------------

    private Grid BuildDock()
    {
        _dock = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 24),
        };
        Anim.AllowSlide(_dock);
        // Cao hết cỡ (không nền nên không chặn bút): nếu co theo bảng nổi thì bảng đang mờ đi bị kéo xuống đáy.
        _dock.RowDefinitions.Add(new RowDefinition());
        _dock.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        foreach (var (mode, tool, icon, key) in new[] {
            (Mode.Select, default(InkTool), Ico.Select, "select"), (Mode.Hand, default(InkTool), Ico.Hand, "hand"),
            (Mode.Laser, default(InkTool), Ico.Laser, "laser"),
            (Mode.Draw, InkTool.Pen, Ico.Pen, "pen"), (Mode.Draw, InkTool.Highlighter, Ico.Highlighter, "highlighter"),
            (Mode.Draw, InkTool.Eraser, Ico.Eraser, "eraser") })
        {
            if (mode == Mode.Draw && tool == InkTool.Pen) bar.Children.Add(Ui.Separator()); // chọn/di chuyển | vẽ
            var chip = new Border { Width = 44, Height = 44, CornerRadius = new CornerRadius(22), CenterPoint = new Vector3(22, 22, 0) };
            var ic = Ui.Icon(icon, 24, Tok.ChromeText);
            chip.Child = ic;
            var b = ChromeButton(chip);
            b.Click += (_, _) => { if (mode == Mode.Draw) SetTool(tool, animate: true); else SetMode(mode, animate: true); };
            Loc(() => Tip(b, L.T(key)));
            _tools[(mode, tool)] = (b, chip, ic);
            bar.Children.Add(b);
        }
        bar.Children.Add(Ui.Separator());

        _styleDot = new Ellipse();
        _styleBtn = ChromeButton(new Border
        {
            Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Background = Tok.Surface,
            Child = _styleDot,
        });
        _styleBtn.Click += (_, _) => ToggleStyleFlyout(animate: true);
        bar.Children.Add(_styleBtn);
        bar.Children.Add(Ui.Separator());

        _undoBtn = ChromeButton(Ui.Icon(Ico.Undo, 24, Tok.ChromeText));
        _redoBtn = ChromeButton(Ui.Icon(Ico.Redo, 24, Tok.ChromeText));
        _undoBtn.Click += (_, _) => Undo();
        _redoBtn.Click += (_, _) => Redo();
        Loc(() => { Tip(_undoBtn, L.T("undo")); Tip(_redoBtn, L.T("redo")); });
        bar.Children.Add(_undoBtn);
        bar.Children.Add(_redoBtn);

        _sepMore = Ui.Separator();
        bar.Children.Add(_sepMore);
        _moreBtn = ChromeButton(Ui.Icon(Ico.More, 24, Tok.ChromeText));
        _moreBtn.Click += (_, _) => ToggleMoreMenu();
        Loc(() => Tip(_moreBtn, L.T("more")));
        bar.Children.Add(_moreBtn);

        // Chỉ hiện khi trình chiếu (design P0 #7).
        bar.Children.Add(_presentNav);
        _exitBtn = ChromeButton(Ui.Icon(Ico.ExitFullscreen, 24, Tok.ChromeText));
        _exitBtn.Visibility = Visibility.Collapsed;
        _exitBtn.Click += (_, _) => TogglePresentation();
        Loc(() => Tip(_exitBtn, L.T("exitPresent")));
        bar.Children.Add(_exitBtn);

        _toolbar = new Border
        {
            Background = Tok.Chrome,
            BorderBrush = Tok.ChromeLine, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(26),
            Padding = new Thickness(4),
            Child = bar,
        };
        Loc(() => AutomationProperties.SetName(_toolbar, L.T("toolbar")));
        Ui.Elevate(_toolbar, 16);
        Grid.SetRow(_toolbar, 1);
        _dock.Children.Add(_toolbar);

        _styleFlyout = Flyout(248);
        _styleFlyout.HorizontalAlignment = HorizontalAlignment.Left;
        _dock.Children.Add(_styleFlyout);
        _moreMenu = Flyout(296);
        _moreMenu.HorizontalAlignment = HorizontalAlignment.Right;
        _moreMenu.Padding = new Thickness(12, 8, 0, 8); // lề phải nằm trong MenuScroll
        _dock.Children.Add(_moreMenu);

        // Tự mờ khi rảnh: 5 s rồi mờ 300 ms về 40% (15% gần như mất trên máy chiếu); hiện lại khi trỏ vào / dùng phím.
        _idleTimer = Timer(TimeSpan.FromSeconds(5), SleepToolbar);
        _dock.PointerEntered += (_, _) => { _toolbarHot = true; WakeToolbar(); };
        _dock.PointerExited += (_, _) => { _toolbarHot = false; WakeToolbar(); };
        _toolbar.GotFocus += (_, _) => WakeToolbar();
        return _dock;
    }

    private static Button ChromeButton(UIElement content)
    {
        var b = Ui.Btn(content, 44, 44, 22, Tok.Transparent, Tok.ChromeHi, Tok.ChromeText);
        b.FocusVisualPrimaryBrush = Tok.FocusOnChrome;
        Anim.PressScale(b, 44);
        return b;
    }

    private static Border Flyout(double width)
    {
        var f = new Border
        {
            Width = width,
            Background = Tok.Surface,
            BorderBrush = Tok.LinePaper, BorderThickness = new Thickness(1), // máy chiếu làm nhạt bóng đổ: viền giữ mép
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(16),
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 12),
            Visibility = Visibility.Collapsed,
            TabFocusNavigation = KeyboardNavigationMode.Cycle,
        };
        Ui.Elevate(f, 16);
        return f;
    }

    private void WakeToolbar()
    {
        _toolbar.OpacityTransition = Anim.On ? new ScalarTransition { Duration = TimeSpan.FromMilliseconds(200) } : null;
        _toolbar.Opacity = 1;
        _idleTimer.Stop();
        if (!_toolbarHot && !FlyoutOpen) _idleTimer.Start();
    }

    private void SleepToolbar()
    {
        if (_toolbarHot || FlyoutOpen) return;
        _toolbar.OpacityTransition = Anim.On ? new ScalarTransition { Duration = TimeSpan.FromMilliseconds(300) } : null;
        _toolbar.Opacity = 0.4;
    }

    private bool FlyoutOpen =>
        _styleFlyout.Visibility == Visibility.Visible || _moreMenu.Visibility == Visibility.Visible || _pagesFlyout.Visibility == Visibility.Visible;

    private void SetTool(InkTool tool, bool animate = false)
    {
        _tool = tool;
        SetMode(Mode.Draw, animate);
    }

    /// <summary>Đổi chế độ con trỏ; chế độ vẽ dùng công cụ <see cref="_tool"/> đang nhớ.</summary>
    private void SetMode(Mode mode, bool animate = false)
    {
        _mode = mode;
        bool left = _explore is not null;
        _explore = null;
        if (mode != Mode.Select && ClearPick() || left) MarkFrame();
        var current = (mode, mode == Mode.Draw ? _tool : default);
        foreach (var (k, (b, chip, icon)) in _tools)
        {
            bool on = k == current;
            chip.BackgroundTransition = animate && Anim.On ? new BrushTransition { Duration = TimeSpan.FromMilliseconds(140) } : null;
            if (animate && on && chip.Background != Tok.Accent) Anim.Grow(chip, 0.85f, 140);
            chip.Background = on ? Tok.Accent : Tok.Transparent;
            Ui.SetIconStroke(icon, on ? Tok.OnAccent : Tok.ChromeText);
            AutomationProperties.SetItemStatus(b, on ? L.T("selected") : "");
        }
        UpdateChromeState();   // cỡ đang chọn đổi theo công cụ
        if (_styleFlyout.Visibility == Visibility.Visible) RenderStyleFlyout();
        WakeToolbar();
        UpdateCursor();
        _overlay.Invalidate(); // vòng con trỏ đổi theo công cụ
    }

    /// <summary>[ ] / Ctrl ± bước qua thang cỡ của công cụ (bút 1 → 48 pt, tẩy 1 → 80 pt), vượt 4 ô của bảng chọn.</summary>
    private void StepWidth(int dir)
    {
        var steps = _tool == InkTool.Eraser ? Tok.EraserSteps : Tok.Steps;
        double width = ToolWidth;
        int i = Array.IndexOf(steps, width);
        if (i < 0) i = Array.FindIndex(steps, s => s > width) - (dir > 0 ? 1 : 0);
        ToolWidth = steps[Math.Clamp(i + dir, 0, steps.Length - 1)];
        UpdateChromeState();
        if (_styleFlyout.Visibility == Visibility.Visible) RenderStyleFlyout();
        WakeToolbar();
    }

    /// <summary>Zoom %, nút hoàn tác/làm lại mờ khi không có gì, chấm màu/cỡ đang chọn.</summary>
    private void UpdateChromeState()
    {
        _zoomLabel.Text = _zoomSliderLabel.Text = $"{_scale * 100:0}%";
        _syncingSlider = true;
        _zoomSlider.Value = Math.Log2(_scale);
        _syncingSlider = false;
        foreach (var (b, can) in new[] { (_undoBtn, _engine.CanUndo), (_redoBtn, _engine.CanRedo) })
        {
            b.IsEnabled = can;
            b.Opacity = can ? 1 : 0.38;
        }
        double d = Math.Clamp(2 + ToolWidth * 2, 6, 20); // cỡ > 8 không làm phình nút
        _styleDot.Width = _styleDot.Height = d;
        _styleDot.Fill = new SolidColorBrush(Ui.ParseHex(_color));
        Tip(_styleBtn, L.T("style", ColorName(_color), ToolWidth));
    }

    private static string ColorName(string hex) =>
        L.T(Tok.Inks.FirstOrDefault(i => i.Hex == hex).Key ?? "cBlack");

    // ---------------- Bảng màu & cỡ nét (M) ----------------

    private void ToggleStyleFlyout(bool animate = false)
    {
        if (_styleFlyout.Visibility == Visibility.Visible) { CloseFlyouts(animate: animate); return; }
        CloseFlyouts();
        RenderStyleFlyout();
        // Canh giữa bảng trên nút màu.
        var x = _styleBtn.TransformToVisual(_dock).TransformPoint(new Point(22, 0)).X;
        _styleFlyout.Margin = new Thickness(Math.Max(0, x - 124), 0, 0, 12);
        ShowFlyout(_styleFlyout, _styleBtn, animate);
    }

    /// <summary>Hiện bảng phía trên thanh công cụ; animate (bấm/chạm, không phải phím tắt): hiện dần và nở từ nút đã mở nó.</summary>
    private void ShowFlyout(Border flyout, Button trigger, bool animate)
    {
        Anim.OnShow(flyout, animate ? 180 : 0);
        flyout.Visibility = Visibility.Visible;
        if (animate)
        {
            flyout.UpdateLayout(); // cần cỡ thật để đặt gốc nở
            var x = trigger.TransformToVisual(flyout).TransformPoint(new Point(trigger.ActualWidth / 2, 0)).X;
            flyout.CenterPoint = new Vector3((float)x, (float)flyout.ActualHeight, 0);
            Anim.Grow(flyout, 0.96f, 180);
        }
        trigger.Background = Tok.ChromeHi;
        WakeToolbar();
    }

    private void RenderStyleFlyout()
    {
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(FlyoutHeader(L.T("inkColor"), "M"));

        var swatches = new Grid { ColumnSpacing = 12, RowSpacing = 12, HorizontalAlignment = HorizontalAlignment.Center };
        for (int c = 0; c < 3; c++) swatches.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (int r = 0; r < 2; r++) swatches.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int i = 0; i < Tok.Inks.Length; i++)
        {
            var (hex, key) = Tok.Inks[i];
            bool on = hex == _color;
            var face = new Grid { Width = 48, Height = 48 };
            face.Children.Add(new Ellipse
            {
                Fill = Tok.Surface, Stroke = on ? Tok.Ink : Tok.LinePaper, StrokeThickness = on ? 3 : 1,
            });
            face.Children.Add(new Ellipse { Width = 36, Height = 36, Fill = new SolidColorBrush(Ui.ParseHex(hex)) });
            if (on) face.Children.Add(Ui.Icon(Ico.Done, 20, Tok.OnAccent, 2.25));
            var b = Ui.Btn(face, 48, 48, 24, Tok.Transparent, Tok.Transparent, Tok.Ink);
            Tip(b, L.T(key));
            AutomationProperties.SetItemStatus(b, on ? L.T("selected") : "");
            b.Click += (_, _) => { _color = hex; UpdateChromeState(); CloseFlyouts(animate: true); RestylePick(color: hex); };
            Grid.SetColumn(b, i % 3);
            Grid.SetRow(b, i / 3);
            swatches.Children.Add(b);
        }
        panel.Children.Add(swatches);
        panel.Children.Add(new Border { Height = 1, Background = Tok.LinePaper });
        bool eraser = _tool == InkTool.Eraser && _pick is not { Picks.Count: > 0 }; // đang chọn nét: bảng này đổi cỡ nét
        double current = eraser ? _eraserWidth : _width;
        var presets = eraser ? Tok.EraserSizes : Tok.Sizes;
        panel.Children.Add(FlyoutHeader(L.T(eraser ? "eraserWidth" : "width"), "[ ]"));

        var sizes = new Grid { ColumnSpacing = 4 };
        for (int i = 0; i < presets.Length; i++)
        {
            sizes.ColumnDefinitions.Add(new ColumnDefinition());
            double pt = presets[i];
            bool on = pt == current;
            // Tẩy: vòng rỗng, cỡ chỉ tượng trưng vì đường kính thật không vừa ô 48.
            double d = eraser ? 8 + i * 5 : 2 + pt * 2;
            var face = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            face.Children.Add(eraser
                ? new Ellipse { Width = d, Height = d, Stroke = Tok.InkSoft, StrokeThickness = 1.5 }
                : new Ellipse { Width = d, Height = d, Fill = new SolidColorBrush(Ui.ParseHex(_color)) });
            face.Children.Add(new TextBlock
            {
                Text = $"{pt} pt", FontSize = 12, FontFamily = Tok.Mono, Foreground = Tok.InkSoft,
                HorizontalAlignment = HorizontalAlignment.Center,
            });
            var chip = new Border
            {
                Height = 48, CornerRadius = new CornerRadius(10), Child = face,
                Background = on ? Tok.AccentSoft : Tok.Subtle,
                BorderBrush = on ? Tok.Accent : Tok.Transparent,
                BorderThickness = new Thickness(on ? 2 : 1),
            };
            var b = Ui.Btn(chip, 0, 48, 10, Tok.Transparent, Tok.Transparent, Tok.Ink);
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
            b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            Tip(b, L.T("sizePt", pt));
            AutomationProperties.SetItemStatus(b, on ? L.T("selected") : "");
            b.Click += (_, _) => { if (eraser) _eraserWidth = pt; else _width = pt; UpdateChromeState(); CloseFlyouts(animate: true); if (!eraser) RestylePick(width: pt); };
            Grid.SetColumn(b, i);
            sizes.Children.Add(b);
        }
        panel.Children.Add(sizes);
        if (Array.IndexOf(presets, current) < 0) // cỡ ngoài 4 ô (từ [ ] / Ctrl ±)
            panel.Children.Add(new TextBlock
            {
                Text = L.T("sizeNow", current), FontSize = 12, Foreground = Tok.InkSoft,
                HorizontalAlignment = HorizontalAlignment.Center,
            });
        _styleFlyout.Child = panel;
    }

    private static Grid FlyoutHeader(string label, string key)
    {
        var g = new Grid();
        g.Children.Add(Ui.Text(label, 13, Tok.Ink, FontWeights.SemiBold));
        var k = Ui.Text(key, 13, Tok.InkSoft, FontWeights.Medium, Tok.Mono);
        k.HorizontalAlignment = HorizontalAlignment.Right;
        g.Children.Add(k);
        return g;
    }

    // ---------------- Menu Thêm ----------------

    private void ToggleMoreMenu()
    {
        if (_moreMenu.Visibility == Visibility.Visible) { CloseFlyouts(animate: true); return; }
        CloseFlyouts();
        RenderMoreMenu();
        ShowFlyout(_moreMenu, _moreBtn, animate: true); // chỉ mở bằng nút ☰
    }

    private void RenderMoreMenu()
    {
        var p = new StackPanel();
        _moreMenu.Width = 296;
        p.Children.Add(MenuItem(Ico.Boards, L.T("boards"), "Ctrl+B", Tok.Ink, () => ToggleSidebar(animate: true)));
        p.Children.Add(MenuItem(Ico.Plus, L.T("newBoardCmd"), "Ctrl+N", Tok.Ink, NewBoard));
        p.Children.Add(MenuItem(Ico.Page, L.T("addPage"), "", Tok.Ink, AddPage));
        p.Children.Add(MenuItem(Ico.Ruled, L.T(_board?.Ruled == true ? "ruledIsOn" : "ruledIsOff"), "", Tok.Ink, ToggleRuled));
        p.Children.Add(MenuItem(Ico.Import, L.T("importPdfCmd"), "", Tok.Ink, ImportPdf));
        p.Children.Add(MenuItem(Ico.Export, L.T("exportCmd"), "Ctrl+E", Tok.Ink, ExportPng));
        p.Children.Add(MenuItem(Ico.Pdf, L.T("exportPdfCmd"), "Ctrl+P", Tok.Ink, ExportPdf));
        p.Children.Add(MenuItem(Ico.Clear, L.T("clearCmd"), "", Tok.Danger, ClearBoard));
        p.Children.Add(MenuItem(Ico.TypeFormula, L.T("typeFormula"), "T", Tok.Ink, TypeFormula));
        p.Children.Add(MenuItem(Ico.Text, L.T("addText"), "X", Tok.Ink, AddText));
        p.Children.Add(MenuItem(Ico.Copy, L.T("copyCmd"), "Ctrl+C", Tok.Ink, CopySelection));
        p.Children.Add(MenuItem(Ico.Duplicate, L.T("duplicateBtn"), "Ctrl+D", Tok.Ink, DuplicateSelection));
        p.Children.Add(MenuItem(Ico.Paste, L.T("pasteCmd"), "Ctrl+V", Tok.Ink, PasteFromClipboard));
        p.Children.Add(MenuHeader(L.T("teaching")));
        p.Children.Add(MenuItem(Ico.Record, L.T(_recorder is null ? "recordStart" : "recordStop"), "", Tok.Ink, ToggleRecording));
        p.Children.Add(MenuItem(Ico.Cover, L.T(Prefs.Current.CoverResults ? "coverIsOn" : "coverIsOff"), "D", Tok.Ink, ToggleCover));
        p.Children.Add(MenuItem(Ico.Snap, L.T(Prefs.Current.Snap ? "snapIsOn" : "snapIsOff"), "N", Tok.Ink, ToggleSnap));
        p.Children.Add(MenuHeader("AI"));
        p.Children.Add(MenuItem(Ico.Recognize, L.T("recognize"), "R", Tok.Ink, ToggleRecognize));
        p.Children.Add(MenuItem(Ico.Solve, L.T("solve"), "S", Tok.Ink, SolveSelected));
        p.Children.Add(MenuItem(Ico.Solve, L.T("steps"), "Shift+S", Tok.Ink, StepsSelected));
        p.Children.Add(MenuItem(Ico.Graph, L.T("graph"), "G", Tok.Ink, GraphSelected));
        p.Children.Add(MenuItem(Ico.Table, L.T("tableMenu"), "B", Tok.Ink, TableSelected));
        p.Children.Add(MenuItem(Ico.Solid3D, L.T("solid"), "K", Tok.Ink, () => OpenSolidMenu(animate: true)));
        p.Children.Add(MenuHeader(L.T("system")));
        p.Children.Add(MenuItem(Ico.Shortcuts, L.T("shortcuts"), "F1", Tok.Ink, () => ToggleShortcuts(animate: true)));
        p.Children.Add(MenuItem(Ico.Fullscreen, L.T("fullscreen"), "F", Tok.Ink, TogglePresentation));
        _moreMenu.Child = MenuScroll(p);
    }

    /// <summary>Menu cao hơn chỗ trống phía trên thanh công cụ (cửa sổ thấp, scale 125%) thì cuộn, không bị cắt đầu. Lề phải 12 là rãnh cho thanh trượt.</summary>
    private ScrollViewer MenuScroll(UIElement content) =>
        new() { Content = content, Padding = new Thickness(0, 0, 12, 0), MaxHeight = Math.Max(200, _overlay.ActualHeight - 120) };

    private Button MenuItem(string icon, string label, string key, Brush fg, Action act) =>
        MenuItem(Ui.Icon(icon, 20, fg), label, key, fg, act);

    private Button MenuItem(FrameworkElement icon, string label, string key, Brush fg, Action act)
    {
        var g = new Grid { ColumnSpacing = 12, Padding = new Thickness(12, 0, 12, 0) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(icon.Width) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(icon);
        var t = Ui.Text(label, 15, fg);
        Grid.SetColumn(t, 1);
        g.Children.Add(t);
        var k = Ui.Text(key, 12, Tok.InkSoft, font: Tok.Mono);
        Grid.SetColumn(k, 2);
        g.Children.Add(k);

        var b = Ui.Btn(g, 0, 44, 8, Tok.Transparent, Tok.Subtle, fg);
        b.HorizontalAlignment = HorizontalAlignment.Stretch;
        b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetName(b, key.Length > 0 ? $"{label} · {key}" : label);
        b.Click += (_, _) => { CloseFlyouts(animate: true); act(); };
        return b;
    }

    private static Border MenuHeader(string text) => new()
    {
        BorderBrush = Tok.LinePaper,
        BorderThickness = new Thickness(0, 1, 0, 0),
        Margin = new Thickness(0, 4, 0, 0),
        Padding = new Thickness(12, 10, 12, 4),
        Child = new TextBlock
        {
            Text = text.ToUpper(System.Globalization.CultureInfo.CurrentCulture),
            FontSize = 12, FontWeight = FontWeights.SemiBold, CharacterSpacing = 40, Foreground = Tok.InkSoft,
        },
    };

    /// <summary>
    /// Đóng bảng màu / menu Thêm. true nếu có cái để đóng.
    /// toTrigger (Esc): focus về nút đã mở nó để người dùng bàn phím không mất chỗ; còn lại về canvas.
    /// </summary>
    private bool CloseFlyouts(bool toTrigger = false, bool animate = false)
    {
        if (!FlyoutOpen) return false;
        // Ẩn panel đang giữ focus → WinUI đẩy focus về nút đầu tiên (nút "−" topbar); trả về canvas.
        bool hadFocus = FocusWithin(_styleFlyout) || FocusWithin(_moreMenu) || FocusWithin(_pagesFlyout);
        var trigger = _styleFlyout.Visibility == Visibility.Visible ? _styleBtn : _pagesFlyout.Visibility == Visibility.Visible ? _pageBtn : _moreBtn;
        foreach (var f in new[] { _styleFlyout, _moreMenu, _pagesFlyout }) Anim.OnHide(f, animate ? 110 : 0);
        _styleFlyout.Visibility = Visibility.Collapsed;
        _moreMenu.Visibility = Visibility.Collapsed;
        _pagesFlyout.Visibility = Visibility.Collapsed;
        _styleBtn.Background = Tok.Transparent;
        _moreBtn.Background = Tok.Transparent;
        if (hadFocus && toTrigger) trigger.Focus(FocusState.Keyboard);
        else if (hadFocus) _overlay.Focus(FocusState.Programmatic);
        WakeToolbar();
        return true;
    }

    // ---------------- Toast (tối đa 1, trên-giữa canvas) ----------------

    private Border BuildToast()
    {
        _toastDot = new Ellipse { Width = 10, Height = 10, VerticalAlignment = VerticalAlignment.Center };
        _toastText = Ui.Text("", 14, Tok.OnAccent);
        _toastText.TextWrapping = TextWrapping.Wrap;
        _toastText.MaxWidth = 420;
        _toastAction = Ui.Btn(Ui.Text("", 14, Tok.OnAccent, FontWeights.SemiBold), 0, 40, 8, Tok.ToastBtn, Tok.ToastBtnHover, Tok.OnAccent);
        _toastAction.Padding = new Thickness(14, 0, 14, 0);
        _toastAction.Click += (_, _) => { var h = _toastHandler; HideToast(); h?.Invoke(); };

        _toast = new Border
        {
            Background = Tok.ToastBg,
            BorderBrush = Tok.ChromeLine, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(16, 16, 16, 0),
            Visibility = Visibility.Collapsed,
            Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { _toastDot, _toastText, _toastAction } },
        };
        AutomationProperties.SetLiveSetting(_toast, AutomationLiveSetting.Assertive);
        Ui.Elevate(_toast, 16);
        Anim.AllowSlide(_toast);
        _toastTimer = Timer(TimeSpan.FromSeconds(4), HideToast);
        return _toast;
    }

    /// <summary>duration null = ở lại tới khi người dùng xử lý (vd. lỗi lưu).</summary>
    private void ShowToast(string text, ToastKind kind, string? action = null, Action? onAction = null, TimeSpan? duration = null)
    {
        _toastKind = kind;
        _toastDot.Fill = kind switch { ToastKind.Ok => Tok.ToastOk, ToastKind.Error => Tok.ToastErr, _ => Tok.ToastInfo };
        _toastText.Text = text;
        _toastHandler = onAction;
        _toastAction.Visibility = action is null ? Visibility.Collapsed : Visibility.Visible;
        if (action is not null) ((TextBlock)_toastAction.Content).Text = action;
        _toast.Padding = action is null ? new Thickness(14, 10, 16, 10) : new Thickness(14, 6, 6, 6);

        bool wasHidden = _toast.Visibility != Visibility.Visible;
        _toast.Visibility = Visibility.Visible;
        PlaceToast();
        if (wasHidden)
        {
            // Toast thường ở trên, dời xuống dưới khi vướng thẻ nổi: luôn trượt vào từ mép gần nhất và ra theo đường cũ.
            var edge = new Vector2(0, _toast.VerticalAlignment == VerticalAlignment.Top ? -12 : 12);
            Anim.OnShow(_toast, 200, edge);
            Anim.OnHide(_toast, 140, edge);
        }
        AutomationProperties.SetName(_toast, text);
        if (FrameworkElementAutomationPeer.FromElement(_toast) is { } peer)
            peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);

        _toastTimer.Stop();
        if (duration is { } d) { _toastTimer.Interval = d; _toastTimer.Start(); }
    }

    private void HideToast()
    {
        _toastTimer.Stop();
        _toastKind = ToastKind.None;
        _toast.Visibility = Visibility.Collapsed;
    }
}
