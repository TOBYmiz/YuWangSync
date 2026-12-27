using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.System;

namespace YuWangCloudSync.Tray;

internal sealed partial class MainWindow
{
    private sealed class Marquee(Pointer pointer, ScrollViewer scroll, Point start, int first, int last,
        HashSet<ListViewItem> original)
    {
        public Pointer Pointer { get; } = pointer;
        public ScrollViewer Scroll { get; } = scroll;
        public Point Start { get; } = start;
        public int First { get; } = first;
        public int Last { get; } = last;
        public HashSet<ListViewItem> Original { get; } = original;
        public Point Current;
        public bool Active;
        public (int First, int Last, bool Control, bool Shift)? Applied;
    }

    private Marquee? _marquee;
    private ScrollViewer? _fileVerticalScroll;
    private long _scrollHeightToken;

    private void AttachFileScrollViewer()
    {
        DetachFileScrollViewer();
        for (DependencyObject? node = _items.ItemsPanelRoot; node is not null && node != _items;
             node = VisualTreeHelper.GetParent(node))
        {
            if (Project<ScrollViewer>(node) is not { } scroll) continue;
            _fileVerticalScroll = scroll;
            _scrollHeightToken = scroll.RegisterPropertyChangedCallback(ScrollViewer.ScrollableHeightProperty,
                (_, _) => UpdateVerticalScrollMode(scroll));
            UpdateVerticalScrollMode(scroll);
            break;
        }
    }

    private void DetachFileScrollViewer()
    {
        EndMarquee(cancel: true);
        _fileVerticalScroll?.UnregisterPropertyChangedCallback(ScrollViewer.ScrollableHeightProperty, _scrollHeightToken);
        _fileVerticalScroll = null;
    }

    private static void UpdateVerticalScrollMode(ScrollViewer scroll)
    {
        var mode = scroll.ScrollableHeight > 0 ? ScrollMode.Enabled : ScrollMode.Disabled;
        if (scroll.VerticalScrollMode != mode) scroll.VerticalScrollMode = mode;
    }
    private readonly Canvas _marqueeLayer = new() { IsHitTestVisible = false };
    private readonly Border _marqueeBox = new()
    {
        Style = WinUiUiHost.GetStyleResource("YuWangDropTargetStyle"),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8),
        Child = new Border
        {
            Style = WinUiUiHost.GetStyleResource("YuWangMarqueeFillStyle"),
            CornerRadius = new CornerRadius(7),
        },
        Visibility = Visibility.Collapsed,
    };
    private readonly DispatcherTimer _marqueeTimer = new() { Interval = TimeSpan.FromMilliseconds(32) };

    private static bool SelectionKeyDown(VirtualKey key) => InputKeyboardSource
        .GetKeyStateForCurrentThread(key).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    private void AttachMarquee()
    {
        _fileSurface.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        Grid.SetRow(_marqueeLayer, 1);
        _marqueeLayer.Children.Add(_marqueeBox);
        _fileSurface.Children.Add(_marqueeLayer);
        _fileSurface.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(BeginMarquee), true);
        _fileSurface.PointerMoved += (_, args) =>
        {
            if (_marquee is not { } drag || drag.Pointer.PointerId != args.Pointer.PointerId) return;
            var point = args.GetCurrentPoint(_marqueeLayer);
            if (!IsMarqueePressed(args.Pointer, point)) { EndMarquee(cancel: true); return; }
            drag.Current = point.Position;
            UpdateMarquee(drag);
            args.Handled = true;
        };
        _fileSurface.PointerReleased += (_, args) =>
        {
            if (_marquee is not { } drag || drag.Pointer.PointerId != args.Pointer.PointerId) return;
            var point = args.GetCurrentPoint(_marqueeLayer);
            if (IsMarqueePressed(args.Pointer, point)) return;
            drag.Current = point.Position;
            UpdateMarquee(drag);
            EndMarquee(cancel: false);
            args.Handled = true;
        };
        _fileSurface.PointerCanceled += CancelMarquee;
        _fileSurface.PointerCaptureLost += CancelMarquee;
        _root.PreviewKeyDown += (_, args) =>
        {
            if (_marquee is null || args.Key != VirtualKey.Escape) return;
            EndMarquee(cancel: true);
            args.Handled = true;
        };
        _marqueeTimer.Tick += (_, _) =>
        {
            if (_marquee is not { Active: true } drag) return;
            var distance = drag.Current.Y - Math.Clamp(drag.Current.Y, 16, Math.Max(16, _items.ActualHeight - 16));
            if (distance != 0 && drag.Scroll.ScrollableHeight > 0)
                drag.Scroll.ChangeView(null, Math.Clamp(drag.Scroll.VerticalOffset + Math.Clamp(distance, -36, 36),
                    0, drag.Scroll.ScrollableHeight), null, true);
            UpdateMarquee(drag);
        };
    }

    private void CancelMarquee(object sender, PointerRoutedEventArgs args)
    {
        if (_marquee?.Pointer.PointerId == args.Pointer.PointerId) EndMarquee(cancel: true);
    }

    private static bool IsMarqueePressed(Pointer pointer, PointerPoint point) => pointer.PointerDeviceType == PointerDeviceType.Touch
        ? point.IsInContact : point.Properties.IsLeftButtonPressed;

    private void BeginMarquee(object sender, PointerRoutedEventArgs args)
    {
        if (_marquee is not null || _busyNow || _isClosed || _outboundDragActive || _touchDragging
            || args.Pointer.PointerDeviceType == PointerDeviceType.Pen || _items.Items.Count == 0 || _currentFolder is null) return;
        var point = args.GetCurrentPoint(_marqueeLayer);
        if (!IsMarqueePressed(args.Pointer, point) || point.Position.Y < 0 || point.Position.Y > _marqueeLayer.ActualHeight) return;
        for (var node = args.OriginalSource as DependencyObject; node is not null && node != _fileSurface;
             node = VisualTreeHelper.GetParent(node))
            if (Project<ScrollBar>(node) is not null || Project<ListViewItem>(node) is not null) return;
        if (_fileVerticalScroll is null) AttachFileScrollViewer();
        if (_fileVerticalScroll is not { } scroll) return;
        if (args.Pointer.PointerDeviceType == PointerDeviceType.Touch)
            _items.ItemsPanelRoot.CancelDirectManipulations();
        if (!_fileSurface.CapturePointer(args.Pointer)) return;
        _dragIntentTimer.Stop();
        _dragSourceRow = null;
        _fileSelectionGesture = null;
        var start = point.Position;
        var bounds = MarqueeBoundary(start.Y);
        start.Y += scroll.VerticalOffset;
        _marquee = new Marquee(args.Pointer, scroll, start, bounds.First, bounds.Last,
            _items.SelectedItems.OfType<ListViewItem>().ToHashSet()) { Current = point.Position };
        _items.Focus(FocusState.Pointer);
        args.Handled = true;
    }

    private (int First, int Last) MarqueeBoundary(double y)
    {
        var first = _items.Items.Count;
        var last = -1;
        if (Project<ItemsStackPanel>(_items.ItemsPanelRoot) is not { } panel) return (first, last);
        for (var index = Math.Max(0, panel.FirstVisibleIndex); index <= panel.LastVisibleIndex; index++)
        {
            if (Project<ListViewItem>(_items.ContainerFromIndex(index)) is not { } row) continue;
            var top = row.TransformToVisual(_marqueeLayer).TransformPoint(new Point()).Y;
            if (top + row.ActualHeight > y) first = Math.Min(first, index);
            if (top < y) last = index;
        }
        return (first, last);
    }

    private void UpdateMarquee(Marquee drag)
    {
        var startY = drag.Start.Y - drag.Scroll.VerticalOffset;
        var current = drag.Current;
        if (!drag.Active)
        {
            var threshold = drag.Pointer.PointerDeviceType == PointerDeviceType.Touch ? 8 : 4;
            if (Math.Abs(current.X - drag.Start.X) < threshold && Math.Abs(current.Y - startY) < threshold) return;
            drag.Active = true;
            _marqueeBox.Visibility = Visibility.Visible;
            _marqueeTimer.Start();
        }
        var left = Math.Max(0, Math.Min(drag.Start.X, current.X));
        var right = Math.Min(_marqueeLayer.ActualWidth, Math.Max(drag.Start.X, current.X));
        var top = Math.Max(0, Math.Min(startY, current.Y));
        var bottom = Math.Min(_items.ActualHeight, Math.Max(startY, current.Y));
        Canvas.SetLeft(_marqueeBox, left);
        Canvas.SetTop(_marqueeBox, top);
        _marqueeBox.Width = Math.Max(0, right - left);
        _marqueeBox.Height = Math.Max(0, bottom - top);

        var end = MarqueeBoundary(Math.Clamp(current.Y, 0, _items.ActualHeight));
        var first = current.Y >= startY ? drag.First : end.First;
        var last = current.Y >= startY ? end.Last : drag.Last;
        if (right <= ListHorizontalMargin || left >= ListHorizontalMargin + _fileRowWidth || current.Y == startY)
            last = -1;
        var control = SelectionKeyDown(VirtualKey.Control);
        var shift = SelectionKeyDown(VirtualKey.Shift);
        var range = (first, last, control, shift);
        if (drag.Applied == range) return;
        drag.Applied = range;
        var desired = control || shift ? new HashSet<ListViewItem>(drag.Original) : new HashSet<ListViewItem>();
        for (var index = first; index <= last; index++)
        {
            if (_items.Items[index] is not ListViewItem row) continue;
            if (control && !shift && drag.Original.Contains(row)) desired.Remove(row);
            else desired.Add(row);
        }
        ApplyMarqueeSelection(desired);
    }

    private void ApplyMarqueeSelection(HashSet<ListViewItem> desired)
    {
        foreach (var row in _items.SelectedItems.OfType<ListViewItem>().ToArray())
            if (!desired.Contains(row)) _items.SelectedItems.Remove(row);
        foreach (var row in desired)
            if (!row.IsSelected) _items.SelectedItems.Add(row);
    }

    private void EndMarquee(bool cancel)
    {
        if (_marquee is not { } drag) return;
        _marqueeTimer.Stop();
        _marqueeBox.Visibility = Visibility.Collapsed;
        if (cancel) ApplyMarqueeSelection(drag.Original);
        else if (!drag.Active && !SelectionKeyDown(VirtualKey.Control) && !SelectionKeyDown(VirtualKey.Shift))
        {
            _items.SelectedItems.Clear();
            _fileSelectionAnchor = null;
        }
        else if (drag.Applied is { } range && (!range.Shift || _fileSelectionAnchor is null))
        {
            var down = drag.Current.Y >= drag.Start.Y - drag.Scroll.VerticalOffset;
            _fileSelectionAnchor = range.First <= range.Last
                ? _items.Items[down ? range.Last : range.First] as ListViewItem : _items.SelectedItem as ListViewItem;
        }
        _marquee = null;
        _fileSurface.ReleasePointerCapture(drag.Pointer);
        if (_isClosed) return;
        if (!cancel && drag.Active && _items.SelectedItems.Count > 1 && _items.SelectionMode == ListViewSelectionMode.Extended)
            _multiSelect.IsChecked = true;
        UpdateCommandStates();
        QueueDragPreparation();
    }
}
