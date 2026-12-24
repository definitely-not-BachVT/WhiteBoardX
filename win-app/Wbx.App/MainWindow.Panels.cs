using System.Globalization;
using System.Numerics;
using Microsoft.UI.Dispatching;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using WbxEngine.Storage;

namespace Wbx.App;

/// <summary>Danh sách bảng (Ctrl+B), modal phím tắt (F1), chế độ trình chiếu (F) — design P0 #4, #5, #7.</summary>
public sealed partial class MainWindow
{
    // ---------------- Danh sách bảng ----------------

    private Border _sidebar = null!;
    private StackPanel _boardList = null!;
    private TextBox _search = null!;
    private string? _confirmId, _renameId;
    private Button? _focusRow;

    private Border BuildSidebar()
    {
        var g = new Grid();
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition());
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new Grid { Padding = new Thickness(20, 12, 8, 8) };
        var title = Ui.Text("", 20, Tok.Ink, FontWeights.SemiBold);
        header.Children.Add(title);
        var close = Ui.Btn(Ui.Icon(Ico.Close, 20, Tok.InkSoft), 44, 44, 10, Tok.Transparent, Tok.Subtle, Tok.InkSoft);
        close.HorizontalAlignment = HorizontalAlignment.Right;
        close.Click += (_, _) => CloseSidebar(animate: true);
        header.Children.Add(close);
        g.Children.Add(header);

        var actions = new StackPanel { Padding = new Thickness(16, 0, 16, 12), Spacing = 10 };
        var newLabel = Ui.Text("", 14, Tok.OnAccent, FontWeights.SemiBold);
        var shortcut = Ui.Text("Ctrl+N", 14, Tok.OnAccent, FontWeights.Medium, Tok.Mono);
        shortcut.Opacity = 0.8;
        var newBtn = Ui.Btn(new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8,
            Children = { Ui.Icon(Ico.Plus, 20, Tok.OnAccent, 2), newLabel, shortcut },
        }, 0, 48, 10, Tok.Accent, Tok.AccentStrong, Tok.OnAccent);
        newBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
        newBtn.Click += (_, _) => NewBoard();
        actions.Children.Add(newBtn);

        _search = new TextBox
        {
            MinHeight = 44, FontSize = 15, CornerRadius = new CornerRadius(10),
            BorderBrush = Tok.LineInput, Padding = new Thickness(40, 10, 14, 10),
        };
        _search.TextChanged += (_, _) => { _confirmId = _renameId = null; RenderBoardList(); };
        // Kính lúp: nhận ra ngay là ô tìm, cả khi đã gõ chữ (chữ gợi ý mờ biến mất).
        var lens = Ui.Icon(Ico.Search, 18, Tok.InkSoft);
        lens.HorizontalAlignment = HorizontalAlignment.Left;
        lens.Margin = new Thickness(14, 0, 0, 0);
        actions.Children.Add(new Grid { Children = { _search, lens } });
        Grid.SetRow(actions, 1);
        g.Children.Add(actions);

        // ↑↓ di chuyển giữa các dòng (XY focus), Enter mở.
        _boardList = new StackPanel
        {
            Padding = new Thickness(8, 0, 8, 8), Spacing = 2,
            XYFocusKeyboardNavigation = XYFocusKeyboardNavigationMode.Enabled,
        };
        var scroll = new ScrollViewer { Content = _boardList };
        Grid.SetRow(scroll, 2);
        g.Children.Add(scroll);

        // TextBlock tự xuống dòng: chú thích tiếng Anh dài hơn 280 DIP.
        var hints = new TextBlock { FontSize = 13, Foreground = Tok.InkSoft, TextWrapping = TextWrapping.Wrap, LineHeight = 20 };
        var footer = new Border
        {
            BorderBrush = Tok.LinePaper, BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(20, 10, 20, 10), Child = hints,
        };
        Grid.SetRow(footer, 3);
        g.Children.Add(footer);

        Loc(() =>
        {
            title.Text = L.T("boards");
            Tip(close, L.T("closeBoards"));
            newLabel.Text = L.T("newBoardCmd");
            AutomationProperties.SetName(newBtn, L.T("newBoardCmd") + " · Ctrl+N");
            _search.PlaceholderText = L.T("search");
            AutomationProperties.SetName(_search, L.T("searchName"));
            hints.Inlines.Clear();
            foreach (var (k, t) in new[] { ("↑↓", "hintSelect"), ("Enter", "hintOpen"), ("F2", "hintRename"), ("Del", "hintDelete") })
            {
                hints.Inlines.Add(new Run { Text = k, FontFamily = Tok.Mono });
                hints.Inlines.Add(new Run { Text = " " + L.T(t) + "    " }); // nbsp: phím + chữ không tách dòng
            }
        });

        _sidebar = new Border
        {
            Width = 320,
            HorizontalAlignment = HorizontalAlignment.Left,
            Background = Tok.Surface,
            BorderBrush = Tok.LinePaper,
            BorderThickness = new Thickness(0, 0, 1, 0),
            Visibility = Visibility.Collapsed,
            Child = g,
        };
        Loc(() => AutomationProperties.SetName(_sidebar, L.T("boards")));
        Ui.Elevate(_sidebar, 16);
        Anim.AllowSlide(_sidebar);
        return _sidebar;
    }

    private void ToggleSidebar(bool animate = false)
    {
        if (CloseSidebar(animate)) return;
        _confirmId = _renameId = null;
        _search.Text = "";
        RenderBoardList();
        Anim.OnShow(_sidebar, animate ? 240 : 0, new Vector2(-(float)_sidebar.Width, 0), fade: false);
        _sidebar.Visibility = Visibility.Visible;
        GlideDock(animate ? 240 : 0);
        _focusRow?.Focus(FocusState.Keyboard);
    }

    /// <summary>
    /// Danh sách bảng mở: dời thanh công cụ vào giữa phần bảng còn lại để không đè hàng cuối danh sách.
    /// Cửa sổ hẹp không đủ chỗ thì giữ ở giữa: dời nửa chừng vẫn đè danh sách mà còn che thêm thanh zoom.
    /// </summary>
    private void PlaceDock()
    {
        bool room = _canvasHost.ActualWidth - _sidebar.Width >= _toolbar.ActualWidth + 16;
        double inset = _sidebar.Visibility == Visibility.Visible && room ? _sidebar.Width : 0;
        _dock.Margin = new Thickness(inset, 0, 0, 24);
        // Thanh công cụ canh giữa; hai bên không đủ chỗ thì ẩn ô zoom (thanh trên cùng đã có − 100% +).
        if (_zoomBox.ActualWidth > 0) _zoomBoxWidth = _zoomBox.ActualWidth;
        double side = (_canvasHost.ActualWidth - inset - _toolbar.ActualWidth) / 2;
        _zoomBox.Visibility = side >= _zoomBoxWidth + 16 + 8 ? Visibility.Visible : Visibility.Collapsed;
    }

    private double _zoomBoxWidth = 240; // cỡ ô zoom lúc còn hiện; ẩn rồi thì ActualWidth = 0

    /// <summary>Thanh công cụ trượt theo danh sách bảng thay vì nhảy sang chỗ mới.</summary>
    private void GlideDock(int ms)
    {
        double before = _dock.Margin.Left;
        PlaceDock();
        double shift = (before - _dock.Margin.Left) / 2; // thanh canh giữa: lề đổi bao nhiêu thì dời một nửa
        if (ms > 0 && shift != 0) Anim.SlideX(_dock, shift, ms);
    }

    private bool CloseSidebar(bool animate = false)
    {
        if (_sidebar.Visibility != Visibility.Visible) return false;
        _confirmId = _renameId = null;
        Anim.OnHide(_sidebar, animate ? 160 : 0, new Vector2(-(float)_sidebar.Width, 0), fade: false);
        _sidebar.Visibility = Visibility.Collapsed;
        GlideDock(animate ? 160 : 0);
        _overlay.Focus(FocusState.Programmatic);
        return true;
    }

    private void RenderBoardList()
    {
        _boardList.Children.Clear();
        _focusRow = null;
        var q = _search.Text.Trim();
        var culture = new CultureInfo(L.Vi ? "vi-VN" : "en-US");
        var today = DateTime.Now.Date;
        string? lastGroup = null;

        foreach (var b in _store.List())
        {
            if (q.Length > 0 && !b.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)) continue;
            var when = DateTime.TryParse(b.UpdatedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt)
                ? dt.ToLocalTime() : DateTime.MinValue;
            string group = when.Date == today ? "today" : (today - when.Date).TotalDays < 7 ? "week" : "older";
            if (group != lastGroup)
            {
                _boardList.Children.Add(new TextBlock
                {
                    Text = L.T(group).ToUpper(culture), FontSize = 12, FontWeight = FontWeights.SemiBold,
                    CharacterSpacing = 40, Foreground = Tok.InkSoft, Margin = new Thickness(12, 12, 12, 4),
                });
                lastGroup = group;
            }
            bool current = b.Id == _board?.Id;
            string time = group switch
            {
                "today" => when.ToString("HH:mm"),
                "week" => Capitalize(culture.DateTimeFormat.GetDayName(when.DayOfWeek), culture),
                _ => when.ToString("dd/MM/yyyy"),
            };
            var (strokes, objects) = current ? (_pages.Sum(p => p.Engine.Strokes.Count), _pages.Sum(p => p.Engine.Objects.Count)) : (b.StrokeCount, b.ObjectCount);
            var content = new List<string>();
            if (strokes > 0) content.Add(L.T("strokes", strokes));
            if (objects > 0) content.Add(L.T("objects", objects));
            if (content.Count == 0) content.Add(L.T("emptyBoard"));
            string meta = (current ? L.T("openNow") + " · " : "") + time + " · " + string.Join(" · ", content);
            _boardList.Children.Add(b.Id == _confirmId ? ConfirmRow(b) : BoardRow(b, current, meta));
        }
        if (_boardList.Children.Count == 0)
        {
            // Tìm không thấy: kèm lối ra ngay tại chỗ, không bắt người dùng tự xoá chữ trong ô.
            var clear = Ui.Btn(Ui.Text(L.T("clearSearch"), 14, Tok.Ink, FontWeights.SemiBold), 0, 44, 8, Tok.Subtle, Tok.LinePaper, Tok.Ink);
            clear.Padding = new Thickness(14, 0, 14, 0);
            clear.Click += (_, _) => { _search.Text = ""; _search.Focus(FocusState.Keyboard); };
            _boardList.Children.Add(new StackPanel
            {
                Spacing = 12, Margin = new Thickness(12),
                Children = { Ui.Text(L.T("noBoards"), 14, Tok.InkSoft), clear },
            });
        }
    }

    private static string Capitalize(string s, CultureInfo c) =>
        s.Length == 0 ? s : char.ToUpper(s[0], c) + s[1..];

    private Border BoardRow(BoardSummary b, bool current, string meta)
    {
        var rowBg = current ? Tok.AccentSoft : Tok.Transparent;
        var row = new Border
        {
            CornerRadius = new CornerRadius(10),
            MinHeight = 56,
            Background = rowBg,
            BorderBrush = Tok.Accent,
            BorderThickness = new Thickness(current ? 3 : 0, 0, 0, 0), // vạch nhấn bên trái = bảng đang mở
        };
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Child = g;

        if (b.Id == _renameId)
        {
            var box = new TextBox
            {
                Text = b.Name, Margin = new Thickness(8, 8, 4, 8), FontSize = 15, MaxLength = 120,
                CornerRadius = new CornerRadius(8), VerticalContentAlignment = VerticalAlignment.Center,
            };
            AutomationProperties.SetName(box, L.T("rename"));
            box.KeyDown += (_, e) =>
            {
                if (e.Key != VirtualKey.Enter) return;
                e.Handled = true;
                CommitRename(b.Id, box.Text);
            };
            box.LostFocus += (_, _) => CommitRename(b.Id, box.Text);
            box.Loaded += (_, _) => { box.Focus(FocusState.Keyboard); box.SelectAll(); };
            g.Children.Add(box);
            return row;
        }

        var name = Ui.Text(b.Name, 15, Tok.Ink, FontWeights.SemiBold);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.TextWrapping = TextWrapping.NoWrap;
        var main = Ui.Btn(new StackPanel { Children = { name, Ui.Text(meta, 13, Tok.InkSoft) } },
            0, 56, 10, Tok.Transparent, Tok.Transparent, Tok.Ink);
        main.HorizontalAlignment = HorizontalAlignment.Stretch;
        main.HorizontalContentAlignment = HorizontalAlignment.Left;
        main.Padding = new Thickness(12, 0, 4, 0);
        AutomationProperties.SetName(main, b.Name + ", " + meta);
        main.Click += (_, _) => OpenBoard(b.Id);
        main.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.F2) { e.Handled = true; BeginRename(b.Id); }
            else if (e.Key == VirtualKey.Delete) { e.Handled = true; BeginDelete(b.Id); }
        };
        g.Children.Add(main);
        if (current || _focusRow is null) _focusRow = main;

        var rename = Ui.Btn(Ui.Icon(Ico.Rename, 20, Tok.InkSoft), 44, 44, 8, Tok.Transparent, Tok.Subtle, Tok.InkSoft);
        var delete = Ui.Btn(Ui.Icon(Ico.Clear, 20, Tok.Danger), 44, 44, 8, Tok.Transparent, Tok.DangerSoft, Tok.Danger);
        Tip(rename, L.T("rename"));
        Tip(delete, L.T("delete"));
        rename.Click += (_, _) => BeginRename(b.Id);
        delete.Click += (_, _) => BeginDelete(b.Id);
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed, Children = { rename, delete },
        };
        Grid.SetColumn(actions, 1);
        g.Children.Add(actions);

        // Hiện nút đổi tên/xoá khi rê chuột hoặc khi dòng có focus bàn phím.
        void Show(bool on)
        {
            actions.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (!current) row.Background = on ? Tok.Subtle : rowBg;
        }
        bool hovered = false;
        row.PointerEntered += (_, _) => { hovered = true; Show(true); };
        row.PointerExited += (_, _) => { hovered = false; Show(FocusWithin(row)); };
        row.GotFocus += (_, _) => Show(true);
        row.LostFocus += (_, _) => DispatcherQueue.TryEnqueue(() => Show(hovered || FocusWithin(row)));
        return row;
    }

    private bool FocusWithin(DependencyObject root)
    {
        for (var d = FocusManager.GetFocusedElement(Content.XamlRoot) as DependencyObject; d is not null; d = VisualTreeHelper.GetParent(d))
            if (d == root) return true;
        return false;
    }

    private Border ConfirmRow(BoardSummary b)
    {
        var text = new TextBlock { FontSize = 14, TextWrapping = TextWrapping.Wrap, Foreground = Tok.Ink };
        text.Inlines.Add(new Run { Text = L.T("confirmDel1") });
        text.Inlines.Add(new Run { Text = $"“{b.Name}”", FontWeight = FontWeights.SemiBold });
        text.Inlines.Add(new Run { Text = L.T("confirmDel2") });

        var cancel = Ui.Btn(Ui.Text(L.T("cancel"), 14, Tok.Ink, FontWeights.SemiBold), 0, 44, 8, Tok.Surface, Tok.Subtle, Tok.Ink);
        cancel.Padding = new Thickness(14, 0, 14, 0);
        cancel.BorderThickness = new Thickness(1);
        cancel.Resources["ButtonBorderBrush"] = Tok.LineInput;
        cancel.Resources["ButtonBorderBrushPointerOver"] = Tok.LineInput;
        cancel.Resources["ButtonBorderBrushPressed"] = Tok.LineInput;
        cancel.Click += (_, _) => { _confirmId = null; RenderBoardList(); _focusRow?.Focus(FocusState.Keyboard); };

        var del = Ui.Btn(Ui.Text(L.T("deleteBoard"), 14, Tok.OnAccent, FontWeights.SemiBold), 0, 44, 8,
            Tok.Danger, new SolidColorBrush(Tok.C(0xFFA82E33)), Tok.OnAccent);
        del.Padding = new Thickness(16, 0, 16, 0);
        del.Click += (_, _) => DeleteBoard(b.Id);

        var panel = new StackPanel
        {
            Spacing = 10,
            Children =
            {
                text,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, del } },
            },
        };
        var row = new Border { Background = Tok.DangerSoft, CornerRadius = new CornerRadius(10), Padding = new Thickness(12), Child = panel };
        AutomationProperties.SetName(row, L.T("deleteBoard"));
        cancel.Loaded += (_, _) => cancel.Focus(FocusState.Keyboard); // mặc định an toàn: Huỷ
        return row;
    }

    private void BeginRename(string id) { _confirmId = null; _renameId = id; RenderBoardList(); }
    private void BeginDelete(string id) { _renameId = null; _confirmId = id; RenderBoardList(); }

    /// <summary>Esc trong danh sách: huỷ đổi tên / xác nhận xoá trước khi đóng danh sách.</summary>
    private bool CancelListEdit()
    {
        if (_sidebar.Visibility != Visibility.Visible || (_renameId is null && _confirmId is null)) return false;
        _renameId = _confirmId = null;
        RenderBoardList();
        _focusRow?.Focus(FocusState.Keyboard);
        return true;
    }

    private void CommitRename(string id, string text)
    {
        if (_renameId != id) return; // đã huỷ (Esc) hoặc đã commit — LostFocus đến sau
        _renameId = null;
        var name = text.Trim();
        if (name.Length > 0)
        {
            try
            {
                if (_board?.Id == id)
                {
                    _board.Name = name;
                    _title.Text = name;
                    _dirty = true;
                    SaveNow();
                }
                else if (_store.Get(id) is { } doc)
                {
                    doc.Name = name;
                    _store.Save(doc, doc.Revision);
                }
            }
            catch
            {
                ShowToast(L.T("saveErr"), ToastKind.Error, duration: TimeSpan.FromSeconds(4));
            }
        }
        RenderBoardList();
        _focusRow?.Focus(FocusState.Keyboard);
    }

    private void DeleteBoard(string id)
    {
        _confirmId = null;
        if (_board?.Id == id)
        {
            _saveTimer.Stop();
            _dirty = false; // không ghi lại file vừa xoá
        }
        _store.Delete(id);
        if (_board?.Id == id)
        {
            var next = _store.List().FirstOrDefault();
            LoadBoard((next is null ? null : _store.Get(next.Id))
                      ?? _store.Create(L.T("newBoard", DateTime.Now.ToString("dd/MM/yyyy HH:mm"))), fit: true);
        }
        RenderBoardList();
        _focusRow?.Focus(FocusState.Keyboard);
    }

    // ---------------- Modal phím tắt (F1 / ?) ----------------

    private Grid _modalLayer = null!;
    private Border _modalCard = null!;
    private Button? _modalClose;

    private Grid BuildShortcutsLayer()
    {
        _modalCard = new Border
        {
            MaxWidth = 880, // cửa sổ hẹp: co lại, bớt cột (ShortcutColumns) thay vì bị cắt hai bên
            Margin = new Thickness(16),
            Background = Tok.Surface,
            CornerRadius = new CornerRadius(14),
            VerticalAlignment = VerticalAlignment.Center,
            TabFocusNavigation = KeyboardNavigationMode.Cycle, // Tab không lọt ra sau lớp mờ
        };
        Ui.Elevate(_modalCard, 64);
        _modalLayer = new Grid { Background = Tok.Scrim, Visibility = Visibility.Collapsed, Children = { _modalCard } };
        _modalLayer.Tapped += (_, e) => { if (ReferenceEquals(e.OriginalSource, _modalLayer)) CloseShortcuts(animate: true); };
        _modalLayer.SizeChanged += (_, _) =>
        {
            if (_modalLayer.Visibility != Visibility.Visible || _shortcutCols == ShortcutColumns()) return;
            RenderShortcuts();
            _modalClose?.Focus(FocusState.Programmatic);
        };
        return _modalLayer;
    }

    private int _shortcutCols;

    /// <summary>3 cột khi đủ 880 DIP, 2 cột từ 560, hẹp hơn thì 1 cột.</summary>
    private int ShortcutColumns() => _modalLayer.ActualWidth switch { >= 912 => 3, >= 592 => 2, _ => 1 };

    private void ToggleShortcuts(bool animate = false)
    {
        if (CloseShortcuts()) return;
        CloseFlyouts();
        RenderShortcuts();
        Anim.OnShow(_modalLayer, animate ? 200 : 0);
        _modalLayer.Visibility = Visibility.Visible;
        if (animate)
        {
            _modalLayer.UpdateLayout(); // cần cỡ thật để nở từ giữa
            _modalCard.CenterPoint = new Vector3((float)_modalCard.ActualWidth / 2, (float)_modalCard.ActualHeight / 2, 0);
            Anim.Grow(_modalCard, 0.97f, 200);
        }
        _modalClose?.Focus(FocusState.Programmatic);
    }

    private bool CloseShortcuts(bool animate = false)
    {
        if (_modalLayer.Visibility != Visibility.Visible) return false;
        Anim.OnHide(_modalLayer, animate ? 140 : 0);
        _modalLayer.Visibility = Visibility.Collapsed;
        _overlay.Focus(FocusState.Programmatic);
        return true;
    }

    private void RenderShortcuts()
    {
        // Header
        var header = new Grid
        {
            Padding = new Thickness(28, 20, 16, 16), ColumnSpacing = 12,
            BorderBrush = Tok.LinePaper, BorderThickness = new Thickness(0, 0, 0, 1),
        };
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var title = Ui.Text(L.T("shortcuts"), 24, Tok.Ink, FontWeights.SemiBold);
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level2);
        var sub = Ui.Text(L.T("scSub"), 14, Tok.InkSoft);
        sub.TextWrapping = TextWrapping.Wrap;
        header.Children.Add(new StackPanel { Children = { title, sub } });

        _langButtons.RemoveAll(x => x.Btn.Tag as string == "modal");
        var lang = LangGroup(44, 44);
        foreach (var (b, _) in _langButtons.TakeLast(2)) b.Tag = "modal";
        Grid.SetColumn(lang, 1);
        header.Children.Add(lang);

        _modalClose = Ui.Btn(Ui.Icon(Ico.Close, 22, Tok.InkSoft), 48, 48, 10, Tok.Transparent, Tok.Subtle, Tok.InkSoft);
        Tip(_modalClose, L.T("close"));
        _modalClose.Click += (_, _) => CloseShortcuts(animate: true);
        Grid.SetColumn(_modalClose, 2);
        header.Children.Add(_modalClose);

        // Body: 6 nhóm, 3 cột
        string drag = L.T("kDrag"), wheel = L.T("kWheel");
        var groups = new (string Title, bool Muted, (string Label, string[] Combos)[] Rows)[]
        {
            (L.T("gTools"), false, new[] {
                (L.T("rSelectTool"), new[] { "V" }), (L.T("rDeletePick"), new[] { "Del" }), (L.T("copyCmd"), new[] { "Ctrl+C" }), (L.T("duplicateBtn"), new[] { "Ctrl+D" }), (L.T("rHand"), new[] { "Q" }),
                (L.T("rLaser"), new[] { "L" }), (L.T("rSnap"), new[] { "N" }), (L.T("rCover"), new[] { "D" }),
                (L.T("rPen"), new[] { "P" }), (L.T("rHl"), new[] { "H" }), (L.T("rEraser"), new[] { "E" }),
                (L.T("rStyle"), new[] { "M" }), (L.T("rSize"), new[] { "[", "]" }),
                (L.T("rSize"), new[] { "Ctrl+=", "Ctrl+−" }) }), // Kbd tách theo '+', nên hiện phím "=" (cùng phím với +)
            (L.T("gView"), false, new[] {
                (L.T("rPan"), new[] { "Space+" + drag, L.T("kRight") }), (L.T("rZoom"), new[] { "Ctrl+" + wheel }),
                (L.T("changePage"), new[] { "PgUp", "PgDn" }), (L.T("rFit"), new[] { "Shift+1" }), (L.T("rReset"), new[] { "Shift+0" }), (L.T("fullscreen"), new[] { "F" }) }),
            (L.T("gBoard"), false, new[] {
                (L.T("newBoardCmd"), new[] { "Ctrl+N" }), (L.T("rSave"), new[] { "Ctrl+S" }), (L.T("exportCmd"), new[] { "Ctrl+E" }), (L.T("exportPdfCmd"), new[] { "Ctrl+P" }),
                (L.T("boards"), new[] { "Ctrl+B" }), (L.T("rRename"), new[] { "F2" }), (L.T("rDelete"), new[] { "Del" }) }),
            (L.T("gHistory"), false, new[] {
                (L.T("rUndo"), new[] { "Ctrl+Z" }), (L.T("rRedo"), new[] { "Ctrl+Y", "Ctrl+Shift+Z" }) }),
            ("AI", false, new[] {
                (L.T("typeFormula"), new[] { "T" }), (L.T("addText"), new[] { "X" }), (L.T("pasteCmd"), new[] { "Ctrl+V" }),
                (L.T("recognize"), new[] { "R" }), (L.T("rAccept"), new[] { "Enter" }),
                (L.T("rSolve"), new[] { "S" }), (L.T("steps"), new[] { "Shift+S" }), (L.T("rGraph"), new[] { "G" }),
                (L.T("rTable"), new[] { "B" }), (L.T("rSolid"), new[] { "K" }),
                (L.T("rSolidTurn"), new[] { "← → ↑ ↓" }), (L.T("rResize"), new[] { "Shift+← →" }) }),
            (L.T("gSystem"), false, new[] {
                (L.T("rHelp"), new[] { "F1", "?" }), (L.T("rCloseDlg"), new[] { "Esc" }), (L.T("rQuit"), new[] { "Alt+F4" }) }),
        };
        int cols = _shortcutCols = ShortcutColumns();
        var body = new Grid { Padding = new Thickness(28, 20, 28, 24), ColumnSpacing = 28, RowSpacing = 24 };
        for (int c = 0; c < cols; c++) body.ColumnDefinitions.Add(new ColumnDefinition());
        for (int r = 0; r < (groups.Length + cols - 1) / cols; r++) body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int i = 0; i < groups.Length; i++)
        {
            var (gTitle, muted, rows) = groups[i];
            var section = new StackPanel { Spacing = 2 };
            var h = new TextBlock
            {
                Text = gTitle.ToUpper(CultureInfo.CurrentCulture), FontSize = 12, FontWeight = FontWeights.SemiBold,
                CharacterSpacing = 50, Foreground = muted ? Tok.InkSoft : Tok.Accent, Margin = new Thickness(0, 0, 0, 6),
            };
            AutomationProperties.SetHeadingLevel(h, AutomationHeadingLevel.Level3);
            section.Children.Add(h);
            foreach (var (label, combos) in rows)
                section.Children.Add(ShortcutRow(label, combos));
            Grid.SetColumn(section, i % cols);
            Grid.SetRow(section, i / cols);
            body.Children.Add(section);
        }

        // Footer
        var footer = new Grid
        {
            Background = Tok.FooterBg, Padding = new Thickness(28, 12, 28, 12),
            BorderBrush = Tok.LinePaper, BorderThickness = new Thickness(0, 1, 0, 0),
        };
        footer.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 16,
            Children =
            {
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 4,
                    Children = { Ui.Text(L.T("scReopen"), 13, Tok.InkSoft), Ui.Kbd("F1"), Ui.Text(L.T("presOr"), 13, Tok.InkSoft), Ui.Kbd("?") },
                },
                Ui.Text(L.T("scMenu"), 13, Tok.InkSoft),
            },
        });
        var tv = Ui.Text(L.T("scTv"), 13, Tok.InkSoft);
        tv.HorizontalAlignment = cols == 3 ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        if (cols < 3) // hẹp: xuống dòng thay vì đè lên chữ bên trái
        {
            footer.RowSpacing = 6;
            footer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            footer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(tv, 1);
        }
        footer.Children.Add(tv);

        // Cửa sổ thấp: phần phím tắt cuộn được, tiêu đề và chân hộp thoại luôn thấy.
        var middle = new ScrollViewer { Content = body };
        Grid.SetRow(middle, 1);
        Grid.SetRow(footer, 2);
        var layout = new Grid { Children = { header, middle, footer } };
        foreach (var height in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto })
            layout.RowDefinitions.Add(new RowDefinition { Height = height });
        _modalCard.Child = layout;
        AutomationProperties.SetName(_modalCard, L.T("shortcuts"));
    }

    private static Grid ShortcutRow(string label, string[] combos)
    {
        var row = new Grid
        {
            MinHeight = 34, ColumnSpacing = 8,
            BorderBrush = Tok.RowLine, BorderThickness = new Thickness(0, 0, 0, 1),
        };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var t = Ui.Text(label, 14, Tok.Ink);
        t.TextWrapping = TextWrapping.Wrap;
        row.Children.Add(t);
        // > 4 phím (vd. Ctrl Y / Ctrl Shift Z): tổ hợp thứ hai xuống dòng, căn phải — cột 1/3 modal không đủ rộng.
        bool stack = combos.Sum(c => c.Split('+').Length) > 4;
        var keys = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(0, 4, 0, 4) };
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Right };
        keys.Children.Add(line);
        for (int i = 0; i < combos.Length; i++)
        {
            if (i > 0 && stack)
            {
                line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Right };
                keys.Children.Add(line);
            }
            if (i > 0) line.Children.Add(Ui.Text("/", 12, Tok.InkSoft));
            foreach (var k in combos[i].Split('+'))
                line.Children.Add(Ui.Kbd(k));
        }
        Grid.SetColumn(keys, 1);
        row.Children.Add(keys);
        return row;
    }

    /// <summary>Cửa sổ nhỏ hơn thế thì thanh công cụ (~570 DIP) và các thẻ nổi không còn chỗ.</summary>
    private void LimitWindowSize()
    {
        if (AppWindow.Presenter is not OverlappedPresenter p) return;
        p.PreferredMinimumWidth = 800;
        p.PreferredMinimumHeight = 600;
    }

    // ---------------- Chế độ trình chiếu (F) ----------------

    private bool _presenting;
    private Border _presentPill = null!;
    private DispatcherQueueTimer _pillTimer = null!;

    private Border BuildPresentPill()
    {
        _presentPill = new Border
        {
            Background = Tok.PresentPill,
            CornerRadius = new CornerRadius(18),
            Padding = new Thickness(16, 8, 16, 8),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 20, 0, 0),
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
        };
        AutomationProperties.SetLiveSetting(_presentPill, AutomationLiveSetting.Polite);
        // shortcut: nhắc thoát tự ẩn sau 4 s (design để cố định) — đỡ che bảng trước lớp; bỏ ẩn nếu GV hay quên cách thoát.
        _pillTimer = Timer(TimeSpan.FromSeconds(4), () => _presentPill.Visibility = Visibility.Collapsed);
        return _presentPill;
    }

    private void TogglePresentation()
    {
        _presenting = !_presenting;
        CloseFlyouts();
        CloseSidebar();
        _topbar.Visibility = _presenting ? Visibility.Collapsed : Visibility.Visible;
        AppWindow.SetPresenter(_presenting ? AppWindowPresenterKind.FullScreen : AppWindowPresenterKind.Overlapped);
        if (!_presenting) LimitWindowSize();

        // Thanh công cụ rút gọn: công cụ, màu, hoàn tác, thoát (design P0 #7).
        var full = _presenting ? Visibility.Collapsed : Visibility.Visible;
        _redoBtn.Visibility = full;
        _moreBtn.Visibility = full;
        _exitBtn.Visibility = _presenting ? Visibility.Visible : Visibility.Collapsed;
        UpdatePageNav();

        if (_presenting)
        {
            var white = Tok.OnAccent;
            var line = new SolidColorBrush(Tok.C(0x59FFFFFF)); // rgba(255,255,255,.35)
            _presentPill.Child = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 8,
                Children =
                {
                    Ui.Text(L.T("presA"), 14, white), Ui.Kbd("F", line, Tok.Transparent, white),
                    Ui.Text(L.T("presOr"), 14, white), Ui.Kbd("Esc", line, Tok.Transparent, white),
                    Ui.Text(L.T("presB"), 14, white),
                },
            };
            AutomationProperties.SetName(_presentPill, $"{L.T("presA")} F {L.T("presOr")} Esc {L.T("presB")}");
            _presentPill.Visibility = Visibility.Visible;
            Restart(_pillTimer);
        }
        else
        {
            _pillTimer.Stop();
            _presentPill.Visibility = Visibility.Collapsed;
        }
        WakeToolbar();
        UpdateEmptyHint();
        _overlay.Focus(FocusState.Programmatic);
    }
}
