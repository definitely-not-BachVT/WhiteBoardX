using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Wbx.App;

/// <summary>
/// Chuyển động của chrome: chỉ cho thao tác chuột/bút/chạm, phím tắt thì tức thì (design-brief §5).
/// Tắt "Animation effects" trong Windows thì mọi hàm ở đây không làm gì.
/// </summary>
internal static class Anim
{
    public static readonly bool On = new Windows.UI.ViewManagement.UISettings().AnimationsEnabled;

    private static Compositor Comp => CompositionTarget.GetCompositorForCurrentThread();

    /// <summary>Nở từ <paramref name="from"/> lên 100% quanh CenterPoint của phần tử.</summary>
    public static void Grow(UIElement e, float from, int ms)
    {
        if (!On) return;
        var a = Comp.CreateVector3KeyFrameAnimation();
        a.Target = "Scale";
        a.Duration = TimeSpan.FromMilliseconds(ms);
        a.InsertKeyFrame(0, new Vector3(from, from, 1));
        a.InsertKeyFrame(1, Vector3.One, EaseOut());
        e.StartAnimation(a);
    }

    /// <summary>
    /// Mờ dần khi Visibility đổi: composition tự chạy, nên Visibility vẫn đổi ngay và logic đóng/mở không phải chờ.
    /// Gọi trước mỗi lần đổi Visibility; ms = 0 là tức thì.
    /// </summary>
    public static void FadeIn(UIElement e, int ms) => ElementCompositionPreview.SetImplicitShowAnimation(e, Fade(0, 1, ms));

    public static void FadeOut(UIElement e, int ms) => ElementCompositionPreview.SetImplicitHideAnimation(e, Fade(1, 0, ms));

    private static ScalarKeyFrameAnimation? Fade(float from, float to, int ms)
    {
        if (!On || ms == 0) return null;
        var a = Comp.CreateScalarKeyFrameAnimation();
        a.Target = "Opacity";
        a.Duration = TimeSpan.FromMilliseconds(ms);
        a.InsertKeyFrame(0, from);
        a.InsertKeyFrame(1, to, EaseOut());
        return a;
    }

    /// <summary>Nút vuông cạnh <paramref name="size"/> co còn 96% khi đang nhấn.</summary>
    public static void PressScale(Button b, double size)
    {
        if (!On) return;
        b.CenterPoint = new Vector3((float)size / 2, (float)size / 2, 0);
        b.ScaleTransition = new Vector3Transition { Duration = TimeSpan.FromMilliseconds(100) };
        PointerEventHandler up = (_, _) => b.Scale = Vector3.One;
        // Button đánh dấu Pressed/Released là đã xử lý: phải nhận cả sự kiện đã xử lý.
        b.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => b.Scale = new Vector3(0.96f, 0.96f, 1)), true);
        b.AddHandler(UIElement.PointerReleasedEvent, up, true);
        b.AddHandler(UIElement.PointerCaptureLostEvent, up, true);
        b.AddHandler(UIElement.PointerCanceledEvent, up, true);
        b.AddHandler(UIElement.PointerExitedEvent, up, true);
    }

    private static CubicBezierEasingFunction EaseOut() =>
        Comp.CreateCubicBezierEasingFunction(new Vector2(0.23f, 1), new Vector2(0.32f, 1));
}
