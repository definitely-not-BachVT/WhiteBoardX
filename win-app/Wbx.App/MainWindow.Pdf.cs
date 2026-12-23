using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;
using WbxEngine.Board;
using WbxEngine.Export;
using Windows.ApplicationModel.DataTransfer;
using Windows.Data.Pdf;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Wbx.App;

// Nhập PDF (đề, giáo án): mỗi trang PDF thành một trang bảng mới có ảnh khoá làm nền, viết đè lên được ngay.
public sealed partial class MainWindow
{
    private const int MaxPdfPages = 50, MaxPdfMegabytes = 200;
    private const ulong MaxPngBytes = 2 << 20; // trang chữ thường vài trăm KB; trang quét thì JPEG gọn hơn nhiều lần

    private Action? _undoPdf; // nút Hoàn tác của lần nhập gần nhất

    private static async Task<List<StorageFile>> PdfsIn(DataPackageView data) =>
        !data.Contains(StandardDataFormats.StorageItems) ? []
            : (await data.GetStorageItemsAsync()).OfType<StorageFile>().Where(f => f.FileType.Equals(".pdf", StringComparison.OrdinalIgnoreCase)).ToList();

    private async void ImportPdf()
    {
        if (EditorOpen) return;
        try
        {
            var picker = new FileOpenPicker(AppWindow.Id);
            picker.FileTypeFilter.Add(".pdf");
            if (await picker.PickSingleFileAsync() is { } picked) await OpenPdf(await StorageFile.GetFileFromPathAsync(picked.Path));
        }
        catch (Exception ex)
        {
            App.LogCrash(ex);
            PdfFailed("pdfBad");
        }
    }

    private void PdfFailed(string key, params object[] args) => ShowToast(L.T(key, args), ToastKind.Error, duration: TimeSpan.FromSeconds(8));

    /// <summary>Mở file rồi hỏi chọn trang; xong khi thẻ đã hiện hoặc đã báo lỗi.</summary>
    private async Task OpenPdf(StorageFile file)
    {
        IRandomAccessStream? input = null;
        try
        {
            input = await file.OpenReadAsync();
            if (input.Size > (ulong)MaxPdfMegabytes << 20) { PdfFailed("pdfTooLarge", MaxPdfMegabytes); return; }
            var pdf = await PdfDocument.LoadFromStreamAsync(input);
            if (pdf.PageCount == 0) { PdfFailed("pdfBad"); return; }
            if (EditorOpen || _board is null) return; // đã mở thẻ khác trong lúc đọc file
            ShowPdfCard(file.Name, pdf, input);
            input = null; // thẻ giữ tới khi đóng
        }
        catch (Exception ex)
        {
            bool locked = (uint)ex.HResult is 0x8007052B or 0x80048040; // sai mật khẩu; mã hoá AES-256 (Windows không đọc, dù mở không cần mật khẩu)
            if (!locked) App.LogCrash(ex);
            PdfFailed(locked ? "pdfPassword" : "pdfBad");
        }
        finally { input?.Dispose(); }
    }

    private void ShowPdfCard(string name, PdfDocument pdf, IRandomAccessStream input)
    {
        int count = (int)pdf.PageCount;
        CloseFlyouts();
        DismissAi();
        string title = L.T("importPdfCmd");
        var info = Ui.Text(L.T("pdfInfo", name, count), 14, Tok.Ink);
        info.TextWrapping = TextWrapping.Wrap;
        info.MaxWidth = 380;
        info.HorizontalAlignment = HorizontalAlignment.Left;
        var box = new TextBox { Text = count == 1 ? "1" : $"1-{Math.Min(count, MaxPdfPages)}", Width = 380 };
        AutomationProperties.SetName(box, L.T("pdfPages"));
        AutomationProperties.SetHelpText(box, L.T("pdfHint", MaxPdfPages));
        var error = InlineError();
        box.TextChanged += (_, _) => ShowInlineError(error, null, Tok.Danger);
        var choose = new StackPanel
        {
            Spacing = 4,
            Children = { Ui.Text(L.T("pdfPages"), 13, Tok.InkSoft), box, Ui.Text(L.T("pdfHint", MaxPdfPages), 13, Tok.InkSoft), error },
        };
        var bar = new ProgressBar { Width = 380 };
        var status = Ui.Text("", 14, Tok.Ink);
        var progress = new StackPanel { Spacing = 8, Visibility = Visibility.Collapsed, Children = { status, bar } };
        var card = new StackPanel { Spacing = 12, Children = { Ui.Text(title, 13, Tok.InkSoft, FontWeights.SemiBold), info, choose, progress } };
        var cancel = CardButton(L.T("cancel"), CloseEditor, tip: L.T("cancel") + " · Esc");
        Button add = null!;
        add = CardButton(L.T("pdfAdd") + "  ↵", Submit, primary: true, tip: L.T("pdfAdd") + " · Enter");
        card.Children.Add(Row(add, cancel));

        bool importing = false;
        async void Submit()
        {
            if (add.Visibility != Visibility.Visible) return;
            var pages = PageRange.Parse(box.Text, count);
            if (pages is null || pages.Count > MaxPdfPages)
            {
                ShowInlineError(error, pages is null ? L.T("pdfErrRange", count) : L.T("pdfErrMany", pages.Count, MaxPdfPages), Tok.Danger);
                box.Focus(FocusState.Programmatic);
                return;
            }
            importing = true;
            _overlay.Focus(FocusState.Programmatic); // không phải nút Huỷ: phím Enter còn giữ sẽ bấm luôn vào nó
            choose.Visibility = add.Visibility = Visibility.Collapsed;
            progress.Visibility = Visibility.Visible;
            bar.Maximum = pages.Count;
            // Huỷ, Esc, đổi bảng, bảng nạp lại đều đóng thẻ: dừng ở trang đang làm, chưa thêm gì vào bảng.
            await AddPdfPages(pdf, pages, () => EditorOpen && _editor.Child == card, done =>
            {
                bar.Value = done;
                status.Text = L.T("pdfProgress", Math.Min(done + 1, pages.Count), pages.Count);
            });
            input.Dispose();
        }

        box.KeyDown += (_, e) =>
        {
            if (e.Key != Windows.System.VirtualKey.Enter) return;
            e.Handled = true;
            Submit();
        };
        AutomationProperties.SetName(card, title);
        _editorSave = null;
        _editorClosed = () => { if (!importing) input.Dispose(); }; // đang dựng trang: dựng xong trang đó mới đóng file
        _editorAnchor = ViewCenterAnchor();
        _editor.Child = card;
        _editor.Visibility = Visibility.Visible;
        _aiCard.Visibility = _objectBar.Visibility = Visibility.Collapsed;
        card.Loaded += (_, _) => { box.Focus(FocusState.Programmatic); box.SelectAll(); };
        PositionAiLayer();
    }

    /// <summary>Dựng mọi trang xong mới thêm vào bảng: lỗi hay huỷ giữa chừng thì bảng không đổi.</summary>
    private async Task AddPdfPages(PdfDocument pdf, List<int> numbers, Func<bool> alive, Action<int> report)
    {
        string error = "pdfBad";
        try
        {
            var boardId = _board!.Id;
            var sheets = new List<(byte[] Bytes, string Extension, double Width, double Height)>();
            foreach (int number in numbers)
            {
                report(sheets.Count);
                sheets.Add(await RenderPdfPage(pdf, number - 1));
                if (!alive()) return;
            }
            report(sheets.Count);
            error = "pdfSaveErr";
            var files = await Task.Run(() => sheets.Select(s => _store.SaveImage(boardId, s.Bytes, s.Extension)).ToList());
            if (!alive()) return;
            CloseEditor(); // ô đang mở chặn chuyển trang
            InsertPdfPages(sheets.Select((s, i) =>
            {
                var page = new BoardPage();
                page.Engine.Load([], [ImageObject.Create(Guid.NewGuid().ToString("n"),
                    new ImageProps { File = files[i], Width = s.Width, Height = s.Height, Locked = true })]);
                return page;
            }).ToList());
        }
        catch (Exception ex)
        {
            App.LogCrash(ex);
            if (!alive()) return;
            CloseEditor();
            PdfFailed(error);
        }
    }

    private void InsertPdfPages(List<BoardPage> added)
    {
        var (from, pages) = (_page, _pages);
        if (!LeavePage()) return;
        pages.InsertRange(PageIndex + 1, added);
        ShowPage(added[0]);
        ScheduleSave();
        _undoPdf = () =>
        {
            if (_pages != pages) return; // đã mở bảng khác
            bool leaving = added.Contains(_page);
            if (leaving && !LeavePage()) return;
            if (pages.All(added.Contains)) pages.Add(from = new BoardPage()); // trang gốc đã bị xoá: bảng luôn còn một trang
            pages.RemoveAll(added.Contains);
            if (leaving) ShowPage(pages.Contains(from) ? from : pages[0]);
            else UpdatePageNav();
            ScheduleSave();
            if (_pagesFlyout.Visibility == Visibility.Visible) RenderPageList();
        };
        ShowToast(L.T("pdfDone", added.Count), ToastKind.Ok, L.T("undoAction"), _undoPdf, TimeSpan.FromSeconds(10));
    }

    private static async Task<(byte[] Bytes, string Extension, double Width, double Height)> RenderPdfPage(PdfDocument pdf, int index)
    {
        using var page = pdf.GetPage((uint)index);
        double shrink = MaxImagePixels / Math.Max(page.Size.Width, page.Size.Height);
        var options = new PdfPageRenderOptions
        {
            DestinationWidth = (uint)Math.Max(1, Math.Round(page.Size.Width * shrink)),
            DestinationHeight = (uint)Math.Max(1, Math.Round(page.Size.Height * shrink)),
        };
        async Task<byte[]> Render()
        {
            using var output = new InMemoryRandomAccessStream();
            await page.RenderToStreamAsync(output, options);
            var bytes = new byte[output.Size];
            output.Seek(0);
            await output.AsStreamForRead().ReadExactlyAsync(bytes);
            return bytes;
        }
        var (width, height) = PdfPages.FitSheet(page.Size.Width, page.Size.Height);
        var png = await Render();
        if ((ulong)png.Length <= MaxPngBytes) return (png, ".png", width, height);
        options.BitmapEncoderId = BitmapEncoder.JpegEncoderId;
        return (await Render(), ".jpg", width, height);
    }
}
