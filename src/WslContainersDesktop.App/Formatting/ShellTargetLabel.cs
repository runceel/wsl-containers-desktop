using WslContainersDesktop_App.State;

namespace WslContainersDesktop_App.Formatting;

/// <summary>Formats the mode and container identity consistently across shell surfaces.</summary>
public static class ShellTargetLabel
{
    /// <summary>Includes the target name and short ID without dropping the mode or app identity.</summary>
    public static string Format(ContainerShellState state, bool terminalMode, Func<string, string> resource)
    {
        string mode = resource(terminalMode ? "TerminalModeName" : "SimpleShellModeName");
        if (state.SelectedId is not { Length: > 0 } id) return $"{mode} — Hakonexa";
        string shortId = id[..Math.Min(12, id.Length)];
        string name = string.IsNullOrWhiteSpace(state.SelectedName) ? resource("ShellUnnamedTarget") : state.SelectedName;
        return $"{name} ({shortId}) — {mode} — Hakonexa";
    }
}
