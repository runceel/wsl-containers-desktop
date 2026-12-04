using System.Collections.Immutable;

namespace WslContainersDesktop_App.State;

/// <summary>Immutable shell presentation shared by inline and popout hosts.</summary>
public sealed record ContainerShellState
{
    /// <summary>Gets the selected container identity.</summary>
    public string? SelectedId { get; init; }
    /// <summary>Gets the display name for this mode's selected target.</summary>
    public string? SelectedName { get; init; }
    /// <summary>Gets retained output chunks with stable identities.</summary>
    public ImmutableArray<ContainerOutputLine> Output { get; init; } = [];
    /// <summary>Gets the maximum retained output count.</summary>
    public int Capacity { get; init; } = 5000;
    /// <summary>Gets the next output identity across selections.</summary>
    public long NextSequence { get; init; }
    /// <summary>Gets the simple-shell viewport request revision, advanced only for an accepted send.</summary>
    public long TailRequestRevision { get; init; }
    /// <summary>Gets the shared editable command, including unsubmitted edits.</summary>
    public string CommandText { get; init; } = string.Empty;
    /// <summary>Gets bounded, process-only command histories in least-recently-used order.</summary>
    public ImmutableArray<ContainerCommandHistory> Histories { get; init; } = [];
    /// <summary>Gets the pre-recall draft until explicitly restored, cleared, or a different container is opened.</summary>
    public string? RecallDraft { get; init; }
    /// <summary>Gets the privacy revision used to reject sends begun before history was cleared.</summary>
    public long HistoryRevision { get; init; }
    /// <summary>Gets the selected container's commands, oldest first.</summary>
    public ImmutableArray<string> CommandHistory =>
        Histories.FirstOrDefault(history => history.Id == SelectedId)?.Commands ?? [];
    /// <summary>Gets whether the inline panel is visible.</summary>
    public bool IsVisible { get; init; }
    /// <summary>Gets whether the current exec session is connected.</summary>
    public bool IsConnected { get; init; }
    /// <summary>Gets whether an accepted connection request is in progress.</summary>
    public bool IsOpening { get; init; }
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
    public sealed record Opening(string Id, string? Name = null) : ContainerShellAction;
    /// <summary>Refreshes the target label without clearing its session or draft.</summary>
    public sealed record TargetNamed(string Name) : ContainerShellAction;
    /// <summary>Reports a rejected request without disconnecting the current target.</summary>
    public sealed record RequestRejected(string Message) : ContainerShellAction;
    /// <summary>Publishes connection or failure status.</summary>
    public sealed record StatusChanged(bool Connected, string Message, bool IsError = false) : ContainerShellAction;
    /// <summary>Appends retained output chunks.</summary>
    public sealed record Appended(ImmutableArray<string> Chunks) : ContainerShellAction;
    /// <summary>Reserves a transcript position before invoking the command writer.</summary>
    public sealed record CommandEchoStarted(string Command) : ContainerShellAction;
    /// <summary>Updates delivery status without moving or resurrecting the transcript entry.</summary>
    public sealed record CommandEchoFinished(long Sequence, bool Succeeded) : ContainerShellAction;
    /// <summary>Removes command text from the transcript when its exec lifetime ends.</summary>
    public sealed record CommandEchoesCleared : ContainerShellAction;
    /// <summary>Updates the shared command editor.</summary>
    public sealed record InputChanged(string Text) : ContainerShellAction;
    /// <summary>Changes inline visibility without disconnecting the session.</summary>
    public sealed record VisibilityChanged(bool Visible) : ContainerShellAction;
    /// <summary>Marks an owned send as active.</summary>
    public sealed record SendStarted : ContainerShellAction;
    /// <summary>Ends a send, clearing only input equal to the successfully submitted text.</summary>
    public sealed record SendFinished(string? SubmittedInput = null) : ContainerShellAction;
    /// <summary>Records a successfully delivered command for its captured container.</summary>
    public sealed record CommandSent(string Id, string Command, long HistoryRevision) : ContainerShellAction;
    /// <summary>Explicitly recalls a command without sending it.</summary>
    public sealed record RecallCommand(string Id, string Command) : ContainerShellAction;
    /// <summary>Restores the draft saved before recall.</summary>
    public sealed record RestoreDraft(string Id) : ContainerShellAction;
    /// <summary>Clears the selected container's command history.</summary>
    public sealed record ClearHistory(string Id) : ContainerShellAction;
    /// <summary>Releases all retained history at terminal shutdown.</summary>
    public sealed record ClearAllHistory : ContainerShellAction;
}

/// <summary>Process-only commands belonging to one stable container identity.</summary>
public sealed record ContainerCommandHistory(string Id, ImmutableArray<string> Commands);

/// <summary>Reduces shell presentation without owning sessions or I/O.</summary>
public static class ContainerShellReducer
{
    /// <summary>Applies a shell presentation transition.</summary>
    public static ContainerShellState Reduce(ContainerShellState state, ContainerShellAction action) => action switch
    {
        ContainerShellAction.Opening opening => state with
        {
            SelectedId = opening.Id, SelectedName = opening.Name ?? (state.SelectedId == opening.Id ? state.SelectedName : null),
            Output = state.SelectedId == opening.Id ? state.Output : [],
            IsVisible = true, IsConnected = false, IsOpening = true,
            IsSending = false, IsError = false, StatusMessage = null,
            Histories = TouchHistory(state.Histories, opening.Id),
            RecallDraft = state.SelectedId == opening.Id ? state.RecallDraft : null,
        },
        ContainerShellAction.StatusChanged status => state with
        {
            IsConnected = status.Connected, IsOpening = false, StatusMessage = status.Message, IsError = status.IsError,
            ErrorRevision = state.ErrorRevision + (status.IsError ? 1 : 0),
        },
        ContainerShellAction.TargetNamed named => state with { SelectedName = named.Name },
        ContainerShellAction.RequestRejected rejected => state with
        {
            IsVisible = true, StatusMessage = rejected.Message, IsError = true, ErrorRevision = state.ErrorRevision + 1,
        },
        ContainerShellAction.InputChanged input => state with { CommandText = input.Text },
        ContainerShellAction.CommandEchoStarted echo => state with
        {
            Output = state.Output.Append(new ContainerOutputLine(state.NextSequence, echo.Command, ContainerOutputKind.CommandSending))
                .TakeLast(state.Capacity).ToImmutableArray(),
            NextSequence = state.NextSequence + 1,
            TailRequestRevision = state.TailRequestRevision + 1,
        },
        ContainerShellAction.CommandEchoFinished echo when state.Output.Any(line =>
            line.Sequence == echo.Sequence && line.Kind == ContainerOutputKind.CommandSending) => state with
        {
            Output = state.Output.Select(line => line.Sequence == echo.Sequence
                ? line with { Kind = echo.Succeeded ? ContainerOutputKind.Command : ContainerOutputKind.CommandFailed }
                : line).ToImmutableArray(),
        },
        ContainerShellAction.CommandEchoesCleared when state.Output.Any(line => line.Kind != ContainerOutputKind.Standard) => state with
        {
            Output = state.Output.Where(line => line.Kind == ContainerOutputKind.Standard).ToImmutableArray(),
        },
        ContainerShellAction.CommandSent sent when sent.HistoryRevision == state.HistoryRevision &&
            !string.IsNullOrWhiteSpace(sent.Command) => state with
        {
            Histories = RecordCommand(state.Histories, sent.Id, sent.Command),
        },
        ContainerShellAction.RecallCommand recall when recall.Id == state.SelectedId &&
            state.CommandHistory.Contains(recall.Command) => state with
        {
            CommandText = recall.Command, RecallDraft = state.RecallDraft ?? state.CommandText,
        },
        ContainerShellAction.RestoreDraft restore when restore.Id == state.SelectedId && state.RecallDraft is not null =>
            state with { CommandText = state.RecallDraft, RecallDraft = null },
        ContainerShellAction.ClearHistory clear when clear.Id == state.SelectedId => state with
        {
            Histories = state.Histories.Where(history => history.Id != clear.Id).ToImmutableArray(),
            RecallDraft = null, HistoryRevision = state.HistoryRevision + 1,
        },
        ContainerShellAction.ClearAllHistory when !state.Histories.IsEmpty || state.RecallDraft is not null => state with
        {
            Histories = [], RecallDraft = null, HistoryRevision = state.HistoryRevision + 1,
        },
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

    private static ImmutableArray<ContainerCommandHistory> TouchHistory(
        ImmutableArray<ContainerCommandHistory> histories, string id)
    {
        ContainerCommandHistory? selected = histories.FirstOrDefault(history => history.Id == id);
        return selected is null ? histories :
            histories.Where(history => history.Id != id).Append(selected).ToImmutableArray();
    }

    private static ImmutableArray<ContainerCommandHistory> RecordCommand(
        ImmutableArray<ContainerCommandHistory> histories, string id, string command)
    {
        ImmutableArray<string> commands = histories.FirstOrDefault(history => history.Id == id)?.Commands ?? [];
        if (commands.IsEmpty || commands[^1] != command)
            commands = commands.Append(command).TakeLast(50).ToImmutableArray();
        return histories.Where(history => history.Id != id)
            .Append(new ContainerCommandHistory(id, commands)).TakeLast(20).ToImmutableArray();
    }
}
