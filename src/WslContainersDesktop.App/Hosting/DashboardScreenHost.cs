// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Microsoft.UI.Reactor.Hosting;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WslContainersDesktop_App.Components;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App.Tables;

namespace WslContainersDesktop_App.Hosting;

/// <summary>Hosts the dashboard without owning its shared queries or navigation.</summary>
public sealed class DashboardScreenHost : ContentControl, IDisposable
{
    private readonly ReactorHostControl _host = new();
    private readonly DashboardRuntime _runtime;
    private bool _disposed;

    /// <summary>Creates a dashboard for existing shared sessions and native column widths.</summary>
    public DashboardScreenHost(DashboardRuntime runtime, NavigationSession navigation, ContainerDetailsRuntime details,
        ContainerLogsRuntime logs, TableColumnLayout layout, Func<string, string> resource)
    {
        _runtime = runtime;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        Content = _host;
        _host.Mount(new DashboardComponent(runtime, navigation, details, logs, layout, resource));
        Loaded += DashboardPage_Loaded;
    }

    /// <summary>Releases only this host's UI resources.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Loaded -= DashboardPage_Loaded;
        _host.Dispose();
    }

    private async void DashboardPage_Loaded(object sender, RoutedEventArgs args) =>
        await _runtime.RunFromUiAsync(_runtime.RefreshAsync);

}
