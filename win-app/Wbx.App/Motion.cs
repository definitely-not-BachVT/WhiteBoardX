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
    /// Gọi một lần lúc dựng phần tử sẽ trượt (sau Ui.Elevate nếu có); thiếu nó thì app thoát khi trượt (0xC000027B).
    /// Phần tử đó không được dùng OpacityTransition, CenterPoint, Scale: WinUI báo E_ACCESSDENIED.
    /// </summary>
    public static void AllowSlide(UIElement e) => ElementCompositionPreview.SetIsTranslationEnabled(e, true);

    /// <summary>Trượt ngang từ chỗ lệch <paramref name="fromX"/> về vị trí hiện tại (phần tử vừa được dàn lại chỗ mới).</summary>
    public static void SlideX(UIElement e, double fromX, int ms)
    {
        if (On) e.StartAnimation(Offset(e, new Vector2((float)fromX, 0), Vector2.Zero, ms));
    }

    /// <summary>
    /// Đặt cách hiện ra / biến mất khi Visibility đổi: composition tự chạy, nên Visibility vẫn đổi ngay và logic
    /// đóng/mở không phải chờ. Gọi trước khi đổi Visibility; ms = 0 là tức thì. slide: trượt từ/về chỗ lệch này.
    /// </summary>
    public static void OnShow(UIElement e, int ms, Vector2 slide = default, bool fade = true) =>
        ElementCompositionPreview.SetImplicitShowAnimation(e, Group(e, ms, fade ? (0, 1) : null, slide, Vector2.Zero));

    public static void OnHide(UIElement e, int ms, Vector2 slide = default, bool fade = true) =>
        ElementCompositionPreview.SetImplicitHideAnimation(e, Group(e, ms, fade ? (1, 0) : null, Vector2.Zero, slide));

    private static CompositionAnimationGroup? Group(UIElement e, int ms, (float From, float To)? fade, Vector2 from, Vector2 to)
    {
        if (!On || ms == 0) return null;
        var g = Comp.CreateAnimationGroup();
        if (fade is { } f)
        {
            var a = Comp.CreateScalarKeyFrameAnimation();
            a.Target = "Opacity";
            a.Duration = TimeSpan.FromMilliseconds(ms);
            a.InsertKeyFrame(0, f.From);
            // Bóng đổ không mờ theo Opacity: khi ẩn thì mờ đều để nội dung không hết trước, trơ lại khung bóng.
            a.InsertKeyFrame(1, f.To, f.To > 0 ? EaseOut() : Comp.CreateLinearEasingFunction());
            g.Add(a);
        }
        if (from != to) g.Add(Offset(e, from, to, ms));
        return g;
    }

    private static Vector3KeyFrameAnimation Offset(UIElement e, Vector2 from, Vector2 to, int ms)
    {
        float z = e.Translation.Z; // độ nổi (Ui.Elevate) nằm ở Z
        var a = Comp.CreateVector3KeyFrameAnimation();
        a.Target = "Translation";
        a.Duration = TimeSpan.FromMilliseconds(ms);
        a.InsertKeyFrame(0, new Vector3(from, z));
        a.InsertKeyFrame(1, new Vector3(to, z), EaseOut());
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
