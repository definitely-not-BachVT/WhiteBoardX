using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.Graphics.Canvas;
using Windows.Foundation;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Media;
using Windows.Media.Audio;
using Windows.Media.Capture;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Render;
using Windows.Media.Transcoding;
using Windows.Storage.Streams;
using WinRT;

namespace Wbx.App;

/// <summary>
/// Ghi một cửa sổ + micro ra MP4 bằng API có sẵn của Windows. Cả hai luồng chạy theo một đồng hồ:
/// hình đứng yên thì lặp khung cuối, thiếu tiếng thì bù im lặng → thời lượng và độ khớp không phụ thuộc nguồn.
/// shortcut: MP4 không phân mảnh — app chết giữa chừng thì mất bản ghi; cần buổi dài an toàn hơn thì ghi theo đoạn.
/// </summary>
internal sealed class Recorder
{
    private const int Fps = 30, Rate = 48000, ChunkSamples = Rate / 10;
    private static readonly TimeSpan Frame = TimeSpan.FromSeconds(1.0 / Fps), Chunk = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan MicDelay = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan RestoreDelay = TimeSpan.FromMilliseconds(200); // cửa sổ vừa mở lại từ thu nhỏ: vài khung đầu còn đen

    private readonly object _gate = new();
    private readonly TaskCompletionSource _firstFrame = new();
    private IntPtr _window;
    private readonly Stopwatch _clock = new();
    private readonly CanvasDevice _device = new();
    private readonly Queue<short> _audio = new();
    private CanvasRenderTarget _latest = null!;
    private Pixels? _pixels; // điểm ảnh của _latest; null = hình đã đổi
    private readonly Stack<IBuffer> _free = new(); // cấp mảng 4 MB mới cho mỗi khung thì bộ nhớ phình vài trăm MB
    private Direct3D11CaptureFramePool _pool = null!;
    private GraphicsCaptureSession _session = null!;
    private SizeInt32 _poolSize;
    private AudioGraph? _graph;
    private long _frames, _chunks;
    private TimeSpan? _stopAt;
    private TimeSpan _holdUntil; // trước mốc này giữ hình cũ; đồng hồ trên nút dừng đổi 4 lần/giây nên luôn có khung mới sau đó
    private bool _released, _failed, _micLost, _minimized;

    /// <summary>Xong khi tệp MP4 đã đóng; lỗi nếu bộ mã hoá chết giữa chừng.</summary>
    public Task Completion { get; private set; } = Task.CompletedTask;
    public bool HasMic => _graph is not null && !_micLost; // rút micro giữa buổi: nút dừng báo "không tiếng"
    public TimeSpan Elapsed => _clock.Elapsed;

    public static async Task<Recorder> StartAsync(IntPtr window, string path, bool mic = true)
    {
        var r = new Recorder();
        try
        {
            await r.OpenAsync(window, path, mic);
            return r;
        }
        catch
        {
            r.Release();
            throw;
        }
    }

    public Task StopAsync()
    {
        lock (_gate) _stopAt ??= _clock.Elapsed;
        return Completion;
    }

    /// <summary>PCM 16-bit mono 48 kHz. Micro gọi hàm này; bài thử đẩy tiếng giả vào.</summary>
    public void PushAudio(ReadOnlySpan<short> samples)
    {
        lock (_gate)
        {
            // Mẫu phải nằm đúng mốc đồng hồ: micro khởi động trễ thì bù im lặng, không thì tiếng chạy trước hình.
            long missing = (long)(_clock.Elapsed.TotalSeconds * Rate) - samples.Length - (_chunks * ChunkSamples + _audio.Count);
            if (missing > ChunkSamples)
                for (long i = Math.Min(missing, Rate * 5); i > 0; i--) _audio.Enqueue(0);
            foreach (var s in samples) _audio.Enqueue(s);
            while (_audio.Count > Rate * 5) _audio.Dequeue(); // đủ chỗ cho bộ mã hoá chậm, không để trễ dồn mãi
        }
    }

    private async Task OpenAsync(IntPtr window, string path, bool mic)
    {
        _window = window;
        var item = ItemFor(window);
        _poolSize = item.Size;
        // H.264 cần kích thước chẵn; thu về tối đa 1920×1080. Cỡ video chốt ở đây, cửa sổ đổi cỡ thì co vào khung.
        double fit = Math.Min(1, Math.Min(1920.0 / _poolSize.Width, 1080.0 / _poolSize.Height));
        int width = (int)(_poolSize.Width * fit) & ~1, height = (int)(_poolSize.Height * fit) & ~1;
        _latest = new CanvasRenderTarget(_device, width, height, 96);
        using (var ds = _latest.CreateDrawingSession()) ds.Clear(Microsoft.UI.Colors.Black);

        if (mic) await OpenMicAsync();

        var video = VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Bgra8, (uint)width, (uint)height);
        video.FrameRate.Numerator = Fps;
        video.FrameRate.Denominator = 1;
        var videoStream = new VideoStreamDescriptor(video);
        var audioStream = new AudioStreamDescriptor(AudioEncodingProperties.CreatePcm(Rate, 1, 16));
        var source = new MediaStreamSource(videoStream, audioStream) { BufferTime = TimeSpan.Zero };
        source.Starting += (_, e) => e.Request.SetActualStartPosition(TimeSpan.Zero);
        source.SampleRequested += (_, e) => Supply(e.Request);

        var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);
        profile.Video.Width = (uint)width;
        profile.Video.Height = (uint)height;
        profile.Video.Bitrate = 4_000_000;
        profile.Video.FrameRate.Numerator = Fps;
        profile.Video.FrameRate.Denominator = 1;
        profile.Audio = AudioEncodingProperties.CreateAac(Rate, 1, 96_000);

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".part"; // MP4 chỉ mở được sau khi đóng: chưa xong thì không mang tên .mp4
        var file = new FileStream(temp, FileMode.Create, FileAccess.ReadWrite);
        try
        {
            var transcoder = new MediaTranscoder { HardwareAccelerationEnabled = true };
            var prepared = await transcoder.PrepareMediaStreamSourceTranscodeAsync(source, file.AsRandomAccessStream(), profile);
            if (!prepared.CanTranscode) throw new InvalidOperationException($"Transcode: {prepared.FailureReason}");

            _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(_device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, _poolSize);
            _pool.FrameArrived += (_, _) => Take();
            _session = _pool.CreateCaptureSession(item);
            await HideBorderAsync();
            _session.StartCapture();
            await Task.WhenAny(_firstFrame.Task, Task.Delay(1000)); // chạy đồng hồ khi đã có hình: khung đầu không đen
            _graph?.Start();
            _clock.Start();
            Completion = FinishAsync(prepared, file, temp, path);
        }
        catch
        {
            file.Dispose();
            File.Delete(temp);
            throw;
        }
    }

    private async Task FinishAsync(PrepareTranscodeResult prepared, FileStream file, string temp, string path)
    {
        bool done = false;
        try
        {
            await prepared.TranscodeAsync().AsTask().ConfigureAwait(false);
            done = true;
        }
        finally
        {
            Release();
            file.Dispose();
            if (done) File.Move(temp, path, overwrite: true);
            else File.Delete(temp);
        }
        // Một luồng đứt giữa chừng: giữ phần đã ghi nhưng không được báo là thành công.
        if (_failed) throw new InvalidOperationException("Recording stopped early");
    }

    private void Take()
    {
        try
        {
            lock (_gate)
            {
                if (_released) return;
                using var frame = _pool.TryGetNextFrame();
                if (IsIconic(_window)) _minimized = true;
                else if (_minimized)
                {
                    _minimized = false;
                    _holdUntil = _clock.Elapsed + RestoreDelay; // tính từ khung đầu tiên sau khi mở lại: máy khựng cũng không hết hạn sớm
                }
                if (frame is null || _minimized || _clock.Elapsed < _holdUntil) return; // thu nhỏ: giữ hình cuối, không ghi thanh tiêu đề tí hon
                var size = frame.ContentSize;
                if (size.Width < 1 || size.Height < 1) return;
                using (var bitmap = CanvasBitmap.CreateFromDirect3D11Surface(_device, frame.Surface))
                using (var ds = _latest.CreateDrawingSession())
                {
                    var from = new Rect(0, 0, Math.Min(size.Width, _poolSize.Width), Math.Min(size.Height, _poolSize.Height));
                    var into = _latest.Size;
                    double fit = Math.Min(into.Width / from.Width, into.Height / from.Height);
                    double w = from.Width * fit, h = from.Height * fit;
                    ds.Clear(Microsoft.UI.Colors.Black);
                    // Bộ mã hoá đọc ảnh RGB trong bộ nhớ từ dòng dưới lên: vẽ lật sẵn.
                    ds.Transform = Matrix3x2.CreateScale(1, -1, new Vector2(0, (float)into.Height / 2));
                    ds.DrawImage(bitmap, new Rect((into.Width - w) / 2, (into.Height - h) / 2, w, h), from);
                }
                Drop(_pixels);
                _pixels = null;
                _firstFrame.TrySetResult();
                if (size.Width != _poolSize.Width || size.Height != _poolSize.Height)
                {
                    _poolSize = size;
                    _pool.Recreate(_device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, size);
                }
            }
        }
        catch (Exception ex) { App.LogCrash(ex); } // mất một khung: giữ khung cũ
    }

    private async void Supply(MediaStreamSourceSampleRequest request)
    {
        var deferral = request.GetDeferral();
        try
        {
            if (request.StreamDescriptor is VideoStreamDescriptor) await SupplyVideoAsync(request);
            else await SupplyAudioAsync(request);
        }
        catch (Exception ex)
        {
            App.LogCrash(ex); // không có mẫu = kết thúc luồng
            lock (_gate) { _failed = true; _stopAt ??= _clock.Elapsed; }
        }
        finally { deferral.Complete(); }
    }

    private sealed class Pixels { public required IBuffer Buffer; public int Uses; }

    private void Drop(Pixels? pixels)
    {
        if (pixels is not null && --pixels.Uses == 0) _free.Push(pixels.Buffer);
    }

    /// <summary>Đợi tới lúc đồng hồ đạt <paramref name="due"/>; false nếu đã bấm dừng trước thời điểm <paramref name="start"/>.</summary>
    private async Task<bool> WaitAsync(TimeSpan start, TimeSpan due)
    {
        while (true)
        {
            lock (_gate) if (_stopAt is { } stop && start >= stop) return false;
            var wait = due - _clock.Elapsed;
            if (wait <= TimeSpan.Zero) return true;
            await Task.Delay(wait < Chunk ? wait : Chunk).ConfigureAwait(false);
        }
    }

    private async Task SupplyVideoAsync(MediaStreamSourceSampleRequest request)
    {
        var at = Frame * _frames;
        if (!await WaitAsync(at, at)) return;
        lock (_gate)
        {
            if (_released) return;
            if (IsIconic(_window)) _minimized = true; // lúc thu nhỏ có thể không có khung nào tới Take
            // Giao điểm ảnh qua bộ nhớ thường: giao thẳng bề mặt GPU thì ~10% khung ra đen (bộ mã hoá dùng thiết bị khác).
            // Bảng đứng yên dùng lại mảng cũ; mảng đã giao không bị ghi đè.
            if (_pixels is null)
            {
                var size = _latest.SizeInPixels;
                var buffer = _free.Count > 0 ? _free.Pop() : new Windows.Storage.Streams.Buffer(size.Width * size.Height * 4);
                _latest.GetPixelBytes(buffer);
                _pixels = new Pixels { Buffer = buffer, Uses = 1 };
            }
            var pixels = _pixels;
            pixels.Uses++;
            var sample = MediaStreamSample.CreateFromBuffer(pixels.Buffer, at);
            sample.Duration = Frame;
            sample.Processed += (_, _) => { lock (_gate) Drop(pixels); }; // bộ mã hoá đọc xong mới được ghi đè
            request.Sample = sample;
        }
        _frames++;
    }

    private async Task SupplyAudioAsync(MediaStreamSourceSampleRequest request)
    {
        var at = Chunk * _chunks;
        if (!await WaitAsync(at, at + Chunk + MicDelay)) return;
        var pcm = new short[ChunkSamples];
        lock (_gate)
        {
            for (int i = 0; i < pcm.Length && _audio.Count > 0; i++) pcm[i] = _audio.Dequeue();
            _chunks++; // cùng khoá với hàng đợi: PushAudio tính vị trí từ hai số này
        }
        var sample = MediaStreamSample.CreateFromBuffer(MemoryMarshal.AsBytes<short>(pcm).ToArray().AsBuffer(), at);
        sample.Duration = Chunk;
        request.Sample = sample;
    }

    /// <summary>Không có micro hoặc Windows chặn quyền: để _graph = null, người gọi báo "không có tiếng".</summary>
    private async Task OpenMicAsync()
    {
        AudioGraph? graph = null;
        try
        {
            var settings = new AudioGraphSettings(AudioRenderCategory.Speech)
            {
                EncodingProperties = AudioEncodingProperties.CreatePcm(Rate, 1, 16),
            };
            var made = await AudioGraph.CreateAsync(settings);
            if (made.Status != AudioGraphCreationStatus.Success) return;
            graph = made.Graph;
            var input = await graph.CreateDeviceInputNodeAsync(MediaCategory.Speech);
            if (input.Status != AudioDeviceNodeCreationStatus.Success) { graph.Dispose(); return; }
            var output = graph.CreateFrameOutputNode(graph.EncodingProperties);
            input.DeviceInputNode.AddOutgoingConnection(output);
            graph.QuantumStarted += (_, _) =>
            {
                try { PushAudio(Pcm(output.GetFrame())); }
                catch (Exception ex) { App.LogCrash(ex); }
            };
            graph.UnrecoverableErrorOccurred += (_, _) => _micLost = true;
            _graph = graph;
        }
        catch (Exception ex)
        {
            App.LogCrash(ex);
            graph?.Dispose();
        }
    }

    private static short[] Pcm(AudioFrame frame)
    {
        using (frame)
        using (var buffer = frame.LockBuffer(AudioBufferAccessMode.Read))
        using (var reference = buffer.CreateReference())
        {
            reference.As<IMemoryBufferByteAccess>().GetBuffer(out var data, out _);
            var floats = new float[buffer.Length / sizeof(float)];
            Marshal.Copy(data, floats, 0, floats.Length);
            return Array.ConvertAll(floats, f => (short)(Math.Clamp(f, -1f, 1f) * short.MaxValue));
        }
    }

    private void Release()
    {
        _graph?.Dispose(); // ngoài khoá: Dispose chờ QuantumStarted đang chạy, mà nó cần _gate
        lock (_gate)
        {
            if (_released) return;
            _released = true;
            _clock.Stop();
            _session?.Dispose();
            _pool?.Dispose();
            _latest?.Dispose();
        }
    }

    /// <summary>Bỏ viền vàng Windows vẽ quanh cửa sổ đang bị ghi; bản Windows cũ không cho thì giữ viền.</summary>
    private async Task HideBorderAsync()
    {
        try
        {
            await GraphicsCaptureAccess.RequestAccessAsync(GraphicsCaptureAccessKind.Borderless);
            _session.IsBorderRequired = false;
        }
        catch { /* chỉ là viền */ }
    }

    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);

    private static GraphicsCaptureItem ItemFor(IntPtr window)
    {
        var iid = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760"); // IGraphicsCaptureItem
        var abi = GraphicsCaptureItem.As<IGraphicsCaptureItemInterop>().CreateForWindow(window, ref iid);
        try { return MarshalInspectable<GraphicsCaptureItem>.FromAbi(abi); }
        finally { Marshal.Release(abi); }
    }

    [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IGraphicsCaptureItemInterop
    {
        IntPtr CreateForWindow(IntPtr window, ref Guid iid);
        IntPtr CreateForMonitor(IntPtr monitor, ref Guid iid);
    }

    [ComImport, Guid("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMemoryBufferByteAccess
    {
        void GetBuffer(out IntPtr buffer, out uint capacity);
    }
}
