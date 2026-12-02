using System.Collections.Immutable;
using System.Globalization;
using WslContainersDesktop.Domain;

namespace WslContainersDesktop_App.State;

/// <summary>Filters the authoritative list without changing backend queries.</summary>
public enum ContainerStateFilter { All, Running, Stopped }

/// <summary>Explicit display ordering; Default preserves the backend order.</summary>
public enum ContainerSortOrder { Default, NameAscending, NameDescending, ImageAscending, NewestFirst }

/// <summary>Stable identity for the existing container table's immutable metadata.</summary>
public static class ContainerIdentity
{
    /// <summary>Gets the logical row identity independently of lifecycle and busy state.</summary>
    public static string Key(Container container) => string.Join('\u001f',
        container.Id, container.Name, container.Image, container.CreatedAt.UtcTicks.ToString(CultureInfo.InvariantCulture));
}

/// <summary>Immutable container rows and ID-owned in-flight operations.</summary>
public sealed record ContainerListState
{
    /// <summary>Gets explicit visible-row selection, independent of ListView selection.</summary>
    public ImmutableHashSet<string> SelectedIds { get; init; } = ImmutableHashSet<string>.Empty.WithComparer(StringComparer.Ordinal);
    /// <summary>Gets the generation used to reject outdated confirmations.</summary>
    public long SelectionRevision { get; init; }
    /// <summary>Gets whether a batch owns lifecycle dispatch.</summary>
    public bool IsBulkRunning { get; init; }
    /// <summary>Gets retained outcomes, including partial failures.</summary>
    public ImmutableArray<ContainerBulkResult> BulkResults { get; init; } = [];
    /// <summary>Captures eligible explicitly selected visible targets for confirmation.</summary>
    public ContainerBulkRequest PrepareBulk(ContainerRowOperation operation) => new(operation,
        VisibleContainers.Where(row => SelectedIds.Contains(row.Id) && !PendingOperations.ContainsKey(row.Id)
            && (operation == ContainerRowOperation.Starting && row.CanStart
                || operation == ContainerRowOperation.Stopping && row.CanStop)).ToImmutableArray(), SelectionRevision);
    /// <summary>Gets the shared name/image search input.</summary>
    public string SearchText { get; init; } = "";
    /// <summary>Gets the current lifecycle filter.</summary>
    public ContainerStateFilter StateFilter { get; init; }
    /// <summary>Gets the explicit display order.</summary>
    public ContainerSortOrder SortOrder { get; init; }
    /// <summary>Gets the visible rows without changing authoritative identities.</summary>
    public ImmutableArray<Container> VisibleContainers
    {
        get
        {
            string query = SearchText.Trim();
            IEnumerable<Container> rows = Containers.Where(row =>
                (query.Length == 0 || row.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || row.Image.Contains(query, StringComparison.OrdinalIgnoreCase))
                && (StateFilter == ContainerStateFilter.All
                    || StateFilter == ContainerStateFilter.Running && row.State == ContainerState.Running
                    || StateFilter == ContainerStateFilter.Stopped && row.State == ContainerState.Stopped));
            rows = SortOrder switch
            {
                ContainerSortOrder.NameAscending => rows.OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase),
                ContainerSortOrder.NameDescending => rows.OrderByDescending(row => row.Name, StringComparer.OrdinalIgnoreCase),
                ContainerSortOrder.ImageAscending => rows.OrderBy(row => row.Image, StringComparer.OrdinalIgnoreCase),
                ContainerSortOrder.NewestFirst => rows.OrderByDescending(row => row.CreatedAt),
                _ => rows,
            };
            return rows.ToImmutableArray();
        }
    }
    /// <summary>Gets authoritative or optimistically updated rows.</summary>
    public ImmutableArray<Container> Containers { get; init; } = [];
    /// <summary>Gets in-flight operations independently of virtualized rows.</summary>
    public ImmutableDictionary<string, ContainerRowOperation> PendingOperations { get; init; } =
        ImmutableDictionary<string, ContainerRowOperation>.Empty.WithComparers(StringComparer.Ordinal);
    /// <summary>Gets whether the latest query is active.</summary>
    public bool IsLoading { get; init; }
    /// <summary>Gets the current explicit error.</summary>
    public string? ErrorMessage { get; init; }
    /// <summary>Gets the latest failure generation.</summary>
    public long ErrorRevision { get; init; }
    /// <summary>Gets whether no row is visible.</summary>
    public bool IsEmpty => Containers.IsEmpty;
}

/// <summary>Pure transitions for container listing and lifecycle operations.</summary>
public abstract record ContainerListAction
{
    /// <summary>Changes explicit row selection.</summary>
    public sealed record SelectionChanged(string Id, bool IsSelected) : ContainerListAction;
    /// <summary>Clears explicit selection.</summary>
    public sealed record SelectionCleared : ContainerListAction;
    /// <summary>Begins a batch and clears previous outcomes.</summary>
    public sealed record BulkStarted : ContainerListAction;
    /// <summary>Publishes one batch outcome.</summary>
    public sealed record BulkResultAdded(ContainerBulkResult Result) : ContainerListAction;
    /// <summary>Releases batch ownership.</summary>
    public sealed record BulkFinished : ContainerListAction;
    /// <summary>Changes the name/image search input.</summary>
    public sealed record SearchChanged(string Text) : ContainerListAction;
    /// <summary>Changes the lifecycle filter.</summary>
    public sealed record FilterChanged(ContainerStateFilter Filter) : ContainerListAction;
    /// <summary>Changes the display order.</summary>
    public sealed record SortChanged(ContainerSortOrder Order) : ContainerListAction;
    /// <summary>Starts a list query.</summary>
    public sealed record LoadStarted : ContainerListAction;
    /// <summary>Publishes authoritative rows.</summary>
    public sealed record Loaded(ImmutableArray<Container> Rows, bool ClearError = true) : ContainerListAction;
    /// <summary>Releases the latest query.</summary>
    public sealed record LoadFinished : ContainerListAction;
    /// <summary>Starts a resource-owned lifecycle operation.</summary>
    public sealed record OperationStarted(string Id, ContainerRowOperation Operation) : ContainerListAction;
    /// <summary>Applies an operation's state to its latest live row and releases busy ownership.</summary>
    public sealed record OperationApplied(Container Row, bool ClearError = true) : ContainerListAction;
    /// <summary>Removes a successfully deleted resource and releases its busy ownership.</summary>
    public sealed record Deleted(string Id, bool ClearError = true) : ContainerListAction;
    /// <summary>Releases busy ownership after an operation.</summary>
    public sealed record OperationFinished(string Id) : ContainerListAction;
    /// <summary>Restores a failed deletion only when recovery also failed and the row is missing.</summary>
    public sealed record RestoreDeleted(Container Row) : ContainerListAction;
    /// <summary>Reports a failure.</summary>
    public sealed record Failed(string Message) : ContainerListAction;
}

/// <summary>Reduces container transitions without mutable rows or I/O.</summary>
public static class ContainerListReducer
{
    /// <summary>Applies a container transition.</summary>
    public static ContainerListState Reduce(ContainerListState state, ContainerListAction action)
    {
        ContainerListState next = Apply(state, action);
        ImmutableHashSet<string> selected = next.SelectedIds.Intersect(next.VisibleContainers.Select(row => row.Id));
        if (!selected.SetEquals(next.SelectedIds)) next = next with { SelectedIds = selected };
        bool invalidated = !state.SelectedIds.SetEquals(next.SelectedIds)
            || next.SearchText != state.SearchText || next.StateFilter != state.StateFilter;
        return invalidated ? next with { SelectionRevision = state.SelectionRevision + 1 } : next;
    }

    private static ContainerListState Apply(ContainerListState state, ContainerListAction action) => action switch
    {
        ContainerListAction.SelectionChanged selection when !state.IsBulkRunning => state with
        {
            SelectedIds = selection.IsSelected ? state.SelectedIds.Add(selection.Id) : state.SelectedIds.Remove(selection.Id),
        },
        ContainerListAction.SelectionCleared when !state.IsBulkRunning => state with { SelectedIds = state.SelectedIds.Clear() },
        ContainerListAction.BulkStarted => state with { IsBulkRunning = true, BulkResults = [] },
        ContainerListAction.BulkResultAdded result => state with { BulkResults = state.BulkResults.Add(result.Result) },
        ContainerListAction.BulkFinished => state with { IsBulkRunning = false },
        ContainerListAction.SearchChanged search => search.Text == state.SearchText ? state
            : state with { SearchText = search.Text, SelectedIds = state.SelectedIds.Clear() },
        ContainerListAction.FilterChanged filter => filter.Filter == state.StateFilter ? state
            : state with { StateFilter = filter.Filter, SelectedIds = state.SelectedIds.Clear() },
        ContainerListAction.SortChanged sort => state with { SortOrder = sort.Order },
        ContainerListAction.LoadStarted => state with { IsLoading = true },
        ContainerListAction.Loaded loaded => state with
        {
            Containers = Reconcile(state, loaded.Rows),
            IsLoading = false,
            ErrorMessage = loaded.ClearError ? null : state.ErrorMessage,
        },
        ContainerListAction.LoadFinished => state with { IsLoading = false },
        ContainerListAction.OperationStarted started => state with
        {
            PendingOperations = state.PendingOperations.SetItem(started.Id, started.Operation),
        },
        ContainerListAction.OperationApplied applied => state with
        {
            Containers = ApplyToLiveRow(state.Containers, applied.Row),
            PendingOperations = state.PendingOperations.Remove(applied.Row.Id),
            ErrorMessage = applied.ClearError ? null : state.ErrorMessage,
        },
        ContainerListAction.Deleted deleted => state with
        {
            Containers = state.Containers.RemoveAll(row => row.Id == deleted.Id),
            PendingOperations = state.PendingOperations.Remove(deleted.Id),
            ErrorMessage = deleted.ClearError ? null : state.ErrorMessage,
        },
        ContainerListAction.OperationFinished finished => !state.PendingOperations.ContainsKey(finished.Id) ? state : state with
        {
            PendingOperations = state.PendingOperations.Remove(finished.Id),
        },
        ContainerListAction.RestoreDeleted restored => state.Containers.Any(row => row.Id == restored.Row.Id) ? state : state with
        {
            Containers = state.Containers.Add(restored.Row),
        },
        ContainerListAction.Failed failed => state with
        {
            ErrorMessage = failed.Message,
            ErrorRevision = state.ErrorRevision + 1,
            IsLoading = false,
        },
        _ => state,
    };

    private static ImmutableArray<Container> ApplyToLiveRow(ImmutableArray<Container> rows, Container updated)
    {
        for (int index = 0; index < rows.Length; index++)
        {
            Container row = rows[index];
            if (row.Id == updated.Id)
                return row.State == updated.State ? rows : rows.SetItem(index, row with { State = updated.State });
        }
        return rows;
    }

    private static ImmutableArray<Container> Reconcile(ContainerListState state, ImmutableArray<Container> incoming)
    {
        Dictionary<string, Container> previous = state.Containers.ToDictionary(ContainerIdentity.Key, StringComparer.Ordinal);
        ImmutableArray<Container> next = incoming
            .Where(row => !state.PendingOperations.TryGetValue(row.Id, out ContainerRowOperation operation)
                || operation != ContainerRowOperation.Deleting)
            .Select(row => previous.TryGetValue(ContainerIdentity.Key(row), out Container? old) && old == row ? old : row)
            .ToImmutableArray();
        return state.Containers.SequenceEqual(next) ? state.Containers : next;
    }
}
