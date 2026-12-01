using WslContainersDesktop_App.Navigation;

namespace WslContainersDesktop_App.State;

/// <summary>Immutable top-level selection shared by navigation and deep actions.</summary>
public sealed record NavigationState
{
    /// <summary>Gets the selected top-level page.</summary>
    public NavigationPageKey CurrentPageKey { get; init; } = NavigationPageKey.Dashboard;

    /// <summary>Gets the current controlled state of the adaptive native pane.</summary>
    public bool IsPaneOpen { get; init; } = true;
}

/// <summary>Typed top-level navigation transitions.</summary>
public abstract record NavigationAction
{
    /// <summary>Selects an existing page without building a history stack.</summary>
    public sealed record Selected(NavigationPageKey PageKey) : NavigationAction;

    /// <summary>Synchronizes title-bar toggles and native adaptive changes.</summary>
    public sealed record PaneChanged(bool IsOpen) : NavigationAction;
}

/// <summary>Reduces top-level selections without native controls or routing I/O.</summary>
public static class NavigationReducer
{
    /// <summary>Applies a typed selection.</summary>
    public static NavigationState Reduce(NavigationState state, NavigationAction action)
    {
        if (action is NavigationAction.PaneChanged pane)
            return state.IsPaneOpen == pane.IsOpen ? state : state with { IsPaneOpen = pane.IsOpen };
        if (action is not NavigationAction.Selected selected) return state;
        NavigationPageKey key = selected.PageKey.EnsureDefined(nameof(selected.PageKey));
        return state.CurrentPageKey == key ? state : state with { CurrentPageKey = key };
    }
}

/// <summary>Shares the selected route independently of mounted hosts.</summary>
public sealed class NavigationSession
{
    /// <summary>Creates a navigation session with the existing default landing page.</summary>
    public NavigationSession(NavigationPageKey initialPageKey = NavigationPageKey.Dashboard)
    {
        initialPageKey.EnsureDefined(nameof(initialPageKey));
        Store = new(new NavigationState { CurrentPageKey = initialPageKey }, NavigationReducer.Reduce);
    }

    /// <summary>Gets the stable immutable navigation store.</summary>
    public StateStore<NavigationState, NavigationAction> Store { get; }

    /// <summary>Selects a defined top-level page.</summary>
    public void NavigateTo(NavigationPageKey pageKey) => Store.Dispatch(new NavigationAction.Selected(pageKey));

    /// <summary>Publishes the native pane state without changing the route.</summary>
    public void SetPaneOpen(bool isOpen) => Store.Dispatch(new NavigationAction.PaneChanged(isOpen));
}
