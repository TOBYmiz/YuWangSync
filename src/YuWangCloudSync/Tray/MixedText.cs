using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;

namespace YuWangCloudSync.Tray;

internal static class MixedText
{
    private sealed class State
    {
        internal string? Source;
        internal List<int>? Gaps;
        internal bool Updating;
        internal bool Pending;
    }

    // Cached per label, including when a virtualized row is unloaded and reused.
    private static readonly ConditionalWeakTable<TextBlock, State> States = new();

    internal static object Content(string source, TextWrapping wrapping = TextWrapping.Wrap)
    {
        if (PanguSpacing.Boundaries(source) is not { } gaps) return source;
        var label = new TextBlock { TextWrapping = wrapping };
        Append(label.Inlines, source, gaps, 0);
        return label;
    }

    // InfoBar only exposes strings. Observe its two text presenters after the template loads.
    internal static void WatchMessage(InfoBar bar)
    {
        bar.DispatcherQueue.TryEnqueue(() =>
        {
            if (bar.IsLoaded && bar.IsOpen) Visit(bar);
        });

        void Visit(DependencyObject parent)
        {
            if (parent is TextBlock label)
            {
                if (label.Text.Length != 0 && (label.Text == bar.Title || label.Text == bar.Message))
                    Watch(label);
                return;
            }
            if (parent is Button) return;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
                Visit(VisualTreeHelper.GetChild(parent, i));
        }
    }

    internal static void Watch(TextBlock text)
    {
        if (States.TryGetValue(text, out _)) return;
        var state = new State();
        States.Add(text, state);
        text.RegisterPropertyChangedCallback(TextBlock.TextProperty, Changed);
        Update(text, state);
    }

    private static void Changed(DependencyObject sender, DependencyProperty property)
    {
        if (sender is not TextBlock text || !States.TryGetValue(text, out var state)
            || state.Updating || state.Pending) return;
        // Wait until the Text setter has replaced any previously generated runs.
        state.Pending = text.DispatcherQueue.TryEnqueue(() =>
        {
            state.Pending = false;
            Update(text, state);
            TextContrast.OnTextChanged(text);
        });
    }

    internal static List<int>? GetGaps(TextBlock text) =>
        States.TryGetValue(text, out var state) && state.Source == text.Text ? state.Gaps : null;

    private static void Update(TextBlock text, State state)
    {
        var source = text.Text;
        state.Source = source;
        state.Gaps = null;
        if (string.IsNullOrEmpty(source) || PanguSpacing.Boundaries(source) is not { } gaps) return;

        // Accessing Inlines itself can switch WinUI out of its plain-text path.
        // Leave authored hyperlinks, spans and existing rich formatting untouched.
        var runs = text.Inlines;
        if (runs.Count > 1 || (runs.Count == 1 && runs[0] is not Run)) return;
        state.Updating = true;
        try
        {
            runs.Clear();
            Append(runs, source, gaps, text.CharacterSpacing);
            state.Gaps = gaps;
        }
        catch (System.Runtime.InteropServices.COMException error)
        {
            text.Text = source;
            Serilog.Log.Debug(error, "无法应用中西文间距");
        }
        finally { state.Updating = false; }
    }

    internal static void Append(InlineCollection runs, string source) =>
        Append(runs, source, PanguSpacing.Boundaries(source), 0);

    private static void Append(InlineCollection runs, string source, List<int>? gaps, int tracking)
    {
        int start = 0;
        if (gaps != null)
        {
            var clusters = StringInfo.ParseCombiningCharacters(source);
            foreach (int end in gaps)
            {
                int index = Array.BinarySearch(clusters, end);
                if (index <= 0) continue;
                int left = clusters[index - 1];
                if (left > start) runs.Add(new Run { Text = source[start..left] });
                runs.Add(new Run { Text = source[left..end], CharacterSpacing = tracking + PanguSpacing.Tracking });
                start = end;
            }
        }
        if (start < source.Length) runs.Add(new Run { Text = source[start..] });
    }
}
