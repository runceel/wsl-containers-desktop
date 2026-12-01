using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Hosting;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WslContainersDesktop_App.Tables;

namespace WslContainersDesktop_App.Components;

/// <summary>Presentation inputs for a typed table with native shared column geometry.</summary>
public sealed record VirtualizedTableProps<TRow>(
    TableColumnLayout Layout,
    IReadOnlyList<TRow> Rows,
    Func<TRow, string> RowKey,
    Element[] Headers,
    Func<TRow, Element[]> Cells,
    Func<TRow, Element> Actions,
    string AutomationId,
    string[] SplitterIds,
    string[] SplitterNames) where TRow : class
{
    /// <summary>Gets the outer header padding.</summary>
    public Thickness HeaderPadding { get; init; } = new(12, 8, 12, 8);
    /// <summary>Gets the outer row padding.</summary>
    public Thickness RowPadding { get; init; } = new(12, 8, 12, 8);
    /// <summary>Gets the gap between the header and the list.</summary>
    public double RowSpacing { get; init; } = 4;
    /// <summary>Gets whether the table supplies its own surface rather than an enclosing section.</summary>
    public bool HasSurface { get; init; } = true;

    /// <summary>Rejects invalid row identities before they can reset a keyed source.</summary>
    public void ValidateRowKeys()
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (TRow row in Rows)
        {
            string key = RowKey(row);
            if (string.IsNullOrEmpty(key) || !keys.Add(key))
            {
                throw new ArgumentException("Table row keys must be nonempty and unique.", nameof(Rows));
            }
        }
    }
}

/// <summary>Hosts typed Reactor rows and the existing WinUI column-layout mechanisms.</summary>
public sealed class VirtualizedTableComponent<TRow> : Component<VirtualizedTableProps<TRow>> where TRow : class
{
    private readonly LayoutBindings _bindings = new();
    // The pinned reconciler rebuilds tracks when Definition identity changes; layout owns these tracks.
    private static readonly GridDefinition NativeTracks = new(Array.Empty<GridSize>(), [GridSize.Auto]);

    /// <summary>Builds the table without placing its header inside the virtualized list.</summary>
    public override Element Render()
    {
        Props.ValidateRowKeys();
        if (Props.Headers.Length != Props.Layout.ColumnCount
            || Props.SplitterIds.Length != Props.Layout.ColumnCount - 1
            || Props.SplitterNames.Length != Props.Layout.ColumnCount - 1)
        {
            throw new ArgumentException("Table headers and splitter identities must match the layout.");
        }

        UseEffect(() => () => _bindings.Dispose(), this);
        Element[] headers = new Element[Props.Layout.ColumnCount * 2 - 1];
        for (int index = 0; index < Props.Layout.ColumnCount; index++)
        {
            headers[index * 2] = Props.Headers[index].Grid(row: 0, column: index * 2);
            if (index + 1 < Props.Layout.ColumnCount)
            {
                int boundary = index;
                // The native template also roots the custom control's XAML metadata and style hierarchy.
                headers[index * 2 + 1] = new XamlHostElement(() =>
                    (TableColumnSplitter)((DataTemplate)Application.Current.Resources["TableColumnSplitterTemplate"]).LoadContent())
                    .AutomationId(Props.SplitterIds[boundary]).AutomationName(Props.SplitterNames[boundary])
                    .Grid(row: 0, column: index * 2 + 1);
            }
        }

        Element header = Outer(Data(headers, TableLayoutRole.Header), Factories.HStack(4), Props.HeaderPadding)
            .Grid(row: 0, column: 0);
        Element list = Factories.ListView(Props.Rows, Props.RowKey, RenderRow)
            .AutomationId(Props.AutomationId).OnMount(element =>
            {
                var native = (ListView)element;
                native.SelectionMode = ListViewSelectionMode.None;
                native.ItemContainerStyle = (Style)Application.Current.Resources["TableListViewItemStyle"];
            }).Grid(row: 1, column: 0);
        Element table = Factories.Grid(
                columns: [GridSize.Star()], rows: [GridSize.Auto, GridSize.Star()], header, list)
                .Set(grid => grid.RowSpacing = Props.RowSpacing);
        return Props.HasSurface
            ? Factories.Border(table).ApplyStyle("WslContainersSurfaceStyle").Padding(0)
            : table;
    }

    private Element RenderRow(TRow row, int index)
    {
        Element[] cells = Props.Cells(row);
        if (cells.Length != Props.Layout.ColumnCount)
        {
            throw new ArgumentException("The row must provide one cell per logical column.");
        }

        return Outer(Data(cells.Select((cell, column) => cell.Grid(row: 0, column: column * 2)).ToArray(),
                TableLayoutRole.Row),
            Props.Actions(row).HorizontalAlignment(HorizontalAlignment.Right), Props.RowPadding);
    }

    private Element Outer(Element data, Element rail, Thickness padding) =>
        Factories.Grid(columns: [GridSize.Star(), GridSize.Px(Props.Layout.ActionRailWidth)],
                rows: [GridSize.Auto], data.Grid(row: 0, column: 0), rail.Grid(row: 0, column: 1))
            .Padding(padding).HorizontalAlignment(HorizontalAlignment.Stretch).Set(grid => grid.ColumnSpacing = 12);

    private Element Data(Element[] cells, TableLayoutRole role) =>
        new GridElement(NativeTracks, cells).Set(grid => _bindings.Bind(grid, Props.Layout, role));

    private sealed class LayoutBindings : IDisposable
    {
        // WinRT weak references can recover a live native Grid after its managed wrapper is collected.
        private readonly List<WeakReference<Grid>> _grids = [];
        private bool _disposed;

        internal void Bind(Grid grid, TableColumnLayout layout, TableLayoutRole role)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _grids.RemoveAll(reference => !reference.TryGetTarget(out _));
            if (!_grids.Any(reference => reference.TryGetTarget(out Grid? target) && target.Equals(grid)))
                _grids.Add(new(grid));
            bool matchingTracks = grid.ColumnDefinitions.Count == layout.ColumnCount * 2 - 1
                && grid.ColumnDefinitions.Where((_, index) => index % 2 == 0)
                    .Select(TableLayoutBehavior.GetColumnIndex).SequenceEqual(Enumerable.Range(0, layout.ColumnCount));
            if (!matchingTracks)
            {
                TableLayoutBehavior.SetLayout(grid, null);
                grid.ColumnDefinitions.Clear();
                for (int index = 0; index < layout.ColumnCount; index++)
                {
                    var column = new ColumnDefinition();
                    TableLayoutBehavior.SetColumnIndex(column, index);
                    grid.ColumnDefinitions.Add(column);
                    if (index + 1 < layout.ColumnCount)
                    {
                        grid.ColumnDefinitions.Add(new ColumnDefinition
                        {
                            Width = new GridLength(8),
                            MinWidth = 8,
                            MaxWidth = 8,
                        });
                    }
                }
            }
            TableLayoutBehavior.SetRole(grid, role);
            TableLayoutBehavior.SetLayout(grid, layout);
            ClipToBoundsBehavior.SetIsEnabled(grid, true);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            foreach (WeakReference<Grid> reference in _grids)
            {
                if (!reference.TryGetTarget(out Grid? grid)) continue;
                TableLayoutBehavior.SetLayout(grid, null);
                ClipToBoundsBehavior.SetIsEnabled(grid, false);
            }
            _grids.Clear();
        }
    }
}
