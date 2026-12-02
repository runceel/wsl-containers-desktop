using System.Xml.Linq;

namespace WslContainersDesktop_App_Tests.Pages;

[TestClass]
public sealed class ContainersResourceTests
{
    [TestMethod]
    public void Resources_ActionButtonsAndSplitters_PreserveLocalizedAccessibilityKeys()
    {
        XDocument document = XDocument.Load(FindResourcesFile());
        XElement? Entry(string name) =>
            document.Descendants("data").SingleOrDefault(element => (string?)element.Attribute("name") == name);
        Assert.IsNull(Entry("BtnStart.Content"));
        Assert.IsNull(Entry("BtnStop.Content"));
        (string Name, string? Value)[] expected =
        [
            ("BtnStart.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip", "Start"),
            ("BtnStart.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name", null),
            ("BtnStop.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip", "Stop"),
            ("BtnStop.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name", null),
            ("BtnMoreActions.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip", null),
            ("BtnMoreActions.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name", null),
            ("SpltContainersNameImage.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name", null),
            ("SpltContainersImageState.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name", null),
            ("SpltContainersStateCreated.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name", null),
        ];
        foreach (var (name, value) in expected)
        {
            XElement? entry = Entry(name);
            Assert.IsNotNull(entry, name);
            string? actual = entry.Element("value")?.Value;
            Assert.IsFalse(string.IsNullOrWhiteSpace(actual), name);
            if (value is not null) Assert.AreEqual(value, actual, name);
        }
    }

    internal static string FindResourcesFile()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            string path = Path.Combine(directory.FullName, @"src\WslContainersDesktop.App\Strings\en-US\Resources.resw");
            if (File.Exists(path)) return path;
            directory = directory.Parent;
        }
        throw new FileNotFoundException("The production container resources were not found.");
    }
}
