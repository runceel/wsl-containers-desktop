namespace WslContainersDesktop_App.Components;

/// <summary>Tracks a physical Enter cycle separately from IME composition.</summary>
internal sealed class ShellEnterKeyGuard
{
    private bool _composing;
    private bool _compositionSinceRelease;
    private bool _armed;

    internal void CompositionStarted()
    {
        _composing = true;
        _compositionSinceRelease = true;
        _armed = false;
    }

    internal void CompositionEnded()
    {
        _composing = false;
        // Ending composition can precede the commit key's routed KeyDown.
        // Only a key release, not a timer or another KeyDown, removes this fence.
        _compositionSinceRelease = true;
        _armed = false;
    }

    internal bool KeyDown(bool enter, bool repeat = false, bool modified = false)
    {
        if (!enter || modified || _composing || _compositionSinceRelease)
            return _armed = false;
        if (!repeat) _armed = true;
        return _armed;
    }

    internal bool KeyUp(bool enter, bool modified = false)
    {
        bool submit = enter && !modified && _armed && !_composing && !_compositionSinceRelease;
        _armed = false;
        _compositionSinceRelease = false;
        return submit;
    }

    internal void Reset()
    {
        _armed = false;
        _composing = false;
        _compositionSinceRelease = false;
    }
}
