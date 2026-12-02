using System.Collections.Immutable;
using WslContainersDesktop.Domain;

namespace WslContainersDesktop_App.State;

/// <summary>Outcome for one explicitly selected container.</summary>
public enum ContainerBulkOutcome { Succeeded, Failed, Skipped }

/// <summary>Immutable confirmation snapshot; only start and stop are supported.</summary>
public sealed record ContainerBulkRequest(ContainerRowOperation Operation, ImmutableArray<Container> Rows, long SelectionRevision);

/// <summary>Retains per-target outcomes independently of filtered or recycled rows.</summary>
public sealed record ContainerBulkResult(Container Container, ContainerBulkOutcome Outcome, string? ErrorMessage = null);
