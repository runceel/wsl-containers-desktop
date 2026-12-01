using System.Globalization;
using WslContainersDesktop.Domain;

namespace WslContainersDesktop_App.State;

/// <summary>
/// Pure transitions for settings presentation state.
/// </summary>
public static class SettingsReducer
{
    /// <summary>
    /// Applies an input or runtime result without performing I/O.
    /// </summary>
    public static SettingsState Reduce(SettingsState state, SettingsAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);
        return action switch
        {
            SettingsAction.LoadStarted => state with
            {
                IsLoading = true,
                HasLoadedResourceLimits = false,
                ErrorMessage = null,
                StatusMessage = null,
            },
            SettingsAction.IntegrationLoaded(var status) => ApplyIntegration(state, status),
            SettingsAction.LimitsReloadStarted => state with { HasLoadedResourceLimits = false },
            SettingsAction.LimitsLoaded(var limits) => ApplyLimits(state, limits),
            SettingsAction.LoadCompleted => state with { IsLoading = false },
            SettingsAction.MemoryInputChanged(var value) => state with
            {
                MemoryMegabytesInput = value ?? throw new ArgumentNullException(nameof(value)),
            },
            SettingsAction.ProcessorInputChanged(var value) => state with
            {
                ProcessorCountInput = value ?? throw new ArgumentNullException(nameof(value)),
            },
            SettingsAction.WriteStarted => state with
            {
                IsSaving = true,
                ErrorMessage = null,
                StatusMessage = null,
            },
            SettingsAction.WriteCompleted(var message) => state with
            {
                IsSaving = false,
                StatusMessage = message ?? throw new ArgumentNullException(nameof(message)),
            },
            SettingsAction.Failed(var message) => state with
            {
                IsLoading = false,
                IsSaving = false,
                ErrorMessage = message ?? throw new ArgumentNullException(nameof(message)),
                StatusMessage = null,
            },
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, "Unknown settings action."),
        };
    }

    private static SettingsState ApplyIntegration(SettingsState state, WslIntegrationStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        return state with
        {
            WslVersionText = string.IsNullOrEmpty(status.WslVersion) ? "Not detected" : status.WslVersion,
            IsWslContainersAvailable = status.IsWslContainersAvailable,
            MeetsRequirements = status.MeetsRequirements,
            IsWslDetected = status.IsWslDetected,
            HasCheckedRequirements = true,
        };
    }

    private static SettingsState ApplyLimits(SettingsState state, WslResourceLimits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        return state with
        {
            MemoryMegabytesInput = limits.MemoryMegabytes?.ToString(CultureInfo.CurrentCulture) ?? string.Empty,
            ProcessorCountInput = limits.ProcessorCount?.ToString(CultureInfo.CurrentCulture) ?? string.Empty,
            HasLoadedResourceLimits = true,
        };
    }
}
