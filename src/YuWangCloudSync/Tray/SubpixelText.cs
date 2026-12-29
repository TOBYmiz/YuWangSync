using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace YuWangCloudSync.Tray;

// Draw a complete line on an opaque top-down DIB. GDI supplies the panel's
// ClearType channel order and hinting; no system font settings are modified.
internal static class SubpixelText
{
    private const uint ClearTypeNaturalQuality = 6;
    private const uint SingleLine = 0x20, VerticalCenter = 4, NoPrefix = 0x800, CalcRect = 0x400;

    internal static unsafe WriteableBitmap? Render(TextBlock text, double scale)
    {
        if (text.IsTextTrimmed || text.CharacterSpacing != 0 ||
            text.Foreground is not SolidColorBrush ink || ink.Color.A == 0 ||
            text.TextWrapping != TextWrapping.NoWrap || text.FlowDirection != FlowDirection.LeftToRight ||
            text.TextAlignment is not (TextAlignment.Left or TextAlignment.Right or TextAlignment.Center) ||
            string.IsNullOrWhiteSpace(text.Text) || text.Text.Length > 1024) return null;
        // Preserve native shaping, color glyphs and bidi for complex runs.
        foreach (var c in text.Text)
            if (char.IsSurrogate(c) || char.IsControl(c) || c is >= '\u0300' and <= '\u1fff'
                or >= '\u200b' and <= '\u200f' or >= '\u2600' and <= '\u27bf' or '\ufe0f') return null;

        var width = (int)Math.Round(text.ActualWidth * scale);
        var height = (int)Math.Round(text.ActualHeight * scale);
        if (width is < 1 or > 4096 || height is < 1 or > 128) return null;
        var info = new BitmapInfo { Size = 40, Width = width, Height = -height, Planes = 1, BitCount = 32 };
        var dc = CreateCompatibleDC(0);
        if (dc == 0) return null;
        nint bitmap = 0, font = 0;
        try
        {
            bitmap = CreateDIBSection(dc, ref info, 0, out var address, 0, 0);
            if (bitmap == 0 || address == 0 || SelectObject(dc, bitmap) == 0) return null;
            var family = text.FontFamily.Source.Split(',')[0].Trim();
            if (family.Length == 0 || family.StartsWith("Xaml", StringComparison.OrdinalIgnoreCase))
                family = text.Text.Any(c => c is >= '\u3400' and <= '\u9fff') ? "Microsoft YaHei UI" : "Segoe UI";
            font = CreateFontW(-(int)Math.Round(text.FontSize * scale), 0, 0, 0, text.FontWeight.Weight,
                0, 0, 0, 1, 0, 0, ClearTypeNaturalQuality, 0, family);
            if (font == 0 || SelectObject(dc, font) == 0) return null;

            var pixels = new Span<byte>((void*)address, width * height * 4);
            var dark = text.ActualTheme == ElementTheme.Dark;
            pixels.Fill(dark ? (byte)0 : (byte)255);
            SetBkMode(dc, 1);
            SetTextColor(dc, dark ? 0xffffffu : 0u);
            if (MixedText.GetGaps(text) is { } gaps)
            {
                if (!DrawSpaced(dc, text, gaps, scale, width, height)) return null;
            }
            else
            {
                // WinUI owns ellipsis. GDI can round advances differently even for a
                // short, fully visible label, so only overlay a complete line.
                var source = text.Text;
                if (!TryMeasure(dc, source, height, out var advance) || advance > width) return null;
                var flags = SingleLine | VerticalCenter | NoPrefix;
                if (text.TextAlignment == TextAlignment.Right) flags |= 2;
                if (text.TextAlignment == TextAlignment.Center) flags |= 1;
                var bounds = new Rect { Right = width, Bottom = height };
                if (DrawTextW(dc, source, source.Length, ref bounds, flags) == 0) return null;
            }
            if (!GdiFlush()) return null;

            // A transparent WinUI image has only one alpha channel. Keep the
            // strongest coverage as alpha and encode the other two as residuals
            // against the light/dark matte. Limit chroma on tinted selections.
            var color = ink.Color;
            var opacity = color.A * ink.Opacity / 255;
            var subpixel = false;
            for (var i = 0; i < pixels.Length; i += 4)
            {
                var b = dark ? pixels[i] : 255 - pixels[i];
                var g = dark ? pixels[i + 1] : 255 - pixels[i + 1];
                var r = dark ? pixels[i + 2] : 255 - pixels[i + 2];
                if ((b | g | r) == 0)
                {
                    pixels.Slice(i, 4).Clear();
                    continue;
                }
                if (b != g || g != r) subpixel = true;
                var mean = (r + 2 * g + b + 2) / 4;
                b = (b + mean) / 2;
                g = (g + mean) / 2;
                r = (r + mean) / 2;
                var alpha = Math.Max(r, Math.Max(g, b));
                pixels[i] = Channel(b, color.B, alpha, dark, opacity);
                pixels[i + 1] = Channel(g, color.G, alpha, dark, opacity);
                pixels[i + 2] = Channel(r, color.R, alpha, dark, opacity);
                pixels[i + 3] = (byte)Math.Round(alpha * opacity);
            }
            if (!subpixel) return null;
            var image = new WriteableBitmap(width, height);
            using (var stream = image.PixelBuffer.AsStream()) stream.Write(pixels);
            image.Invalidate();
            return image;
        }
        finally
        {
            DeleteDC(dc);
            if (font != 0) DeleteObject(font);
            if (bitmap != 0) DeleteObject(bitmap);
        }
    }

    private static bool TryMeasure(nint dc, string value, int height, out int width)
    {
        var size = new Rect();
        var measured = DrawTextW(dc, value, value.Length, ref size, SingleLine | NoPrefix | CalcRect);
        width = size.Right;
        return measured > 0 && size.Bottom <= height;
    }

    private static bool DrawSpaced(nint dc, TextBlock text, List<int> gaps, double scale, int width, int height)
    {
        const uint flags = SingleLine | NoPrefix;
        var source = text.Text;
        var parts = new (string Text, double Left)[gaps.Count + 1];
        double gap = text.FontSize * scale * PanguSpacing.Tracking / 1000;
        double advance = 0;
        int start = 0;
        for (int i = 0; i < parts.Length; i++)
        {
            int end = i < gaps.Count ? gaps[i] : source.Length;
            var part = source[start..end];
            if (!TryMeasure(dc, part, height, out var partWidth)) return false;
            if (i > 0) advance += gap;
            parts[i] = (part, advance);
            advance += partWidth;
            if (advance > width) return false;
            start = end;
        }
        double offset = text.TextAlignment switch
        {
            TextAlignment.Right => width - advance,
            TextAlignment.Center => (width - advance) / 2,
            _ => 0
        };
        foreach (var (part, left) in parts)
        {
            var rect = new Rect { Left = (int)Math.Round(offset + left), Right = width, Bottom = height };
            if (DrawTextW(dc, part, part.Length, ref rect, flags | VerticalCenter) == 0) return false;
        }
        return true;
    }

    private static byte Channel(int coverage, byte ink, int alpha, bool dark, double opacity) =>
        (byte)Math.Round((coverage * ink / 255d + (dark ? 0 : alpha - coverage)) * opacity);

    [StructLayout(LayoutKind.Sequential)] private struct Rect { internal int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct BitmapInfo
    {
        internal uint Size; internal int Width, Height; internal ushort Planes, BitCount;
        internal uint Compression, ImageSize; internal int XPixels, YPixels; internal uint Colors, Important;
    }

    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, ref BitmapInfo info, uint usage, out nint pixels, nint section, uint offset);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern nint CreateFontW(int height, int width, int escape, int orientation, int weight, uint italic, uint underline, uint strikeOut, uint charset, uint output, uint clip, uint quality, uint family, string face);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint value);
    [DllImport("gdi32.dll")] private static extern int SetBkMode(nint dc, int mode);
    [DllImport("gdi32.dll")] private static extern uint SetTextColor(nint dc, uint color);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern int DrawTextW(nint dc, string text, int length, ref Rect rect, uint flags);
    [DllImport("gdi32.dll")] private static extern bool GdiFlush();
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint value);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
}
