using System.Collections.Immutable;
using System.Globalization;
using WslContainersDesktop.Domain;

namespace WslContainersDesktop_App.State;

/// <summary>Immutable detail selection shared by container views and navigation entry points.</summary>
public sealed record ContainerDetailsState
{
    /// <summary>Gets the requested container identity.</summary>
    public string? SelectedId { get; init; }
    /// <summary>Gets a detail record with immutable nested collections.</summary>
    public ContainerDetail? Detail { get; init; }
    /// <summary>Gets formatted detail lines in the existing display order.</summary>
    public ImmutableArray<string> Lines { get; init; } = [];
    /// <summary>Gets whether the inline detail panel is visible.</summary>
    public bool IsVisible { get; init; }
    /// <summary>Gets the selected request's error.</summary>
    public string? ErrorMessage { get; init; }
}

/// <summary>Pure detail selection transitions.</summary>
public abstract record ContainerDetailsAction
{
    /// <summary>Begins a new detail selection.</summary>
    public sealed record Opening(string Id) : ContainerDetailsAction;
    /// <summary>Publishes the selected container's detail.</summary>
    public sealed record Loaded(ContainerDetail Detail) : ContainerDetailsAction;
    /// <summary>Hides the panel while retaining its last accepted data.</summary>
    public sealed record Closed : ContainerDetailsAction;
    /// <summary>Reports a failure for the current selection.</summary>
    public sealed record Failed(string Message) : ContainerDetailsAction;
}

/// <summary>Copies and reduces detail data without native controls or I/O.</summary>
public static class ContainerDetailsReducer
{
    /// <summary>Applies a detail transition.</summary>
    public static ContainerDetailsState Reduce(ContainerDetailsState state, ContainerDetailsAction action) => action switch
    {
        ContainerDetailsAction.Opening opening => state with
        {
            SelectedId = opening.Id, Detail = null, Lines = [], ErrorMessage = null, IsVisible = true,
        },
        ContainerDetailsAction.Loaded loaded => Accept(state, loaded.Detail),
        ContainerDetailsAction.Closed => state with { IsVisible = false },
        ContainerDetailsAction.Failed failed => state with { ErrorMessage = failed.Message },
        _ => state,
    };

    private static ContainerDetailsState Accept(ContainerDetailsState state, ContainerDetail detail)
    {
        ContainerDetail snapshot = detail with
        {
            Ports = detail.Ports.ToImmutableArray(),
            Environment = detail.Environment.ToImmutableArray(),
            Mounts = detail.Mounts.ToImmutableArray(),
            Networks = detail.Networks.ToImmutableArray(),
        };
        var lines = ImmutableArray.CreateBuilder<string>();
        lines.Add($"ID: {snapshot.Id}");
        lines.Add($"Name: {snapshot.Name}");
        lines.Add($"Image: {snapshot.Image}");
        lines.Add($"State: {snapshot.State}");
        lines.Add($"Created: {snapshot.CreatedAt:u}");
        lines.Add($"Command: {snapshot.Command ?? "(none)"}");
        lines.Add($"Entrypoint: {snapshot.Entrypoint ?? "(none)"}");
        lines.Add($"Exit code: {snapshot.RunState.ExitCode?.ToString(CultureInfo.InvariantCulture) ?? "(none)"}");
        lines.Add($"Started: {FormatDate(snapshot.RunState.StartedAt)}");
        lines.Add($"Finished: {FormatDate(snapshot.RunState.FinishedAt)}");
        AddSection(lines, "Ports:", snapshot.Ports.Select(port =>
        {
            string host = port.HostPort is null ? "(not published)" : $"{port.HostAddress ?? "0.0.0.0"}:{port.HostPort}";
            return $"{host} -> {port.ContainerPort}/{port.Protocol}";
        }));
        AddSection(lines, "Environment:", snapshot.Environment.Select(variable => $"{variable.Name}={variable.Value}"));
        AddSection(lines, "Mounts:", snapshot.Mounts.Select(mount =>
            $"{mount.Type}: {mount.Source} -> {mount.Target} ({(mount.IsReadOnly ? "ro" : "rw")})"));
        AddSection(lines, "Networks:", snapshot.Networks.Select(network => $"{network.Name}: {network.IpAddress ?? "(no IP)"}"));
        return state with { SelectedId = snapshot.Id, Detail = snapshot, Lines = lines.ToImmutable(), ErrorMessage = null };
    }

    private static void AddSection(ImmutableArray<string>.Builder lines, string title, IEnumerable<string> values)
    {
        lines.Add(title);
        bool any = false;
        foreach (string value in values)
        {
            lines.Add($"  {value}");
            any = true;
        }
        if (!any) lines.Add("  (none)");
    }

    private static string FormatDate(DateTimeOffset? value) =>
        value?.ToString("u", CultureInfo.InvariantCulture) ?? "(none)";
}
