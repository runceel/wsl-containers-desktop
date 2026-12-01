using Microsoft.UI.Reactor.Hosting;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using WslContainersDesktop_App.Components;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App.Tables;

namespace WslContainersDesktop_App.Hosting;

/// <summary>Hosts the volume screen without owning its shared session or column widths.</summary>
public sealed class VolumesScreenHost : ContentControl, IDisposable
{
    private readonly ReactorHostControl _host = new();
    private readonly VolumesRuntime _runtime;
    private readonly Func<string, string> _resource;
    private ContentDialog? _deleteDialog;
    private bool _disposed;

    /// <summary>Creates native interop for an existing volume session and column layout.</summary>
    public VolumesScreenHost(VolumesRuntime runtime, TableColumnLayout layout, Func<string, string> resource)
    {
        _runtime = runtime;
        _resource = resource;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        Content = _host;
        _host.Mount(new VolumesComponent(runtime, layout, resource, ConfirmDeleteAsync));
        Loaded += VolumesPage_Loaded;
    }

    /// <summary>Releases terminal UI subscriptions without stopping shared operations.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Loaded -= VolumesPage_Loaded;
        _deleteDialog?.Hide();
        _host.Dispose();
    }

    private async void VolumesPage_Loaded(object sender, RoutedEventArgs args) =>
        await _runtime.RunFromUiAsync(_runtime.RefreshAsync);

    private async Task<bool> ConfirmDeleteAsync(string name)
    {
        if (_disposed || _deleteDialog is not null) return false;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = _resource("DeleteVolumeConfirmationDialog_Title"),
            Content = string.Format(_resource("DeleteVolumeConfirmationDialog_Message"), name),
            PrimaryButtonText = _resource("DeleteVolumeConfirmationDialog_PrimaryButtonText"),
            CloseButtonText = _resource("DeleteVolumeConfirmationDialog_CloseButtonText"),
            DefaultButton = ContentDialogButton.Close,
        };
        AutomationProperties.SetAutomationId(dialog, "DeleteVolumeConfirmationDialog");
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
