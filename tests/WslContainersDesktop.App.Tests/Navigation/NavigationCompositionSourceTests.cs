using System.Xml.Linq;

namespace WslContainersDesktop_App_Tests.Navigation;

[TestClass]
public sealed class NavigationCompositionSourceTests
{
    [TestMethod]
    public void Composition_UsesSharedDashboardAndNavigationOwners()
    {
        string app = ReadSource(@"src\WslContainersDesktop.App\App.xaml.cs");
        string window = ReadSource(@"src\WslContainersDesktop.App\MainWindow.xaml.cs");
        StringAssert.Contains(app, "AddSingleton<NavigationSession>");
        StringAssert.Contains(app, "AddSingleton<DashboardRuntime>");
        StringAssert.Contains(app, "services.GetRequiredService<DashboardRuntime>");
        StringAssert.Contains(app, "services.GetRequiredService<NavigationSession>");
        StringAssert.Contains(window, "ShellHost");
        Assert.IsFalse(app.Contains("AddSingleton<NavigationViewModel>", StringComparison.Ordinal));
        Assert.IsFalse(app.Contains("AddSingleton<DashboardViewModel>", StringComparison.Ordinal));
    }

    [TestMethod]
    public void DashboardResources_Splitters_RetainAccessibleNames()
    {
        XDocument document = XDocument.Parse(ReadSource(@"src\WslContainersDesktop.App\Strings\en-US\Resources.resw"));
        foreach (string id in new[] { "SpltDashboardStatsNameCpu", "SpltDashboardStatsCpuMemory" })
        {
            string key = $"{id}.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name";
            XElement? resource = document.Descendants("data").SingleOrDefault(element => (string?)element.Attribute("name") == key);
            Assert.IsNotNull(resource);
            Assert.IsFalse(string.IsNullOrWhiteSpace(resource.Element("value")?.Value));
        }
    }

    private static string ReadSource(string relativePath)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            string path = Path.Combine(directory.FullName, relativePath);
            if (File.Exists(path)) return File.ReadAllText(path);
            directory = directory.Parent;
        }
        throw new FileNotFoundException(relativePath);
    }
}
