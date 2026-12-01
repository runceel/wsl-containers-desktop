using Microsoft.UI.Dispatching;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Hosting;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Markup;
using Microsoft.VisualStudio.TestTools.UnitTesting.AppContainer;
using WslContainersDesktop_App.Components;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App.Hosting;
using WslContainersDesktop_App_Tests.Fakes;

using WslContainersDesktop_App_Tests.Testing;
using static WslContainersDesktop_App_Tests.Testing.NativeUiTest;

namespace WslContainersDesktop_App_Tests.Components;

[TestClass]
[DoNotParallelize]
public sealed class SettingsComponentTests
{
    [UITestMethod]
    public async Task Render_LoadedSnapshot_LocalizesInputsAndSynchronizesControlledText()
    {
        await RunOnUIThreadAsync(async () =>
        {
            var runtime = new SettingsRuntime(MetService());
            await runtime.RefreshAsync();
            using var fixture = new Fixture(runtime, () => Task.FromResult(false));
            await UntilAsync(() => Find<TextBox>(fixture.Host, "TxtMemoryMegabytes") is not null);
            Assert.IsNotNull(Find<TextBox>(fixture.Host, "TxtMemoryMegabytes"), "Expected the resource input to be mounted.");
            TextBox memory = Find<TextBox>(fixture.Host, "TxtMemoryMegabytes")!;
            TextBox processors = Find<TextBox>(fixture.Host, "TxtProcessorCount")!;
            Assert.AreEqual("localized:TxtMemoryMegabytes.Header", memory.Header);
            Assert.AreEqual("localized:TxtProcessorCount.PlaceholderText", processors.PlaceholderText);
            Assert.IsTrue(memory.IsEnabled);
            memory.Text = "08192";
            memory.SelectionStart = 2;
            processors.Text = "04";
            await UntilAsync(() => runtime.Store.GetSnapshot().MemoryMegabytesInput == "08192"
                && runtime.Store.GetSnapshot().ProcessorCountInput == "04");
            Assert.AreSame(memory, Find<TextBox>(fixture.Host, "TxtMemoryMegabytes"));
            Assert.AreEqual(2, memory.SelectionStart);
            Assert.AreEqual("1.2.3.4", Find<TextBlock>(fixture.Host, "TxtAppVersionValue")!.Text);
        });
    }

    [UITestMethod]
    public async Task Render_ReadFailure_DisablesInputsAndDisplaysError()
    {
        await RunOnUIThreadAsync(async () =>
        {
            var service = MetService();
            service.GetLimitsException = new InvalidOperationException("cannot read .wslconfig");
            var runtime = new SettingsRuntime(service);
            await runtime.RefreshAsync();
            using var fixture = new Fixture(runtime, () => Task.FromResult(false));
            await UntilAsync(() => Find<TextBox>(fixture.Host, "TxtMemoryMegabytes") is not null);
            Assert.IsNotNull(Find<TextBox>(fixture.Host, "TxtMemoryMegabytes"), "Expected the disabled resource input to be mounted.");

            Assert.IsFalse(Find<TextBox>(fixture.Host, "TxtMemoryMegabytes")!.IsEnabled);
            Assert.IsFalse(Find<Button>(fixture.Host, "BtnSaveResourceLimits")!.IsEnabled);
            InfoBar error = Find<InfoBar>(fixture.Host, "InfoBarSettingsError")!;
            Assert.AreEqual(InfoBarSeverity.Error, error.Severity);
            Assert.IsTrue(error.IsOpen);
            Assert.AreEqual("cannot read .wslconfig", error.Message);
        });
    }

    [UITestMethod]
    public async Task Reset_ConfirmationCancelled_DoesNotResetService()
    {
        await RunOnUIThreadAsync(async () =>
        {
            var service = MetService();
            var runtime = new SettingsRuntime(service);
            await runtime.RefreshAsync();
            int confirmations = 0;
            using var fixture = new Fixture(runtime, () =>
            {
                confirmations++;
                return Task.FromResult(false);
            });
            await UntilAsync(() => Find<Button>(fixture.Host, "BtnResetResourceLimits") is not null);
            Assert.IsNotNull(Find<Button>(fixture.Host, "BtnResetResourceLimits"), "Expected the confirmation action to be mounted.");
            Button button = Find<Button>(fixture.Host, "BtnResetResourceLimits")!;
            var peer = new ButtonAutomationPeer(button);
            var invoke = (IInvokeProvider)peer.GetPattern(PatternInterface.Invoke);

            invoke.Invoke();
            await UntilAsync(() => confirmations == 1);

            Assert.AreEqual(0, service.ResetCalls);
            Assert.IsNull(runtime.Store.GetSnapshot().StatusMessage);
        });
    }

    [UITestMethod]
    public async Task Render_ResourceCard_PreservesThemedSurfaceGeometry()
    {
        await RunOnUIThreadAsync(async () =>
        {
            var runtime = new SettingsRuntime(MetService());
            await runtime.RefreshAsync();
            using var fixture = new Fixture(runtime, () => Task.FromResult(false));
            await UntilAsync(() => Find<TextBox>(fixture.Host, "TxtMemoryMegabytes") is not null);
            DependencyObject? parent = VisualTreeHelper.GetParent(Find<TextBox>(fixture.Host, "TxtMemoryMegabytes")!);
            while (parent is not null && parent is not Border)
            {
                parent = VisualTreeHelper.GetParent(parent);
            }

            Assert.IsInstanceOfType<Border>(parent);
            var surface = (Border)parent;
            Assert.AreEqual(new Thickness(1), surface.BorderThickness);
            Assert.AreEqual(new Thickness(16), surface.Padding);
            Assert.AreEqual(new CornerRadius(8), surface.CornerRadius);
        });
    }

    [UITestMethod]
    public async Task Render_LaterFailureAndRecovery_ReconcilesExistingInfoBar()
    {
        await RunOnUIThreadAsync(async () =>
        {
            var service = MetService();
            var runtime = new SettingsRuntime(service);
            await runtime.RefreshAsync();
            using var fixture = new Fixture(runtime, () => Task.FromResult(false));
            await UntilAsync(() => Find<TextBox>(fixture.Host, "TxtMemoryMegabytes") is not null);
            InfoBar error = Find<InfoBar>(fixture.Host, "InfoBarSettingsError")!;
            Assert.IsFalse(error.IsOpen);

            service.GetLimitsException = new InvalidOperationException("later read failure");
            await runtime.RefreshAsync();
            await UntilAsync(() => Find<InfoBar>(fixture.Host, "InfoBarSettingsError")!.Message == "later read failure");
            Assert.IsTrue(error.IsOpen);
            Assert.IsFalse(Find<TextBox>(fixture.Host, "TxtMemoryMegabytes")!.IsEnabled);

            service.GetLimitsException = null;
            await runtime.RefreshAsync();
            await UntilAsync(() => Find<TextBox>(fixture.Host, "TxtMemoryMegabytes")!.IsEnabled);
            Assert.AreSame(error, Find<InfoBar>(fixture.Host, "InfoBarSettingsError"));
            Assert.IsFalse(error.IsOpen);
        });
    }

    [UITestMethod]
    public async Task Render_LoadingTransition_ReconcilesSpinner()
    {
        await RunOnUIThreadAsync(async () =>
        {
            var runtime = new SettingsRuntime(MetService());
            await runtime.RefreshAsync();
            using var fixture = new Fixture(runtime, () => Task.FromResult(false));
            await UntilAsync(() => Find<ProgressRing>(fixture.Host, "PrgSettingsLoading") is not null);
            ProgressRing ring = Find<ProgressRing>(fixture.Host, "PrgSettingsLoading")!;
            runtime.Store.Dispatch(new SettingsAction.LoadStarted());
            await Task.Delay(100);
            Assert.IsTrue(ring.IsActive);
            Assert.AreEqual(Visibility.Visible, ring.Visibility);

            runtime.Store.Dispatch(new SettingsAction.LoadCompleted());
            await UntilAsync(() => !ring.IsActive);
            Assert.AreEqual(Visibility.Collapsed, ring.Visibility);
        });
    }

    [UITestMethod]
    public async Task Render_UnmetRequirementsCheck_OpensExistingWarning()
    {
        await RunOnUIThreadAsync(async () =>
        {
            var runtime = new SettingsRuntime(new FakeSettingsService());
            using var fixture = new Fixture(runtime, () => Task.FromResult(false));
            await UntilAsync(() => Find<InfoBar>(fixture.Host, "InfoBarRequirementsWarning") is not null);
            InfoBar warning = Find<InfoBar>(fixture.Host, "InfoBarRequirementsWarning")!;
            Assert.IsFalse(warning.IsOpen);
            await runtime.RefreshAsync();
            await UntilAsync(() => warning.IsOpen);
            Assert.IsTrue(warning.IsOpen);
            Assert.IsFalse(Find<TextBox>(fixture.Host, "TxtMemoryMegabytes")!.IsEnabled);
        });
    }

    [UITestMethod]
    public async Task Page_Loaded_RefreshesSharedRuntimeAndMountsSettings()
    {
        await RunOnUIThreadAsync(async () =>
        {
            var service = MetService();
            var runtime = new SettingsRuntime(service);
            using var fixture = new Fixture(runtime, () => Task.FromResult(false), usePage: true);
            await Task.Delay(100);
            Assert.AreEqual(1, service.GetStatusCalls);
            await UntilAsync(() => Find<TextBox>(fixture.Host, "TxtMemoryMegabytes") is { IsEnabled: true });
            Assert.IsTrue(Find<TextBox>(fixture.Host, "TxtMemoryMegabytes")!.IsEnabled);
            Assert.AreEqual("2.9.3", Find<TextBlock>(fixture.Host, "TxtWslVersionValue")!.Text);
            Assert.AreEqual("1.2.3.4", Find<TextBlock>(fixture.Host, "TxtAppVersionValue")!.Text);
        });
    }

    [UITestMethod]
    public async Task Page_TemporaryUnloadReload_PreservesMountedControls()
    {
        await RunOnUIThreadAsync(async () =>
        {
            var service = MetService();
            var runtime = new SettingsRuntime(service);
            using var fixture = new Fixture(runtime, () => Task.FromResult(false), usePage: true);
            await UntilAsync(() => Find<TextBox>(fixture.Host, "TxtMemoryMegabytes") is not null);
            TextBox memory = Find<TextBox>(fixture.Host, "TxtMemoryMegabytes")!;
            fixture.Window.Content = null;
            await Task.Delay(50);
            service.Limits = new(8192, 4);
            fixture.Window.Content = fixture.Page;
            await UntilAsync(() => memory.Text == "8192");
            Assert.AreSame(memory, Find<TextBox>(fixture.Host, "TxtMemoryMegabytes"));
            Assert.AreEqual(2, service.GetStatusCalls);
            memory.Text = "16384";
            memory.SelectionStart = 3;
            Assert.AreEqual("16384", runtime.Store.GetSnapshot().MemoryMegabytesInput);
            await UntilAsync(() => memory.IsEnabled);
            Assert.AreEqual(3, memory.SelectionStart);
        });
    }

    [UITestMethod]
    public async Task Page_TerminalDispose_ClearsHostAndKeepsSharedRuntimeReusable()
    {
        await RunOnUIThreadAsync(async () =>
        {
            var runtime = new SettingsRuntime(MetService());
            using var fixture = new Fixture(runtime, () => Task.FromResult(false), usePage: true);
            await UntilAsync(() => Find<TextBox>(fixture.Host, "TxtMemoryMegabytes") is not null);
            TextBox detachedInput = Find<TextBox>(fixture.Host, "TxtMemoryMegabytes")!;
            fixture.Page!.Dispose();
            fixture.Page.Dispose();
            Assert.IsNull(fixture.Host.Content);
            string previousInput = runtime.Store.GetSnapshot().MemoryMegabytesInput;
            detachedInput.Text = "9999";
            await Task.Delay(50);
            Assert.AreEqual(previousInput, runtime.Store.GetSnapshot().MemoryMegabytesInput);
            await runtime.RefreshAsync();
            using var reopened = new Fixture(runtime, () => Task.FromResult(false), usePage: true);
            await UntilAsync(() => Find<TextBox>(reopened.Host, "TxtMemoryMegabytes") is not null);
            Assert.IsTrue(Find<TextBox>(reopened.Host, "TxtMemoryMegabytes")!.IsEnabled);
        });
    }

    [UITestMethod]
    public async Task Page_SaveInvoked_DisablesInputsUntilNormalizedResultsAreShown()
    {
        await RunOnUIThreadAsync(async () =>
        {
            var service = MetService();
            service.SaveGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var runtime = new SettingsRuntime(service);
            using var fixture = new Fixture(runtime, () => Task.FromResult(false), usePage: true);
            try
            {
                await UntilAsync(() => Find<Button>(fixture.Host, "BtnSaveResourceLimits")?.IsEnabled == true);
                TextBox memory = Find<TextBox>(fixture.Host, "TxtMemoryMegabytes")!;
                memory.Text = "08192";
                Find<TextBox>(fixture.Host, "TxtProcessorCount")!.Text = "04";
                Invoke(Find<Button>(fixture.Host, "BtnSaveResourceLimits")!);
                await UntilAsync(() => service.SaveCalls.Count == 1 && !memory.IsEnabled);
                Assert.AreEqual(8192, service.SaveCalls[0].MemoryMegabytes);
                Assert.AreEqual(4, service.SaveCalls[0].ProcessorCount);
                service.SaveGate.SetResult(true);
                await UntilAsync(() => memory.IsEnabled && memory.Text == "8192"
                    && Find<InfoBar>(fixture.Host, "InfoBarSettingsStatus")!.IsOpen,
                    () => $"State: {runtime.Store.GetSnapshot()}; control='{memory.Text}', enabled={memory.IsEnabled}; "
                        + $"statusOpen={Find<InfoBar>(fixture.Host, "InfoBarSettingsStatus")!.IsOpen}");
                StringAssert.Contains(Find<InfoBar>(fixture.Host, "InfoBarSettingsStatus")!.Message, "wsl --shutdown");
            }
            finally
            {
                service.SaveGate.TrySetResult(true);
            }
        });
    }

    [UITestMethod]
    public async Task Page_ResetDialog_CancellationDefaultsToCloseAndDoesNotWrite()
    {
        await RunOnUIThreadAsync(async () =>
        {
            var service = MetService();
            var runtime = new SettingsRuntime(service);
            using var fixture = new Fixture(runtime, () => Task.FromResult(false), usePage: true);
            await UntilAsync(() => Find<Button>(fixture.Host, "BtnResetResourceLimits")?.IsEnabled == true);
            Invoke(Find<Button>(fixture.Host, "BtnResetResourceLimits")!);
            await UntilAsync(() => FindDialog(fixture.Page!) is not null);
            ContentDialog dialog = FindDialog(fixture.Page!)!;
            Assert.AreEqual(ContentDialogButton.Close, dialog.DefaultButton);
            Assert.AreEqual("localized:ResetResourceLimitsConfirmationDialog_Title", dialog.Title);
            dialog.Hide();
            await UntilAsync(() => FindDialog(fixture.Page!) is null);
            Assert.AreEqual(0, service.ResetCalls);
        });
    }

    [UITestMethod]
    public async Task Page_ResetDialog_PrimaryConfirmationResetsAndReloadsInputs()
    {
        await RunOnUIThreadAsync(async () =>
        {
            var service = MetService();
            service.Limits = new(8192, 4);
            var runtime = new SettingsRuntime(service);
            using var fixture = new Fixture(runtime, () => Task.FromResult(false), usePage: true);
            await UntilAsync(() => Find<Button>(fixture.Host, "BtnResetResourceLimits")?.IsEnabled == true);
            Invoke(Find<Button>(fixture.Host, "BtnResetResourceLimits")!);
            await UntilAsync(() => FindDialog(fixture.Page!) is not null);
            ContentDialog dialog = FindDialog(fixture.Page!)!;
            await UntilAsync(() => Descendants(dialog).OfType<Button>()
                .Any(button => button.Name == "PrimaryButton" && button.IsEnabled));
            Invoke(Descendants(dialog).OfType<Button>().Single(button => button.Name == "PrimaryButton"));
            await UntilAsync(() => service.ResetCalls == 1
                && Find<TextBox>(fixture.Host, "TxtMemoryMegabytes")!.Text == ""
                && Find<InfoBar>(fixture.Host, "InfoBarSettingsStatus")!.IsOpen);
            Assert.AreEqual("", Find<TextBox>(fixture.Host, "TxtProcessorCount")!.Text);
            StringAssert.Contains(Find<InfoBar>(fixture.Host, "InfoBarSettingsStatus")!.Message, "wsl --shutdown");
        });
    }

    [UITestMethod]
    public async Task Page_TerminalDisposeDuringConfirmation_ClosesDialogWithoutReset()
    {
        await RunOnUIThreadAsync(async () =>
        {
            var service = MetService();
            service.Limits = new(8192, 4);
            var runtime = new SettingsRuntime(service);
            using var fixture = new Fixture(runtime, () => Task.FromResult(false), usePage: true);
            await UntilAsync(() => Find<Button>(fixture.Host, "BtnResetResourceLimits")?.IsEnabled == true);
            Invoke(Find<Button>(fixture.Host, "BtnResetResourceLimits")!);
            await UntilAsync(() => FindDialog(fixture.Page!) is not null);
            ContentDialog dialog = FindDialog(fixture.Page!)!;
            XamlRoot root = fixture.Page!.XamlRoot;
            fixture.Page.Dispose();
            await UntilAsync(() => VisualTreeHelper.GetOpenPopupsForXamlRoot(root)
                .All(popup => !Descendants(popup.Child).Contains(dialog)));
            Assert.IsNull(fixture.Host.Content);
            Assert.AreEqual(0, service.ResetCalls);
            Assert.AreEqual("8192", runtime.Store.GetSnapshot().MemoryMegabytesInput);
            Assert.IsNull(runtime.Store.GetSnapshot().ErrorMessage);
        });
    }

    [UITestMethod]
    public async Task Render_AllCards_UseMicaLayerSurfacesAndFourPixelAccentRail()
    {
        await RunOnUIThreadAsync(async () =>
        {
            var runtime = new SettingsRuntime(MetService());
            await runtime.RefreshAsync();
            using var fixture = new Fixture(runtime, () => Task.FromResult(false));
            await UntilAsync(() => Find<TextBox>(fixture.Host, "TxtMemoryMegabytes") is not null);
            var surfaceStyle = (Style)Application.Current.Resources["WslContainersSurfaceStyle"];
            Border[] surfaces = Descendants(fixture.Host).OfType<Border>()
                .Where(border => border.Style == surfaceStyle).ToArray();
            Assert.HasCount(4, surfaces);
            foreach (Border surface in surfaces)
            {
                Assert.AreSame(ThemeResource.Brush("LayerFillColorDefaultBrush"), surface.Background);
            }
            var accentStyle = (Style)Application.Current.Resources["WslContainersHeaderAccentStyle"];
            Border accent = Descendants(fixture.Host).OfType<Border>()
                .Single(border => border.Style == accentStyle);
            Assert.AreEqual(4d, accent.ActualWidth);
            CheckBox status = Find<CheckBox>(fixture.Host, "ChkWslContainersAvailable")!;
            Assert.IsTrue(status.IsChecked == true);
            Assert.IsFalse(status.IsTabStop);
            Assert.IsFalse(status.IsHitTestVisible);
        });
    }

    [UITestMethod]
    public async Task Save_TwoEditsRevertWithinOneTurn_WritesVisibleInput()
    {
        await RunOnUIThreadAsync(async () =>
        {
            var service = MetService();
            service.Limits = new(4096, 2);
            var runtime = new SettingsRuntime(service);
            await runtime.RefreshAsync();
            using var fixture = new Fixture(runtime, () => Task.FromResult(false));
            await UntilAsync(() => Find<TextBox>(fixture.Host, "TxtMemoryMegabytes") is not null);
            TextBox memory = Find<TextBox>(fixture.Host, "TxtMemoryMegabytes")!;
            memory.Text = "40961";
            memory.Text = "4096";
            Invoke(Find<Button>(fixture.Host, "BtnSaveResourceLimits")!);
            await UntilAsync(() => service.SaveCalls.Count == 1);
            Assert.AreEqual(4096, service.SaveCalls[0].MemoryMegabytes);
            Assert.AreEqual(2, service.SaveCalls[0].ProcessorCount);
        });
    }

    [UITestMethod]
    public async Task Runtime_BackgroundRefresh_NotifiesSharedStateOnUIThread()
    {
        await RunOnUIThreadAsync(async () =>
        {
            Microsoft.UI.Dispatching.DispatcherQueue queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
            var runtime = new SettingsRuntime(MetService(),
                new WslContainersDesktop_App.Dispatching.DispatcherQueueUiDispatcher(queue));
            int wrongThreadCalls = 0;
            int notifications = 0;
            Action unsubscribe = runtime.Store.Subscribe(() =>
            {
                Interlocked.Increment(ref notifications);
                if (!queue.HasThreadAccess)
                {
                    Interlocked.Increment(ref wrongThreadCalls);
                }
            });
            try
            {
                await Task.Run(runtime.RefreshAsync);
                Assert.AreEqual(0, wrongThreadCalls);
                Assert.IsTrue(notifications > 0);
                Assert.IsTrue(runtime.Store.GetSnapshot().CanEditResourceLimits);
            }
            finally
            {
                unsubscribe();
            }
        });
    }

    [UITestMethod]
    public async Task Runtime_ShutdownWithQueuedUIMutation_ReleasesOwnedTaskWithoutLatePublication()
    {
        await RunOnUIThreadAsync(async () =>
        {
            Microsoft.UI.Dispatching.DispatcherQueue queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
            var service = MetService();
            var runtime = new SettingsRuntime(service,
                new WslContainersDesktop_App.Dispatching.DispatcherQueueUiDispatcher(queue));
            SettingsState initial = runtime.Store.GetSnapshot();
            Task pending = runtime.RefreshAsync();

            await runtime.ShutdownAsync().WaitAsync(TimeSpan.FromSeconds(3));

            await Assert.ThrowsAsync<OperationCanceledException>(() => pending);
            Assert.AreSame(initial, runtime.Store.GetSnapshot());
            Assert.AreEqual(0, service.GetStatusCalls);
        });
    }

    [UITestMethod]
    public async Task Page_AfterRuntimeShutdown_LoadedSaveResetAndInputDoNotPublish()
    {
        await RunOnUIThreadAsync(async () =>
        {
            var service = MetService();
            var runtime = new SettingsRuntime(service);
            await runtime.RefreshAsync();
            await runtime.ShutdownAsync();
            SettingsState before = runtime.Store.GetSnapshot();
            int reads = service.GetStatusCalls;
            using var fixture = new Fixture(runtime, () => Task.FromResult(false), usePage: true);
            await UntilAsync(() => Find<Button>(fixture.Host, "BtnSaveResourceLimits")?.IsEnabled == true);
            Invoke(Find<Button>(fixture.Host, "BtnSaveResourceLimits")!);
            Invoke(Find<Button>(fixture.Host, "BtnResetResourceLimits")!);
            Find<TextBox>(fixture.Host, "TxtMemoryMegabytes")!.Text = "9999";
            await Task.Delay(50);

            Assert.AreSame(before, runtime.Store.GetSnapshot());
            Assert.AreEqual(reads, service.GetStatusCalls);
            Assert.IsEmpty(service.SaveCalls);
            Assert.AreEqual(0, service.ResetCalls);
            Assert.IsNull(FindDialog(fixture.Page!));
        });
    }

    [UITestMethod]
    public async Task Page_ShutdownDuringNativeSave_DoesNotRaiseUnhandledHandlerFailure()
    {
        await RunOnUIThreadAsync(async () =>
        {
            var service = MetService();
            var runtime = new SettingsRuntime(service);
            using var fixture = new Fixture(runtime, () => Task.FromResult(false), usePage: true);
            await UntilAsync(() => Find<Button>(fixture.Host, "BtnSaveResourceLimits")?.IsEnabled == true);
            service.SaveGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Invoke(Find<Button>(fixture.Host, "BtnSaveResourceLimits")!);
            await UntilAsync(() => service.SaveCalls.Count == 1);
            SettingsState before = runtime.Store.GetSnapshot();

            await runtime.ShutdownAsync().WaitAsync(TimeSpan.FromSeconds(3));
            await Task.Delay(50);

            Assert.AreSame(before, runtime.Store.GetSnapshot());
            Assert.IsNull(runtime.Store.GetSnapshot().ErrorMessage);
        });
    }

    [UITestMethod]
    public async Task Reset_ConfirmationFaultAfterShutdown_ReportsDiagnosticWithoutClosedStateMutation()
    {
        await RunOnUIThreadAsync(async () =>
        {
            var runtime = new SettingsRuntime(MetService());
            await runtime.RefreshAsync();
            var confirmation = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var output = new StringWriter();
            using var listener = new System.Diagnostics.TextWriterTraceListener(output);
            System.Diagnostics.Trace.Listeners.Add(listener);
            try
            {
                using var fixture = new Fixture(runtime, () => confirmation.Task);
                await UntilAsync(() => Find<Button>(fixture.Host, "BtnResetResourceLimits") is not null);
                Invoke(Find<Button>(fixture.Host, "BtnResetResourceLimits")!);
                await runtime.ShutdownAsync();
                SettingsState before = runtime.Store.GetSnapshot();
                confirmation.SetException(new InvalidOperationException("confirmation failed after shutdown"));

                await UntilAsync(() => output.ToString().Contains("confirmation failed after shutdown", StringComparison.Ordinal));
                Assert.AreSame(before, runtime.Store.GetSnapshot());
            }
            finally
            {
                System.Diagnostics.Trace.Listeners.Remove(listener);
            }
        });
    }

    private static void Invoke(Button button)
    {
        var peer = new ButtonAutomationPeer(button);
        ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
    }

    private static ContentDialog? FindDialog(SettingsScreenHost page)
    {
        foreach (Microsoft.UI.Xaml.Controls.Primitives.Popup popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(page.XamlRoot))
        {
            ContentDialog? dialog = Find<ContentDialog>(popup.Child, "ResetResourceLimitsConfirmationDialog");
            if (dialog is not null)
            {
                return dialog;
            }
        }
        return null;
    }

    private static FakeSettingsService MetService() => new() { Status = new("2.9.3", true, true) };

    private static T? Find<T>(DependencyObject root, string id) where T : FrameworkElement
    {
        if (root is T element && AutomationProperties.GetAutomationId(element) == id)
        {
            return element;
        }

        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            T? result = Find<T>(VisualTreeHelper.GetChild(root, index), id);
            if (result is not null)
            {
                return result;
            }
        }

        return null;
    }

    private sealed class Fixture : IDisposable
    {
        private readonly Window _window;
        private readonly ThemeResourceFixture _appResources;
        public ReactorHostControl Host { get; }
        public SettingsScreenHost? Page { get; }
        public Window Window => _window;

        public Fixture(SettingsRuntime runtime, Func<Task<bool>> confirmReset, bool usePage = false)
        {
            _appResources = new ThemeResourceFixture();
            if (usePage)
            {
                Page = new SettingsScreenHost(runtime, key => $"localized:{key}", "1.2.3.4");
                Host = (ReactorHostControl)Page.Content;
            }
            else
            {
                Host = new ReactorHostControl();
                Host.Mount(new SettingsComponent(runtime, key => $"localized:{key}", "1.2.3.4", confirmReset));
            }
            _window = new Window { Content = Page is null ? Host : Page };
            _window.Activate();
            _window.AppWindow.Hide();
        }

        public void Dispose()
        {
            Host.Dispose();
            Page?.Dispose();
            _window.Close();
            _appResources.Dispose();
        }
    }
}
