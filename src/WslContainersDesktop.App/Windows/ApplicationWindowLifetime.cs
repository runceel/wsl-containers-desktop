using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;

namespace WslContainersDesktop_App.Windows;

/// <summary>Joins shared owners before allowing the final native application window to close.</summary>
public sealed class ApplicationWindowLifetime(Func<Task> shutdown, Func<Window, Exception, Task> reportFailure,
    Action<Window, Exception> reportFallback)
{
    private readonly Dictionary<Window, Registration> _windows = [];
    private readonly int _threadId = Environment.CurrentManagedThreadId;

    /// <summary>Gets whether the last-window shutdown has started.</summary>
    public bool IsShuttingDown { get; private set; }

    /// <summary>Gets the observed shutdown failure, if any.</summary>
    public Exception? ShutdownFailure { get; private set; }

    /// <summary>Registers a native window and its terminal UI-only cleanup.</summary>
    public void Register(Window window, Action releaseUi)
    {
        VerifyAccess(window);
        ObjectDisposedException.ThrowIf(IsShuttingDown, this);
        var registration = new Registration(window, releaseUi);
        _windows.Add(window, registration);
        AppWindow appWindow = window.AppWindow;
        async void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
        {
            if (registration.AllowClose) return;
            args.Cancel = true;
            try
            {
                await RequestCloseAsync(window);
            }
            catch (Exception failure)
            {
                System.Diagnostics.Trace.TraceError("Application window could not close: {0}", failure);
            }
        }
        void OnClosed(object sender, WindowEventArgs args)
        {
            appWindow.Closing -= OnClosing;
            window.Closed -= OnClosed;
            _windows.Remove(window);
        }
        appWindow.Closing += OnClosing;
        window.Closed += OnClosed;
    }

    /// <summary>Closes one window, joining shared work only for the final window.</summary>
    public Task RequestCloseAsync(Window window)
    {
        VerifyAccess(window);
        if (!_windows.TryGetValue(window, out Registration? registration))
            throw new ArgumentException("The window is not registered.", nameof(window));
        if (registration.Close is not null) return registration.Close.Task;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        registration.Close = completion;
        bool final = _windows.Values.All(candidate => candidate.Close is not null);
        if (final) IsShuttingDown = true;
        _ = CloseAsync(registration, final, completion);
        return completion.Task;
    }

    private async Task CloseAsync(Registration registration, bool final, TaskCompletionSource completion)
    {
        try
        {
            registration.ReleaseUi();
            if (final)
            {
                Task? stopping = null;
                try
                {
                    stopping = shutdown();
                    await stopping;
                }
                catch (Exception error)
                {
                    Exception failure = stopping?.Exception?.Flatten() is { InnerExceptions.Count: > 1 } all ? all : error;
                    ShutdownFailure = failure;
                    try
                    {
                        await reportFailure(registration.Window, failure);
                    }
                    catch (Exception reportingFailure)
                    {
                        var combined = new AggregateException(failure, reportingFailure).Flatten();
                        ShutdownFailure = combined;
                        reportFallback(registration.Window, combined);
                    }
                }
            }
            registration.AllowClose = true;
            registration.Window.Close();
            completion.TrySetResult();
        }
        catch (Exception failure)
        {
            if (ShutdownFailure is { } previous && !ReferenceEquals(previous, failure))
                failure = new AggregateException(previous, failure).Flatten();
            ShutdownFailure = failure;
            registration.Close = null;
            completion.TrySetException(failure);
        }
    }

    private void VerifyAccess(Window window)
    {
        if (Environment.CurrentManagedThreadId != _threadId || !window.DispatcherQueue.HasThreadAccess)
            throw new InvalidOperationException("Application windows must be managed on their owning UI thread.");
    }

    private sealed class Registration(Window window, Action releaseUi)
    {
        internal Window Window { get; } = window;
        internal Action ReleaseUi { get; } = releaseUi;
        internal TaskCompletionSource? Close { get; set; }
        internal bool AllowClose { get; set; }
    }
}
