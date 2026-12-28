using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Graphics;
using WinRT.Interop;
using YuWangCloudSync.Models;
using YuWangCloudSync.Net;

namespace YuWangCloudSync.Tray;

internal sealed partial class MainWindow
{
    // Opt-in desktop regression: use real mouse/key input so the ListView's own
    // pointer and tap handlers participate, including checkbox and double-tap routing.
    internal static async Task<IReadOnlyList<UiSelfTestCheck>> CheckFileSelectionAsync(SyncRootContext config)
    {
        var checks = new List<UiSelfTestCheck>();
        var browser = new MainWindow(config, loadDiskTree: false);
        var cursor = NativeFileDrag.CursorPosition;
        try
        {
            var disk = new DiskTreeNode { Id = 10, Name = "Selection fixture", NodeType = "disk" };
            var node = browser.CreateNavigationNode(disk.Name, NavigationNodeKind.Disk);
            var state = new NavigationFolderState
            {
                Disk = disk, Id = 0, ParentId = 0, Name = disk.Name, Node = node,
                Permission = DirectoryPermission.FullAccess, ChildrenLoaded = true,
            };
            browser.RegisterFolderNode(state);
            browser._navigationTree.RootNodes.Add(node);
            browser._currentNode = node;
            browser._currentFolder = state.ToRemoteFolder();
            browser._currentItems = Enumerable.Range(1, 6)
                .Select(index => new YuWangItem { Id = (ulong)index, Name = $"Selection {index}.txt", Type = 'F' }).ToList();
            browser.RenderItems();
            browser.Activate();
            browser.AppWindow.MoveAndResize(new RectInt32(40, 40, 1100, 720));
            var window = WindowNative.GetWindowHandle(browser);
            PointerTestSetWindowPos(window, new nint(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0040);
            PointerTestSetForegroundWindow(window);
            for (var attempt = 0; attempt < 100 && browser._root.ActualWidth == 0; attempt++) await Task.Delay(50);
            await Task.Delay(400);
            browser._root.UpdateLayout();

            ListViewItem Row(int id) => browser._items.Items.OfType<ListViewItem>()
                .Single(row => row.Tag is YuWangItem item && item.Id == (ulong)id);
            void CheckSelection(string name, params int[] expected)
            {
                var actual = browser.SelectedEntries().Select(item => (int)item.Id).Order().ToArray();
                checks.Add(new(name, actual.SequenceEqual(expected.Order()),
                    $"Selected=[{string.Join(',', actual)}]; expected=[{string.Join(',', expected)}]; "
                    + $"mode={browser._items.SelectionMode}; toolbar={browser._multiSelect.IsChecked}."));
            }
            async Task ClickAsync(FrameworkElement target, bool checkbox = false,
                bool shift = false, bool control = false, bool twice = false)
            {
                await Task.Delay(600); // Keep separate clicks outside the system double-click interval.
                browser._root.UpdateLayout();
                var position = target.TransformToVisual(null).TransformPoint(
                    new Windows.Foundation.Point(checkbox ? 24 : Math.Min(100, target.ActualWidth / 2), target.ActualHeight / 2));
                var scale = PointerTestGetDpiForWindow(window) / 96d;
                var point = new PointerTestPoint { X = (int)Math.Round(position.X * scale), Y = (int)Math.Round(position.Y * scale) };
                if (!PointerTestClientToScreen(window, ref point)) throw new InvalidOperationException("Cannot locate selection fixture.");
                var hit = PointerTestWindowFromPoint(point);
                PointerTestGetWindowThreadProcessId(hit, out var hitProcess);
                if (hitProcess != (uint)Environment.ProcessId)
                    throw new InvalidOperationException($"Selection fixture is obscured at {point.X},{point.Y}; hit process={hitProcess}.");
                await Task.Run(async () =>
                {
                    try
                    {
                        PointerTestMoveMouse(point.X, point.Y);
                        if (shift) PointerTestKeyboardEvent(16, 0, 0, 0);
                        if (control) PointerTestKeyboardEvent(17, 0, 0, 0);
                        await Task.Delay(80);
                        for (var click = 0; click < (twice ? 2 : 1); click++)
                        {
                            PointerTestMouseEvent(2);
                            await Task.Delay(60);
                            PointerTestMouseEvent(4);
                            await Task.Delay(80);
                        }
                    }
                    finally
                    {
                        PointerTestMouseEvent(4);
                        if (shift) PointerTestKeyboardEvent(16, 0, 2, 0);
                        if (control) PointerTestKeyboardEvent(17, 0, 2, 0);
                    }
                });
                await Task.Delay(250);
            }

            await ClickAsync(Row(1));
            CheckSelection("Default click selects one row", 1);
            await ClickAsync(Row(4), shift: true);
            CheckSelection("Shift click selects a range while entering multiselect", 1, 2, 3, 4);
            checks.Add(new("Modifier selection enables checkbox mode", browser._multiSelect.IsChecked == true
                && browser._items.SelectionMode == ListViewSelectionMode.Multiple, "The toolbar and list agree after the tap."));
            await ClickAsync(Row(5), checkbox: true);
            CheckSelection("Checkbox click selects exactly once", 1, 2, 3, 4, 5);
            await ClickAsync(Row(5), checkbox: true);
            CheckSelection("Checkbox click deselects exactly once", 1, 2, 3, 4);
            await ClickAsync(Row(6));
            CheckSelection("Multiselect row click adds a row", 1, 2, 3, 4, 6);
            await ClickAsync(Row(2), control: true);
            CheckSelection("Ctrl click toggles an existing selection", 1, 3, 4, 6);
            await ClickAsync(Row(5), shift: true);
            CheckSelection("Shift selects from a previously deselected anchor", 2, 3, 4, 5);
            browser._multiSelect.IsChecked = false;
            await Task.Delay(150);
            CheckSelection("Leaving multiselect retains its anchor", 2);
            await ClickAsync(Row(6), shift: true);
            CheckSelection("Shift selection works after leaving multiselect", 2, 3, 4, 5, 6);
            await ClickAsync(Row(4), shift: true);
            CheckSelection("Repeated Shift selection keeps the original anchor", 2, 3, 4);
            await ClickAsync(Row(1), control: true);
            CheckSelection("Ctrl click adds a separate row", 1, 2, 3, 4);
            await ClickAsync(Row(2), shift: true, control: true);
            CheckSelection("Ctrl Shift preserves selections outside its range", 1, 2, 3, 4);
            await ClickAsync(Row(6), shift: true);
            CheckSelection("Shift expands the anchored range again", 1, 2, 3, 4, 5, 6);
            browser._multiSelect.IsChecked = false;
            await Task.Delay(150);
            await ClickAsync(Row(3), shift: true);
            CheckSelection("A second multiselect exit and reentry preserves range selection", 1, 2, 3);
            browser.RenderItems(preserveSelection: true);
            await ClickAsync(Row(5), shift: true);
            CheckSelection("Refreshing rows preserves the Shift anchor", 1, 2, 3, 4, 5);

            browser._multiSelect.IsChecked = false;
            await ClickAsync(Row(2));
            CheckSelection("Default click after multiselect still selects one row", 2);
            await ClickAsync(Row(5), control: true);
            CheckSelection("Ctrl click enters multiselect and preserves the first row", 2, 5);
            browser._multiSelect.IsChecked = false;
            browser._multiSelect.IsChecked = true;
            await ClickAsync(Row(4), checkbox: true);
            CheckSelection("Manually enabled multiselect accepts checkbox clicks", 4, 5);
            await ClickAsync(Row(2), shift: true);
            CheckSelection("Shift range works after manual mode changes", 2, 3, 4);

            browser._items.SelectedItems.Clear();
            var doubleTaps = 0;
            browser._items.AddHandler(UIElement.DoubleTappedEvent,
                new DoubleTappedEventHandler((_, _) => doubleTaps++), handledEventsToo: true);
            await ClickAsync(Row(6), checkbox: true, twice: true);
            checks.Add(new("Checkbox double tap never opens a file", doubleTaps == 1
                && !browser._infoBar.IsOpen && !browser._busyNow && browser._dragSourceRow is null,
                $"Double taps={doubleTaps}; error banner={browser._infoBar.IsOpen}; busy={browser._busyNow}; drag armed={browser._dragSourceRow is not null}."));
            browser._items.SelectedItems.Clear();
            await ClickAsync(Row(6), twice: true);
            checks.Add(new("Row double tap still invokes Open", doubleTaps == 2 && browser._infoBar.IsOpen,
                "The isolated account has no backend, so Open reports an error instead of launching a real file."));
        }
        catch (Exception error) { checks.Add(new("File selection input regression", false, error.ToString())); }
        finally
        {
            PointerTestKeyboardEvent(16, 0, 2, 0);
            PointerTestKeyboardEvent(17, 0, 2, 0);
            PointerTestSetCursorPos(cursor.X, cursor.Y);
            browser.Close();
        }
        return checks;
    }

    /// <summary>Samples every rendered frame while checkbox mode toggles; needs no pointer input.</summary>
    private async Task<IReadOnlyList<UiSelfTestCheck>> CheckMultiSelectAnimationAsync()
    {
        var checks = new List<UiSelfTestCheck>();
        _multiSelect.IsChecked = false;
        foreach (var enter in new[] { true, false, true, false })
        {
            await Task.Delay(400 + checks.Count * 5);
            var cells = _fileRows[0];
            FrameworkElement Cell(int column) => cells.Children.OfType<FrameworkElement>()
                .First(cell => Grid.GetColumn(cell) == column);
            double Left(UIElement element) => element.TransformToVisual(_root)
                .TransformPoint(new Windows.Foundation.Point()).X;
            var frames = new List<(double Time, double Name, double Header, double Trailing, double Size)>();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            void Sample(object? sender, object args) => frames.Add((clock.Elapsed.TotalMilliseconds,
                Left(Cell(0)), Left(_nameSortHeader!), Left(Cell(3)), Left(_sizeSortHeader!)));
            Sample(null, new object());
            _multiSelect.IsChecked = enter;
            Microsoft.UI.Xaml.Media.CompositionTarget.Rendering += Sample;
            await Task.Delay(450);
            Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= Sample;
            var first = frames[0];
            var last = frames[^1];
            // The first callback can precede the layout pass of the mode change.
            var moving = frames.Skip(2).ToArray();
            var trailing = moving.Max(frame => Math.Abs(frame.Trailing - first.Trailing));
            var size = moving.Max(frame => Math.Abs(frame.Size - first.Size));
            var gap = moving.Max(frame => Math.Abs(frame.Name - frame.Header - (last.Name - last.Header)));
            checks.Add(new($"Multiselect {(enter ? "enter" : "exit")} animation keeps columns aligned",
                trailing < 1 && size < 1 && gap < 1 && Math.Abs(last.Name - first.Name) > 20
                    && _multiSelectShifted.Count == 0,
                $"Trailing drift={trailing:F1}; size header drift={size:F1}; name/header gap={gap:F1} DIP; frames="
                + string.Join(' ', frames.Take(12).Select(frame =>
                    $"{frame.Time:F0}:{frame.Name:F2}/{frame.Header:F2}/{frame.Trailing:F2}"))));
        }
        return checks;
    }
}
