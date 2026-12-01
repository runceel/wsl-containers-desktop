using System.Globalization;
using Microsoft.UI.Reactor.Hosting;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App.Components;

namespace WslContainersDesktop_App.Hosting;

/// <summary>Hosts the Reactor settings screen without owning its shared session.</summary>
public sealed class SettingsScreenHost : ContentControl, IDisposable
{
    private readonly ReactorHostControl _host = new();
    private readonly SettingsRuntime _runtime;
    private readonly Func<string, string> _resource;
    private bool _disposed;
    private ContentDialog? _resetDialog;

    /// <summary>Creates a host for an existing settings session and localized resources.</summary>
    public SettingsScreenHost(SettingsRuntime runtime, Func<string, string> resource, string appVersion)
    {
        _runtime = runtime;
        _resource = resource;
        AppVersionText = appVersion;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        Content = _host;
        _host.Mount(new SettingsComponent(runtime, resource, appVersion, ConfirmResetAsync));
        Loaded += SettingsPage_Loaded;
    }

    /// <summary>Gets the displayed four-part package version.</summary>
    public string AppVersionText { get; }

    /// <summary>Releases the terminal host while leaving the shared runtime alive.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        Loaded -= SettingsPage_Loaded;
        _resetDialog?.Hide();
        _host.Dispose();
    }

    /// <summary>Formats the package version without culture-dependent separators.</summary>
    public static string FormatPackageVersion(int major, int minor, int build, int revision) =>
        string.Format(CultureInfo.InvariantCulture, "{0}.{1}.{2}.{3}", major, minor, build, revision);

    private async void SettingsPage_Loaded(object sender, RoutedEventArgs args) =>
        await _runtime.RunFromUiAsync(_runtime.RefreshAsync);

    private async Task<bool> ConfirmResetAsync()
    {
        if (_disposed)
        {
            return false;
        }
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = _resource("ResetResourceLimitsConfirmationDialog_Title"),
            Content = _resource("ResetResourceLimitsConfirmationDialog_Message"),
            PrimaryButtonText = _resource("ResetResourceLimitsConfirmationDialog_PrimaryButtonText"),
            CloseButtonText = _resource("ResetResourceLimitsConfirmationDialog_CloseButtonText"),
            DefaultButton = ContentDialogButton.Close,
        };
        AutomationProperties.SetAutomationId(dialog, "ResetResourceLimitsConfirmationDialog");
        _resetDialog = dialog;
        try
        {
            return await dialog.ShowAsync() == ContentDialogResult.Primary && !_disposed;
        }
        finally
        {
            _resetDialog = null;
        }
    }

}
