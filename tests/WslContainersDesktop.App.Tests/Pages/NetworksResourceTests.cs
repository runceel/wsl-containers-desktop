using System.Xml.Linq;

namespace WslContainersDesktop_App_Tests.Pages;

[TestClass]
public sealed class NetworksResourceTests
{
    [TestMethod]
    public void Resources_SplitterAttachedNames_UseNonemptyLocalizedKeys()
    {
        XDocument document = XDocument.Parse(ReadRepositorySourceFile(
            @"src\WslContainersDesktop.App\Strings\en-US\Resources.resw"));
        foreach (string id in new[] { "SpltNetworksNameDriver", "SpltNetworksDriverCreated", "SpltNetworksCreatedContainers",
            "SpltNetworksContainersType", "SpltNetworksTypeUsage" })
        {
            string key = $"{id}.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name";
            XElement? entry = document.Descendants("data").SingleOrDefault(element => (string?)element.Attribute("name") == key);
            Assert.IsNotNull(entry);
            Assert.IsFalse(string.IsNullOrWhiteSpace(entry.Element("value")?.Value));
        }
    }

    private static string ReadRepositorySourceFile(string relativePath)
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string project = Path.Combine(directory.FullName, @"src\WslContainersDesktop.App\WslContainersDesktop.App.csproj");
            if (File.Exists(project)) return File.ReadAllText(Path.Combine(directory.FullName, relativePath));
        }
        Assert.Fail("Could not locate repository root.");
        return "";
    }
}
