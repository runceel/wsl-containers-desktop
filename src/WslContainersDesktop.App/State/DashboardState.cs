using System.Collections.Immutable;
using WslContainersDesktop.Application.Ports;
using WslContainersDesktop.Domain;

namespace WslContainersDesktop_App.State;

/// <summary>Immutable dashboard values independent of mounted pages.</summary>
public sealed record DashboardState
{
    /// <summary>Gets the running container count, or no value while unavailable.</summary>
    public int? RunningContainerCount { get; init; }
    /// <summary>Gets the stopped container count, or no value while unavailable.</summary>
    public int? StoppedContainerCount { get; init; }
    /// <summary>Gets the image count, or no value while unavailable.</summary>
    public int? ImageCount { get; init; }
    /// <summary>Gets the volume count, or no value while unavailable.</summary>
    public int? VolumeCount { get; init; }
    /// <summary>Gets the network count, including system networks.</summary>
    public int? NetworkCount { get; init; }
    /// <summary>Gets the container section's failure.</summary>
    public string? ContainerCountErrorMessage { get; init; }
    /// <summary>Gets the image section's failure.</summary>
    public string? ImageCountErrorMessage { get; init; }
    /// <summary>Gets the volume section's failure.</summary>
    public string? VolumeCountErrorMessage { get; init; }
    /// <summary>Gets the network section's failure.</summary>
    public string? NetworkCountErrorMessage { get; init; }
    /// <summary>Gets the resource usage section's failure.</summary>
    public string? StatsErrorMessage { get; init; }
    /// <summary>Gets copied, immutable resource usage rows.</summary>
    public ImmutableArray<ContainerResourceUsage> ContainerStats { get; init; } = [];
    /// <summary>Gets whether a refresh is still owned by the runtime.</summary>
    public bool IsRefreshing { get; init; }
    /// <summary>Gets whether statistics are being loaded rather than known to be empty.</summary>
    public bool IsStatsLoading => IsRefreshing;
    /// <summary>Gets whether the statistics section is successfully empty.</summary>
    public bool IsStatsEmpty => !IsStatsLoading && ContainerStats.IsEmpty && StatsErrorMessage is null;

    /// <summary>Copies service values without retaining mutable sections or collections.</summary>
    public static DashboardState FromSnapshot(DashboardSnapshot? snapshot) => new()
    {
        RunningContainerCount = CountContainers(snapshot?.Containers, ContainerState.Running),
        StoppedContainerCount = CountContainers(snapshot?.Containers, ContainerState.Stopped),
        ImageCount = Count(snapshot?.Images),
        VolumeCount = Count(snapshot?.Volumes),
        NetworkCount = Count(snapshot?.Networks),
        ContainerCountErrorMessage = snapshot?.Containers?.Exception?.Message,
        ImageCountErrorMessage = snapshot?.Images?.Exception?.Message,
        VolumeCountErrorMessage = snapshot?.Volumes?.Exception?.Message,
        NetworkCountErrorMessage = snapshot?.Networks?.Exception?.Message,
        StatsErrorMessage = snapshot?.Stats?.Exception?.Message,
        ContainerStats = snapshot?.Stats?.Exception is not null ? []
            : snapshot?.Stats?.Value?.ToImmutableArray() ?? [],
    };

    private static int? Count<T>(DashboardSection<IReadOnlyList<T>>? section) =>
        section?.Exception is not null ? null : section?.Value?.Count ?? 0;

    private static int? CountContainers(DashboardSection<IReadOnlyList<Container>>? section, ContainerState state) =>
        section?.Exception is not null ? null : section?.Value?.Count(container => container.State == state) ?? 0;
}

/// <summary>Dashboard transitions containing no mutable service results.</summary>
public abstract record DashboardAction
{
    /// <summary>Clears previous values before beginning a refresh.</summary>
    public sealed record LoadStarted : DashboardAction;
    /// <summary>Publishes an immutable service projection.</summary>
    public sealed record Loaded(DashboardState Snapshot) : DashboardAction;
    /// <summary>Ends the loading presentation.</summary>
    public sealed record LoadFinished : DashboardAction;
}

/// <summary>Pure dashboard display transitions.</summary>
public static class DashboardReducer
{
    /// <summary>Applies an immutable dashboard transition.</summary>
    public static DashboardState Reduce(DashboardState state, DashboardAction action) => action switch
    {
        DashboardAction.LoadStarted => new() { IsRefreshing = true },
        DashboardAction.Loaded loaded => loaded.Snapshot with { IsRefreshing = state.IsRefreshing },
        DashboardAction.LoadFinished => state with { IsRefreshing = false },
        _ => state,
    };
}
