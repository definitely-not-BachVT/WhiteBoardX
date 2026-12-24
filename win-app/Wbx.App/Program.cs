using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.XamlTypeInfo;
using WbxEngine.Storage;

namespace Wbx.App;

public static class Program
{
    [STAThread]
    public static void Main()
    {
        // App code-only (không XAML) → tự làm những gì Main sinh từ XAML vẫn làm.
        // Self-contained (WindowsAppSDKSelfContained=true) → không cần bootstrap/cài runtime.
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(_ =>
        {
            // await (vd. SaveAsync khi xuất PNG) phải quay về UI thread.
            SynchronizationContext.SetSynchronizationContext(
                new LoggedContext(DispatcherQueue.GetForCurrentThread()));
            new App();
        });
    }
}

/// <summary>
/// Như <c>DispatcherQueueSynchronizationContext</c>, thêm ghi crash.log: lỗi trong async void và callback của
/// DispatcherQueue không qua Application.UnhandledException hay AppDomain.UnhandledException, app thoát 0xC000027B không dấu vết.
/// </summary>
internal sealed class LoggedContext(DispatcherQueue queue) : SynchronizationContext
{
    public override void Post(SendOrPostCallback d, object? state) => queue.TryEnqueue(() =>
    {
        try { d(state); }
        catch (Exception ex) { App.LogCrash(ex); throw; }
    });

    public override void Send(SendOrPostCallback d, object? state) => throw new NotSupportedException();

    public override SynchronizationContext CreateCopy() => new LoggedContext(queue);
}

/// <summary>
/// WinUI 3 bắt buộc có 1 Application. IXamlMetadataProvider + XamlControlsResources
/// = style/template mặc định cho Button, Slider, ToolTip (thiếu → crash 0xC000027B).
/// </summary>
public sealed partial class App : Application, IXamlMetadataProvider
{
    private readonly XamlControlsXamlMetaDataProvider _provider = new();

    private static readonly string Root = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "WhiteBoardX");

    public App()
    {
        // Lỗi không bắt được → crash.log (máy lớp học không có debugger).
        UnhandledException += (_, e) => LogCrash(e.Exception);
    }

    public static void LogCrash(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(Root);
            File.AppendAllText(Path.Combine(Root, "crash.log"), $"[{DateTime.Now:O}] {ex}\n\n");
        }
        catch { /* không ghi được log thì thôi — không che lỗi gốc */ }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            Resources.MergedDictionaries.Add(new XamlControlsResources());
            var store = new BoardStore(Path.Combine(Root, "boards"));
            L.Init(Root);
            Prefs.Init(Root);
            var window = new MainWindow(store);
            window.Activate();
        }
        catch (Exception ex)
        {
            LogCrash(ex);
            throw;
        }
    }

    public IXamlType GetXamlType(Type type) => _provider.GetXamlType(type);
    public IXamlType GetXamlType(string fullName) => _provider.GetXamlType(fullName);
    public XmlnsDefinition[] GetXmlnsDefinitions() => _provider.GetXmlnsDefinitions();
}
