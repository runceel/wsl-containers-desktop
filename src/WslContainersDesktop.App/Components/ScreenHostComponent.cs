using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Hosting;
using Microsoft.UI.Xaml;

namespace WslContainersDesktop_App.Components;

/// <summary>Defers native screen-host creation until the route is mounted.</summary>
public sealed record ScreenHostProps<THost>(Func<THost> Create) where THost : FrameworkElement, IDisposable;

/// <summary>Owns native dialog and loaded-event interop for one mounted Reactor route.</summary>
public sealed class ScreenHostComponent<THost> : Component<ScreenHostProps<THost>>
    where THost : FrameworkElement, IDisposable
{
    private readonly Func<FrameworkElement> _createHost;
    private THost? _host;

    /// <summary>Keeps the native factory stable across controlled shell updates.</summary>
    public ScreenHostComponent() => _createHost = () => _host = Props.Create();

    /// <summary>Builds native screen interop without owning shared runtime operations.</summary>
    public override Element Render()
    {
        UseEffect(() => () =>
        {
            _host?.Dispose();
            _host = null;
        }, this);
        return new XamlHostElement(_createHost);
    }
}
