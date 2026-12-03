using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Windows.ApplicationModel.DataTransfer;
using WslContainersDesktop_App.State;

namespace WslContainersDesktop_App.Hosting;

/// <summary>Mounts the application's one live emulator without transferring exec ownership to a component.</summary>
public sealed class ShellTerminalSurface(ContainerShellRuntime runtime, Func<string, string> resource) : IDisposable
{
    private Grid? _host;
    private TerminalSurfaceOwner? _owner;
    private bool _wasVisible;

    /// <summary>Binds native host events once; render itself performs no terminal I/O.</summary>
    public void Apply(Grid host)
    {
        if (ReferenceEquals(host, _host)) return;
        Dispose();
        _host = host;
        _owner = TerminalSurfaceOwner.For(runtime, resource);
        host.Loaded += Loaded;
        host.EffectiveViewportChanged += ViewportChanged;
    }

    private void Loaded(object sender, RoutedEventArgs args) => AttachVisible();
    private void ViewportChanged(FrameworkElement sender, EffectiveViewportChangedEventArgs args)
    {
        if (args.EffectiveViewport.Width > 0 && args.EffectiveViewport.Height > 0) AttachVisible();
        else _wasVisible = false;
    }
    private void AttachVisible()
    {
        if (_host is not { IsLoaded: true, ActualWidth: > 0, ActualHeight: > 0 } host) return;
        for (DependencyObject? element = host; element is not null;
            element = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(element))
            if (element is UIElement { Visibility: Visibility.Collapsed }) { _wasVisible = false; return; }
        if (!_wasVisible) _owner?.Attach(host);
        _wasVisible = true;
    }

    /// <summary>Detaches this mount only; the emulator and exec remain application-owned.</summary>
    public void Dispose()
    {
        if (_host is null) return;
        _host.Loaded -= Loaded;
        _host.EffectiveViewportChanged -= ViewportChanged;
        _owner?.Detach(_host);
        _host = null;
        _wasVisible = false;
    }
}

internal sealed class TerminalSurfaceOwner
{
    private const string Origin = "https://hakonexa-terminal.invalid/";
    private const string Entry = Origin + "index.html";
    private static readonly ConditionalWeakTable<ContainerShellRuntime, TerminalSurfaceOwner> Owners = new();
    private readonly ContainerShellRuntime _runtime;
    private readonly Func<string, string> _resource;
    private readonly WebView2 _view = new();
    private readonly CancellationTokenSource _lifetime = new();
    private Grid? _host;
    private Task? _initialization;
    private Task? _pump;
    private TerminalOutputFrame? _pending;
    private long _sequence;
    private bool _ready;
    private bool _pasteActive;
    private bool _closed;
    private bool _failed;

    internal static TerminalSurfaceOwner For(ContainerShellRuntime runtime, Func<string, string> resource) =>
        Owners.GetValue(runtime, key => new TerminalSurfaceOwner(key, resource));

    private TerminalSurfaceOwner(ContainerShellRuntime runtime, Func<string, string> resource)
    {
        _runtime = runtime;
        _resource = resource;
        AutomationProperties.SetAutomationId(_view, "ShellTerminal");
        AutomationProperties.SetName(_view, resource("TerminalAccessibleName"));
        _view.Loaded += ViewLoaded;
        _view.ActualThemeChanged += ThemeChanged;
        runtime.TerminalShutdown += ShutdownAsync;
    }

    internal void Attach(Grid host)
    {
        if (_closed || ReferenceEquals(_host, host)) return;
        _host?.Children.Remove(_view);
        _host = host;
        host.Children.Add(_view);
        if (_ready) { Send(new("focus")); SendTheme(); }
    }

    internal void Detach(Grid host)
    {
        if (!ReferenceEquals(_host, host)) return;
        host.Children.Remove(_view);
        _host = null;
    }

    private async void ViewLoaded(object sender, RoutedEventArgs args)
    {
        try { await (_initialization ??= InitializeAsync()); }
        catch (Exception error) { await FailAsync(error); }
    }

    private async Task InitializeAsync()
    {
        Exception? initializationError = null;
        void Initialized(WebView2 sender, CoreWebView2InitializedEventArgs args) => initializationError = args.Exception;
        _view.CoreWebView2Initialized += Initialized;
        try
        {
            string dataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Hakonexa", "TerminalWebView2");
            CoreWebView2Environment environment = await CoreWebView2Environment.CreateWithOptionsAsync(null, dataFolder, null);
            CoreWebView2ControllerOptions options = environment.CreateCoreWebView2ControllerOptions();
            options.IsInPrivateModeEnabled = true;
            await _view.EnsureCoreWebView2Async(environment, options);
        }
        finally { _view.CoreWebView2Initialized -= Initialized; }
        if (_closed) return;
        if (initializationError is not null) throw initializationError;
        CoreWebView2 core = _view.CoreWebView2 ?? throw new InvalidOperationException("WebView2 did not initialize a browser controller.");
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDefaultScriptDialogsEnabled = false;
        core.Settings.AreHostObjectsAllowed = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.IsBuiltInErrorPageEnabled = false;
        core.SetVirtualHostNameToFolderMapping("hakonexa-terminal.invalid",
            Path.Combine(AppContext.BaseDirectory, "Terminal"), CoreWebView2HostResourceAccessKind.DenyCors);
        core.NavigationStarting += (_, args) => args.Cancel = args.Uri != Entry;
        core.NewWindowRequested += (_, args) => args.Handled = true;
        core.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
        core.DownloadStarting += (_, args) => args.Cancel = true;
        core.WebMessageReceived += MessageReceived;
        core.ProcessFailed += ProcessFailed;
        core.NavigationCompleted += NavigationCompleted;
        core.Navigate(Entry);
    }

    private async void NavigationCompleted(CoreWebView2 sender, CoreWebView2NavigationCompletedEventArgs args)
    {
        if (!args.IsSuccess && !_closed)
            await FailAsync(new InvalidOperationException($"{_resource("TerminalUnavailable")} ({args.WebErrorStatus})"));
    }

    private async void ProcessFailed(CoreWebView2 sender, CoreWebView2ProcessFailedEventArgs args) =>
        await FailAsync(new InvalidOperationException($"{_resource("TerminalUnavailable")} ({args.ProcessFailedKind})"));

    private async void MessageReceived(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (_closed || _failed || args.Source != Entry) return;
        try
        {
            string json = args.WebMessageAsJson;
            if (json.Length > 1600000) throw new InvalidDataException("Terminal bridge message is too large.");
            TerminalBridgeMessage message = JsonSerializer.Deserialize(json, TerminalBridgeJsonContext.Default.TerminalBridgeMessage)
                ?? throw new InvalidDataException("Terminal bridge message is empty.");
            if (message.Kind == "ready")
            {
                if (_ready) throw new InvalidDataException("Unexpected terminal reload.");
                _ready = true;
                SendTheme();
                _pump = PumpAsync();
                return;
            }
            if (!_ready) throw new InvalidDataException("Terminal bridge is not ready.");
            if (message.Kind == "parsed")
            {
                if (_pending?.Session == message.Session && message.Sequence == _sequence)
                {
                    TerminalOutputFrame parsed = _pending;
                    _pending = null;
                    parsed.Acknowledge();
                }
                return;
            }
            if (message.Session != _runtime.TerminalSessionId || message.Session == 0) return;
            switch (message.Kind)
            {
                case "input" when message.Text is { Length: > 0 and <= 16384 }:
                    await _runtime.WriteTerminalInputAsync(message.Session, message.Text);
                    Send(new("inputAck", message.Session));
                    break;
                case "resize" when message.Cols is >= 2 and <= 500 && message.Rows is >= 1 and <= 300:
                    await _runtime.ResizeTerminalAsync(message.Session, message.Cols, message.Rows);
                    Send(new("resizeAck", message.Session));
                    break;
                case "copy" when message.Text is { Length: <= 262144 }:
                    var data = new DataPackage();
                    data.SetText(message.Text);
                    Clipboard.SetContent(data);
                    break;
                case "paste":
                    await PasteAsync(message.Session);
                    break;
                case "escape":
                    Microsoft.UI.Xaml.Input.FocusManager.TryMoveFocus(
                        Microsoft.UI.Xaml.Input.FocusNavigationDirection.Previous);
                    break;
                case "error":
                    throw new InvalidOperationException(message.Text ?? "Terminal renderer failed.");
                default:
                    throw new InvalidDataException("Invalid terminal bridge message.");
            }
        }
        catch (Exception error) { await FailAsync(error); }
    }

    private async Task PumpAsync()
    {
        try
        {
            await foreach (TerminalOutputFrame frame in _runtime.TerminalOutput.ReadAllAsync(_lifetime.Token))
            {
                if (frame.Session != _runtime.TerminalSessionId) { frame.Acknowledge(); continue; }
                _pending = frame;
                Send(new("output", frame.Session, ++_sequence, frame.Text));
                await frame.Parsed.WaitAsync(_lifetime.Token);
            }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception error) { await FailAsync(error); }
    }

    private async Task PasteAsync(long session)
    {
        if (_pasteActive || _host?.XamlRoot is null) return;
        _pasteActive = true;
        try
        {
            DataPackageView clipboard = Clipboard.GetContent();
            if (!clipboard.Contains(StandardDataFormats.Text)) return;
            string text = await clipboard.GetTextAsync();
            if (text.Length > 262144) throw new InvalidDataException(_resource("TerminalPasteTooLarge"));
            // Every paste is explicit: even a one-line shell fragment may contain executable controls.
            var dialog = new ContentDialog
            {
                XamlRoot = _host.XamlRoot,
                Title = _resource("TerminalPasteTitle"),
                Content = _resource("TerminalPasteWarning"),
                PrimaryButtonText = _resource("TerminalPasteConfirm"),
                CloseButtonText = _resource("TerminalPasteCancel"),
                DefaultButton = ContentDialogButton.Close,
            };
            if (await dialog.ShowAsync() == ContentDialogResult.Primary && session == _runtime.TerminalSessionId && !_closed)
                Send(new("paste", session, Text: text));
        }
        finally { _pasteActive = false; }
    }

    private void ThemeChanged(FrameworkElement sender, object args) { if (_ready) SendTheme(); }
    private void SendTheme() => Send(new("theme", Text: _view.ActualTheme == ElementTheme.Dark ? "dark" : "light"));
    private void Send(TerminalBridgeMessage message)
    {
        if (!_closed && !_failed)
            _view.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(message, TerminalBridgeJsonContext.Default.TerminalBridgeMessage));
    }

    private async Task FailAsync(Exception error)
    {
        if (_closed || _failed) return;
        _failed = true;
        _pending?.Fail(error);
        await _runtime.ReportTerminalErrorAsync($"{_resource("TerminalUnavailable")} {error.Message}");
    }

    private async Task ShutdownAsync()
    {
        if (_closed) return;
        _closed = true;
        _runtime.TerminalShutdown -= ShutdownAsync;
        await _lifetime.CancelAsync();
        _host?.Children.Remove(_view);
        _host = null;
        _view.Loaded -= ViewLoaded;
        _view.ActualThemeChanged -= ThemeChanged;
        _view.Close();
        if (_pump is not null) await _pump;
        if (_initialization is not null)
        {
            try { await _initialization; }
            catch (Exception error) { await _runtime.ReportTerminalErrorAsync(error.Message); }
        }
        _lifetime.Dispose();
        Owners.Remove(_runtime);
    }
}

internal sealed record TerminalBridgeMessage(string Kind, long Session = 0, long Sequence = 0,
    string? Text = null, int Cols = 0, int Rows = 0);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(TerminalBridgeMessage))]
internal partial class TerminalBridgeJsonContext : JsonSerializerContext;
