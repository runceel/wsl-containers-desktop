using System.Collections.Immutable;
using System.Globalization;
using WslContainersDesktop.Domain;

namespace WslContainersDesktop_App.State;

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
    public static ContainerListState Reduce(ContainerListState state, ContainerListAction action) => action switch
    {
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
