using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using WbxEngine.Board;
using WbxEngine.Ink;

namespace Wbx.App;

/// <summary>
/// Bảng nhiều trang: mỗi trang là một <see cref="InkEngine"/> riêng (nên lịch sử hoàn tác cũng riêng) và nhớ khung nhìn
/// của mình trong lúc bảng đang mở. PageUp/PageDown, cụm ‹ 2/5 › + trên thanh trên cùng, danh sách trang có hình thu nhỏ.
/// </summary>
public sealed partial class MainWindow
{
    private sealed class BoardPage
    {
        public InkEngine Engine { get; } = new();
        public (double Scale, double X, double Y)? View; // null: chưa mở lần nào, vừa khung khi mở
        public WriteableBitmap? Thumb; // hình thu nhỏ khi trang không mở (chỉ trang đang mở mới sửa được)
    }

    private List<BoardPage> _pages = [];
    private BoardPage _page = new();

    private InkEngine _engine => _page.Engine;
    private int PageIndex => Math.Max(0, _pages.IndexOf(_page));

    /// <summary>Dựng các trang từ file; <paramref name="index"/> là trang mở đầu tiên.</summary>
    private void LoadPages(BoardDocument doc, int index)
    {
        CloseFlyouts(); // danh sách trang đang mở là của bảng cũ
        _pages = doc.ReadPages().Select(p =>
        {
            var page = new BoardPage();
            page.Engine.Load(p.Strokes.Select(s => s.ToEngine()).ToList(), GraphObject.Split(p.Objects)); // file cũ: đồ thị nằm trong công thức
            return page;
        }).ToList();
        _page = _pages[Math.Min(index, _pages.Count - 1)];
        _engine.SnapEnabled = Prefs.Current.Snap;
        UpdatePageNav();
    }

    // shortcut: mỗi lần tự lưu ghi lại mọi trang trên luồng giao diện (20 trang × 300 nét: 0,3–0,4 s) — lưu ở luồng nền khi bảng thật chạm cỡ đó.
    private List<PageJson> PagesToSave() => _pages.Select(p => new PageJson
    {
        Strokes = p.Engine.Strokes.Select(StrokeJson.FromEngine).ToList(),
        Objects = p.Engine.Objects.ToList(),
    }).ToList();

    // ---------------- Chuyển, thêm, xoá, sắp xếp ----------------

    /// <summary>
    /// Kết thúc mọi việc đang dở trên trang này trước khi rời đi: nét, kéo, nhận diện, phép giải, tham số chưa ghi.
    /// false nếu còn ô đang gõ: không được làm mất chữ của người dùng.
    /// </summary>
    private bool LeavePage()
    {
        if (EditorOpen)
        {
            ShowToast(L.T("pageEditing"), ToastKind.Info, duration: TimeSpan.FromSeconds(4));
            return false;
        }
        StopPointer();
        CommitGraph();
        _explore = null;
        DismissAi();
        CancelSolve();
        ClearPick();
        _selectedId = null;
        if (_toastKind == ToastKind.Info) HideToast(); // gợi ý và nút Hoàn tác ở đó thuộc về trang cũ
        _page.View = (_scale, _offsetX, _offsetY);
        return true;
    }

    private void ShowPage(BoardPage page)
    {
        _page = page;
        page.Thumb = null;
        TrimImages();
        _engine.SnapEnabled = Prefs.Current.Snap;
        if (page.View is { } v) (_scale, _offsetX, _offsetY) = v;
        else ViewFit();
        UpdatePageNav();
        MarkFrame();
        // Trình chiếu không có thanh trên cùng: báo ngắn đang ở trang nào.
        if (!_presenting) return;
        _presentPill.Visibility = Visibility.Collapsed; // cùng chỗ với thông báo
        ShowToast(L.T("pageOf", PageIndex + 1, _pages.Count), ToastKind.Info, duration: TimeSpan.FromSeconds(1.5));
    }

    private void GoToPage(int index)
    {
        if (index < 0 || index >= _pages.Count || _pages[index] == _page || !LeavePage()) return;
        ShowPage(_pages[index]);
    }

    /// <summary>Trang trống ngay sau trang đang mở.</summary>
    private void AddPage() => InsertPage(new BoardPage(), PageIndex + 1);

    private void InsertPage(BoardPage page, int index)
    {
        if (_board is null || !LeavePage()) return;
        _pages.Insert(Math.Min(index, _pages.Count), page);
        ShowPage(page);
        ScheduleSave();
    }

    private void DuplicatePage(BoardPage source)
    {
        if (_board is null || !_pages.Contains(source)) return;
        CommitGraph();
        var copy = new BoardClip(_board.Id, source.Engine.Strokes, source.Engine.Objects).Copy(0, 0); // Id mới cho mọi thứ
        var page = new BoardPage { View = source == _page ? (_scale, _offsetX, _offsetY) : source.View };
        page.Engine.Load(copy.Strokes, copy.Objects);
        InsertPage(page, _pages.IndexOf(source) + 1);
    }

    private void MovePage(BoardPage page, int by)
    {
        int from = _pages.IndexOf(page), to = from + by;
        if (from < 0 || to < 0 || to >= _pages.Count) return;
        _pages.RemoveAt(from);
        _pages.Insert(to, page);
        UpdatePageNav();
        ScheduleSave();
    }

    /// <summary>Không hỏi trước, nhưng lấy lại được bằng nút Hoàn tác (kèm cả lịch sử hoàn tác của trang đó).</summary>
    private void DeletePage(BoardPage page)
    {
        int index = _pages.IndexOf(page);
        if (index < 0 || _pages.Count == 1 || page == _page && !LeavePage()) return;
        _pages.RemoveAt(index);
        if (page == _page) ShowPage(_pages[Math.Min(index, _pages.Count - 1)]);
        else UpdatePageNav();
        ScheduleSave();
        var pages = _pages;
        ShowToast(L.T("pageDeleted", index + 1), ToastKind.Ok, L.T("undoAction"), () =>
        {
            if (_pages != pages) return; // đã mở bảng khác
            // Trả trang về trước, rồi mới thử mở nó: đang có ô sửa dở thì vẫn không mất trang.
            _pages.Insert(Math.Min(index, _pages.Count), page);
            UpdatePageNav();
            ScheduleSave();
            GoToPage(_pages.IndexOf(page));
            if (_pagesFlyout.Visibility == Visibility.Visible) RenderPageList();
        }, TimeSpan.FromSeconds(10));
    }

    // ---------------- Cụm ‹ 2/5 › + ----------------

    private Button _prevPage = null!, _nextPage = null!, _pageBtn = null!, _addPage = null!;
    private TextBlock _pageLabel = null!, _presentLabel = null!;
    private Button _presentPrev = null!, _presentNext = null!;
    private StackPanel _presentNav = null!; // ‹ 2/5 › trên thanh công cụ, chỉ khi trình chiếu bảng nhiều trang: bút, cảm ứng không có PageUp/PageDown
    private Border _pagesFlyout = null!;

    private Border BuildPageNav()
    {
        Button Nav(string icon, Action act)
        {
            var b = Ui.Btn(Ui.Icon(icon, 20, Tok.Ink), 44, 44, 9, Tok.Transparent, Tok.Subtle, Tok.Ink);
            b.Click += (_, _) => { CloseFlyouts(); act(); }; // danh sách trang đang mở sẽ cũ
            return b;
        }
        _prevPage = Nav(Ico.Left, () => GoToPage(PageIndex - 1));
        _nextPage = Nav(Ico.Right, () => GoToPage(PageIndex + 1));
        _addPage = Nav(Ico.Plus, AddPage);
        _pageLabel = new TextBlock { FontSize = 14, FontFamily = Tok.Mono, Foreground = Tok.Ink };
        _pageBtn = Ui.Btn(_pageLabel, 0, 44, 9, Tok.Transparent, Tok.Subtle, Tok.Ink);
        _pageBtn.MinWidth = 52;
        _pageBtn.Click += (_, _) => TogglePageList();
        _presentPrev = ChromeButton(Ui.Icon(Ico.Left, 24, Tok.ChromeText));
        _presentNext = ChromeButton(Ui.Icon(Ico.Right, 24, Tok.ChromeText));
        _presentPrev.Click += (_, _) => GoToPage(PageIndex - 1);
        _presentNext.Click += (_, _) => GoToPage(PageIndex + 1);
        _presentLabel = Ui.Text("", 14, Tok.ChromeText, font: Tok.Mono);
        _presentLabel.VerticalAlignment = VerticalAlignment.Center;
        _presentLabel.TextAlignment = TextAlignment.Center;
        _presentLabel.MinWidth = 40; // số trang đổi không xô lệch nút
        _presentNav = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 2,
            Children = { _presentPrev, _presentLabel, _presentNext, Ui.Separator() },
        };
        Loc(() =>
        {
            Tip(_presentPrev, L.T("prevPage") + " · PageUp");
            Tip(_presentNext, L.T("nextPage") + " · PageDown");
            Tip(_prevPage, L.T("prevPage") + " · PageUp");
            Tip(_nextPage, L.T("nextPage") + " · PageDown");
            Tip(_addPage, L.T("addPage"));
            UpdatePageNav();
        });
        return new Border
        {
            BorderBrush = Tok.LinePaper, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { _prevPage, _pageBtn, _nextPage, _addPage } },
        };
    }

    private void UpdatePageNav()
    {
        int count = Math.Max(1, _pages.Count);
        _presentNav.Visibility = _presenting && count > 1 ? Visibility.Visible : Visibility.Collapsed;
        _pageLabel.Text = _presentLabel.Text = $"{PageIndex + 1}/{count}";
        Tip(_pageBtn, L.T("pageOf", PageIndex + 1, count) + " · " + L.T("pageList"));
        foreach (var (b, can) in new[]
        {
            (_prevPage, PageIndex > 0), (_presentPrev, PageIndex > 0),
            (_nextPage, PageIndex < count - 1), (_presentNext, PageIndex < count - 1),
        })
        {
            b.IsEnabled = can;
            b.Opacity = can ? 1 : 0.38;
        }
    }

    // ---------------- Danh sách trang ----------------

    private const int ThumbWidth = 128, ThumbHeight = 80;

    private Border BuildPageList()
    {
        _pagesFlyout = Flyout(396);
        _pagesFlyout.HorizontalAlignment = HorizontalAlignment.Right;
        _pagesFlyout.VerticalAlignment = VerticalAlignment.Top;
        _pagesFlyout.Margin = new Thickness(0, 8, 8, 0);
        _pagesFlyout.Padding = new Thickness(12);
        return _pagesFlyout;
    }

    private readonly Dictionary<BoardPage, Image> _thumbs = [];
    private bool _fillingThumbs;

    private bool ImagesReady(BoardPage page) => ImageFiles(page.Engine.Objects).All(f => _images.GetValueOrDefault(f) is not null);

    /// <summary>Hình thu nhỏ của các trang có ảnh chưa nạp: nạp, vẽ rồi bỏ từng trang một, để đề PDF dài không chiếm hết bộ nhớ.</summary>
    private async void FillThumbnails()
    {
        if (_fillingThumbs) return;
        _fillingThumbs = true;
        try
        {
            while (_pagesFlyout.Visibility == Visibility.Visible && _thumbs.FirstOrDefault(t => t.Value.Source is null && t.Key.Engine.Objects.Count > 0) is { Key: { } page })
            {
                using var images = await WaitForImages(page.Engine.Objects);
                if (!_thumbs.TryGetValue(page, out var image)) continue; // trang đã bị xoá, danh sách đã dựng lại
                var thumb = Thumbnail(page.Engine);
                if (page != _page) page.Thumb = thumb;
                if (thumb is null) _thumbs.Remove(page); // không có gì để vẽ
                image.Source = thumb;
            }
        }
        catch (Exception ex) { App.LogCrash(ex); }
        finally { _fillingThumbs = false; }
    }

    private void TogglePageList()
    {
        if (_pagesFlyout.Visibility == Visibility.Visible) { CloseFlyouts(animate: true); return; }
        CloseFlyouts();
        CommitGraph(); // hình thu nhỏ đúng với những gì đang thấy
        Anim.OnShow(_pagesFlyout, 180);
        _pagesFlyout.Visibility = Visibility.Visible;
        RenderPageList(_page);
    }

    /// <summary><paramref name="focus"/>, <paramref name="action"/>: dòng và nút nhận focus sau khi dựng lại (0 = chính trang đó).</summary>
    private void RenderPageList(BoardPage? focus = null, int action = 0)
    {
        double scrolled = (_pagesFlyout.Child as ScrollViewer)?.VerticalOffset ?? 0;
        var list = new StackPanel { Spacing = 4 };
        _thumbs.Clear();
        Button? target = null;
        foreach (var page in _pages)
        {
            var buttons = PageRow(page, list);
            if (page == focus) target = buttons[action].IsEnabled ? buttons[action] : buttons[0];
        }
        var add = MenuItem(Ico.Plus, L.T("addPage"), "", Tok.Ink, AddPage);
        list.Children.Add(add);
        var scroll = MenuScroll(list);
        _pagesFlyout.Child = scroll;
        _pagesFlyout.UpdateLayout();
        scroll.ChangeView(null, scrolled, null, disableAnimation: true);
        target?.Focus(FocusState.Programmatic);
        FillThumbnails();
    }

    /// <summary>Một dòng: hình thu nhỏ (bấm để mở), lên, xuống, nhân bản, xoá.</summary>
    private Button[] PageRow(BoardPage page, StackPanel list)
    {
        int index = _pages.IndexOf(page);
        bool current = page == _page;
        var number = Ui.Text($"{index + 1}", 14, current ? Tok.Accent : Tok.InkSoft, FontWeights.SemiBold, Tok.Mono);
        number.Width = 24;
        number.VerticalAlignment = VerticalAlignment.Center;
        // Ảnh chưa nạp: để trống, FillThumbnails vẽ sau.
        var thumb = page.Thumb ?? (ImagesReady(page) ? Thumbnail(page.Engine) : null);
        if (!current) page.Thumb = thumb;
        var picture = _thumbs[page] = new Image { Source = thumb, Width = ThumbWidth, Height = ThumbHeight, Stretch = Stretch.Uniform };
        var open = Ui.Btn(new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 4,
            Children =
            {
                number,
                new Border
                {
                    BorderBrush = current ? Tok.Accent : Tok.LinePaper, BorderThickness = new Thickness(2),
                    Background = Tok.PaperB,
                    Child = picture,
                },
            },
        }, 0, ThumbHeight + 12, 8, Tok.Transparent, Tok.Subtle, Tok.Ink);
        open.Padding = new Thickness(4, 0, 4, 0);
        AutomationProperties.SetName(open, L.T("pageOf", index + 1, _pages.Count) + (current ? ", " + L.T("openNow") : ""));
        open.Click += (_, _) => { CloseFlyouts(animate: true); GoToPage(_pages.IndexOf(page)); };

        Button Act(string icon, Brush fg, string tip, bool enabled, Action act)
        {
            var b = Ui.Btn(Ui.Icon(icon, 20, fg), 44, 44, 8, Tok.Transparent, Tok.Subtle, fg);
            b.IsEnabled = enabled;
            b.Opacity = enabled ? 1 : 0.38;
            Tip(b, L.T(tip) + " · " + L.T("pageOf", index + 1, _pages.Count));
            b.Click += (_, _) => act();
            return b;
        }
        Button[] all =
        [
            open,
            Act(Ico.Up, Tok.Ink, "pageUp", index > 0, () => { MovePage(page, -1); RenderPageList(page, 1); }),
            Act(Ico.Down, Tok.Ink, "pageDown", index < _pages.Count - 1, () => { MovePage(page, 1); RenderPageList(page, 2); }),
            Act(Ico.Duplicate, Tok.Ink, "pageCopy", true, () => { DuplicatePage(page); RenderPageList(_page); }),
            Act(Ico.Clear, Tok.Danger, "pageDelete", _pages.Count > 1, () => { DeletePage(page); RenderPageList(_page); }),
        ];
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var b in all) { b.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(b); }
        list.Children.Add(row);
        return all;
    }

    /// <summary>Hình thu nhỏ cả trang, vẽ đúng cỡ điểm ảnh của màn hình. Trang mới có vài nét thì không phóng to nét lên.</summary>
    private WriteableBitmap? Thumbnail(InkEngine page)
    {
        if (ContentBounds(page) is not { } bounds) return null;
        double w = Math.Max(640, bounds.Width * 1.1), h = Math.Max(400, bounds.Height * 1.1);
        double x = (bounds.X0 + bounds.X1 - w) / 2, y = (bounds.Y0 + bounds.Y1 - h) / 2;
        double scale = Math.Min(ThumbWidth / w, ThumbHeight / h) * (Content.XamlRoot?.RasterizationScale ?? 1);
        using var image = RenderToImage(page.Strokes, page.Objects, new Rect2(x, y, x + w, y + h), 0, scale, Tok.Paper);
        var bitmap = new WriteableBitmap((int)image.SizeInPixels.Width, (int)image.SizeInPixels.Height);
        image.GetPixelBytes(bitmap.PixelBuffer);
        return bitmap;
    }
}
