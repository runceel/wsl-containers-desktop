using System.Collections.Immutable;
using WslContainersDesktop.Domain;

namespace WslContainersDesktop_App.State;

/// <summary>Immutable network projection keyed by service name.</summary>
public sealed record NetworkRowState(string Name, string Driver, DateTimeOffset CreatedAt,
    ImmutableArray<string> ConnectedContainerNames, bool IsSystem)
{
    /// <summary>Gets whether containers currently use the network.</summary>
    public bool IsInUse => !ConnectedContainerNames.IsEmpty;
    /// <summary>Gets the existing network type label.</summary>
    public string TypeText => IsSystem ? "System" : "User-created";
    /// <summary>Gets the existing usage label.</summary>
    public string UsageText => IsInUse ? string.Join(", ", ConnectedContainerNames) : "Unused";
    /// <summary>Copies backend collections into immutable presentation state.</summary>
    public static NetworkRowState FromNetwork(ContainerNetworkResource network) =>
        new(network.Name, network.Driver, network.CreatedAt, network.ConnectedContainerNames.ToImmutableArray(), network.IsSystem);
}

/// <summary>Shared network inputs, rows and operation state.</summary>
public sealed record NetworksState
{
    /// <summary>Gets authoritative rows in service order.</summary>
    public ImmutableArray<NetworkRowState> Networks { get; init; } = [];
    /// <summary>Gets raw creation input.</summary>
    public string NewNetworkName { get; init; } = "";
    /// <summary>Gets active operation names independently of recycled rows.</summary>
    public ImmutableHashSet<string> BusyNames { get; init; } = ImmutableHashSet<string>.Empty.WithComparer(StringComparer.Ordinal);
    /// <summary>Gets whether creation is running.</summary>
    public bool IsCreating { get; init; }
    /// <summary>Gets whether a list request is running.</summary>
    public bool IsLoading { get; init; }
    /// <summary>Gets the visible error.</summary>
    public string? ErrorMessage { get; init; }
    /// <summary>Gets the visible status.</summary>
    public string? StatusMessage { get; init; }
    /// <summary>Gets whether creation can start.</summary>
    public bool CanCreate => !IsCreating;
    /// <summary>Gets whether the list is empty.</summary>
    public bool IsEmpty => Networks.IsEmpty;
    /// <summary>Gets whether the existing system-only informational message is visible.</summary>
    public bool IsNoUserNetworksInfoVisible => !Networks.IsEmpty && Networks.All(row => row.IsSystem);
}

/// <summary>Pure network presentation transitions.</summary>
public abstract record NetworksAction
{
    /// <summary>Changes creation input.</summary>
    public sealed record InputChanged(string Value) : NetworksAction;
    /// <summary>Starts a list query.</summary>
    public sealed record LoadStarted : NetworksAction;
    /// <summary>Replaces authoritative rows.</summary>
    public sealed record Loaded(ImmutableArray<NetworkRowState> Rows) : NetworksAction;
    /// <summary>Releases a completed or invalidated list request.</summary>
    public sealed record LoadFinished : NetworksAction;
    /// <summary>Starts creation.</summary>
    public sealed record CreateStarted : NetworksAction;
    /// <summary>Confirms creation and clears only its submitted input.</summary>
    public sealed record Created(string SubmittedInput) : NetworksAction;
    /// <summary>Starts deletion for an identity.</summary>
    public sealed record DeleteStarted(string Name) : NetworksAction;
    /// <summary>Confirms deletion.</summary>
    public sealed record Deleted(string Name) : NetworksAction;
    /// <summary>Releases a row operation.</summary>
    public sealed record DeleteFinished(string Name) : NetworksAction;
    /// <summary>Releases creation.</summary>
    public sealed record CreateFinished : NetworksAction;
    /// <summary>Shows an explicit failure.</summary>
    public sealed record Failed(string Message) : NetworksAction;
}

/// <summary>Pure network state reducer.</summary>
public static class NetworksReducer
{
    /// <summary>Applies a transition without performing I/O.</summary>
    public static NetworksState Reduce(NetworksState state, NetworksAction action) => action switch
    {
        NetworksAction.InputChanged input => state.NewNetworkName == input.Value ? state : state with { NewNetworkName = input.Value },
        NetworksAction.LoadStarted => state with { IsLoading = true, StatusMessage = null },
        NetworksAction.Loaded loaded => state with { Networks = Reconcile(state.Networks, loaded.Rows), IsLoading = false, ErrorMessage = null },
        NetworksAction.LoadFinished => state with { IsLoading = false },
        NetworksAction.CreateStarted => state with { IsCreating = true, ErrorMessage = null, StatusMessage = "Creating network..." },
        NetworksAction.Created created => state with
        {
            NewNetworkName = state.NewNetworkName == created.SubmittedInput ? "" : state.NewNetworkName,
            ErrorMessage = null,
            StatusMessage = "Network created.",
        },
        NetworksAction.CreateFinished => state with { IsCreating = false },
        NetworksAction.DeleteStarted started => state with { BusyNames = state.BusyNames.Add(started.Name), StatusMessage = null },
        NetworksAction.Deleted deleted => state with
        {
            Networks = state.Networks.RemoveAll(row => row.Name == deleted.Name),
            BusyNames = state.BusyNames.Remove(deleted.Name),
            ErrorMessage = null,
        },
        NetworksAction.DeleteFinished finished => state with { BusyNames = state.BusyNames.Remove(finished.Name) },
        NetworksAction.Failed failed => state with { ErrorMessage = failed.Message, StatusMessage = null, IsLoading = false },
        _ => state,
    };

    private static ImmutableArray<NetworkRowState> Reconcile(
        ImmutableArray<NetworkRowState> previous, ImmutableArray<NetworkRowState> incoming)
    {
        Dictionary<string, NetworkRowState> byName = previous.ToDictionary(row => row.Name, StringComparer.Ordinal);
        ImmutableArray<NetworkRowState> next = incoming.Select(row =>
            byName.TryGetValue(row.Name, out NetworkRowState? old)
                && old.Driver == row.Driver && old.CreatedAt == row.CreatedAt && old.IsSystem == row.IsSystem
                && old.ConnectedContainerNames.SequenceEqual(row.ConnectedContainerNames)
                    ? old : row).ToImmutableArray();
        return previous.SequenceEqual(next) ? previous : next;
    }
}
