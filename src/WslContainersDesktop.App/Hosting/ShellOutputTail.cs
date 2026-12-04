using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation.Collections;
using Windows.System;
using WslContainersDesktop_App.State;

namespace WslContainersDesktop_App.Hosting;

/// <summary>Owns one simple-shell viewport, without focusing its editor or changing its output.</summary>
internal sealed class ShellOutputTail : IDisposable
{
    private readonly PointerEventHandler _wheelHandler;
    private readonly List<ScrollBar> _bars = [];
    private ListView? _list;
    private ScrollViewer? _scroll;
    private Button? _latest;
    private string? _target;
    private long _request = -1;
    private bool _following = true;
    private bool _pending;
    private bool _realizing;
    private bool _externalNavigation;
    private bool _disposed;
    private double _requestedOffset = -1;
    private double _lastOffset;
    private double _lastExtent;
    private IReadOnlyList<ContainerOutputLine> _lines = [];
    private long? _anchor;
    private double _anchorY;
    private bool _restoreAnchor;
    private bool _anchorRealizing;

    internal ShellOutputTail() => _wheelHandler = WheelChanged;

    internal void Apply(ListView list, string? target, long request, IReadOnlyList<ContainerOutputLine> lines)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!ReferenceEquals(_list, list))
        {
            Detach();
            _list = list;
            list.Loaded += Loaded;
            list.Unloaded += Unloaded;
            list.LayoutUpdated += LayoutUpdated;
            list.Items.VectorChanged += ItemsChanged;
            list.PreviewKeyDown += KeyDown;
            list.AddHandler(UIElement.PointerWheelChangedEvent, _wheelHandler, true);
            if (_following) ScheduleTail();
        }
        if (!_following && _anchor is not null && _lines.Count > 0 &&
            (lines.Count < _lines.Count || (lines.Count > 0 && lines[0].Sequence != _lines[0].Sequence)))
        {
            _restoreAnchor = true;
            _anchorRealizing = false;
        }
        _lines = lines;
        if (_target != target || _request != request)
        {
            _target = target;
            _request = request;
            Resume();
        }
        ConnectScroll();
    }

    internal void ApplyLatest(Button button)
    {
        _latest = button;
        UpdatePresentation();
    }

    internal void Resume()
    {
        _following = true;
        _restoreAnchor = false;
        _externalNavigation = false;
        ScheduleTail();
        UpdatePresentation();
    }

    private void Pause()
    {
        _following = false;
        _pending = false;
        _restoreAnchor = false;
        UpdatePresentation();
    }

    private void UpdatePresentation()
    {
        if (_latest is not null) _latest.Visibility = _following ? Visibility.Collapsed : Visibility.Visible;
        if (_list?.ItemsPanelRoot is ItemsStackPanel panel)
            panel.ItemsUpdatingScrollMode = _following
                ? ItemsUpdatingScrollMode.KeepLastItemInView : ItemsUpdatingScrollMode.KeepItemsInView;
    }

    private void ScheduleTail()
    {
        _pending = true;
        _realizing = false;
        _requestedOffset = -1;
    }

    private void Loaded(object sender, RoutedEventArgs args) { ConnectScroll(); if (_following) ScheduleTail(); }
    private void Unloaded(object sender, RoutedEventArgs args) => DisconnectScroll();
    private void ItemsChanged(IObservableVector<object> sender, IVectorChangedEventArgs args)
    {
        if (_following) ScheduleTail();
    }

    private void LayoutUpdated(object? sender, object args)
    {
        ConnectScroll();
        if (_list is not { IsLoaded: true, ActualHeight: > 0 } list || _scroll is null) return;
        if (!_following)
        {
            if (_restoreAnchor) RestoreAnchor(list);
            else if (list.ItemsPanelRoot is ItemsStackPanel panel && panel.FirstVisibleIndex >= 0 &&
                panel.FirstVisibleIndex < _lines.Count &&
                list.ContainerFromIndex(panel.FirstVisibleIndex) is FrameworkElement row)
            {
                _anchor = _lines[panel.FirstVisibleIndex].Sequence;
                _anchorY = row.TransformToVisual(_scroll).TransformPoint(default).Y;
            }
            return;
        }
        if (!_pending) return;
        if (list.Items.Count == 0) { _pending = false; return; }
        if (list.ContainerFromIndex(list.Items.Count - 1) is FrameworkElement { ActualHeight: > 0 })
        {
            if (AtTail()) { _pending = false; return; }
            if (_requestedOffset != _scroll.ScrollableHeight)
            {
                _requestedOffset = _scroll.ScrollableHeight;
                _scroll.ChangeView(null, _requestedOffset, null, true);
            }

        }
        else if (!_realizing)
        {
            _realizing = true;
            list.ScrollIntoView(list.Items[^1]);
        }
    }

    private void RestoreAnchor(ListView list)
    {
        if (_scroll is not { } scroll) return;
        int index = 0;
        while (index < _lines.Count && _lines[index].Sequence != _anchor) index++;
        if (index == _lines.Count)
        {
            // Once the retained buffer evicts the anchor, show its oldest surviving row.
            index = 0;
            _anchorY = 0;
        }
        if (list.Items.Count != _lines.Count) return;
        if (list.Items.Count == 0) { _restoreAnchor = false; return; }
        if (list.ContainerFromIndex(index) is FrameworkElement { ActualHeight: > 0 } row)
        {
            double delta = row.TransformToVisual(scroll).TransformPoint(default).Y - _anchorY;
            double offset = Math.Clamp(scroll.VerticalOffset + delta, 0, scroll.ScrollableHeight);
            if (Math.Abs(offset - scroll.VerticalOffset) <= 1) _restoreAnchor = false;
            else scroll.ChangeView(null, offset, null, true);
        }
        else if (!_anchorRealizing)
        {
            _anchorRealizing = true;
            list.ScrollIntoView(list.Items[index]);
        }
    }

    private bool AtTail() => _scroll is not null && _scroll.ScrollableHeight - _scroll.VerticalOffset <= 1;

    private void ViewChanging(object? sender, ScrollViewerViewChangingEventArgs args)
    {
        if (_scroll is null) return;
        // Extent/virtualization adjustments are not navigation away from the latest output.
        if (_following && (!_pending || AtTail()) &&
            args.FinalView.VerticalOffset < Math.Min(_scroll.VerticalOffset, _scroll.ScrollableHeight) - 1)
            Pause();
        if (!_following) _externalNavigation = true;
    }

    private void ViewChanged(object? sender, ScrollViewerViewChangedEventArgs args)
    {
        if (_scroll is null) return;
        double offset = _scroll.VerticalOffset;
        double extent = _scroll.ScrollableHeight;
        // Accessibility scroll requests may raise ViewChanged without ViewChanging.
        if (_following && !_pending && offset < _lastOffset - 1 &&
            Math.Abs(extent - _lastExtent) <= 1 && !AtTail()) Pause();
        if (!args.IsIntermediate && !_following && (_externalNavigation || offset > _lastOffset + 1) && AtTail())
        {
            _following = true;
            UpdatePresentation();
        }
        _lastOffset = offset;
        _lastExtent = extent;
        if (!args.IsIntermediate) _externalNavigation = false;
    }

    private void WheelChanged(object sender, PointerRoutedEventArgs args)
    {
        PointerPointProperties properties = args.GetCurrentPoint(_list).Properties;
        if (!properties.IsHorizontalMouseWheel && properties.MouseWheelDelta > 0 && _scroll?.VerticalOffset > 0) Pause();
    }

    private void KeyDown(object sender, KeyRoutedEventArgs args)
    {
        if ((args.Key is VirtualKey.Up or VirtualKey.PageUp or VirtualKey.Home) && _scroll?.VerticalOffset > 0) Pause();
    }

    private void ManipulationStarted(object? sender, object args)
    {
        if (_scroll?.VerticalOffset > 0) Pause();
    }

    private void ManipulationCompleted(object? sender, object args)
    {
        if (AtTail()) { _following = true; UpdatePresentation(); }
    }

    private void BarScrolled(object sender, ScrollEventArgs args)
    {
        if (_scroll is not null && args.NewValue < _scroll.ScrollableHeight - 1) Pause();
    }

    private void ConnectScroll()
    {
        if (_scroll is not null || _list is not { IsLoaded: true }) return;
        _scroll = Descendants(_list).OfType<ScrollViewer>().FirstOrDefault();
        if (_scroll is null) return;
        _lastOffset = _scroll.VerticalOffset;
        _lastExtent = _scroll.ScrollableHeight;
        _scroll.ViewChanging += ViewChanging;
        _scroll.ViewChanged += ViewChanged;
        _scroll.DirectManipulationStarted += ManipulationStarted;
        _scroll.DirectManipulationCompleted += ManipulationCompleted;
        foreach (ScrollBar bar in Descendants(_scroll).OfType<ScrollBar>().Where(bar => bar.Orientation == Orientation.Vertical))
        {
            _bars.Add(bar);
            bar.Scroll += BarScrolled;
        }
        UpdatePresentation();
    }

    private void DisconnectScroll()
    {
        foreach (ScrollBar bar in _bars) bar.Scroll -= BarScrolled;
        _bars.Clear();
        if (_scroll is not null)
        {
            _scroll.ViewChanging -= ViewChanging;
            _scroll.ViewChanged -= ViewChanged;
            _scroll.DirectManipulationStarted -= ManipulationStarted;
            _scroll.DirectManipulationCompleted -= ManipulationCompleted;
            _scroll = null;
        }
        _pending = false;
        _externalNavigation = false;
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, index);
            yield return child;
            foreach (DependencyObject descendant in Descendants(child)) yield return descendant;
        }
    }

    private void Detach()
    {
        DisconnectScroll();
        if (_list is not null)
        {
            _list.Loaded -= Loaded;
            _list.Unloaded -= Unloaded;
            _list.LayoutUpdated -= LayoutUpdated;
            _list.Items.VectorChanged -= ItemsChanged;
            _list.PreviewKeyDown -= KeyDown;
            _list.RemoveHandler(UIElement.PointerWheelChangedEvent, _wheelHandler);
            _list = null;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Detach();
        _latest = null;
        _lines = [];
    }
}
