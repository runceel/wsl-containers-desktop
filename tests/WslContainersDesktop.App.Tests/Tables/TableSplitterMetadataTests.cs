using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Markup;
using Microsoft.VisualStudio.TestTools.UnitTesting.AppContainer;
using WslContainersDesktop_App.Tables;
using static WslContainersDesktop_App_Tests.Testing.NativeUiTest;

namespace WslContainersDesktop_App_Tests.Tables;

[TestClass]
[DoNotParallelize]
public sealed class TableSplitterMetadataTests
{
    [UITestMethod]
    public Task GeneratedMetadata_CustomSplitter_PreservesNativeStyleTypeHierarchy() => RunOnUIThreadAsync(() =>
    {
        var provider = (IXamlMetadataProvider)Application.Current;
        IXamlType? type = provider.GetXamlType(typeof(TableColumnSplitter));
        Assert.IsNotNull(type, "Native styling needs the custom control's metadata after the last screen XAML is removed.");
        Assert.AreEqual(typeof(TableColumnSplitter), type.UnderlyingType);
        Assert.AreEqual(typeof(GridSplitter), type.BaseType.UnderlyingType);
        return Task.CompletedTask;
    });
}
