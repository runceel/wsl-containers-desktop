using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;
using WslContainersDesktop_App.State;

namespace WslContainersDesktop_App.Components;

/// <summary>Owns native editor subscriptions, leaving composition and caret movement to WinUI.</summary>
internal sealed class ShellCommandInput(Func<ContainerShellRuntime> runtime) : IDisposable
{
    private readonly ShellEnterKeyGuard _keys = new();
    private readonly ControlledTextInput _text = new(
        () => runtime().Store.GetSnapshot().CommandText,
        value =>
        {
            if (!runtime().IsShuttingDown) runtime().Store.Dispatch(new ContainerShellAction.InputChanged(value));
        });
    private TextBox? _control;
    private string? _pressedContainer;
    private string? _pressedText;
    private bool _disposed;

    internal void Apply(TextBox control)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!ReferenceEquals(control, _control))
        {
            Detach();
            _control = control;
            control.TextCompositionStarted += OnCompositionStarted;
            control.TextCompositionEnded += OnCompositionEnded;
            control.PreviewKeyDown += OnKeyDown;
            control.PreviewKeyUp += OnKeyUp;
            control.LostFocus += OnLostFocus;
        }
        _text.Apply(control);
    }

    internal void CompositionStarted() => _keys.CompositionStarted();
    internal void CompositionEnded() => _keys.CompositionEnded();

    internal bool KeyDown(bool enter, bool repeat = false, bool modified = false)
    {
        if (_disposed) return false;
        bool armed = _keys.KeyDown(enter, repeat, modified);
        if (armed && !repeat)
        {
            ContainerShellState state = runtime().Store.GetSnapshot();
            _pressedContainer = state.IsConnected && !state.IsSending ? state.SelectedId : null;
            _pressedText = state.CommandText;
        }
        return armed;
    }

    internal Task KeyUpAsync(bool enter, bool modified = false)
    {
        if (_disposed || !_keys.KeyUp(enter, modified)) return Task.CompletedTask;
        ContainerShellRuntime owner = runtime();
        ContainerShellState state = owner.Store.GetSnapshot();
        return !owner.IsShuttingDown && state.IsConnected && !state.IsSending &&
            state.SelectedId == _pressedContainer && state.CommandText == _pressedText
                ? owner.RunFromUiAsync(owner.SendAsync) : Task.CompletedTask;
    }

    private static bool HasModifiers() => new[] { VirtualKey.Control, VirtualKey.Shift, VirtualKey.Menu, VirtualKey.LeftWindows, VirtualKey.RightWindows }
        .Any(key => InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down));

    private void OnCompositionStarted(TextBox sender, TextCompositionStartedEventArgs args) => CompositionStarted();
    private void OnCompositionEnded(TextBox sender, TextCompositionEndedEventArgs args) => CompositionEnded();
    private void OnKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (!args.Handled && KeyDown(args.Key == VirtualKey.Enter, args.KeyStatus.WasKeyDown, HasModifiers()))
            args.Handled = true;
    }
    private async void OnKeyUp(object sender, KeyRoutedEventArgs args)
    {
        await KeyUpAsync(!args.Handled && args.Key == VirtualKey.Enter, HasModifiers());
    }
    private void OnLostFocus(object sender, RoutedEventArgs args) => _keys.Reset();

    private void Detach()
    {
        if (_control is not null)
        {
            _control.TextCompositionStarted -= OnCompositionStarted;
            _control.TextCompositionEnded -= OnCompositionEnded;
            _control.PreviewKeyDown -= OnKeyDown;
            _control.PreviewKeyUp -= OnKeyUp;
            _control.LostFocus -= OnLostFocus;
        }
        _keys.Reset();
        _control = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Detach();
        _text.Dispose();
    }
}
