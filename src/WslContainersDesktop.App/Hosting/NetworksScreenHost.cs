// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Microsoft.UI.Reactor.Hosting;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using WslContainersDesktop_App.Components;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App.Tables;

namespace WslContainersDesktop_App.Hosting;

/// <summary>Hosts the network screen without owning its shared session or column widths.</summary>
public sealed class NetworksScreenHost : ContentControl, IDisposable
{
    private readonly ReactorHostControl _host = new();
    private readonly NetworksRuntime _runtime;
    private readonly Func<string, string> _resource;
    private ContentDialog? _deleteDialog;
    private bool _disposed;

    /// <summary>Creates native interop for an existing network session and column layout.</summary>
    public NetworksScreenHost(NetworksRuntime runtime, TableColumnLayout layout, Func<string, string> resource)
    {
        _runtime = runtime;
        _resource = resource;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        Content = _host;
        _host.Mount(new NetworksComponent(runtime, layout, resource, ConfirmDeleteAsync));
        Loaded += NetworksPage_Loaded;
    }

    /// <summary>Releases terminal UI subscriptions without stopping shared operations.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Loaded -= NetworksPage_Loaded;
        _deleteDialog?.Hide();
        _host.Dispose();
    }

    private async void NetworksPage_Loaded(object sender, RoutedEventArgs args) =>
        await _runtime.RunFromUiAsync(_runtime.RefreshAsync);

    private async Task<bool> ConfirmDeleteAsync(string name)
    {
        if (_disposed || _deleteDialog is not null) return false;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = _resource("DeleteNetworkConfirmationDialog_Title"),
            Content = string.Format(_resource("DeleteNetworkConfirmationDialog_Message"), name),
            PrimaryButtonText = _resource("DeleteNetworkConfirmationDialog_PrimaryButtonText"),
            CloseButtonText = _resource("DeleteNetworkConfirmationDialog_CloseButtonText"),
            DefaultButton = ContentDialogButton.Close,
        };
        AutomationProperties.SetAutomationId(dialog, "DeleteNetworkConfirmationDialog");
        _deleteDialog = dialog;
        try
        {
            return await dialog.ShowAsync() == ContentDialogResult.Primary && !_disposed;
        }
        finally
        {
            _deleteDialog = null;
        }
    }

}
