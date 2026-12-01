using Microsoft.UI.Reactor.Hosting;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting.AppContainer;
using WslContainersDesktop.Domain;
using WslContainersDesktop_App.Components;
using WslContainersDesktop_App.Hosting;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App.Tables;
using WslContainersDesktop_App_Tests.Fakes;
using WslContainersDesktop_App_Tests.Testing;
using static WslContainersDesktop_App_Tests.Testing.NativeUiTest;

namespace WslContainersDesktop_App_Tests.Components;

[TestClass]
[DoNotParallelize]
public sealed class ImagesComponentTests
{
    [UITestMethod]
    public Task Render_TypedRows_PreservesFieldsResourcesAndNativeListAcrossMetadataUpdate() => RunOnUIThreadAsync(async () =>
    {
        ContainerImage image = Image("latest");
        var service = new FakeImageManagementService { DefaultImages = [image] };
        var runtime = new ImagesRuntime(service, new FakeContainerManagementService());
        await runtime.RefreshAsync();
        using var fixture = new Fixture(runtime);
        await UntilAsync(() => Find<ListView>(fixture.Host, "LstImages")?.Items.Count == 1);
        ListView list = Find<ListView>(fixture.Host, "LstImages")!;
        await UntilAsync(() => Descendants(list).OfType<TextBlock>().Any(text => text.Text == image.DisplayName));
        foreach (string value in new[] { "ubuntu:latest", "shared", "120", image.CreatedAt.LocalDateTime.ToString("yyyy-MM-dd HH:mm") })
            Assert.IsTrue(Descendants(list).OfType<TextBlock>().Any(text => text.Text == value), value);
        Assert.AreEqual(ListViewSelectionMode.None, list.SelectionMode);
        Assert.AreSame(Application.Current.Resources["TableListViewItemStyle"], list.ItemContainerStyle);
        Assert.AreEqual("localized:TxtPullReference.Header", Find<TextBox>(fixture.Host, "TxtPullReference")!.Header);
        Assert.AreEqual("localized:BtnRunImage.Content", Find<Button>(list, "BtnRunImage_shared")!.Content);
        Assert.AreEqual("localized:BtnDeleteImage.Content", Find<Button>(list, "BtnDeleteImage_shared")!.Content);
        foreach (string name in new[] { "Name", "Id", "Size", "CreatedAt" })
            Assert.IsTrue(Descendants(fixture.Host).OfType<TextBlock>()
                .Any(text => text.Text == $"localized:TxtImageColumn{name}.Text"));
        Border[] surfaces = Descendants(fixture.Host).OfType<Border>()
            .Where(border => border.Style == Application.Current.Resources["WslContainersSurfaceStyle"]).ToArray();
        Assert.HasCount(2, surfaces);
        foreach (Border surface in surfaces)
            Assert.AreSame(Application.Current.Resources["LayerFillColorDefaultBrush"], surface.Background);
        Assert.IsTrue(Descendants(fixture.Host).OfType<Grid>()
            .Any(grid => grid.ColumnDefinitions.Count == 3 && grid.ColumnDefinitions[0].Width.Value == 4));
        Assert.AreEqual(VerticalAlignment.Bottom, Find<ProgressRing>(fixture.Host, "PrgPullImage")!.VerticalAlignment);
        Assert.IsTrue(Descendants(fixture.Host).OfType<Grid>().Any(grid =>
            grid.ColumnDefinitions.Count == 2 && grid.ColumnDefinitions[1].Width.Value == 224));
        TableColumnSplitter splitter = Find<TableColumnSplitter>(fixture.Host, "SpltImagesSizeCreated")!;
        Assert.AreEqual("localized:SpltImagesSizeCreated.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name",
            AutomationProperties.GetName(splitter));
        service.DefaultImages = [image with { SizeBytes = 456 }];
        await runtime.RefreshAsync();
        await UntilAsync(() => Descendants(list).OfType<TextBlock>().Any(text => text.Text == "456"));
        Assert.AreSame(list, Find<ListView>(fixture.Host, "LstImages"));
        service.DefaultImages = [];
        await runtime.RefreshAsync();
        await UntilAsync(() => Find<TextBlock>(fixture.Host, "TxtImagesEmptyState")?.Visibility == Visibility.Visible);
        Assert.AreEqual("localized:TxtImagesEmptyState.Text", Find<TextBlock>(fixture.Host, "TxtImagesEmptyState")!.Text);
        await runtime.ShutdownAsync();
    });

    [UITestMethod]
    public Task Pull_ImmediateInputThenInvoke_UsesTrimmedValueAndLiveBusyState() => RunOnUIThreadAsync(async () =>
    {
        var service = new FakeImageManagementService
        {
            PullGate = new(TaskCreationOptions.RunContinuationsAsynchronously),
            PullResultImages = [Image("latest")],
        };
        var runtime = new ImagesRuntime(service, new FakeContainerManagementService());
        using var fixture = new Fixture(runtime);
        await UntilAsync(() => Find<TextBox>(fixture.Host, "TxtPullReference") is not null);
        TextBox input = Find<TextBox>(fixture.Host, "TxtPullReference")!;
        Button pull = Find<Button>(fixture.Host, "BtnPullImage")!;
        input.Text = " ubuntu:latest ";
        input.Text = "other";
        input.Text = " ubuntu:latest ";
        Invoke(pull);
        await UntilAsync(() => service.PullCalls.Count == 1 && !pull.IsEnabled && !input.IsEnabled);
        Assert.AreEqual("ubuntu:latest", service.PullCalls[0]);
        Assert.IsTrue(Find<ProgressRing>(fixture.Host, "PrgPullImage")!.IsActive);
        service.PullGate.SetResult(true);
        await UntilAsync(() => pull.IsEnabled && input.Text == "" && Find<ListView>(fixture.Host, "LstImages")?.Items.Count == 1);
        Assert.AreEqual("Pull completed.", Find<InfoBar>(fixture.Host, "InfoBarImageStatus")!.Message);
        fixture.Dispose();
        ImagesState detached = runtime.Store.GetSnapshot();
        input.Text = "detached";
        Assert.AreSame(detached, runtime.Store.GetSnapshot());
        await runtime.ShutdownAsync();
    });

    [UITestMethod]
    public Task Confirm_AliasedRows_RunAndDeleteOnlyAcceptedLogicalIdentityWithSharedResourceBusy() => RunOnUIThreadAsync(async () =>
    {
        var service = new FakeImageManagementService
        {
            DefaultImages = [Image("latest"), Image("stable")],
            DeleteGate = new(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        var containers = new FakeContainerManagementService();
        var runtime = new ImagesRuntime(service, containers);
        await runtime.RefreshAsync();
        bool accept = false;
        var confirmations = new List<string>();
        Task<bool> Confirm(ContainerImage image)
        {
            confirmations.Add(image.Tag);
            return Task.FromResult(accept);
        }
        using var fixture = new Fixture(runtime, Confirm, Confirm);
        await UntilAsync(() => Descendants(fixture.Host).OfType<ListViewItem>().Count() == 2);
        Button RowButton(string prefix) => Descendants(fixture.Host).OfType<ListViewItem>()
            .Where(item => Descendants(item).OfType<TextBlock>().Any(text => text.Text == "ubuntu:stable"))
            .Select(item => Find<Button>(item, $"{prefix}_shared")).Single()!;
        Invoke(RowButton("BtnRunImage"));
        await UntilAsync(() => confirmations.Count == 1);
        Assert.IsEmpty(containers.RunRequests);
        accept = true;
        Invoke(RowButton("BtnRunImage"));
        await UntilAsync(() => containers.RunRequests.Count == 1);
        Assert.AreEqual("ubuntu:stable", containers.RunRequests[0].ImageReference);
        accept = false;
        Invoke(RowButton("BtnDeleteImage"));
        await UntilAsync(() => confirmations.Count == 3);
        Assert.IsEmpty(service.DeleteCalls);
        accept = true;
        Invoke(RowButton("BtnDeleteImage"));
        await UntilAsync(() => service.DeleteCalls.Count == 1 &&
            Descendants(fixture.Host).OfType<Button>().Count(button =>
                AutomationProperties.GetAutomationId(button) == "BtnDeleteImage_shared" && !button.IsEnabled) == 2);
        service.DeleteGate.SetResult(true);
        await UntilAsync(() => runtime.Store.GetSnapshot().Images.Length == 1);
        Assert.AreEqual("latest", runtime.Store.GetSnapshot().Images[0].Tag);
        Assert.AreEqual("shared", service.DeleteCalls[0]);
        CollectionAssert.AreEqual(new[] { "stable", "stable", "stable", "stable" }, confirmations);
        await runtime.ShutdownAsync();
    });

    [UITestMethod]
    public Task Dispose_PendingRunAndDeleteConfirmations_RejectsLateAcceptanceWithoutStoppingSession() => RunOnUIThreadAsync(async () =>
    {
        foreach (string prefix in new[] { "BtnRunImage", "BtnDeleteImage" })
        {
            var service = new FakeImageManagementService { DefaultImages = [Image("latest")] };
            var containers = new FakeContainerManagementService();
            var runtime = new ImagesRuntime(service, containers);
            await runtime.RefreshAsync();
            var confirmation = new TaskCompletionSource<bool>();
            bool requested = false;
            Task<bool> Confirm(ContainerImage image)
            {
                requested = true;
                return confirmation.Task;
            }
            using var fixture = new Fixture(runtime, Confirm, Confirm);
            await UntilAsync(() => Find<Button>(fixture.Host, $"{prefix}_shared") is not null);
            Invoke(Find<Button>(fixture.Host, $"{prefix}_shared")!);
            await UntilAsync(() => requested);
            fixture.Dispose();
            confirmation.SetResult(true);
            await Task.Yield();
            Assert.IsEmpty(service.DeleteCalls);
            Assert.IsEmpty(containers.RunRequests);
            Assert.IsFalse(runtime.IsShuttingDown);
            await runtime.RefreshAsync();
            Assert.HasCount(1, runtime.Store.GetSnapshot().Images);
            await runtime.ShutdownAsync();
        }
    });

    private static ContainerImage Image(string tag) => new("shared", "ubuntu", tag, 120, DateTimeOffset.UnixEpoch);

    [UITestMethod]
    public Task Page_RunDialog_CloseKeepsInputsAndDisposeDismissesWithoutStoppingSession() => RunOnUIThreadAsync(async () =>
    {
        var service = new FakeImageManagementService { DefaultImages = [Image("latest")] };
        var containers = new FakeContainerManagementService();
        var runtime = new ImagesRuntime(service, containers);
        using var fixture = new Fixture(runtime, usePage: true);
        await UntilAsync(() => Find<Button>(fixture.Host, "BtnRunImage_shared") is not null);
        Invoke(Find<Button>(fixture.Host, "BtnRunImage_shared")!);
        await UntilAsync(() => Dialog(fixture.Page!, "RunImageDialog") is not null);
        ContentDialog dialog = Dialog(fixture.Page!, "RunImageDialog")!;
        Assert.AreEqual(ContentDialogButton.Primary, dialog.DefaultButton);
        Assert.AreEqual("localized:RunImageDialog.Title", dialog.Title);
        await UntilAsync(() => Find<TextBox>(dialog, "TxtRunContainerName") is not null);
        Find<TextBox>(dialog, "TxtRunContainerName")!.Text = "later";
        await PressDialogButtonAsync(dialog, "CloseButton");
        await UntilAsync(() => Dialog(fixture.Page!, "RunImageDialog") is null);
        Assert.IsEmpty(containers.RunRequests);
        Invoke(Find<Button>(fixture.Host, "BtnRunImage_shared")!);
        await UntilAsync(() => Dialog(fixture.Page!, "RunImageDialog") is not null);
        dialog = Dialog(fixture.Page!, "RunImageDialog")!;
        await UntilAsync(() => Find<TextBox>(dialog, "TxtRunContainerName")?.Text == "later");
        TextBox detached = Find<TextBox>(dialog, "TxtRunContainerName")!;
        fixture.Page!.Dispose();
        await UntilAsync(() => Dialog(fixture.Page!, "RunImageDialog") is null);
        detached.Text = "detached";
        Assert.AreEqual("later", runtime.Store.GetSnapshot().RunInputs.ContainerName);
        Assert.IsEmpty(containers.RunRequests);
        Assert.IsFalse(runtime.IsShuttingDown);
        await runtime.RefreshAsync();
        await runtime.ShutdownAsync();
    });

    [UITestMethod]
    public Task Page_RunDialog_PrimaryUsesAllVisibleInputsAndClearsSubmittedState() => RunOnUIThreadAsync(async () =>
    {
        var service = new FakeImageManagementService { DefaultImages = [Image("latest")] };
        var containers = new FakeContainerManagementService();
        var runtime = new ImagesRuntime(service, containers);
        using var fixture = new Fixture(runtime, usePage: true);
        await UntilAsync(() => Find<Button>(fixture.Host, "BtnRunImage_shared") is not null);
        Invoke(Find<Button>(fixture.Host, "BtnRunImage_shared")!);
        await UntilAsync(() => Dialog(fixture.Page!, "RunImageDialog") is not null);
        ContentDialog dialog = Dialog(fixture.Page!, "RunImageDialog")!;
        await UntilAsync(() => Find<TextBox>(dialog, "TxtRunContainerName") is not null);
        Find<TextBox>(dialog, "TxtRunContainerName")!.Text = " web ";
        Find<ToggleSwitch>(dialog, "TglRunRemoveWhenStopped")!.IsOn = true;
        Find<TextBox>(dialog, "TxtRunPortMappings")!.Text = "8080:80";
        Find<TextBox>(dialog, "TxtRunEnvironmentVariables")!.Text = "FOO=bar";
        Find<TextBox>(dialog, "TxtRunCommand")!.Text = " echo hi ";
        await PressDialogButtonAsync(dialog, "PrimaryButton");
        await UntilAsync(() => containers.RunRequests.Count == 1 && runtime.Store.GetSnapshot().StatusMessage == "Container started.");
        var actual = containers.RunRequests[0];
        Assert.AreEqual("ubuntu:latest", actual.ImageReference);
        Assert.AreEqual("web", actual.ContainerName);
        Assert.IsTrue(actual.RemoveWhenStopped);
        Assert.AreEqual("8080:80", actual.PortMappings.Single());
        Assert.AreEqual("FOO=bar", actual.EnvironmentVariables.Single());
        Assert.AreEqual("echo hi", actual.Command);
        Assert.AreEqual(new ImageRunInputs(), runtime.Store.GetSnapshot().RunInputs);
        await runtime.ShutdownAsync();
    });

    [UITestMethod]
    public Task Page_DeleteDialog_CloseCancelsWithCloseDefault() => TestDeleteDialogAsync(accept: false);

    [UITestMethod]
    public Task Page_DeleteDialog_PrimaryDeletesWithCloseDefault() => TestDeleteDialogAsync(accept: true);

    private static Task TestDeleteDialogAsync(bool accept) => RunOnUIThreadAsync(async () =>
    {
        var service = new FakeImageManagementService { DefaultImages = [Image("latest")] };
        var runtime = new ImagesRuntime(service, new FakeContainerManagementService());
        using var fixture = new Fixture(runtime, usePage: true);
        await UntilAsync(() => Find<Button>(fixture.Host, "BtnDeleteImage_shared") is not null);
        Invoke(Find<Button>(fixture.Host, "BtnDeleteImage_shared")!);
        await UntilAsync(() => Dialog(fixture.Page!, "DeleteImageConfirmationDialog") is not null);
        ContentDialog dialog = Dialog(fixture.Page!, "DeleteImageConfirmationDialog")!;
        Assert.AreEqual(ContentDialogButton.Close, dialog.DefaultButton);
        Assert.AreEqual("localized:DeleteImageConfirmationDialog_Title", dialog.Title);
        await PressDialogButtonAsync(dialog, accept ? "PrimaryButton" : "CloseButton");
        if (accept) await UntilAsync(() => service.DeleteCalls.Count == 1 && runtime.Store.GetSnapshot().IsEmpty);
        else
        {
            await UntilAsync(() => Dialog(fixture.Page!, "DeleteImageConfirmationDialog") is null);
            Assert.IsEmpty(service.DeleteCalls);
        }
        await runtime.ShutdownAsync();
    });

    private static ContentDialog? Dialog(ImagesScreenHost page, string id) =>
        VisualTreeHelper.GetOpenPopupsForXamlRoot(page.XamlRoot)
            .Select(popup => Find<ContentDialog>(popup.Child, id)).FirstOrDefault(dialog => dialog is not null);
    private static async Task PressDialogButtonAsync(ContentDialog dialog, string name)
    {
        await UntilAsync(() => Descendants(dialog).OfType<Button>().Any(button => button.Name == name && button.IsEnabled));
        bool closed = false;
        void OnClosed(ContentDialog sender, ContentDialogClosedEventArgs args) => closed = true;
        dialog.Closed += OnClosed;
        try
        {
            Invoke(Descendants(dialog).OfType<Button>().Single(button => button.Name == name));
            await UntilAsync(() => closed);
        }
        finally
        {
            dialog.Closed -= OnClosed;
        }
    }

    private static T? Find<T>(DependencyObject root, string id) where T : FrameworkElement =>
        Descendants(root).OfType<T>().FirstOrDefault(element => AutomationProperties.GetAutomationId(element) == id);
    private static void Invoke(Button button) =>
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();

    private sealed class Fixture : IDisposable
    {
        private readonly ThemeResourceFixture _resources = new();
        private readonly Window _window;
        private bool _disposed;
        internal ReactorHostControl Host { get; } = new();
        internal ImagesScreenHost? Page { get; }
        internal Fixture(ImagesRuntime runtime, Func<ContainerImage, Task<bool>>? delete = null,
            Func<ContainerImage, Task<bool>>? run = null, bool usePage = false)
        {
            TableColumnLayout layout = TableColumnLayoutCatalog.Create(TableLayoutPreset.Images);
            if (usePage)
            {
                Page = new ImagesScreenHost(runtime, layout, key => $"localized:{key}");
                Host = (ReactorHostControl)Page.Content;
            }
            else
                Host.Mount(new ImagesComponent(runtime, layout, key => $"localized:{key}",
                    delete ?? (_ => Task.FromResult(false)), run ?? (_ => Task.FromResult(false))));
            _window = new Window { Content = Page is null ? Host : Page };
            _window.Activate();
            _window.AppWindow.Hide();
        }
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Host.Dispose();
            Page?.Dispose();
            _window.Close();
            _resources.Dispose();
        }
    }
}
