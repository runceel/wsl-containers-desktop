using Microsoft.UI.Reactor.Hosting;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting.AppContainer;
using WslContainersDesktop.Domain;
using WslContainersDesktop_App.Components;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App_Tests.Fakes;
using WslContainersDesktop_App_Tests.Testing;
using static WslContainersDesktop_App_Tests.Testing.NativeUiTest;

namespace WslContainersDesktop_App_Tests.Components;

[TestClass]
[DoNotParallelize]
public sealed class ImageRunInputsComponentTests
{
    [UITestMethod]
    public Task Render_AllRunFields_PreserveLocalizedMetadataAndDurableValues() => RunOnUIThreadAsync(async () =>
    {
        var runtime = new ImagesRuntime(new FakeImageManagementService(), new FakeContainerManagementService());
        runtime.Store.Dispatch(new ImagesAction.RunInputsChanged(new("web", true, "8080:80", "FOO=bar", "echo hi")));
        using var fixture = new Fixture(runtime);
        await UntilAsync(() => Find<TextBox>(fixture.Host, "TxtRunContainerName") is not null);
        Assert.AreEqual("web", Find<TextBox>(fixture.Host, "TxtRunContainerName")!.Text);
        Assert.AreEqual("localized:TxtRunContainerName.Header", Find<TextBox>(fixture.Host, "TxtRunContainerName")!.Header);
        Assert.IsTrue(Find<ToggleSwitch>(fixture.Host, "TglRunRemoveWhenStopped")!.IsOn);
        Assert.AreEqual("localized:TglRunRemoveWhenStopped.Header", Find<ToggleSwitch>(fixture.Host, "TglRunRemoveWhenStopped")!.Header);
        foreach (string id in new[] { "TxtRunPortMappings", "TxtRunEnvironmentVariables", "TxtRunCommand" })
            Assert.IsTrue(Find<TextBox>(fixture.Host, id)!.AcceptsReturn);
        Assert.AreEqual(96, Find<TextBox>(fixture.Host, "TxtRunPortMappings")!.Height);
        Assert.AreEqual(96, Find<TextBox>(fixture.Host, "TxtRunEnvironmentVariables")!.Height);
        Assert.AreEqual("8080:80", Find<TextBox>(fixture.Host, "TxtRunPortMappings")!.Text);
        Assert.AreEqual("FOO=bar", Find<TextBox>(fixture.Host, "TxtRunEnvironmentVariables")!.Text);
        Assert.AreEqual("echo hi", Find<TextBox>(fixture.Host, "TxtRunCommand")!.Text);
        await runtime.ShutdownAsync();
    });

    [UITestMethod]
    public Task Edit_SameTurnTextAndToggleReverts_ReachesRequestWithoutStaleRenderEcho() => RunOnUIThreadAsync(async () =>
    {
        var containers = new FakeContainerManagementService();
        var runtime = new ImagesRuntime(new FakeImageManagementService(), containers);
        var image = new ContainerImage("image", "ubuntu", "latest", 120, DateTimeOffset.UnixEpoch);
        runtime.Store.Dispatch(new ImagesAction.Loaded([image]));
        using var fixture = new Fixture(runtime);
        await UntilAsync(() => Find<TextBox>(fixture.Host, "TxtRunContainerName") is not null);
        TextBox name = Find<TextBox>(fixture.Host, "TxtRunContainerName")!;
        ToggleSwitch remove = Find<ToggleSwitch>(fixture.Host, "TglRunRemoveWhenStopped")!;
        name.Text = " web ";
        name.Text = "other";
        name.Text = " web ";
        remove.IsOn = true;
        remove.IsOn = false;
        remove.IsOn = true;
        Find<TextBox>(fixture.Host, "TxtRunPortMappings")!.Text = "8080:80\r8443:443";
        Find<TextBox>(fixture.Host, "TxtRunEnvironmentVariables")!.Text = "FOO=bar";
        Find<TextBox>(fixture.Host, "TxtRunCommand")!.Text = " echo hi ";
        await runtime.RunAsync(ImageIdentity.Key(image));
        Assert.HasCount(1, containers.RunRequests);
        Assert.AreEqual("web", containers.RunRequests[0].ContainerName);
        Assert.IsTrue(containers.RunRequests[0].RemoveWhenStopped);
        CollectionAssert.AreEqual(new[] { "8080:80", "8443:443" }, containers.RunRequests[0].PortMappings.ToArray());
        Assert.AreEqual("FOO=bar", containers.RunRequests[0].EnvironmentVariables.Single());
        Assert.AreEqual("echo hi", containers.RunRequests[0].Command);
        await UntilAsync(() => name.Text == "" && !remove.IsOn);
        Assert.AreSame(name, Find<TextBox>(fixture.Host, "TxtRunContainerName"));
        fixture.Dispose();
        ImagesState detached = runtime.Store.GetSnapshot();
        name.Text = "detached";
        remove.IsOn = true;
        Assert.AreSame(detached, runtime.Store.GetSnapshot());
        await runtime.ShutdownAsync();
    });

    private static T? Find<T>(DependencyObject root, string id) where T : FrameworkElement =>
        Descendants(root).OfType<T>().FirstOrDefault(element => AutomationProperties.GetAutomationId(element) == id);

    private sealed class Fixture : IDisposable
    {
        private readonly ThemeResourceFixture _resources = new();
        private readonly Window _window;
        private bool _disposed;
        internal ReactorHostControl Host { get; } = new();
        internal Fixture(ImagesRuntime runtime)
        {
            Host.Mount(new ImageRunInputsComponent(runtime, key => $"localized:{key}"));
            _window = new Window { Content = Host };
            _window.Activate();
            _window.AppWindow.Hide();
        }
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Host.Dispose();
            _window.Close();
            _resources.Dispose();
        }
    }
}
