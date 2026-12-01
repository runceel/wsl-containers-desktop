using WslContainersDesktop_App.Localization;

namespace WslContainersDesktop_App_Tests.Localization;

[TestClass]
public sealed class XamlResourcePathTests
{
    [TestMethod]
    [DataRow("DashboardPageTitle.Text", "DashboardPageTitle/Text")]
    [DataRow("SpltNetworksNameDriver.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name",
        "SpltNetworksNameDriver/[using:Microsoft.UI.Xaml.Automation]AutomationProperties/Name")]
    [DataRow("BtnStart.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip",
        "BtnStart/[using:Microsoft.UI.Xaml.Controls]ToolTipService/ToolTip")]
    public void FromKey_XamlPropertyKey_PreservesNamespaceDots(string key, string expected)
    {
        Assert.AreEqual(expected, XamlResourcePath.FromKey(key));
    }
}
