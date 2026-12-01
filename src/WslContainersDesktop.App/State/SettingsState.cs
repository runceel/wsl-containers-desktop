namespace WslContainersDesktop_App.State;

/// <summary>
/// Immutable, application-lifetime settings presentation state.
/// </summary>
public sealed record SettingsState
{
    /// <summary>Gets the detected WSL version.</summary>
    public string WslVersionText { get; init; } = "Not detected";
    /// <summary>Gets whether WSL Containers is available.</summary>
    public bool IsWslContainersAvailable { get; init; }
    /// <summary>Gets whether WSL meets the requirements.</summary>
    public bool MeetsRequirements { get; init; }
    /// <summary>Gets whether WSL was detected.</summary>
    public bool IsWslDetected { get; init; }
    /// <summary>Gets the unnormalized memory input.</summary>
    public string MemoryMegabytesInput { get; init; } = string.Empty;
    /// <summary>Gets the unnormalized processor input.</summary>
    public string ProcessorCountInput { get; init; } = string.Empty;
    /// <summary>Gets whether settings are being loaded.</summary>
    public bool IsLoading { get; init; }
    /// <summary>Gets whether a write is in progress.</summary>
    public bool IsSaving { get; init; }
    /// <summary>Gets whether requirements have been checked.</summary>
    public bool HasCheckedRequirements { get; init; }
    /// <summary>Gets whether the current limits were successfully loaded.</summary>
    public bool HasLoadedResourceLimits { get; init; }
    /// <summary>Gets the current operation error.</summary>
    public string? ErrorMessage { get; init; }
    /// <summary>Gets the latest successful operation message.</summary>
    public string? StatusMessage { get; init; }
    /// <summary>Gets whether editing and writes are enabled.</summary>
    public bool CanEditResourceLimits => MeetsRequirements && HasLoadedResourceLimits && !IsSaving;
    /// <summary>Gets whether to show the requirements warning.</summary>
    public bool IsRequirementsWarningVisible => HasCheckedRequirements && !MeetsRequirements;
    /// <summary>Gets whether to show the error.</summary>
    public bool IsErrorMessageVisible => !string.IsNullOrEmpty(ErrorMessage);
    /// <summary>Gets whether to show the status.</summary>
    public bool IsStatusMessageVisible => !string.IsNullOrEmpty(StatusMessage);
}
