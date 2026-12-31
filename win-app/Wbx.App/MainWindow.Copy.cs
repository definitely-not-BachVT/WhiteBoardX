using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.Graphics.Canvas;
using Microsoft.UI;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Streams;
using WbxEngine.Board;
using WbxEngine.Export;
using WbxEngine.Ink;

namespace Wbx.App;

/// <summary>Sao chép, dán, nhân bản vùng chọn (Ctrl+C/V/D); đổi màu, cỡ nét đã vẽ; xuất PDF (Ctrl+P).</summary>
public sealed partial class MainWindow
{
    private const string ClipFormat = "WhiteBoardX.Selection";
    private const ulong MaxClipBytes = 100_000_000;

    private BoardSelection? CurrentPick() =>
        _pick ?? (_selectedId is { } id ? BoardSelection.Of(_engine.Objects, id) : null);

    private BoardClip? SelectionClip()
    {
        CommitGraph(); // tham số, khung nhìn đang chờ ghi cũng được chép
        if (_board is null || CurrentPick() is not { } pick)
        {
            ShowToast(L.T("copyPick"), ToastKind.Info, duration: TimeSpan.FromSeconds(4));
            return null;
        }
        return BoardClip.Of(_board.Id, pick, _engine.Strokes, _engine.Objects);
    }

    /// <summary>
    /// Chép vùng chọn: dữ liệu gốc để dán lại vào bảng, kèm ảnh PNG để dán vào Word, Zalo, slide.
    /// </summary>
    private async void CopySelection()
    {
        if (SelectionClip() is not { } clip) return;
        try
        {
            var data = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
            // Stream chứ không phải chuỗi: định dạng riêng qua clipboard thật (nhất là sau khi đóng app) là khối byte.
            var raw = new InMemoryRandomAccessStream();
            await raw.WriteAsync(System.Text.Encoding.UTF8.GetBytes(clip.Serialize()).AsBuffer());
            raw.Seek(0);
            data.SetData(ClipFormat, raw);
            using var images = await WaitForImages(clip.Objects);
            var bounds = clip.Strokes.Select(InkArea).Concat(clip.Objects.Select(BoardObjects.Bounds).OfType<Rect2>()).Aggregate((a, b) => a.Union(b));
            using var image = RenderToImage(clip.Strokes, clip.Objects, bounds, 12, 2, Colors.White);
            var png = new InMemoryRandomAccessStream(); // clipboard giữ tới khi có nội dung khác
            await image.SaveAsync(png, CanvasBitmapFileFormat.Png);
            png.Seek(0);
            data.SetBitmap(RandomAccessStreamReference.CreateFromStream(png));
            Clipboard.SetContent(data);
            try { Clipboard.Flush(); } // còn dán được sau khi đóng app
            catch { /* chương trình khác đang giữ clipboard: vẫn dán được khi app còn mở */ }
            ShowToast(L.T("copied"), ToastKind.Ok, duration: TimeSpan.FromSeconds(3));
        }
        catch (Exception ex)
        {
            App.LogCrash(ex);
            ShowToast(L.T("copyErr"), ToastKind.Error, duration: TimeSpan.FromSeconds(6));
        }
    }

    private static Rect2 InkArea(Stroke s) => Rect2.Of(s).Inflate(InkTools.Thickness(s.Tool, s.Width) * 0.8); // 0.8: lực bút làm nét dày tới 1,6 lần

    private void DuplicateSelection()
    {
        if (SelectionClip() is { } clip) InsertClip(clip.Copy(24 / _scale, 24 / _scale));
    }

    private static async Task<BoardClip?> ClipIn(DataPackageView content)
    {
        if (!content.Contains(ClipFormat)) return null;
        var data = await content.GetDataAsync(ClipFormat);
        if (data is not IRandomAccessStream source) return BoardClip.TryParse(data as string);
        using var stream = source.CloneStream();
        if (stream.Size > MaxClipBytes) return null;
        var bytes = new byte[stream.Size];
        await stream.AsStreamForRead().ReadExactlyAsync(bytes);
        return BoardClip.TryParse(bytes);
    }

    /// <summary>Dán vùng chọn vào giữa màn (tránh đè thứ đã có). Từ bảng khác thì chép cả file ảnh sang.</summary>
    private void PasteClip(BoardClip clip)
    {
        if (_board is null) return;
        if (clip.BoardId != _board.Id)
            foreach (var file in clip.Objects.Select(ImageObject.Read).OfType<ImageProps>().Select(p => p.File).Distinct())
                if (_store.ImagePath(clip.BoardId, file) is { } path)
                    try { _store.SaveImage(_board.Id, File.ReadAllBytes(path), Path.GetExtension(path)); }
                    catch (Exception ex) { App.LogCrash(ex); } // ảnh hiện khung "Không tìm thấy ảnh"
        var (b, c) = (clip.Bounds, ViewCenterAnchor());
        var box = new Rect2(c.X0 - b.Width / 2, c.Y0 - b.Height / 2, c.X0 + b.Width / 2, c.Y0 + b.Height / 2);
        var (x, y) = FreeSpot(box, avoidInk: true);
        InsertClip(clip.Copy(x - b.X0, y - b.Y0));
    }

    /// <summary>Bản sao được chọn sẵn bằng công cụ Chọn, để kéo ngay tới chỗ cần.</summary>
    private void InsertClip(BoardClip copy)
    {
        if (_engine.Insert(copy) is not { } added) return;
        DismissAi();
        ClearPick();
        SetMode(Mode.Select);
        _pick = added;
        SyncPickedFormula();
        ScheduleSave();
        MarkFrame();
    }

    // ---------------- Đổi màu, cỡ của nét đã vẽ ----------------

    /// <summary>Áp màu hoặc cỡ vừa chọn ở bảng màu lên các nét đang được chọn (nếu có).</summary>
    private void RestylePick(string? color = null, double? width = null)
    {
        if (_pick is not { Picks.Count: > 0 } pick) return;
        ChangePickedInk(pick, s =>
        {
            var c = s.Clone();
            (c.Color, c.Width) = (color ?? c.Color, width ?? c.Width);
            return c;
        });
    }

    /// <summary>Chỉ có nét trong vùng chọn thì kéo góc để đổi cỡ được; có lẫn công thức, ảnh thì không.</summary>
    private BoardSelection? InkPick() => _pick is { ObjectIds.Count: 0, Picks.Count: > 0 } pick ? pick : null;

    private void ScalePick(double factor)
    {
        if (InkPick() is { } pick && LimitScale(pick, factor) is var f && f != 1)
            ChangePickedInk(pick, s => s.Scaled(f, pick.Bounds.X0, pick.Bounds.Y0));
    }

    private static double LimitScale(BoardSelection pick, double factor)
    {
        double side = Math.Max(pick.Bounds.Width, pick.Bounds.Height);
        return Math.Clamp(factor, Math.Min(1, 8 / side), Math.Max(1, 20_000 / side));
    }

    private void ChangePickedInk(BoardSelection pick, Func<Stroke, Stroke> change)
    {
        DismissAi();
        if (_engine.ChangeInk(pick, change) is not { } next) return;
        _pick = next;
        SyncPickedFormula();
        ScheduleSave();
        MarkFrame();
    }

    // ---------------- Xuất PDF ----------------

    /// <summary>Mọi trang của bảng thành PDF khổ A4, nền trắng để in, cùng thư mục với ảnh PNG. Mỗi trang bảng bắt đầu ở tờ mới; trang trống bỏ qua.</summary>
    private async void ExportPdf()
    {
        CommitGraph();
        var (boardId, ruled) = (_board?.Id, _board?.Ruled == true);
        // Chốt nội dung: người dùng có thể vẽ tiếp trong lúc nén từng tờ.
        var sheets = _pages.Select(p => (Strokes: p.Engine.Strokes.ToArray(), Objects: p.Engine.Objects.ToArray()))
            .Select(p => (p.Strokes, p.Objects, Layout: PdfPages.Split(p.Strokes.Where(s => s.Points.Count > 0 && s.Tool != InkTool.Eraser)
                .Select(InkArea).Concat(p.Objects.Select(BoardObjects.Bounds).OfType<Rect2>()).ToList())))
            .Where(p => p.Layout is not null).ToList();
        if (sheets.Count == 0) { ShowToast(L.T("exportEmpty"), ToastKind.Info, duration: TimeSpan.FromSeconds(4)); return; }
        try
        {
            var pages = new List<PdfImage>();
            foreach (var (strokes, objects, layout, area) in sheets.SelectMany(p => p.Layout!.Areas.Select(a => (p.Strokes, p.Objects, p.Layout, a))))
            {
                // Từng tờ một: nạp ảnh của mọi trang cùng lúc thì đề PDF dài tốn hàng trăm MB.
                using var images = await WaitForImages(objects);
                if (_board?.Id != boardId) { ShowToast(L.T("exportStopped"), ToastKind.Info, duration: TimeSpan.FromSeconds(6)); return; }
                var sheet = ruled ? layout.Sheet(area) : area;
                using var image = RenderToImage(strokes, objects, sheet, 0, 200 / 72.0 * layout.PointsPerUnit, Colors.White, ruled, ruled ? area : null); // 200 dpi
                using var jpeg = new InMemoryRandomAccessStream();
                await image.SaveAsync(jpeg, CanvasBitmapFileFormat.Jpeg, 0.92f);
                var bytes = new byte[jpeg.Size];
                await jpeg.AsStreamForRead().ReadExactlyAsync(bytes);
                pages.Add(new(bytes, (int)image.SizeInPixels.Width, (int)image.SizeInPixels.Height,
                    sheet.Width * layout.PointsPerUnit, sheet.Height * layout.PointsPerUnit, layout.PaperWidth, layout.PaperHeight));
            }
            var file = ExportPath("pdf");
            using (var output = File.Create(file)) PdfWriter.Write(output, pages);
            ShowToast(L.T("exportedPdf", pages.Count), ToastKind.Ok, L.T("openFolder"), () => ShowInFolder(file), TimeSpan.FromSeconds(4));
        }
        catch (Exception ex)
        {
            App.LogCrash(ex);
            ShowToast(L.T("exportPdfErr"), ToastKind.Error, L.T("retry"), ExportPdf, TimeSpan.FromSeconds(10));
        }
    }

    /// <summary>Pictures (hoặc thư mục được chỉ định)\WhiteBoardX\{tên bảng}-{giờ}.{đuôi}; tạo thư mục nếu chưa có.</summary>
    private string ExportPath(string extension, Environment.SpecialFolder folder = Environment.SpecialFolder.MyPictures)
    {
        var dir = Path.Combine(Environment.GetFolderPath(folder), "WhiteBoardX");
        Directory.CreateDirectory(dir);
        var safe = string.Concat((_board?.Name ?? "board").Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c));
        return Path.Combine(dir, $"{safe}-{DateTime.Now:yyyyMMdd-HHmmss}.{extension}");
    }

    private static void ShowInFolder(string file) =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") { UseShellExecute = true });
}
