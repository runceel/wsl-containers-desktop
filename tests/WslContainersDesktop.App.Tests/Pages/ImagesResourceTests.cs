using System.Xml.Linq;

namespace WslContainersDesktop_App_Tests.Pages;

[TestClass]
public sealed class ImagesResourceTests
{
    [TestMethod]
    public void Resources_SplitterAttachedNames_UseNonemptyLocalizedKeys()
    {
        DirectoryInfo? root = new(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName,
            @"src\WslContainersDesktop.App\WslContainersDesktop.App.csproj")))
            root = root.Parent;
        Assert.IsNotNull(root, "Could not locate repository root.");
        XDocument document = XDocument.Load(Path.Combine(root.FullName,
            @"src\WslContainersDesktop.App\Strings\en-US\Resources.resw"));
        foreach (string id in new[] { "SpltImagesNameId", "SpltImagesIdSize", "SpltImagesSizeCreated" })
        {
            string key = $"{id}.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name";
            XElement? entry = document.Descendants("data").SingleOrDefault(element => (string?)element.Attribute("name") == key);
            Assert.IsNotNull(entry);
            Assert.IsFalse(string.IsNullOrWhiteSpace(entry.Element("value")?.Value));
        }
    }
}
