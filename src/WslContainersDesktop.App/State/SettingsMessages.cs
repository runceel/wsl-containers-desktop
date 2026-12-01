namespace WslContainersDesktop_App.State;

internal static class SettingsMessages
{
    internal const string Saved =
        "Resource limits saved. Restart WSL (run 'wsl --shutdown') to apply the changes.";
    internal const string Reset =
        "Resource limits reset to WSL defaults. Restart WSL (run 'wsl --shutdown') to apply the changes.";
    internal const string RequirementsNotMet =
        "WSL Containers requirements are not met, so resource limits cannot be changed.";
    internal const string InvalidInput =
        "Enter a positive whole number, or leave the field blank to use the WSL default.";
}
