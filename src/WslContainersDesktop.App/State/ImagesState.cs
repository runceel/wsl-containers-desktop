using System.Collections.Immutable;
using WslContainersDesktop.Application.Ports;
using WslContainersDesktop.Domain;

namespace WslContainersDesktop_App.State;

/// <summary>Stable logical image-row identity, including distinct tags of the same image.</summary>
public static class ImageIdentity
{
    /// <summary>Gets the existing ID/repository/tag identity without mutable metadata.</summary>
    public static string Key(ContainerImage image) => string.Join('\u001f', image.Id, image.Repository, image.Tag);
}

/// <summary>Durable, immutable inputs for starting a container from an image.</summary>
public sealed record ImageRunInputs(string ContainerName = "", bool RemoveWhenStopped = false,
    string PortMappingsText = "", string EnvironmentVariablesText = "", string CommandText = "")
{
    /// <summary>Creates an isolated request using the existing normalization rules.</summary>
    public ContainerRunRequest ToRequest(ContainerImage image) => new()
    {
        ImageReference = !string.IsNullOrEmpty(image.Repository) && !string.IsNullOrEmpty(image.Tag)
            && image.Repository != "<none>" && image.Tag != "<none>"
                ? $"{image.Repository}:{image.Tag}" : image.Id,
        ContainerName = ContainerName.Trim(),
        RemoveWhenStopped = RemoveWhenStopped,
        PortMappings = SplitLines(PortMappingsText),
        EnvironmentVariables = SplitLines(EnvironmentVariablesText),
        Command = CommandText.Trim(),
    };

    private static string[] SplitLines(string text) => text.Split(['\r', '\n'])
        .Select(line => line.Trim()).Where(line => line.Length > 0).ToArray();
}

/// <summary>Shared image rows, inputs and operation state.</summary>
public sealed record ImagesState
{
    /// <summary>Gets immutable domain image records in service order.</summary>
    public ImmutableArray<ContainerImage> Images { get; init; } = [];
    /// <summary>Gets raw pull input.</summary>
    public string PullReference { get; init; } = "";
    /// <summary>Gets durable run-dialog inputs.</summary>
    public ImageRunInputs RunInputs { get; init; } = new();
    /// <summary>Gets image resource IDs with active deletion, independently of tagged rows.</summary>
    public ImmutableHashSet<string> BusyIds { get; init; } = ImmutableHashSet<string>.Empty.WithComparer(StringComparer.Ordinal);
    /// <summary>Gets whether pulling is active.</summary>
    public bool IsPulling { get; init; }
    /// <summary>Gets whether starting a container is active.</summary>
    public bool IsRunningImage { get; init; }
    /// <summary>Gets whether the latest list request is active.</summary>
    public bool IsLoading { get; init; }
    /// <summary>Gets the visible error.</summary>
    public string? ErrorMessage { get; init; }
    /// <summary>Gets the generation of the latest reported failure.</summary>
    public long ErrorRevision { get; init; }
    /// <summary>Gets the visible status.</summary>
    public string? StatusMessage { get; init; }
    /// <summary>Gets whether the list is empty.</summary>
    public bool IsEmpty => Images.IsEmpty;
}

/// <summary>Pure image presentation transitions.</summary>
public abstract record ImagesAction
{
    /// <summary>Changes raw pull input.</summary>
    public sealed record PullInputChanged(string Value) : ImagesAction;
    /// <summary>Changes durable run inputs.</summary>
    public sealed record RunInputsChanged(ImageRunInputs Value) : ImagesAction;
    /// <summary>Starts a list query.</summary>
    public sealed record LoadStarted : ImagesAction;
    /// <summary>Replaces authoritative rows.</summary>
    public sealed record Loaded(ImmutableArray<ContainerImage> Rows, bool ClearError = true) : ImagesAction;
    /// <summary>Releases a completed or invalidated list query.</summary>
    public sealed record LoadFinished : ImagesAction;
    /// <summary>Starts pulling an image.</summary>
    public sealed record PullStarted : ImagesAction;
    /// <summary>Confirms pulling and clears only its submitted input.</summary>
    public sealed record Pulled(string SubmittedInput, bool ClearError = true) : ImagesAction;
    /// <summary>Releases pulling.</summary>
    public sealed record PullFinished : ImagesAction;
    /// <summary>Starts deletion for an image resource.</summary>
    public sealed record DeleteStarted(string Id) : ImagesAction;
    /// <summary>Removes the selected logical row after successful deletion.</summary>
    public sealed record Deleted(string Key, bool ClearError = true) : ImagesAction;
    /// <summary>Releases deletion for a resource.</summary>
    public sealed record DeleteFinished(string Id) : ImagesAction;
    /// <summary>Starts a container.</summary>
    public sealed record RunStarted : ImagesAction;
    /// <summary>Confirms starting and clears only its submitted run inputs.</summary>
    public sealed record Ran(ImageRunInputs SubmittedInputs, bool ClearError = true) : ImagesAction;
    /// <summary>Releases starting a container.</summary>
    public sealed record RunFinished : ImagesAction;
    /// <summary>Shows an explicit failure, optionally retaining a completed operation's status.</summary>
    public sealed record Failed(string Message, bool ClearStatus = true) : ImagesAction;
}

/// <summary>Pure image state reducer.</summary>
public static class ImagesReducer
{
    /// <summary>Applies an image transition without I/O.</summary>
    public static ImagesState Reduce(ImagesState state, ImagesAction action) => action switch
    {
        ImagesAction.PullInputChanged input => state.PullReference == input.Value ? state : state with { PullReference = input.Value },
        ImagesAction.RunInputsChanged input => state.RunInputs == input.Value ? state : state with { RunInputs = input.Value },
        ImagesAction.LoadStarted => state with { IsLoading = true, StatusMessage = null },
        ImagesAction.Loaded loaded => state with
        {
            Images = Reconcile(state.Images, loaded.Rows),
            IsLoading = false,
            ErrorMessage = loaded.ClearError ? null : state.ErrorMessage,
        },
        ImagesAction.LoadFinished => state with { IsLoading = false },
        ImagesAction.PullStarted => state with { IsPulling = true, ErrorMessage = null, StatusMessage = "Pulling image..." },
        ImagesAction.Pulled pulled => state with
        {
            PullReference = state.PullReference == pulled.SubmittedInput ? "" : state.PullReference,
            ErrorMessage = pulled.ClearError ? null : state.ErrorMessage,
            StatusMessage = "Pull completed.",
        },
        ImagesAction.PullFinished => state with { IsPulling = false },
        ImagesAction.DeleteStarted started => state with { BusyIds = state.BusyIds.Add(started.Id), StatusMessage = null },
        ImagesAction.Deleted deleted => state with
        {
            Images = state.Images.RemoveAll(image => ImageIdentity.Key(image) == deleted.Key),
            ErrorMessage = deleted.ClearError ? null : state.ErrorMessage,
        },
        ImagesAction.DeleteFinished finished => state with { BusyIds = state.BusyIds.Remove(finished.Id) },
        ImagesAction.RunStarted => state with { IsRunningImage = true, ErrorMessage = null, StatusMessage = null },
        ImagesAction.Ran ran => state with
        {
            RunInputs = state.RunInputs == ran.SubmittedInputs ? new() : state.RunInputs,
            ErrorMessage = ran.ClearError ? null : state.ErrorMessage,
            StatusMessage = "Container started.",
        },
        ImagesAction.RunFinished => state with { IsRunningImage = false },
        ImagesAction.Failed failed => state with
        {
            ErrorMessage = failed.Message,
            ErrorRevision = state.ErrorRevision + 1,
            StatusMessage = failed.ClearStatus ? null : state.StatusMessage,
            IsLoading = false,
        },
        _ => state,
    };

    private static ImmutableArray<ContainerImage> Reconcile(
        ImmutableArray<ContainerImage> previous, ImmutableArray<ContainerImage> incoming)
    {
        Dictionary<string, ContainerImage> byKey = previous.ToDictionary(ImageIdentity.Key, StringComparer.Ordinal);
        ImmutableArray<ContainerImage> next = incoming.Select(image =>
            byKey.TryGetValue(ImageIdentity.Key(image), out ContainerImage? old) && old == image
                ? old : image).ToImmutableArray();
        return previous.SequenceEqual(next) ? previous : next;
    }
}
