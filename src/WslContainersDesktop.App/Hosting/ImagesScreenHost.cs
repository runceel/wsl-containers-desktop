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

/// <summary>Hosts image UI without owning the shared image session.</summary>
public sealed class ImagesScreenHost : ContentControl, IDisposable
{
    private readonly ReactorHostControl _host = new();
    private readonly ImagesRuntime _runtime;
    private readonly Func<string, string> _resource;
    private ReactorHostControl? _runInputsHost;
    private ContentDialog? _dialog;
    private bool _disposed;

    /// <summary>Creates native interop using shared image state and column widths.</summary>
    public ImagesScreenHost(ImagesRuntime runtime, TableColumnLayout layout, Func<string, string> resource)
    {
        _runtime = runtime;
        _resource = resource;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        Content = _host;
        _host.Mount(new ImagesComponent(runtime, layout, resource, ConfirmDeleteAsync, ConfirmRunAsync));
        Loaded += ImagesPage_Loaded;
    }

    /// <summary>Releases terminal UI subscriptions.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Loaded -= ImagesPage_Loaded;
        _dialog?.Hide();
        _runInputsHost?.Dispose();
        _host.Dispose();
    }

    private async void ImagesPage_Loaded(object sender, RoutedEventArgs args)
    {
        if (!_disposed) await _runtime.RunFromUiAsync(_runtime.RefreshAsync);
    }

    private Task<bool> ConfirmDeleteAsync(ContainerImage image)
    {
        if (_disposed || _dialog is not null) return Task.FromResult(false);
        return ShowDialogAsync(new ContentDialog
        {
            Title = _resource("DeleteImageConfirmationDialog_Title"),
            Content = string.Format(_resource("DeleteImageConfirmationDialog_Message"), image.DisplayName),
            PrimaryButtonText = _resource("DeleteImageConfirmationDialog_PrimaryButtonText"),
            CloseButtonText = _resource("DeleteImageConfirmationDialog_CloseButtonText"),
            DefaultButton = ContentDialogButton.Close,
        }, "DeleteImageConfirmationDialog");
    }

    private async Task<bool> ConfirmRunAsync(ContainerImage image)
    {
        if (_disposed || _dialog is not null) return false;
        using var inputs = new ReactorHostControl();
        _runInputsHost = inputs;
        try
        {
            inputs.Mount(new ImageRunInputsComponent(_runtime, _resource));
            return await ShowDialogAsync(new ContentDialog
            {
                Title = _resource("RunImageDialog.Title"),
                Content = inputs,
                PrimaryButtonText = _resource("RunImageDialog.PrimaryButtonText"),
                CloseButtonText = _resource("RunImageDialog.CloseButtonText"),
                DefaultButton = ContentDialogButton.Primary,
            }, "RunImageDialog");
        }
        finally
        {
            _runInputsHost = null;
        }
    }

    private async Task<bool> ShowDialogAsync(ContentDialog dialog, string id)
    {
        dialog.XamlRoot = XamlRoot;
        AutomationProperties.SetAutomationId(dialog, id);
        _dialog = dialog;
        try
        {
            return await dialog.ShowAsync() == ContentDialogResult.Primary && !_disposed;
        }
        finally
        {
            _dialog = null;
        }
    }

}
