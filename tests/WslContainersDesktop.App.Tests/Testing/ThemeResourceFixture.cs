using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Markup;

namespace WslContainersDesktop_App_Tests.Testing;

internal sealed class ThemeResourceFixture : IDisposable
{
    private readonly ResourceDictionary _resources;
    private bool _disposed;

    internal ThemeResourceFixture()
    {
        _resources = LoadAppResources();
        Application.Current.Resources.MergedDictionaries.Add(_resources);
        Theme.NotifyResourcesChanged();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        Application.Current.Resources.MergedDictionaries.Remove(_resources);
        Theme.NotifyResourcesChanged();
    }

    private static ResourceDictionary LoadAppResources()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            string path = Path.Combine(directory.FullName, @"src\WslContainersDesktop.App\Themes\AppThemeResources.xaml");
            if (File.Exists(path))
            {
                return (ResourceDictionary)XamlReader.Load(File.ReadAllText(path));
            }
            directory = directory.Parent;
        }
        throw new FileNotFoundException("The production theme dictionary was not found.");
    }
}
