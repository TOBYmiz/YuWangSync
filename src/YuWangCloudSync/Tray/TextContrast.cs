using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI.ViewManagement;

namespace YuWangCloudSync.Tray;

// Keep the WinUI label for measurement, automation, hit testing and native fallback.
// The transparent canvas paints the RGB bitmap without influencing column widths.
internal static class TextContrast
{
    private sealed class Label
    {
        internal long ForegroundToken;
        internal Canvas? Layer;
        internal double Scale;
        internal bool Queued;
    }

    private static readonly Dictionary<TextBlock, Label> Labels = new();
    private static DispatcherTimer? _monitor;
    private static bool _enabled;
    private static readonly UISettings Settings = new();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint GetModuleHandleW(string name);

    // Only inspect this process. Respect both loader-only and core DLLs.
    private static bool MacTypeLoaded() =>
        GetModuleHandleW("MacType64.dll") != 0 || GetModuleHandleW("MacType64.Core.dll") != 0 ||
        GetModuleHandleW("MacType.dll") != 0 || GetModuleHandleW("MacType.Core.dll") != 0;

    internal static void Watch(FrameworkElement root) => root.Loaded += OnLoaded;

    internal static Grid Host(TextBlock text)
    {
        var host = new Grid { VerticalAlignment = VerticalAlignment.Center, Children = { text } };
        Watch(host);
        return host;
    }

    // Walk application-owned content only, never control templates or unrealized rows.
    internal static void OnLoaded(object sender, RoutedEventArgs args)
    {
        if (sender is not UIElement root) return;
        try { Visit(root); }
        catch (COMException error) { Serilog.Log.Debug(error, "无法初始化文字增强"); }
    }

    private static void Visit(UIElement element)
    {
        // Spacing also applies to native text when MacType or accessibility settings are active.
        if (element is TextBlock block) MixedText.Watch(block);
        switch (element)
        {
            case TextBlock text when text.IsLoaded && !text.IsTextSelectionEnabled && text.FontSize <= 16
                && text.VerticalAlignment == VerticalAlignment.Center && text.Parent is Grid
                && text.Margin.Equals(new Thickness(0)) && text.Opacity == 1
                && text.FontWeight.Weight < 600 && !Labels.ContainsKey(text):
                if (Labels.Count == 0)
                {
                    if (_monitor is null)
                    {
                        _monitor = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                        _monitor.Tick += (_, _) => CheckRenderer();
                    }
                    CheckRenderer();
                    _monitor.Start();
                }
                var label = new Label();
                Labels.Add(text, label);
                text.Unloaded += OnUnloaded;
                text.ActualThemeChanged += OnThemeChanged;
                label.ForegroundToken = text.RegisterPropertyChangedCallback(TextBlock.ForegroundProperty, OnPropertyChanged);
                text.SizeChanged += OnSizeChanged;
                QueueRefresh(text, label);
                break;
            case Panel panel:
                foreach (var child in panel.Children) Visit(child);
                break;
            case Border { Child: { } borderChild }:
                Visit(borderChild);
                break;
            case ContentControl { Content: UIElement content }:
                Visit(content);
                break;
        }
    }

    private static void CheckRenderer()
    {
        var macType = MacTypeLoaded();
        var enabled = !macType && !WinUiWindowChrome.IsHighContrast() && Settings.TextScaleFactor == 1;
        if (_enabled == enabled)
        {
            if (enabled)
                foreach (var (text, label) in Labels)
                    if (text.XamlRoot is { } root && label.Scale != root.RasterizationScale)
                        QueueRefresh(text, label);
            return;
        }
        _enabled = enabled;
        Serilog.Log.Debug("次像素文字渲染：{Enabled}，MacType 已加载：{MacType}", enabled, macType);
        foreach (var (text, label) in Labels)
            if (enabled) QueueRefresh(text, label);
            else Restore(text, label);
    }

    private static void OnPropertyChanged(DependencyObject sender, DependencyProperty property)
    {
        if (sender is TextBlock text && Labels.TryGetValue(text, out var label)) QueueRefresh(text, label);
    }

    internal static void OnTextChanged(TextBlock text)
    {
        if (Labels.TryGetValue(text, out var label)) QueueRefresh(text, label);
    }

    private static void OnThemeChanged(FrameworkElement sender, object args)
    {
        if (sender is TextBlock text && Labels.TryGetValue(text, out var label)) QueueRefresh(text, label);
    }

    private static void OnUnloaded(object sender, RoutedEventArgs args)
    {
        if (sender is not TextBlock text || !Labels.Remove(text, out var label)) return;
        text.Unloaded -= OnUnloaded;
        text.ActualThemeChanged -= OnThemeChanged;
        text.UnregisterPropertyChangedCallback(TextBlock.ForegroundProperty, label.ForegroundToken);
        text.SizeChanged -= OnSizeChanged;
        if (Labels.Count == 0) _monitor?.Stop();
        Restore(text, label);
    }

    private static void OnSizeChanged(object sender, SizeChangedEventArgs args)
    {
        if (sender is TextBlock text && Labels.TryGetValue(text, out var label)) QueueRefresh(text, label);
    }

    private static void Restore(TextBlock text, Label label)
    {
        if (label.Layer is not { } layer) return;
        text.Opacity = 1;
        layer.SizeChanged -= PositionImage;
        layer.Visibility = Visibility.Collapsed;
        if (layer.Parent is Grid grid)
            grid.DispatcherQueue.TryEnqueue(() => grid.Children.Remove(layer));
        label.Layer = null;
    }

    private static void PositionImage(object sender, SizeChangedEventArgs args)
    {
        if (sender is not Canvas layer || layer.Children[0] is not Image image) return;
        var scale = layer.XamlRoot?.RasterizationScale ?? 1;
        var x = image.HorizontalAlignment switch
        {
            HorizontalAlignment.Right => args.NewSize.Width - image.Width,
            HorizontalAlignment.Center => (args.NewSize.Width - image.Width) / 2,
            _ => 0,
        };
        Canvas.SetLeft(image, Math.Round(x * scale) / scale);
        Canvas.SetTop(image, Math.Round((args.NewSize.Height - image.Height) * scale / 2) / scale);
    }

    private static void QueueRefresh(TextBlock text, Label label)
    {
        if (!_enabled || label.Queued) return;
        label.Queued = text.DispatcherQueue.TryEnqueue(() =>
        {
            label.Queued = false;
            if (!Labels.TryGetValue(text, out var current) || current != label) return;
            try
            {
                Restore(text, label);
                if (!_enabled || !text.IsLoaded || text.Parent is not Grid grid || text.XamlRoot is null) return;
                var scale = label.Scale = text.XamlRoot.RasterizationScale;
                if (SubpixelText.Render(text, scale) is not { } bitmap) return;
                var image = new Image
                {
                    Source = bitmap, Width = bitmap.PixelWidth / scale, Height = bitmap.PixelHeight / scale,
                    Stretch = Stretch.Fill, IsHitTestVisible = false,
                };
                var layer = new Canvas
                {
                    IsHitTestVisible = false,
                    Children = { image },
                };
                Grid.SetColumn(layer, Grid.GetColumn(text));
                Grid.SetRow(layer, Grid.GetRow(text));
                Grid.SetColumnSpan(layer, Grid.GetColumnSpan(text));
                Grid.SetRowSpan(layer, Grid.GetRowSpan(text));
                image.HorizontalAlignment = text.HorizontalAlignment;
                layer.SizeChanged += PositionImage;
                grid.Children.Add(layer);
                label.Layer = layer;
                text.Opacity = 0;
            }
            catch (Exception error)
            {
                Restore(text, label);
                Serilog.Log.Debug(error, "无法应用次像素文字渲染，使用 WinUI 默认渲染");
            }
        });
    }
}
