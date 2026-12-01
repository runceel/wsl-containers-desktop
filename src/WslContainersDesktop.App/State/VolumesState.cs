using System.Collections.Immutable;
using WslContainersDesktop.Domain;

namespace WslContainersDesktop_App.State;

/// <summary>Immutable projection of one volume, keyed by its service identity.</summary>
public sealed record VolumeRowState(string Name, string Driver, DateTimeOffset CreatedAt, ImmutableArray<string> ReferencingContainerNames)
{
    /// <summary>Gets whether deletion is forbidden by current references.</summary>
    public bool IsInUse => !ReferencingContainerNames.IsEmpty;
    /// <summary>Gets the existing usage text.</summary>
    public string UsageText => IsInUse ? string.Join(", ", ReferencingContainerNames) : "Unused";
    /// <summary>Copies backend collections into an immutable presentation row.</summary>
    public static VolumeRowState FromVolume(ContainerVolume volume) =>
        new(volume.Name, volume.Driver, volume.CreatedAt, volume.ReferencingContainerNames.ToImmutableArray());
}

/// <summary>Shared volume inputs, rows and operation state.</summary>
public sealed record VolumesState
{
    /// <summary>Gets volume projections in service order.</summary>
    public ImmutableArray<VolumeRowState> Volumes { get; init; } = [];
    /// <summary>Gets raw creation input.</summary>
    public string NewVolumeName { get; init; } = "";
    /// <summary>Gets active row-operation identities independently of row recycling.</summary>
    public ImmutableHashSet<string> BusyNames { get; init; } = ImmutableHashSet<string>.Empty.WithComparer(StringComparer.Ordinal);
    /// <summary>Gets whether creation is running.</summary>
    public bool IsCreating { get; init; }
    /// <summary>Gets whether the latest list request is running.</summary>
    public bool IsLoading { get; init; }
    /// <summary>Gets the visible error.</summary>
    public string? ErrorMessage { get; init; }
    /// <summary>Gets the visible status.</summary>
    public string? StatusMessage { get; init; }
    /// <summary>Gets whether creation can start.</summary>
    public bool CanCreate => !IsCreating;
    /// <summary>Gets whether the list is empty.</summary>
    public bool IsEmpty => Volumes.IsEmpty;
}

/// <summary>Pure volume presentation transitions.</summary>
public abstract record VolumesAction
{
    /// <summary>Changes creation input.</summary>
    public sealed record InputChanged(string Value) : VolumesAction;
    /// <summary>Starts a list query.</summary>
    public sealed record LoadStarted : VolumesAction;
    /// <summary>Replaces authoritative rows.</summary>
    public sealed record Loaded(ImmutableArray<VolumeRowState> Rows) : VolumesAction;
    /// <summary>Releases a completed or invalidated list request.</summary>
    public sealed record LoadFinished : VolumesAction;
    /// <summary>Starts creation.</summary>
    public sealed record CreateStarted : VolumesAction;
    /// <summary>Confirms a successful creation and clears only its submitted input.</summary>
    public sealed record Created(string SubmittedInput) : VolumesAction;
    /// <summary>Starts deletion for an identity.</summary>
    public sealed record DeleteStarted(string Name) : VolumesAction;
    /// <summary>Confirms deletion.</summary>
    public sealed record Deleted(string Name) : VolumesAction;
    /// <summary>Releases a row operation.</summary>
    public sealed record DeleteFinished(string Name) : VolumesAction;
    /// <summary>Releases creation.</summary>
    public sealed record CreateFinished : VolumesAction;
    /// <summary>Shows an explicit failure.</summary>
    public sealed record Failed(string Message) : VolumesAction;
}

/// <summary>Pure volume state reducer.</summary>
public static class VolumesReducer
{
    /// <summary>Applies a transition without performing I/O.</summary>
    public static VolumesState Reduce(VolumesState state, VolumesAction action) => action switch
    {
        VolumesAction.InputChanged input => state.NewVolumeName == input.Value ? state : state with { NewVolumeName = input.Value },
        VolumesAction.LoadStarted => state with { IsLoading = true, StatusMessage = null },
        VolumesAction.Loaded loaded => state with { Volumes = Reconcile(state.Volumes, loaded.Rows), IsLoading = false, ErrorMessage = null },
        VolumesAction.LoadFinished => state with { IsLoading = false },
        VolumesAction.CreateStarted => state with { IsCreating = true, ErrorMessage = null, StatusMessage = "Creating volume..." },
        VolumesAction.Created created => state with
        {
            NewVolumeName = state.NewVolumeName == created.SubmittedInput ? "" : state.NewVolumeName,
            ErrorMessage = null,
            StatusMessage = "Volume created.",
        },
        VolumesAction.CreateFinished => state with { IsCreating = false },
        VolumesAction.DeleteStarted started => state with
        {
            BusyNames = state.BusyNames.Add(started.Name),
            StatusMessage = null,
        },
        VolumesAction.Deleted deleted => state with
        {
            Volumes = state.Volumes.RemoveAll(row => row.Name == deleted.Name),
            BusyNames = state.BusyNames.Remove(deleted.Name),
            ErrorMessage = null,
        },
        VolumesAction.DeleteFinished finished => state with { BusyNames = state.BusyNames.Remove(finished.Name) },
        VolumesAction.Failed failed => state with { ErrorMessage = failed.Message, StatusMessage = null, IsLoading = false },
        _ => state,
    };

    private static ImmutableArray<VolumeRowState> Reconcile(
        ImmutableArray<VolumeRowState> previous, ImmutableArray<VolumeRowState> incoming)
    {
        Dictionary<string, VolumeRowState> byName = previous.ToDictionary(row => row.Name, StringComparer.Ordinal);
        ImmutableArray<VolumeRowState> next = incoming.Select(row =>
            byName.TryGetValue(row.Name, out VolumeRowState? old)
                && old.Driver == row.Driver && old.CreatedAt == row.CreatedAt
                && old.ReferencingContainerNames.SequenceEqual(row.ReferencingContainerNames)
                    ? old : row).ToImmutableArray();
        return previous.SequenceEqual(next) ? previous : next;
    }
}
