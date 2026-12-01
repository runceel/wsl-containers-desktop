using System.Xml.Linq;
using WslContainersDesktop_App.Hosting;

namespace WslContainersDesktop_App_Tests.Pages;

[TestClass]
public sealed class SettingsResourceTests
{
    [TestMethod]
    public void AppVersionLabelResource_English_UsesLocalizedText()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            string path = Path.Combine(directory.FullName, @"src\WslContainersDesktop.App\Strings\en-US\Resources.resw");
            if (File.Exists(path))
            {
                XDocument resources = XDocument.Load(path);
                Assert.AreEqual("App version:", resources.Root!.Elements("data")
                    .Single(element => (string?)element.Attribute("name") == "TxtAppVersionLabel.Text")
                    .Element("value")!.Value);
                return;
            }
            directory = directory.Parent;
        }
        Assert.Fail("The production resource file was not found.");
    }

    [TestMethod]
    public void FormatPackageVersion_Components_ReturnsFourPartVersion()
    {
        Assert.AreEqual("1.2.3.4", SettingsScreenHost.FormatPackageVersion(1, 2, 3, 4));
        Assert.AreEqual("10.20.30.40", SettingsScreenHost.FormatPackageVersion(10, 20, 30, 40));
    }
}
