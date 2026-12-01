using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using WslContainersDesktop_App.Navigation;
using WslContainersDesktop_App.State;
using static Microsoft.UI.Reactor.Factories;

namespace WslContainersDesktop_App.Components;

/// <summary>Renders typed screen routes inside the native adaptive navigation control.</summary>
public sealed class ShellComponent(NavigationSession navigation,
    IReadOnlyDictionary<NavigationPageKey, Func<Element>> screens, Func<string, string> resource) : Component
{
    private static readonly (NavigationPageKey Key, string Tag, string Glyph)[] Routes =
    [
        (NavigationPageKey.Dashboard, "Dashboard", "\uE80A"),
        (NavigationPageKey.Containers, "Containers", "\uE80F"),
        (NavigationPageKey.Images, "Images", "\uE8B1"),
        (NavigationPageKey.Volumes, "Volumes", "\uE8B7"),
        (NavigationPageKey.Networks, "Networks", "\uE774"),
        (NavigationPageKey.Settings, "Settings", "\uE713"),
    ];

    /// <summary>Builds the controlled shell without owning shared runtimes.</summary>
    public override Element Render()
    {
        NavigationState state = UseExternalStore(navigation.Store.Subscribe, navigation.Store.GetSnapshot);
        NavigationViewItemData[] items = Routes.Select(route =>
            new NavigationViewItemData(resource($"NavItem{route.Tag}.Content"), Tag: route.Tag)).ToArray();
        string selectedTag = Routes.Single(route => route.Key == state.CurrentPageKey).Tag;
        Element content = screens[state.CurrentPageKey]() with { Key = selectedTag };
        return (NavigationView(items, content: content) with
        {
            SelectedTag = selectedTag,
            OnSelectedTagChanged = tag =>
            {
                if (tag is not null)
                    navigation.NavigateTo(Routes.Single(route => route.Tag == tag).Key);
            },
            IsSettingsVisible = false,
            IsBackButtonVisible = NavigationViewBackButtonVisible.Collapsed,
            IsPaneToggleButtonVisible = false,
            IsPaneOpen = state.IsPaneOpen,
            OnPaneOpenChanged = navigation.SetPaneOpen,
            PaneDisplayMode = NavigationViewPaneDisplayMode.Auto,
        }).Set(view =>
        {
            foreach (NavigationViewItem item in view.MenuItems.OfType<NavigationViewItem>())
            {
                var route = Routes.Single(route => route.Tag == item.Tag as string);
                AutomationProperties.SetAutomationId(item, $"NavItem{route.Tag}");
                if (item.Icon is not FontIcon icon || icon.Glyph != route.Glyph)
                    item.Icon = new FontIcon { Glyph = route.Glyph };
            }
        });
    }
}
