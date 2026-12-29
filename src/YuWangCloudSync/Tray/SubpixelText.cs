using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace YuWangCloudSync.Tray;

internal static unsafe class SubpixelText
{
    internal static WriteableBitmap? Render(TextBlock text, double scale)
    {
        var source = text.Text;
        if (text.IsTextTrimmed || text.CharacterSpacing != 0 ||
            text.Foreground is not SolidColorBrush ink || ink.Color.A == 0 ||
            text.TextWrapping != TextWrapping.NoWrap || text.FlowDirection != FlowDirection.LeftToRight ||
            text.TextAlignment is not (TextAlignment.Left or TextAlignment.Right or TextAlignment.Center) ||
            string.IsNullOrWhiteSpace(source) || source.Length > 1024) return null;
        foreach (var c in source)
            if (char.IsSurrogate(c) || char.IsControl(c) || c is >= '\u0300' and <= '\u1fff'
                or >= '\u200b' and <= '\u200f' or >= '\u2600' and <= '\u27bf' or '\ufe0f') return null;

        int width = (int)Math.Round(text.ActualWidth * scale);
        int height = (int)Math.Round(text.ActualHeight * scale);
        if (width is < 1 or > 4096 || height is < 1 or > 128) return null;
        var family = text.FontFamily.Source.Split(',')[0].Trim();
        if (family.Length == 0 || family.StartsWith("Xaml", StringComparison.OrdinalIgnoreCase))
            family = "Segoe UI";

        // Lay out in physical pixels, keeping fractional advances until rasterization.
        float em = (float)(text.FontSize * scale);
        var iid = new Guid("b859ee5a-d838-4b5b-a2e8-1adc7d93db48");
        nint factory = 0, format = 0, layout = 0, parameters = 0;
        byte[]? buffer = null;
        try
        {
            if (DWriteCreateFactory(0, &iid, &factory) < 0) return null;
            var createFormat = (delegate* unmanaged[Stdcall]<nint, char*, nint, int, int, int, float, char*, nint*, int>)Slot(factory, 15);
            fixed (char* face = family, locale = text.Language)
                if (createFormat(factory, face, 0, text.FontWeight.Weight, 0, 5, em, locale, &format) < 0) return null;
            var createLayout = (delegate* unmanaged[Stdcall]<nint, char*, int, nint, float, float, nint*, int>)Slot(factory, 18);
            fixed (char* value = source)
                if (createLayout(factory, value, source.Length, format, width, height, &layout) < 0) return null;

            // IDWriteTextFormat::SetWordWrapping(NO_WRAP), inherited by IDWriteTextLayout.
            if (((delegate* unmanaged[Stdcall]<nint, int, int>)Slot(layout, 5))(layout, 1) < 0) return null;
            if (MixedText.GetGaps(text) is { } gaps && !ApplySpacing(layout, gaps, em)) return null;
            Metrics metrics;
            if (((delegate* unmanaged[Stdcall]<nint, Metrics*, int>)Slot(layout, 60))(layout, &metrics) < 0 ||
                metrics.Lines != 1 || metrics.Advance > width || metrics.Height > height) return null;

            // IDWriteFactory::CreateRenderingParams reads the system ClearType settings.
            if (((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(factory, 10))(factory, &parameters) < 0) return null;
            var gamma = ((delegate* unmanaged[Stdcall]<nint, float>)Slot(parameters, 3))(parameters);
            var contrast = ((delegate* unmanaged[Stdcall]<nint, float>)Slot(parameters, 4))(parameters);
            var level = ((delegate* unmanaged[Stdcall]<nint, float>)Slot(parameters, 5))(parameters);
            var geometry = ((delegate* unmanaged[Stdcall]<nint, int>)Slot(parameters, 6))(parameters);
            if (geometry == 0 || level <= 0) return null;

            float x = text.TextAlignment switch
            {
                TextAlignment.Right => width - metrics.Advance,
                TextAlignment.Center => (width - metrics.Advance) / 2,
                _ => 0
            };
            int count = width * height;
            // One RGB coverage plane plus scratch for a single run. Reuse both for BGRA output.
            buffer = ArrayPool<byte>.Shared.Rent(6 * count);
            fixed (byte* pixels = buffer)
            {
                new Span<byte>(pixels, count * 3).Clear();
                var target = new Target { Factory = factory, Width = width, Height = height, Pixels = pixels };
                var draw = (delegate* unmanaged[Stdcall]<nint, Target*, nint, float, float, int>)Slot(layout, 58);
                if (draw(layout, &target, Renderer, x, (height - metrics.Height) / 2) < 0 || !target.HasInk)
                    return null;
            }
            Composite(buffer, count, ink, text.ActualTheme == ElementTheme.Dark, gamma, contrast, level, geometry == 2);
            var image = new WriteableBitmap(width, height);
            using (var stream = image.PixelBuffer.AsStream()) stream.Write(buffer, 0, count * 4);
            image.Invalidate();
            return image;
        }
        finally
        {
            if (buffer != null) ArrayPool<byte>.Shared.Return(buffer);
            Release(parameters);
            Release(layout);
            Release(format);
            Release(factory);
        }
    }

    private static bool ApplySpacing(nint layout, List<int> gaps, float em)
    {
        var iid = new Guid("9064d822-80a7-465c-a986-df65f78b8feb");
        nint layout1 = 0;
        if (((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Slot(layout, 0))(layout, &iid, &layout1) < 0)
            return false;
        try
        {
            var setSpacing = (delegate* unmanaged[Stdcall]<nint, float, float, float, TextRange, int>)Slot(layout1, 69);
            foreach (int end in gaps)
                if (setSpacing(layout1, 0, em * PanguSpacing.Tracking / 1000, 0,
                    new TextRange { Start = end - 1, Length = 1 }) < 0) return false;
            return true;
        }
        finally { Release(layout1); }
    }

    // IDWriteTextLayout::Draw calls this stateless IDWriteTextRenderer synchronously.
    // All per-draw state is in the client context; no managed object crosses the ABI.
    private static readonly nint Renderer = CreateRendererTable();

    private static nint CreateRendererTable()
    {
        var table = (nint*)RuntimeHelpers.AllocateTypeAssociatedMemory(typeof(SubpixelText), 11 * sizeof(nint));
        table[0] = (nint)(delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)&QueryInterface;
        table[1] = table[2] = (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&Reference;
        table[3] = (nint)(delegate* unmanaged[Stdcall]<nint, nint, int*, int>)&SnappingDisabled;
        table[4] = (nint)(delegate* unmanaged[Stdcall]<nint, nint, float*, int>)&Transform;
        table[5] = (nint)(delegate* unmanaged[Stdcall]<nint, nint, float*, int>)&PixelsPerDip;
        table[6] = (nint)(delegate* unmanaged[Stdcall]<nint, Target*, float, float, int, nint, nint, nint, int>)&DrawGlyphRun;
        table[7] = table[8] = (nint)(delegate* unmanaged[Stdcall]<nint, nint, float, float, nint, nint, int>)&Decoration;
        table[9] = (nint)(delegate* unmanaged[Stdcall]<nint, nint, float, float, nint, int, int, nint, int>)&InlineObject;
        // The singleton COM object and vtable share the type's lifetime.
        table[10] = (nint)table;
        return (nint)(table + 10);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int QueryInterface(nint self, Guid* iid, nint* result)
    {
        if (*iid == new Guid("00000000-0000-0000-c000-000000000046") ||
            *iid == new Guid("eaf3a2da-ecf4-4d24-b644-b34f6842024b") ||
            *iid == new Guid("ef8a8135-5cc6-45fe-8825-c5a0724eb819"))
        {
            *result = self;
            return 0;
        }
        *result = 0;
        return unchecked((int)0x80004002);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint Reference(nint self) => 1;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int SnappingDisabled(nint self, nint context, int* value) { *value = 0; return 0; }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Transform(nint self, nint context, float* matrix)
    {
        matrix[0] = matrix[3] = 1;
        matrix[1] = matrix[2] = matrix[4] = matrix[5] = 0;
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int PixelsPerDip(nint self, nint context, float* value) { *value = 1; return 0; }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Decoration(nint self, nint context, float x, float y, nint value, nint effect) => NotSupported;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int InlineObject(nint self, nint context, float x, float y, nint value, int sideways,
        int rtl, nint effect) => NotSupported;

    private const int NotSupported = unchecked((int)0x80004001);
    private const int NaturalSymmetric = 5, ClearType3x1 = 1;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int DrawGlyphRun(nint self, Target* target, float x, float y, int mode,
        nint run, nint description, nint effect)
    {
        nint analysis = 0;
        try
        {
            var analyze = (delegate* unmanaged[Stdcall]<nint, nint, float, nint, int, int, float, float, nint*, int>)Slot(target->Factory, 23);
            int hr = analyze(target->Factory, run, 1, 0, NaturalSymmetric, mode, x, y, &analysis);
            if (hr < 0) return hr;
            Rect bounds;
            var getBounds = (delegate* unmanaged[Stdcall]<nint, int, Rect*, int>)Slot(analysis, 3);
            hr = getBounds(analysis, ClearType3x1, &bounds);
            if (hr < 0) return hr;
            if (bounds.Right <= bounds.Left || bounds.Bottom <= bounds.Top) return 0;
            if (bounds.Left < 0 || bounds.Top < 0 || bounds.Right > target->Width || bounds.Bottom > target->Height)
                return NotSupported;

            int stride = (bounds.Right - bounds.Left) * 3;
            var scratch = target->Pixels + target->Width * target->Height * 3;
            var createAlphaTexture = (delegate* unmanaged[Stdcall]<nint, int, Rect*, byte*, int, int>)Slot(analysis, 4);
            hr = createAlphaTexture(analysis, ClearType3x1, &bounds, scratch, stride * (bounds.Bottom - bounds.Top));
            if (hr < 0) return hr;
            for (int row = bounds.Top; row < bounds.Bottom; row++)
            {
                var dest = target->Pixels + (row * target->Width + bounds.Left) * 3;
                for (int i = 0; i < stride; i++)
                {
                    int coverage = *scratch++;
                    dest[i] = (byte)(coverage + (dest[i] * (255 - coverage) + 127) / 255);
                    if (coverage != 0) target->HasInk = true;
                }
            }
            return 0;
        }
        catch { return NotSupported; }
        finally { Release(analysis); }
    }

    // UI thread only. Rebuild when the system rendering parameters change.
    private static readonly byte[] Coverage = new byte[256];
    private static (float Gamma, float Contrast) _curve;

    private static void Composite(byte[] pixels, int count, SolidColorBrush brush, bool dark,
        float gamma, float contrast, float level, bool bgr)
    {
        if (_curve != (gamma, contrast))
        {
            for (int i = 0; i < Coverage.Length; i++)
            {
                double a = i / 255d;
                a = a * (1 + contrast) / (1 + contrast * a);
                Coverage[i] = (byte)Math.Round(255 * Math.Pow(a, 2.2 / gamma));
            }
            _curve = (gamma, contrast);
        }

        var color = brush.Color;
        double opacity = color.A * brush.Opacity / 255;
        // Expand RGB to premultiplied BGRA backwards to avoid overwriting unread coverage.
        for (int i = count - 1; i >= 0; i--)
        {
            int r = Coverage[pixels[3 * i + (bgr ? 2 : 0)]];
            int g = Coverage[pixels[3 * i + 1]];
            int b = Coverage[pixels[3 * i + (bgr ? 0 : 2)]];
            int mean = (r + 2 * g + b + 2) / 4;
            // A transparent image has one alpha channel. Limit fringing on selection backgrounds.
            r = mean + (int)((r - mean) * level * 0.5f);
            g = mean + (int)((g - mean) * level * 0.5f);
            b = mean + (int)((b - mean) * level * 0.5f);
            int alpha = Math.Max(r, Math.Max(g, b));
            pixels[4 * i] = Channel(b, color.B, alpha, dark, opacity);
            pixels[4 * i + 1] = Channel(g, color.G, alpha, dark, opacity);
            pixels[4 * i + 2] = Channel(r, color.R, alpha, dark, opacity);
            pixels[4 * i + 3] = (byte)Math.Round(alpha * opacity);
        }
    }

    private static byte Channel(int coverage, byte ink, int alpha, bool dark, double opacity) =>
        (byte)Math.Round((coverage * ink / 255d + (dark ? 0 : alpha - coverage)) * opacity);

    // DirectWrite COM slots from dwrite.h and dwrite_1.h; no runtime COM marshalling under NativeAOT.
    private static nint Slot(nint instance, int index) => (*(nint**)instance)[index];

    private static void Release(nint instance)
    {
        if (instance != 0) ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(instance, 2))(instance);
    }

    [DllImport("dwrite.dll", ExactSpelling = true)]
    private static extern int DWriteCreateFactory(int type, Guid* iid, nint* factory);

    [StructLayout(LayoutKind.Sequential)]
    private struct Target
    {
        internal nint Factory;
        internal int Width, Height;
        internal byte* Pixels;
        internal bool HasInk;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Rect { internal int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct TextRange { internal int Start, Length; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Metrics
    {
        internal float Left, Top, Width, Advance, Height, LayoutWidth, LayoutHeight;
        internal uint BidiDepth, Lines;
    }
}
