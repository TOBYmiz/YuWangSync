using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace YuWangCloudSync.Tray;

/// <summary>Compositor-driven fades that share one curve and honor the Windows animation setting.</summary>
internal static class UiAnimations
{
    private const int EntranceMilliseconds = 160;
    private static readonly Windows.UI.ViewManagement.UISettings Settings = new();

    /// <summary>Fades from the current opacity, so an interrupted fade reverses without a jump.</summary>
    internal static void FadeTo(UIElement element, float opacity, int milliseconds)
        => Start(element, null, opacity, milliseconds);

    internal static void FadeIn(UIElement element)
    {
        if (Settings.AnimationsEnabled) Start(element, 0, 1, EntranceMilliseconds);
    }

    private static void Start(UIElement element, float? from, float to, int milliseconds)
    {
        var compositor = CompositionTarget.GetCompositorForCurrentThread();
        var animation = compositor.CreateScalarKeyFrameAnimation();
        animation.Target = "Opacity";
        if (from is { } initial) animation.InsertKeyFrame(0f, initial);
        animation.InsertKeyFrame(1f, to,
            compositor.CreateCubicBezierEasingFunction(new Vector2(0.33f, 1f), new Vector2(0.68f, 1f)));
        // 1 ms is the shortest valid duration: with animations disabled the value changes at once.
        animation.Duration = TimeSpan.FromMilliseconds(Settings.AnimationsEnabled ? milliseconds : 1);
        element.StartAnimation(animation);
    }
}
