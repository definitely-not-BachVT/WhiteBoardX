using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;

namespace Wbx.App;

/// <summary>Ghi bài giảng (menu Thêm): cửa sổ + micro → Videos\WhiteBoardX\*.mp4. Nút dừng kiêm đồng hồ hiện cả khi trình chiếu.</summary>
public sealed partial class MainWindow
{
    private Recorder? _recorder;
    private bool _recordBusy, _recordStopping, _closeAsked;
    private Button _recordPill = null!;
    private TextBlock _recordText = null!;
    private DispatcherQueueTimer _recordTimer = null!;

    private Button BuildRecordPill()
    {
        _recordText = Ui.Text("", 14, Tok.Ink);
        var dot = new Ellipse { Width = 12, Height = 12, Fill = Tok.Danger, VerticalAlignment = VerticalAlignment.Center };
        _recordPill = Ui.Btn(
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Padding = new Thickness(14, 0, 14, 0), Children = { dot, _recordText } },
            0, 44, 22, Tok.Surface, Tok.Subtle, Tok.Ink);
        _recordPill.HorizontalAlignment = HorizontalAlignment.Right;
        _recordPill.VerticalAlignment = VerticalAlignment.Top;
        _recordPill.Margin = new Thickness(0, 16, 16, 0);
        _recordPill.BorderBrush = Tok.LinePaper;
        _recordPill.BorderThickness = new Thickness(1);
        _recordPill.Visibility = Visibility.Collapsed;
        _recordPill.Click += (_, _) => StopRecording();
        _recordTimer = Timer(TimeSpan.FromMilliseconds(250), () =>
        {
            ShowRecordTime();
            if (_recorder is not null) Restart(_recordTimer);
        });
        Loc(ShowRecordTime);
        return _recordPill;
    }

    /// <summary>Đóng cửa sổ giữa lúc ghi: đợi đóng xong tệp MP4 rồi mới đóng. Bấm đóng lần nữa thì đóng luôn.</summary>
    private void KeepRecordingOnClose() => AppWindow.Closing += async (_, e) =>
    {
        if (_recorder is not { } recorder || _closeAsked) return;
        _closeAsked = true;
        e.Cancel = true;
        StopRecording();
        try { await recorder.Completion; }
        catch { /* StartRecording đã ghi log */ }
        Close();
    };

    private void ToggleRecording()
    {
        if (_recorder is null) StartRecording();
        else StopRecording();
    }

    private async void StartRecording()
    {
        if (_recordBusy) return;
        _recordBusy = true;
        try
        {
            var file = ExportPath("mp4", Environment.SpecialFolder.MyVideos);
            var recorder = await Recorder.StartAsync(WinRT.Interop.WindowNative.GetWindowHandle(this), file);
            if (_closed) { await recorder.StopAsync(); return; }
            _recorder = recorder;
            _recordStopping = false;
            _recordPill.IsEnabled = true;
            _recordPill.Visibility = Visibility.Visible;
            ShowRecordTime();
            Restart(_recordTimer);
            if (recorder.HasMic) ShowToast(L.T("recordOn"), ToastKind.Info, duration: TimeSpan.FromSeconds(3));
            else ShowToast(L.T("recordNoMic"), ToastKind.Error, duration: TimeSpan.FromSeconds(8));
            await recorder.Completion; // xong khi bấm dừng, hoặc ném lỗi nếu bộ mã hoá chết giữa chừng
            if (!_closed) ShowToast(L.T("recordSaved"), ToastKind.Ok, L.T("openFolder"), () => ShowInFolder(file), TimeSpan.FromSeconds(8));
        }
        catch (Exception ex)
        {
            App.LogCrash(ex);
            if (!_closed) ShowToast(L.T("recordErr"), ToastKind.Error, duration: TimeSpan.FromSeconds(10));
        }
        finally
        {
            _recorder = null;
            _recordBusy = false;
            if (!_closed)
            {
                _recordTimer.Stop();
                _recordPill.Visibility = Visibility.Collapsed;
            }
        }
    }

    private void StopRecording()
    {
        if (_recorder is null || _recordStopping) return;
        _recordStopping = true;
        if (FocusWithin(_recordPill)) _overlay.Focus(FocusState.Programmatic); // tắt nút đang focus thì focus nhảy lên nút "−"
        _recordPill.IsEnabled = false;
        _ = _recorder.StopAsync(); // StartRecording đang đợi Completion: lỗi và thông báo xử lý ở đó
        ShowRecordTime();
    }

    private void ShowRecordTime()
    {
        var at = _recorder?.Elapsed ?? TimeSpan.Zero;
        var time = at.ToString(at.TotalHours >= 1 ? @"h\:mm\:ss" : @"mm\:ss");
        var text = _recordStopping ? L.T("recordSaving")
            : _recorder is { HasMic: false } ? L.T("recordPillNoMic", time)
            : L.T("recordPill", time);
        _recordText.Text = text;
        AutomationProperties.SetName(_recordPill, text);
    }
}
