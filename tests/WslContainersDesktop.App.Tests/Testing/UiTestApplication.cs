using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using WslContainersDesktop_App.WslContainersDesktop_App_XamlTypeInfo;

namespace WslContainersDesktop_App_Tests.Testing;

/// <summary>
/// Provides the XAML application used by WinUI tests.
/// </summary>
public sealed partial class UiTestApplication : Application, IXamlMetadataProvider
{
    private readonly XamlMetaDataProvider _metadata = new();
    private readonly Window _lifetimeWindow;

    /// <summary>
    /// Initializes the test application and keeps its shared UI dispatcher alive.
    /// </summary>
    public UiTestApplication()
    {
        ResourceManagerRequested += (_, args) =>
            args.CustomResourceManager = new Microsoft.Windows.ApplicationModel.Resources.ResourceManager(
                Path.Combine(AppContext.BaseDirectory, "WslContainersDesktop.App.Tests.pri"));
        _lifetimeWindow = new Window();
        _lifetimeWindow.Activate();
        _lifetimeWindow.AppWindow.Hide();
        Resources = new ResourceDictionary();
        Resources.MergedDictionaries.Add(new XamlControlsResources());
    }

    /// <summary>Resolves control metadata through the XAML compiler's provider.</summary>
    public IXamlType GetXamlType(Type type) => _metadata.GetXamlType(type);

    /// <summary>Resolves named control metadata through the XAML compiler's provider.</summary>
    public IXamlType GetXamlType(string fullName) => _metadata.GetXamlType(fullName);

    /// <summary>Gets the compiler's XAML namespace mappings.</summary>
    public XmlnsDefinition[] GetXmlnsDefinitions() => _metadata.GetXmlnsDefinitions();
}
