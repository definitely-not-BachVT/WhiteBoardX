using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;
using WbxEngine.Board;
using WbxEngine.Ink;

namespace Wbx.App;

// Ảnh đề bài (object image): dán, kéo thả file; luôn nằm dưới mực để viết lên được; khoá làm nền để khỏi kéo nhầm.
public sealed partial class MainWindow
{
    private const int MaxImagePixels = 2560;             // cạnh dài khi lưu: đủ nét ở 2× trên màn 1280
    private const long MaxImageBytes = 50L << 20, MaxDecodePixels = 100_000_000;
    private static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".tif", ".tiff"];

    /// <summary>Ảnh đã giải mã của trang đang mở, theo tên file; null = đang nạp hoặc không đọc được.</summary>
    private readonly Dictionary<string, CanvasBitmap?> _images = [];
    private readonly List<string> _pinnedImages = []; // đang cần cho việc xuất, sao chép, hình thu nhỏ

    private static bool IsImageFile(IStorageItem item) =>
        item is StorageFile f && ImageExtensions.Contains(f.FileType.ToLowerInvariant());

    /// <summary>Các nguồn ảnh trong clipboard hoặc gói kéo thả: file ảnh trước, rồi ảnh thô (chụp màn hình).</summary>
    private static async Task<List<IRandomAccessStreamReference>> ImagesIn(DataPackageView data)
    {
        if (data.Contains(StandardDataFormats.StorageItems))
        {
            var files = (await data.GetStorageItemsAsync()).Where(IsImageFile).Cast<IRandomAccessStreamReference>().ToList();
            if (files.Count > 0) return files;
        }
        return data.Contains(StandardDataFormats.Bitmap) ? [await data.GetBitmapAsync()] : [];
    }

    /// <summary>Đặt từng ảnh lên bảng; <paramref name="at"/> (tọa độ board) là chỗ thả, null thì giữa màn.</summary>
    private async Task PlaceImages(IReadOnlyList<IRandomAccessStreamReference> sources, Point? at = null)
    {
        var (boardId, page) = (_board?.Id, _page);
        foreach (var source in sources)
        {
            try
            {
                var (bytes, extension, width, height) = await EncodeImage(source);
                if (boardId is null || _board?.Id != boardId || _page != page) return; // đã sang bảng, trang khác trong lúc giải mã
                var file = _store.SaveImage(boardId, bytes, extension);
                PlaceImage(file, width, height, at);
                if (at is { } p) at = new Point(p.X + 24 / _scale, p.Y + 24 / _scale); // thả nhiều file: xếp lệch nhau
            }
            catch (Exception ex)
            {
                bool tooBig = ex is ImageTooLargeException;
                if (!tooBig) App.LogCrash(ex);
                ShowToast(L.T(tooBig ? "imageTooLarge" : "imageBad"), ToastKind.Error, duration: TimeSpan.FromSeconds(6));
            }
        }
    }

    private sealed class ImageTooLargeException : Exception;

    /// <summary>
    /// Giải mã (thu nhỏ khi cần, xoay theo EXIF) rồi mã hoá lại: ảnh JPEG giữ JPEG, còn lại PNG. Mã hoá lại cũng bỏ
    /// luôn thông tin vị trí chụp trong ảnh điện thoại.
    /// </summary>
    private static async Task<(byte[] Bytes, string Extension, double Width, double Height)> EncodeImage(IRandomAccessStreamReference source)
    {
        using var input = await source.OpenReadAsync();
        if (input.Size > (ulong)MaxImageBytes) throw new ImageTooLargeException();
        var decoder = await BitmapDecoder.CreateAsync(input);
        if ((long)decoder.PixelWidth * decoder.PixelHeight > MaxDecodePixels) throw new ImageTooLargeException();
        double shrink = Math.Min(1, (double)MaxImagePixels / Math.Max(decoder.PixelWidth, decoder.PixelHeight));
        var transform = new BitmapTransform
        {
            ScaledWidth = (uint)Math.Max(1, Math.Round(decoder.PixelWidth * shrink)),
            ScaledHeight = (uint)Math.Max(1, Math.Round(decoder.PixelHeight * shrink)),
            InterpolationMode = BitmapInterpolationMode.Fant,
        };
        using var software = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform,
            ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb);
        bool jpeg = decoder.DecoderInformation.CodecId == BitmapDecoder.JpegDecoderId;
        using var output = new InMemoryRandomAccessStream();
        using (var bitmap = CanvasBitmap.CreateFromSoftwareBitmap(CanvasDevice.GetSharedDevice(), software))
            await bitmap.SaveAsync(output, jpeg ? CanvasBitmapFileFormat.Jpeg : CanvasBitmapFileFormat.Png, 0.92f);
        var bytes = new byte[output.Size];
        await output.AsStreamForRead().ReadExactlyAsync(bytes);
        return (bytes, jpeg ? ".jpg" : ".png", software.PixelWidth, software.PixelHeight);
    }

    /// <summary>Ảnh mới cỡ thật trên màn (thu lại nếu quá 60% bề ngang hay 70% chiều cao), được chọn sẵn.</summary>
    private void PlaceImage(string file, double pixelWidth, double pixelHeight, Point? at)
    {
        double dpi = Content.XamlRoot?.RasterizationScale ?? 1;
        double fit = Math.Min(1 / dpi, Math.Min(_overlay.ActualWidth * 0.6 / pixelWidth, _overlay.ActualHeight * 0.7 / pixelHeight));
        var center = at ?? ToBoard(new Point(_overlay.ActualWidth / 2, _overlay.ActualHeight / 2), _scale, _offsetX, _offsetY);
        double limit = ImageObject.MaxSide / Math.Max(pixelWidth, pixelHeight), size = Math.Min(fit / _scale, limit);
        var props = new ImageProps { File = file, Width = pixelWidth * size, Height = pixelHeight * size };
        (props.X, props.Y) = (center.X - props.Width / 2, center.Y - props.Height / 2);
        if (at is null) (props.X, props.Y) = FreeSpot(ImageObject.Bounds(props), avoidInk: true);
        var id = Guid.NewGuid().ToString("n");
        if (!_engine.AddObject(ImageObject.Create(id, props))) // đang vẽ dở một nét
        {
            ShowToast(L.T("imageBusy"), ToastKind.Info, duration: TimeSpan.FromSeconds(4));
            return;
        }
        ClearPick();
        _selectedId = id;
        if (_mode == Mode.Select) _pick = HitAt(new Point(props.X + props.Width / 2, props.Y + props.Height / 2));
        if (_pick is not null) SyncPickedFormula();
        ScheduleSave();
        MarkFrame();
    }

    // ---------------- Kéo thả file ----------------

    private void EnableImageDrop()
    {
        _overlay.AllowDrop = true;
        _overlay.DragOver += (_, e) =>
        {
            if (EditorOpen || !(e.DataView.Contains(StandardDataFormats.StorageItems) || e.DataView.Contains(StandardDataFormats.Bitmap))) return;
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.DragUIOverride.Caption = L.T("imageDrop");
        };
        _overlay.Drop += async (_, e) =>
        {
            if (EditorOpen) return;
            var at = ToBoard(e.GetPosition(_overlay), _scale, _offsetX, _offsetY);
            var deferral = e.GetDeferral();
            List<IRandomAccessStreamReference> images = [];
            List<StorageFile> pdfs = [];
            try
            {
                pdfs = await PdfsIn(e.DataView);
                if (pdfs.Count == 0) images = await ImagesIn(e.DataView);
            }
            catch (Exception ex) { App.LogCrash(ex); }
            finally { deferral.Complete(); }
            if (pdfs.Count > 0) await OpenPdf(pdfs[0]);
            else if (images.Count == 0) ShowToast(L.T("imageDropOther"), ToastKind.Info, duration: TimeSpan.FromSeconds(4));
            else await PlaceImages(images, at);
        };
    }

    // ---------------- Vẽ ----------------

    private void ForgetImages()
    {
        foreach (var bitmap in _images.Values) bitmap?.Dispose();
        _images.Clear();
    }

    private static IEnumerable<string> ImageFiles(IEnumerable<ObjectJson> objects) =>
        objects.Select(ImageObject.Read).OfType<ImageProps>().Select(p => p.File).Distinct();

    /// <summary>Bỏ ảnh của các trang không mở (mỗi trang PDF gần 20 MB); quay lại trang đó thì nạp lại.</summary>
    private void TrimImages()
    {
        var keep = ImageFiles(_engine.Objects).Concat(_pinnedImages).ToHashSet();
        foreach (var file in _images.Keys.Where(f => !keep.Contains(f)).ToList())
        {
            _images[file]?.Dispose();
            _images.Remove(file); // đang nạp dở: LoadImage thấy mất chỗ thì tự bỏ
        }
    }

    private async Task LoadImage(string file)
    {
        if (_board?.Id is not { } boardId || !_images.TryAdd(file, null)) return;
        if (_store.ImagePath(boardId, file) is not { } path) return; // thiếu file: khung thay thế
        CanvasBitmap? bitmap = null;
        try
        {
            // Nạp qua bộ nhớ: nạp thẳng từ đường dẫn thì file bị giữ khoá, xoá bảng sẽ bỏ sót ảnh.
            using var stream = new MemoryStream(await File.ReadAllBytesAsync(path)).AsRandomAccessStream();
            bitmap = await CanvasBitmap.LoadAsync(CanvasDevice.GetSharedDevice(), stream, 96);
        }
        catch (Exception ex) { App.LogCrash(ex); }
        if (bitmap is null) return;
        if (_board?.Id != boardId || !_images.TryGetValue(file, out var current) || current is not null) { bitmap.Dispose(); return; }
        _images[file] = bitmap;
        _committed.Invalidate();
    }

    /// <summary>Vẽ ảnh, gọi trước lớp mực. Ảnh chưa nạp thì hiện khung xám rồi tự vẽ lại khi nạp xong.</summary>
    private void DrawImages(CanvasDrawingSession s, IEnumerable<ObjectJson> objects)
    {
        foreach (var obj in objects)
        {
            if (ImageObject.Read(obj) is not { } p) continue;
            var rect = new Rect(p.X, p.Y, p.Width, p.Height);
            if (_images.TryGetValue(p.File, out var bitmap) && bitmap is not null && bitmap.Device != s.Device)
            {
                bitmap.Dispose(); // card đồ hoạ bị khởi động lại: ảnh cũ thuộc thiết bị đã mất
                _images.Remove(p.File);
                bitmap = null;
            }
            if (bitmap is not null)
            {
                s.DrawImage(bitmap, rect, bitmap.Bounds, 1, CanvasImageInterpolation.HighQualityCubic);
                continue;
            }
            _ = LoadImage(p.File);
            s.FillRectangle(rect, Tok.C(0xFFECEAE4));
            if (_board is null || _store.ImagePath(_board.Id, p.File) is not null) continue;
            using var format = new CanvasTextFormat
            {
                FontFamily = "Segoe UI", FontSize = (float)Math.Clamp(p.Width / 16, 1, 200),
                HorizontalAlignment = CanvasHorizontalAlignment.Center, VerticalAlignment = CanvasVerticalAlignment.Center,
            };
            s.DrawText(L.T("imageMissing"), rect, Tok.C(0xFF5B616A), format);
        }
    }

    private sealed class ImagePin(Action act) : IDisposable { public void Dispose() => act(); }

    /// <summary>
    /// Chờ mọi ảnh trong các object này nạp xong (xuất PNG, PDF không được ra khung xám) và giữ chúng tới khi Dispose,
    /// dù người dùng chuyển trang giữa chừng.
    /// </summary>
    private async Task<IDisposable> WaitForImages(IEnumerable<ObjectJson> objects)
    {
        var files = ImageFiles(objects).ToList();
        _pinnedImages.AddRange(files);
        foreach (var file in files) await LoadImage(file);
        // Ảnh do lượt vẽ nạp dở: LoadImage ở trên trả về ngay, nên chờ thêm (tối đa 5 s).
        for (int i = 0; i < 100 && files.Any(f => _images.GetValueOrDefault(f) is null && _board is { } b && _store.ImagePath(b.Id, f) is not null); i++)
            await Task.Delay(50);
        return new ImagePin(() =>
        {
            foreach (var file in files) _pinnedImages.Remove(file);
            TrimImages();
        });
    }

    // ---------------- Thanh nổi ----------------

    private ImageProps? SelectedImage() => SelectedObject() is { } obj ? ImageObject.Read(obj) : null;

    private void ToggleImageLock()
    {
        if (_selectedId is not { } id || SelectedImage() is not { } p) return;
        p.Locked = !p.Locked;
        ClearPick(); // ảnh khoá không thuộc vùng chọn nữa
        _selectedId = id;
        if (_engine.UpdateObject(ImageObject.Create(id, p))) ScheduleSave();
        MarkFrame();
    }

    private void RenderImageBar(ImageProps p)
    {
        var tag = string.Join('|', "image", _selectedId, L.Vi, p.Locked);
        bool changed = _objectBar.Tag as string != tag;
        if (changed)
        {
            _objectBar.Tag = tag;
            var row = Row();
            if (!p.Locked) AddResizeButtons(row, "imageSize");
            row.Children.Add(CardButton(L.T(p.Locked ? "unlockImage" : "lockImage"), ToggleImageLock, primary: p.Locked, tip: L.T(p.Locked ? "unlockImageTip" : "lockImageTip")));
            row.Children.Add(CardButton(L.T("deleteObj"), DeleteSelected, tip: L.T("deleteObj") + " · Del"));
            _objectBar.Child = row;
            AutomationProperties.SetName(_objectBar, L.T(p.Locked ? "imageLockedName" : "imageName"));
        }
        _objectBar.Visibility = EditorOpen ? Visibility.Collapsed : Visibility.Visible;
        if (changed && FrameworkElementAutomationPeer.FromElement(_objectBar) is { } peer)
            peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
