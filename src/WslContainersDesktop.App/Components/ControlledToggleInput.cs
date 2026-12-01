using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WslContainersDesktop_App.Components;

/// <summary>Separates toggle edits from live snapshot application.</summary>
internal sealed class ControlledToggleInput(Func<bool> read, Action<bool> write) : IDisposable
{
    private ToggleSwitch? _control;
    private bool _applying;
    private bool _disposed;

    internal void Apply(ToggleSwitch control)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!ReferenceEquals(control, _control))
        {
            if (_control is not null) _control.Toggled -= OnToggled;
            _control = control;
            control.Toggled += OnToggled;
        }
        bool value = read();
        if (control.IsOn == value) return;
        _applying = true;
        try { control.IsOn = value; }
        finally { _applying = false; }
    }

    private void OnToggled(object sender, RoutedEventArgs args)
    {
        if (!_applying && !_disposed && sender is ToggleSwitch toggle && toggle.IsOn != read())
            write(toggle.IsOn);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_control is not null) _control.Toggled -= OnToggled;
        _control = null;
    }
}
