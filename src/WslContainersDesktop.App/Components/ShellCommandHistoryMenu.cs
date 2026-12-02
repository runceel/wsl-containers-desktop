using System.Globalization;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using WslContainersDesktop_App.State;

namespace WslContainersDesktop_App.Components;

/// <summary>Builds a history menu only on explicit opening, without retaining cleared commands in closed menus.</summary>
internal sealed class ShellCommandHistoryMenu(Func<ContainerShellRuntime> runtime, Func<string, string> resource) : IDisposable
{
    private readonly MenuFlyout _menu = new();
    private Button? _button;
    private bool _disposed;

    internal void Apply(Button button)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!ReferenceEquals(_button, button))
        {
            if (_button is not null) _button.Flyout = null;
            else
            {
                _menu.Opening += OnOpening;
                _menu.Closed += OnClosed;
            }
            _button = button;
        }
        button.Flyout = _menu;
    }

    private void OnOpening(object? sender, object args)
    {
        _menu.Items.Clear();
        ContainerShellState state = runtime().Store.GetSnapshot();
        if (state.SelectedId is not string id || runtime().IsShuttingDown) return;
        int index = 0;
        foreach (string command in state.CommandHistory.Reverse())
        {
            Add(FormatLabel(command), $"ShellHistory_{index++}", new ContainerShellAction.RecallCommand(id, command));
        }
        if (state.CommandHistory.IsEmpty)
            Add(resource("ShellHistoryEmpty"), "ShellHistory_Empty", null);
        _menu.Items.Add(new MenuFlyoutSeparator());
        Add(resource("ShellHistoryRestoreDraft"), "ShellHistory_RestoreDraft",
            state.RecallDraft is null ? null : new ContainerShellAction.RestoreDraft(id));
        Add(resource("ShellHistoryClear"), "ShellHistory_Clear",
            state.CommandHistory.IsEmpty ? null : new ContainerShellAction.ClearHistory(id));
    }

    private void Add(string text, string automationId, ContainerShellAction? action)
    {
        var item = new MenuFlyoutItem { Text = text, IsEnabled = action is not null };
        AutomationProperties.SetAutomationId(item, automationId);
        AutomationProperties.SetName(item, text);
        if (action is not null)
            item.Click += (_, _) =>
            {
                if (!_disposed && !runtime().IsShuttingDown) runtime().Store.Dispatch(action);
                _menu.Hide();
            };
        _menu.Items.Add(item);
    }

    private void OnClosed(object? sender, object args) => _menu.Items.Clear();

    internal static string FormatLabel(string command)
    {
        string singleLine = command.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');
        int[] elements = StringInfo.ParseCombiningCharacters(singleLine);
        return elements.Length <= 120 ? singleLine : singleLine[..elements[120]] + "...";
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _menu.Opening -= OnOpening;
        _menu.Closed -= OnClosed;
        _menu.Hide();
        _menu.Items.Clear();
        if (_button is not null) _button.Flyout = null;
        _button = null;
    }
}
