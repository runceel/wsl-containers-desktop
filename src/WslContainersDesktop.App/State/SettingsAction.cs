using WslContainersDesktop.Domain;

namespace WslContainersDesktop_App.State;

/// <summary>
/// State transitions produced by settings inputs and its runtime owner.
/// </summary>
public abstract record SettingsAction
{
    /// <summary>Starts loading the integration status and limits.</summary>
    public sealed record LoadStarted : SettingsAction;
    /// <summary>Updates the integration status.</summary>
    public sealed record IntegrationLoaded(WslIntegrationStatus Status) : SettingsAction;
    /// <summary>Invalidates stale limits before a post-write reload.</summary>
    public sealed record LimitsReloadStarted : SettingsAction;
    /// <summary>Updates successfully reloaded limits.</summary>
    public sealed record LimitsLoaded(WslResourceLimits Limits) : SettingsAction;
    /// <summary>Completes a load.</summary>
    public sealed record LoadCompleted : SettingsAction;
    /// <summary>Preserves the exact memory input.</summary>
    public sealed record MemoryInputChanged(string Value) : SettingsAction;
    /// <summary>Preserves the exact processor input.</summary>
    public sealed record ProcessorInputChanged(string Value) : SettingsAction;
    /// <summary>Starts a save or reset operation.</summary>
    public sealed record WriteStarted : SettingsAction;
    /// <summary>Completes a successful save or reset.</summary>
    public sealed record WriteCompleted(string Message) : SettingsAction;
    /// <summary>Reports an operation failure.</summary>
    public sealed record Failed(string Message) : SettingsAction;
}
