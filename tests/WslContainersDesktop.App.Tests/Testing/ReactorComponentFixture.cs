using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Hosting;
using Microsoft.UI.Xaml;

namespace WslContainersDesktop_App_Tests.Testing;

internal sealed class ReactorComponentFixture : IDisposable
{
    private readonly ThemeResourceFixture _resources = new();
    private readonly Window _window;
    private bool _disposed;
    internal ReactorHostControl Host { get; } = new();
    internal ReactorComponentFixture(Component component) : this(host => host.Mount(component)) { }
    internal static ReactorComponentFixture Create<TComponent, TProps>(TProps props)
        where TComponent : Component<TProps>, new() =>
        new(host => host.Mount(_ => Factories.Component<TComponent, TProps>(props)));
    private ReactorComponentFixture(Action<ReactorHostControl> mount)
    {
        mount(Host);
        _window = new Window { Content = Host };
        _window.Activate();
        _window.AppWindow.Hide();
    }
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Host.Dispose();
        _window.Close();
        _resources.Dispose();
    }
}
