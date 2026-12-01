using System.Collections.Immutable;

namespace WslContainersDesktop_App.State;

/// <summary>Immutable shell presentation shared by inline and popout hosts.</summary>
public sealed record ContainerShellState
{
    /// <summary>Gets the selected container identity.</summary>
    public string? SelectedId { get; init; }
    /// <summary>Gets retained output chunks with stable identities.</summary>
    public ImmutableArray<ContainerOutputLine> Output { get; init; } = [];
    /// <summary>Gets the maximum retained output count.</summary>
    public int Capacity { get; init; } = 5000;
    /// <summary>Gets the next output identity across selections.</summary>
    public long NextSequence { get; init; }
    /// <summary>Gets the shared editable command, including unsubmitted edits.</summary>
    public string CommandText { get; init; } = string.Empty;
    /// <summary>Gets whether the inline panel is visible.</summary>
    public bool IsVisible { get; init; }
    /// <summary>Gets whether the current exec session is connected.</summary>
    public bool IsConnected { get; init; }
    /// <summary>Gets whether the current command is being sent.</summary>
    public bool IsSending { get; init; }
    /// <summary>Gets whether the current status is an error.</summary>
    public bool IsError { get; init; }
    /// <summary>Gets the connection or failure status.</summary>
    public string? StatusMessage { get; init; }
    /// <summary>Gets the failure generation used to protect newer errors from older successes.</summary>
    public long ErrorRevision { get; init; }
}

/// <summary>Pure shell presentation transitions.</summary>
public abstract record ContainerShellAction
{
    /// <summary>Begins a selection without losing unsubmitted command text.</summary>
    public sealed record Opening(string Id) : ContainerShellAction;
    /// <summary>Publishes connection or failure status.</summary>
    public sealed record StatusChanged(bool Connected, string Message, bool IsError = false) : ContainerShellAction;
    /// <summary>Appends retained output chunks.</summary>
    public sealed record Appended(ImmutableArray<string> Chunks) : ContainerShellAction;
    /// <summary>Updates the shared command editor.</summary>
    public sealed record InputChanged(string Text) : ContainerShellAction;
    /// <summary>Changes inline visibility without disconnecting the session.</summary>
    public sealed record VisibilityChanged(bool Visible) : ContainerShellAction;
    /// <summary>Marks an owned send as active.</summary>
    public sealed record SendStarted : ContainerShellAction;
    /// <summary>Ends a send, clearing only input equal to the successfully submitted text.</summary>
    public sealed record SendFinished(string? SubmittedInput = null) : ContainerShellAction;
}

/// <summary>Reduces shell presentation without owning sessions or I/O.</summary>
public static class ContainerShellReducer
{
    /// <summary>Applies a shell presentation transition.</summary>
    public static ContainerShellState Reduce(ContainerShellState state, ContainerShellAction action) => action switch
    {
        ContainerShellAction.Opening opening => state with
        {
            SelectedId = opening.Id, Output = [], IsVisible = true, IsConnected = false,
            IsSending = false, IsError = false, StatusMessage = null,
        },
        ContainerShellAction.StatusChanged status => state with
        {
            IsConnected = status.Connected, StatusMessage = status.Message, IsError = status.IsError,
            ErrorRevision = state.ErrorRevision + (status.IsError ? 1 : 0),
        },
        ContainerShellAction.InputChanged input => state with { CommandText = input.Text },
        ContainerShellAction.VisibilityChanged visibility => state with { IsVisible = visibility.Visible },
        ContainerShellAction.SendStarted => state with { IsSending = true },
        ContainerShellAction.SendFinished finished => state with
        {
            IsSending = false,
            CommandText = finished.SubmittedInput == state.CommandText ? string.Empty : state.CommandText,
        },
        ContainerShellAction.Appended appended when !appended.Chunks.IsEmpty => state with
        {
            Output = state.Output.Concat(appended.Chunks.Select((text, index) =>
                new ContainerOutputLine(state.NextSequence + index, text))).TakeLast(state.Capacity).ToImmutableArray(),
            NextSequence = state.NextSequence + appended.Chunks.Length,
        },
        _ => state,
    };
}
