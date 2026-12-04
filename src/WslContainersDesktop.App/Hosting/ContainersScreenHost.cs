// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Microsoft.UI.Reactor.Hosting;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using WslContainersDesktop.Domain;
using WslContainersDesktop_App.Components;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App.Tables;

namespace WslContainersDesktop_App.Hosting;

/// <summary>Hosts container UI without owning shared sessions.</summary>
public sealed class ContainersScreenHost : ContentControl, IDisposable
{
    private readonly ReactorHostControl _host = new();
    private readonly ContainerListRuntime _runtime;
    private readonly Func<string, string> _resource;
    private ContentDialog? _dialog;
    private bool _disposed;

    /// <summary>Creates native interop using shared sessions and column widths.</summary>
    public ContainersScreenHost(ContainerListRuntime runtime, ContainerDetailsRuntime details,
        ContainerLogsRuntime logs, ContainerShellRuntime shell, TableColumnLayout layout,
        Func<string, string> resource, Action openLogsWindow, Action openShellWindow, ContainerShellRuntime? terminal = null)
    {
        _runtime = runtime;
        _resource = resource;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        Content = _host;
        _host.Mount(new ContainersComponent(runtime, details, logs, shell, layout, resource, ConfirmDeleteAsync,
            openLogsWindow, openShellWindow, ConfirmBulkStopAsync,
            row => OpenShellAsync(shell, row),
            terminal is null ? null : row => OpenShellAsync(terminal, row, openShellWindow)));
        Loaded += ContainersPage_Loaded;
    }

    private Task OpenShellAsync(ContainerShellRuntime runtime, Container row, Action? showWindow = null) =>
        runtime.RunFromUiAsync(async () =>
        {
            ContainerShellState before = runtime.Store.GetSnapshot();
            bool accepted = await runtime.RequestOpenAsync(row,
                (current, next) => ConfirmShellSwitchAsync(runtime.TerminalMode, current, next));
            if (!_disposed && (accepted || !ReferenceEquals(before, runtime.Store.GetSnapshot())))
                showWindow?.Invoke();
        });

    private async Task<bool> ConfirmShellSwitchAsync(bool terminalMode, ContainerShellState current, Container next)
    {
        if (_disposed || _dialog is not null) return false;
        string mode = _resource(terminalMode ? "TerminalModeName" : "SimpleShellModeName");
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = string.Format(_resource("ShellSwitchTitle"), mode),
            Content = string.Format(_resource("ShellSwitchMessage"),
                current.SelectedName ?? _resource("ShellUnnamedTarget"), current.SelectedId, next.Name, next.Id, mode),
            PrimaryButtonText = _resource("ShellSwitchConfirm"),
            CloseButtonText = _resource("DeleteConfirmationDialog_CloseButtonText"),
            DefaultButton = ContentDialogButton.Close,
        };
        AutomationProperties.SetAutomationId(dialog, "ShellSwitchConfirmationDialog");
        _dialog = dialog;
        try { return await dialog.ShowAsync() == ContentDialogResult.Primary && !_disposed; }
        finally { _dialog = null; }
    }

    /// <summary>Releases terminal UI subscriptions without stopping shared work.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Loaded -= ContainersPage_Loaded;
        _dialog?.Hide();
        _host.Dispose();
    }

    private async void ContainersPage_Loaded(object sender, RoutedEventArgs args)
    {
        if (!_disposed) await _runtime.RunFromUiAsync(_runtime.RefreshAsync);
    }

    private async Task<bool> ConfirmDeleteAsync(Container row)
    {
        if (_disposed || _dialog is not null) return false;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = _resource("DeleteConfirmationDialog_Title"),
            Content = string.Format(_resource("DeleteConfirmationDialog_Message"), row.Name),
            PrimaryButtonText = _resource("DeleteConfirmationDialog_PrimaryButtonText"),
            CloseButtonText = _resource("DeleteConfirmationDialog_CloseButtonText"),
            DefaultButton = ContentDialogButton.Close,
        };
        AutomationProperties.SetAutomationId(dialog, "DeleteConfirmationDialog");
        _dialog = dialog;
        try { return await dialog.ShowAsync() == ContentDialogResult.Primary && !_disposed; }
        finally { _dialog = null; }
    }

    private async Task<bool> ConfirmBulkStopAsync(ContainerBulkRequest request)
    {
        if (_disposed || _dialog is not null) return false;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = _resource("ContainersBulkStopTitle"),
            Content = new ScrollViewer
            {
                MaxHeight = 320,
                Content = new TextBlock
                {
                    Text = _resource("ContainersBulkStopMessage") + Environment.NewLine
                        + string.Join(Environment.NewLine, request.Rows.Select(row => $"{row.Name} ({row.Id})")),
                    TextWrapping = TextWrapping.Wrap,
                    IsTextSelectionEnabled = true,
                },
            },
            PrimaryButtonText = _resource("ContainersBulkStop"),
            CloseButtonText = _resource("DeleteConfirmationDialog_CloseButtonText"),
            DefaultButton = ContentDialogButton.Close,
        };
        AutomationProperties.SetAutomationId(dialog, "BulkStopConfirmationDialog");
        _dialog = dialog;
        try { return await dialog.ShowAsync() == ContentDialogResult.Primary && !_disposed; }
        finally { _dialog = null; }
    }

}
