using System.Collections.Immutable;

namespace WslContainersDesktop_App.State;

/// <summary>One output item whose identity survives eviction and repeated text.</summary>
public sealed record ContainerOutputLine(long Sequence, string Text);

/// <summary>Shared immutable log presentation, independent of inline and popout hosts.</summary>
public sealed record ContainerLogsState
{
    /// <summary>Gets the selected container identity.</summary>
    public string? SelectedId { get; init; }
    /// <summary>Gets displayed log lines.</summary>
    public ImmutableArray<ContainerOutputLine> Lines { get; init; } = [];
    /// <summary>Gets the display retention limit.</summary>
    public int Capacity { get; init; } = 5000;
    /// <summary>Gets the next output identity, never reset by Clear or a new selection.</summary>
    public long NextSequence { get; init; }
    /// <summary>Gets whether the inline panel is visible.</summary>
    public bool IsVisible { get; init; }
    /// <summary>Gets whether incoming lines are buffered instead of displayed.</summary>
    public bool IsPaused { get; init; }
    /// <summary>Gets whether the current status is an error.</summary>
    public bool IsError { get; init; }
    /// <summary>Gets the current missing, stopped, or error status.</summary>
    public string? StatusMessage { get; init; }
    /// <summary>Gets whether no log lines are displayed.</summary>
    public bool IsEmpty => Lines.IsEmpty;
}

/// <summary>Pure log presentation transitions.</summary>
public abstract record ContainerLogsAction
{
    /// <summary>Begins a new selection and resets its display.</summary>
    public sealed record Opening(string Id) : ContainerLogsAction;
    /// <summary>Appends a bounded batch of accepted output.</summary>
    public sealed record Appended(ImmutableArray<string> Lines) : ContainerLogsAction;
    /// <summary>Changes inline visibility without disconnecting the reader.</summary>
    public sealed record VisibilityChanged(bool Visible) : ContainerLogsAction;
    /// <summary>Changes display pause state.</summary>
    public sealed record PauseChanged(bool Paused) : ContainerLogsAction;
    /// <summary>Clears display without stopping the reader.</summary>
    public sealed record Cleared : ContainerLogsAction;
    /// <summary>Changes the visible reader status.</summary>
    public sealed record StatusChanged(string? Message, bool IsError = false) : ContainerLogsAction;
}

/// <summary>Maintains bounded output and stable per-line identities.</summary>
public static class ContainerLogsReducer
{
    /// <summary>Applies a log transition.</summary>
    public static ContainerLogsState Reduce(ContainerLogsState state, ContainerLogsAction action) => action switch
    {
        ContainerLogsAction.Opening opening => state with
        {
            SelectedId = opening.Id, Lines = [], IsVisible = true, IsPaused = false, IsError = false, StatusMessage = null,
        },
        ContainerLogsAction.Appended appended when !appended.Lines.IsEmpty => Append(state, appended.Lines),
        ContainerLogsAction.VisibilityChanged visibility => state with { IsVisible = visibility.Visible },
        ContainerLogsAction.PauseChanged pause => state with { IsPaused = pause.Paused },
        ContainerLogsAction.Cleared => state with { Lines = [] },
        ContainerLogsAction.StatusChanged status => state with { StatusMessage = status.Message, IsError = status.IsError },
        _ => state,
    };

    private static ContainerLogsState Append(ContainerLogsState state, ImmutableArray<string> lines)
    {
        var appended = lines.Select((text, index) => new ContainerOutputLine(state.NextSequence + index, text));
        return state with
        {
            Lines = state.Lines.Concat(appended).TakeLast(state.Capacity).ToImmutableArray(),
            NextSequence = state.NextSequence + lines.Length,
        };
    }
}
