using Microsoft.UI.Xaml.Controls;

namespace WslContainersDesktop_App.Components;

/// <summary>Separates native user edits from programmatic snapshot application.</summary>
internal sealed class ControlledTextInput(Func<string> read, Action<string> write) : IDisposable
{
    private TextBox? _control;
    private bool _applying;
    private bool _disposed;

    internal void Apply(TextBox control)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!ReferenceEquals(control, _control))
        {
            if (_control is not null) _control.TextChanging -= OnTextChanging;
            _control = control;
            control.TextChanging += OnTextChanging;
        }

        // A queued render can contain an older snapshot; read at native application time.
        string value = read();
        if (control.Text == value) return;
        _applying = true;
        try { control.Text = value; }
        finally { _applying = false; }
    }

    private void OnTextChanging(TextBox sender, TextBoxTextChangingEventArgs args)
    {
        if (!_applying && !_disposed && sender.Text != read()) write(sender.Text);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_control is not null) _control.TextChanging -= OnTextChanging;
        _control = null;
    }
}
