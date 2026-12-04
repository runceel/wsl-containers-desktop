using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Resources;
using WslContainersDesktop.Application.Ports;
using WslContainersDesktop.Application.Services;
using WslContainersDesktop.Infrastructure.Cli;
using WslContainersDesktop.Infrastructure.Clients;
using WslContainersDesktop.Infrastructure.Settings;
using WslContainersDesktop.Infrastructure.Wsl;
using WslContainersDesktop_App.Tables;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App.Dispatching;
using WslContainersDesktop_App.Windows;
using WslContainersDesktop_App.Components;
using WslContainersDesktop_App.Hosting;
using WslContainersDesktop_App.Navigation;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace WslContainersDesktop_App;

/// <summary>
/// Provides application-specific behavior to supplement the default Application class.
/// </summary>
public partial class App : Application
{
    private Window? _window;

    /// <summary>
    /// Gets the shared services assembled by the application composition root.
    /// </summary>
    public IServiceProvider Services { get; }

    /// <summary>
    /// Initializes the singleton application object.  This is the first line of authored code
    /// executed, and as such is the logical equivalent of main() or WinMain().
    /// </summary>
    public App()
    {
        InitializeComponent();
        Services = ConfigureServices();
    }

    private static IServiceProvider ConfigureServices()
    {
        var services = new ServiceCollection();

        services.AddSingleton<IWslcCliRunner, WslcCliRunner>();
        services.AddSingleton<IContainerQueryClient, WslcCliContainerQueryClient>();
        services.AddSingleton<IContainerLifecycleClient, WslcCliContainerLifecycleClient>();
        services.AddSingleton<IContainerLogClient, WslcCliContainerLogClient>();
        services.AddSingleton<IContainerExecClient>(_ => new WslcCliContainerExecClient(
            new WslcCliRunner(new WslcProcessFactory(usePseudoConsole: false)), terminalMode: false));
        services.AddKeyedSingleton<IContainerManagementService>("terminal", (provider, _) => new ContainerManagementService(
            provider.GetRequiredService<IContainerQueryClient>(), provider.GetRequiredService<IContainerLifecycleClient>(),
            provider.GetRequiredService<IContainerLogClient>(), new WslcCliContainerExecClient(provider.GetRequiredService<IWslcCliRunner>()),
            provider.GetRequiredService<IContainerStatsClient>()));
        services.AddSingleton<IContainerStatsClient, WslcCliContainerStatsClient>();
        services.AddSingleton<IImageRuntimeClient, WslcCliImageRuntimeClient>();
        services.AddSingleton<IVolumeRuntimeClient, WslcCliVolumeRuntimeClient>();
        services.AddSingleton<INetworkRuntimeClient, WslcCliNetworkRuntimeClient>();
        services.AddSingleton<IContainerManagementService, ContainerManagementService>();
        services.AddSingleton<IImageManagementService, ImageManagementService>();
        services.AddSingleton<IVolumeManagementService, VolumeManagementService>();
        services.AddSingleton<INetworkManagementService, NetworkManagementService>();
        services.AddSingleton<IDashboardService, DashboardService>();
        services.AddSingleton<IUiDispatcher>(_ => new DispatcherQueueUiDispatcher(DispatcherQueue.GetForCurrentThread()));

        // 設定画面（Issue #7）。WSL環境検出と .wslconfig 編集の低レベルseamと、
        // 要件ポリシーを所有するSettingsServiceを登録する。
        services.AddSingleton<IWslCommandRunner, WslCommandRunner>();
        services.AddSingleton<IWslcExecutableProbe, WslcExecutableProbe>();
        services.AddSingleton<IWslConfigFileAccessor, WslConfigFileAccessor>();
        services.AddSingleton<IWslEnvironmentProbe, WslEnvironmentProbe>();
        services.AddSingleton<IWslResourceLimitsStore, WslConfigResourceLimitsStore>();
        services.AddSingleton<ISettingsService, SettingsService>();

        services.AddSingleton<NavigationSession>();
        services.AddSingleton<DashboardRuntime>();
        services.AddSingleton<ContainerListRuntime>();
        services.AddSingleton<ContainerDetailsRuntime>();
        services.AddSingleton<ContainerLogsRuntime>();
        services.AddSingleton<ContainerShellRuntime>();
        services.AddKeyedSingleton<ContainerShellRuntime>("terminal", (provider, _) => new ContainerShellRuntime(
            provider.GetRequiredKeyedService<IContainerManagementService>("terminal"),
            provider.GetRequiredService<IUiDispatcher>(), terminalMode: true));
        services.AddSingleton<ImagesRuntime>();
        services.AddSingleton<VolumesRuntime>();
        services.AddSingleton<NetworksRuntime>();
        services.AddSingleton<SettingsRuntime>();
        services.AddSingleton(provider => new ApplicationWindowLifetime(() => Task.WhenAll(
            provider.GetRequiredService<DashboardRuntime>().ShutdownAsync(),
            provider.GetRequiredService<ContainerListRuntime>().ShutdownAsync(),
            provider.GetRequiredService<ContainerDetailsRuntime>().ShutdownAsync(),
            provider.GetRequiredService<ContainerLogsRuntime>().ShutdownAsync(),
            provider.GetRequiredService<ContainerShellRuntime>().ShutdownAsync(),
            provider.GetRequiredKeyedService<ContainerShellRuntime>("terminal").ShutdownAsync(),
            provider.GetRequiredService<ImagesRuntime>().ShutdownAsync(),
            provider.GetRequiredService<VolumesRuntime>().ShutdownAsync(),
            provider.GetRequiredService<NetworksRuntime>().ShutdownAsync(),
            provider.GetRequiredService<SettingsRuntime>().ShutdownAsync()), ReportShutdownFailureAsync, ReportShutdownFallback));

        // Popout ownership outlives mounted screen interop.
        services.AddSingleton(provider => new ContainerAuxiliaryWindowManager(
            provider.GetRequiredService<ContainerLogsRuntime>(),
            provider.GetRequiredKeyedService<ContainerShellRuntime>("terminal"),
            provider.GetRequiredService<ApplicationWindowLifetime>()));

        return services.BuildServiceProvider();
    }

    /// <summary>
    /// Invoked when the application is launched.
    /// </summary>
    /// <param name="args">Details about the launch request and process.</param>
    protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        TableColumnLayoutCatalog.RegisterResources(Resources);
        var loader = new ResourceLoader();
        string Resource(string key) => loader.GetString(Localization.XamlResourcePath.FromKey(key));
        var window = new MainWindow(Services.GetRequiredService<NavigationSession>(),
            CreateShellComponent(Services, Resources, Resource, () =>
            {
                PackageVersion version = Package.Current.Id.Version;
                return SettingsScreenHost.FormatPackageVersion(version.Major, version.Minor, version.Build, version.Revision);
            }), Resource);
        Services.GetRequiredService<ApplicationWindowLifetime>().Register(window, window.ReleaseUi);
        _window = window;
        _window.Activate();
    }

    /// <summary>Composes typed lazy routes using the same application-lifetime sessions.</summary>
    public static ShellComponent CreateShellComponent(IServiceProvider services, ResourceDictionary resources,
        Func<string, string> resource, Func<string> appVersion) =>
        new(services.GetRequiredService<NavigationSession>(), new Dictionary<NavigationPageKey, Func<Element>>
        {
            [NavigationPageKey.Dashboard] = () => Screen(() => new DashboardScreenHost(
                services.GetRequiredService<DashboardRuntime>(), services.GetRequiredService<NavigationSession>(),
                services.GetRequiredService<ContainerDetailsRuntime>(), services.GetRequiredService<ContainerLogsRuntime>(),
                (TableColumnLayout)resources[TableColumnLayoutCatalog.DashboardStatsResourceKey], resource)),
            [NavigationPageKey.Containers] = () => Screen(() => new ContainersScreenHost(
                services.GetRequiredService<ContainerListRuntime>(), services.GetRequiredService<ContainerDetailsRuntime>(),
                services.GetRequiredService<ContainerLogsRuntime>(), services.GetRequiredService<ContainerShellRuntime>(),
                (TableColumnLayout)resources[TableColumnLayoutCatalog.ContainersResourceKey], resource,
                services.GetRequiredService<ContainerAuxiliaryWindowManager>().ShowLogsWindow,
                services.GetRequiredService<ContainerAuxiliaryWindowManager>().ShowShellWindow,
                services.GetRequiredKeyedService<ContainerShellRuntime>("terminal"))),
            [NavigationPageKey.Images] = () => Screen(() => new ImagesScreenHost(services.GetRequiredService<ImagesRuntime>(),
                (TableColumnLayout)resources[TableColumnLayoutCatalog.ImagesResourceKey], resource)),
            [NavigationPageKey.Volumes] = () => Screen(() => new VolumesScreenHost(services.GetRequiredService<VolumesRuntime>(),
                (TableColumnLayout)resources[TableColumnLayoutCatalog.VolumesResourceKey], resource)),
            [NavigationPageKey.Networks] = () => Screen(() => new NetworksScreenHost(services.GetRequiredService<NetworksRuntime>(),
                (TableColumnLayout)resources[TableColumnLayoutCatalog.NetworksResourceKey], resource)),
            [NavigationPageKey.Settings] = () => Screen(() => new SettingsScreenHost(services.GetRequiredService<SettingsRuntime>(),
                resource, appVersion())),
        }, resource);

    private static Element Screen<THost>(Func<THost> create) where THost : FrameworkElement, IDisposable =>
        Factories.Component<ScreenHostComponent<THost>, ScreenHostProps<THost>>(new(create));

    private static async Task ReportShutdownFailureAsync(Window window, Exception failure)
    {
        var loader = new ResourceLoader();
        var dialog = new ContentDialog
        {
            XamlRoot = ((FrameworkElement)window.Content).XamlRoot,
            Title = loader.GetString("ShutdownErrorDialog_Title"),
            Content = string.Format(loader.GetString("ShutdownErrorDialog_Message"), failure.Message),
            CloseButtonText = loader.GetString("ShutdownErrorDialog_CloseButtonText"),
            DefaultButton = ContentDialogButton.Close,
        };
        AutomationProperties.SetAutomationId(dialog, "ShutdownErrorDialog");
        await dialog.ShowAsync();
    }

    private static void ReportShutdownFallback(Window window, Exception failure)
    {
        System.Diagnostics.Trace.TraceError("{0}", failure);
        if (MessageBoxW(WinRT.Interop.WindowNative.GetWindowHandle(window), failure.Message, window.Title, 0x00010010) == 0)
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern int MessageBoxW(nint owner, string text, string caption, uint type);
}
