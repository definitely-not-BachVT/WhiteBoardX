using Microsoft.UI.Xaml;
using WbxEngine.Storage;

namespace Wbx.App;

public static class Program
{
    [STAThread]
    public static void Main()
    {
        // Self-contained (WindowsAppSDKSelfContained=true) → WindowsAppRuntime đóng
        // gói cùng .exe, không cần cài runtime hay Store (cài đặt file cho lớp học).
        Application.Start(_ =>
        {
            var storeDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "WhiteBoardX", "boards");
            var window = new MainWindow(new BoardStore(storeDir));
            window.Activate();
        });
    }
}
