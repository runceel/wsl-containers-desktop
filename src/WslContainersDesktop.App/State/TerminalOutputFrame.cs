namespace WslContainersDesktop_App.State;

/// <summary>One ordered terminal write, acknowledged only after the emulator parses it.</summary>
public sealed class TerminalOutputFrame(long session, string text)
{
    private readonly TaskCompletionSource _parsed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    /// <summary>Gets the exec identity, independent of UI mount generations.</summary>
    public long Session { get; } = session;
    /// <summary>Gets unchanged VT output; an empty first write resets a new emulator session.</summary>
    public string Text { get; } = text;
    /// <summary>Acknowledges successful emulator parsing.</summary>
    public void Acknowledge() => _parsed.TrySetResult();
    /// <summary>Reports a renderer failure to the runtime error boundary.</summary>
    public void Fail(Exception error) => _parsed.TrySetException(error);
    internal Task Parsed => _parsed.Task;
}
