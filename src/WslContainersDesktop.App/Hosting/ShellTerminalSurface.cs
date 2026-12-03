using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.Web.WebView2.Core;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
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
        host.LayoutUpdated += LayoutUpdated;
        host.EffectiveViewportChanged += ViewportChanged;
    }

    private void Loaded(object sender, RoutedEventArgs args) => AttachVisible();
    private void LayoutUpdated(object? sender, object args) => AttachVisible();
    private void ViewportChanged(FrameworkElement sender, EffectiveViewportChangedEventArgs args)
    {
        if (args.EffectiveViewport.Width > 0 && args.EffectiveViewport.Height > 0) AttachVisible();
        else _wasVisible = false;
        if (_host is { } host) _owner?.UpdateViewport(host, args.EffectiveViewport);
    }
    private void AttachVisible()
    {
        if (_host is not { ActualWidth: > 0, ActualHeight: > 0 } host ||
            !TerminalNativeWindow.IsAttached(host)) { _wasVisible = false; return; }
        for (DependencyObject? element = host; element is not null;
            element = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(element))
            if (element is UIElement { Visibility: Visibility.Collapsed }) { _wasVisible = false; return; }
        if (_owner is { } owner && (!_wasVisible || !owner.HasHost)) owner.Attach(host);
        _wasVisible = true;
    }

    /// <summary>Detaches this mount only; the emulator and exec remain application-owned.</summary>
    public void Dispose()
    {
        if (_host is null) return;
        _host.Loaded -= Loaded;
        _host.LayoutUpdated -= LayoutUpdated;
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
    private readonly ConditionalWeakTable<Grid, ContentControl> _focusEntries = new();
    private readonly Microsoft.UI.Dispatching.DispatcherQueue _dispatcher =
        Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
    private ContentControl? _focusEntry;
    private readonly CancellationTokenSource _lifetime = new();
    private CoreWebView2Controller? _controller;
    private CoreWebView2? _core;
    private TerminalNativeWindow? _parking;
    private TerminalNativeWindow? _window;
    private Rect _viewport;
    private bool _movingFocusOut;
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
        runtime.TerminalShutdown += ShutdownAsync;
    }

    internal CoreWebView2? Core => _core;
    internal nint ParentWindow => (nint)(_controller?.ParentWindow.WindowHandle ?? 0);
    internal nint HostWindow => _window?.Handle ?? 0;
    internal bool IsVisible => _controller?.IsVisible == true;
    internal bool HasHost => _host is not null;
    internal string LayoutDiagnostic => $"loaded={_host?.IsLoaded}; size={_host?.ActualWidth}x{_host?.ActualHeight}; " +
        $"viewport={_viewport}; closed={_closed}; failed={_failed}; " +
        $"popups={(_host?.XamlRoot is { } root ? VisualTreeHelper.GetOpenPopupsForXamlRoot(root).Count : -1)}";
    internal bool Owns(Grid host) => ReferenceEquals(_host, host);

    internal async void Attach(Grid host)
    {
        if (_closed || ReferenceEquals(_host, host)) return;
        try
        {
            DetachCurrent();
            nint parent = Microsoft.UI.Win32Interop.GetWindowFromWindowId(host.XamlRoot.ContentIslandEnvironment.AppWindowId);
            _window = new TerminalNativeWindow(parent);
            _host = host;
            _viewport = new Rect(0, 0, host.ActualWidth, host.ActualHeight);
            _focusEntry = _focusEntries.GetValue(host, _ =>
            {
                var entry = new ContentControl { IsTabStop = true };
                AutomationProperties.SetAutomationId(entry, "ShellTerminal");
                AutomationProperties.SetName(entry, _resource("TerminalAccessibleName"));
                return entry;
            });
            _focusEntry.GotFocus += FocusEntered;
            _focusEntry.ActualThemeChanged += ThemeChanged;
            host.Children.Add(_focusEntry);
            if (_controller is not null) _controller.ParentWindow = WindowReference(_window.Handle);
            CompositionTarget.Rendering += Rendering;
            await (_initialization ??= InitializeAsync());
            if (!_closed && ReferenceEquals(_host, host))
            {
                UpdateLayout();
                Focus();
                if (_ready) SendTheme();
            }
        }
        catch (Exception error) { await FailAsync(error); }
    }

    internal void Detach(Grid host)
    {
        if (!ReferenceEquals(_host, host)) return;
        DetachCurrent();
    }

    private void DetachCurrent()
    {
        CompositionTarget.Rendering -= Rendering;
        if (_controller is not null)
        {
            _controller.IsVisible = false;
            // The browser must outlive a closed popout, including its native child HWNDs.
            if (_parking is not null) _controller.ParentWindow = WindowReference(_parking.Handle);
        }
        if (_focusEntry is not null)
        {
            _focusEntry.GotFocus -= FocusEntered;
            _focusEntry.ActualThemeChanged -= ThemeChanged;
            _host?.Children.Remove(_focusEntry);
            _focusEntry = null;
        }
        _host = null;
        _window?.Dispose();
        _window = null;
    }

    internal void UpdateViewport(Grid host, Rect viewport)
    {
        if (ReferenceEquals(_host, host)) _viewport = viewport;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "WUI4001",
        Justification = "The public controller is explicitly created and awaited; there is no WinUI WebView2 wrapper to initialize.")]
    private async Task InitializeAsync()
    {
        _parking = new TerminalNativeWindow();
        string dataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Hakonexa", "TerminalWebView2");
        CoreWebView2Environment environment = await CoreWebView2Environment.CreateWithOptionsAsync(null, dataFolder, null);
        if (_closed) return;
        CoreWebView2ControllerOptions options = environment.CreateCoreWebView2ControllerOptions();
        options.IsInPrivateModeEnabled = true;
        CoreWebView2Controller controller = await environment.CreateCoreWebView2ControllerAsync(
            WindowReference(_parking.Handle), options);
        if (_closed) { controller.Close(); return; }
        _controller = controller;
        controller.IsVisible = false;
        controller.AllowExternalDrop = false;
        controller.MoveFocusRequested += MoveFocusRequested;
        if (_window is not null) controller.ParentWindow = WindowReference(_window.Handle);
        _parking.Disable();
        CoreWebView2 core = _core = controller.CoreWebView2;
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

    private static CoreWebView2ControllerWindowReference WindowReference(nint handle) =>
        CoreWebView2ControllerWindowReference.CreateFromWindowHandle((ulong)handle);

    private async void Rendering(object? sender, object args)
    {
        try { UpdateLayout(); }
        catch (Exception error) { await FailAsync(error); }
    }

    private void UpdateLayout()
    {
        if (_closed || _failed || _controller is null || _window is null || _host is not { } host) return;
        if (!TerminalNativeWindow.IsAttached(host))
        {
            _controller.IsVisible = false;
            _window.Show(false);
            return;
        }
        (Rect bounds, bool visible, bool moved) = _window.Update(host, _viewport);
        for (DependencyObject? element = host; element is not null; element = VisualTreeHelper.GetParent(element))
            if (element is UIElement { Visibility: Visibility.Collapsed }) visible = false;
        visible &= !_pasteActive && VisualTreeHelper.GetOpenPopupsForXamlRoot(host.XamlRoot).Count == 0;
        if (_controller.Bounds != bounds) _controller.Bounds = bounds;
        if (_controller.IsVisible != visible) _controller.IsVisible = visible;
        _window.Show(visible);
        if (moved) _controller.NotifyParentWindowPositionChanged();
    }

    internal void Focus()
    {
        if (_controller is null || !_controller.IsVisible || _movingFocusOut || _closed || _failed) return;
        _controller.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
        if (_ready) Send(new("focus"));
    }

    private async void FocusEntered(object sender, RoutedEventArgs args)
    {
        try { Focus(); }
        catch (Exception error) { await FailAsync(error); }
    }

    private void MoveFocusRequested(CoreWebView2Controller sender, CoreWebView2MoveFocusRequestedEventArgs args)
    {
        args.Handled = MoveFocusOut(args.Reason == CoreWebView2MoveFocusReason.Previous
            ? FocusNavigationDirection.Previous : FocusNavigationDirection.Next);
    }

    private bool MoveFocusOut(FocusNavigationDirection direction)
    {
        if (_host?.XamlRoot is not { } root || _focusEntry is null) return false;
        _movingFocusOut = true;
        try
        {
            _focusEntry.Focus(FocusState.Programmatic);
            return FocusManager.TryMoveFocus(direction, new FindNextElementOptions { SearchRoot = root.Content });
        }
        finally { _movingFocusOut = false; }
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
                if (_host is not null) Send(new("focus"));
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
                    MoveFocusOut(FocusNavigationDirection.Previous);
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
        UpdateLayout();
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
        finally { _pasteActive = false; UpdateLayout(); }
    }

    private void ThemeChanged(FrameworkElement sender, object args) { if (_ready) SendTheme(); }
    private void SendTheme() => Send(new("theme", Text: _host?.ActualTheme == ElementTheme.Dark ? "dark" : "light"));
    private void Send(TerminalBridgeMessage message)
    {
        if (!_closed && !_failed)
            Core?.PostWebMessageAsJson(JsonSerializer.Serialize(message, TerminalBridgeJsonContext.Default.TerminalBridgeMessage));
    }

    private async Task FailAsync(Exception error)
    {
        if (_closed || _failed) return;
        _failed = true;
        CompositionTarget.Rendering -= Rendering;
        if (_controller is not null) _controller.IsVisible = false;
        _window?.Show(false);
        _pending?.Fail(error);
        await _runtime.ReportTerminalErrorAsync($"{_resource("TerminalUnavailable")} {error.Message}");
    }

    private Task ShutdownAsync()
    {
        if (_dispatcher.HasThreadAccess) return ShutdownOnUiThreadAsync();
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_dispatcher.TryEnqueue(async () =>
        {
            try { await ShutdownOnUiThreadAsync(); completion.TrySetResult(); }
            catch (Exception error) { completion.TrySetException(error); }
        }))
            completion.TrySetException(new InvalidOperationException("The terminal UI dispatcher has shut down."));
        return completion.Task;
    }

    private async Task ShutdownOnUiThreadAsync()
    {
        if (_closed) return;
        _closed = true;
        _runtime.TerminalShutdown -= ShutdownAsync;
        await _lifetime.CancelAsync();
        DetachCurrent();
        if (_pump is not null) await _pump;
        if (_initialization is not null)
        {
            try { await _initialization; }
            catch (Exception error) { await _runtime.ReportTerminalErrorAsync(error.Message); }
        }
        if (_controller is not null)
        {
            _controller.MoveFocusRequested -= MoveFocusRequested;
            _controller.Close();
            _controller = null;
            _core = null;
        }
        _parking?.Dispose();
        _parking = null;
        _lifetime.Dispose();
        Owners.Remove(_runtime);
    }
}

internal sealed record TerminalBridgeMessage(string Kind, long Session = 0, long Sequence = 0,
    string? Text = null, int Cols = 0, int Rows = 0);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(TerminalBridgeMessage))]
internal partial class TerminalBridgeJsonContext : JsonSerializerContext;
