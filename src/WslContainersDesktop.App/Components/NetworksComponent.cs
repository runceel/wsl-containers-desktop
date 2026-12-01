using System.Globalization;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App.Tables;
using static Microsoft.UI.Reactor.Factories;

namespace WslContainersDesktop_App.Components;

/// <summary>Renders shared network state with virtualized immutable rows.</summary>
public sealed class NetworksComponent(NetworksRuntime runtime, TableColumnLayout layout,
    Func<string, string> resource, Func<string, Task<bool>> confirmDelete) : Component
{
    private readonly ControlledTextInput _input = new(
        () => runtime.Store.GetSnapshot().NewNetworkName,
        value =>
        {
            if (!runtime.IsShuttingDown) runtime.Store.Dispatch(new NetworksAction.InputChanged(value));
        });

    /// <summary>Builds the network screen.</summary>
    public override Element Render()
    {
        NetworksState state = UseExternalStore(runtime.Store.Subscribe, runtime.Store.GetSnapshot);
        Ref<bool> disposed = UseRef(false);
        UseEffect(() => () =>
        {
            disposed.Current = true;
            _input.Dispose();
        }, runtime);

        string[] splitters = ["SpltNetworksNameDriver", "SpltNetworksDriverCreated", "SpltNetworksCreatedContainers",
            "SpltNetworksContainersType", "SpltNetworksTypeUsage"];
        Element table = Component<VirtualizedTableComponent<NetworkRowState>, VirtualizedTableProps<NetworkRowState>>(
            new(layout, state.Networks, row => row.Name,
                new[] { "Name", "Driver", "CreatedAt", "Containers", "Type", "Usage" }
                    .Select(name => TextBlock(resource($"TxtNetworkColumn{name}.Text")).SemiBold()).ToArray(),
                row =>
                [
                    TextBlock(row.Name).VerticalAlignment(VerticalAlignment.Center),
                    TextBlock(row.Driver).VerticalAlignment(VerticalAlignment.Center),
                    TextBlock(row.CreatedAt == DateTimeOffset.MinValue ? "Unknown" : row.CreatedAt.ToString("u", CultureInfo.InvariantCulture))
                        .VerticalAlignment(VerticalAlignment.Center),
                    TextBlock(row.ConnectedContainerNames.Length.ToString(CultureInfo.InvariantCulture)).VerticalAlignment(VerticalAlignment.Center),
                    TextBlock(row.TypeText).VerticalAlignment(VerticalAlignment.Center),
                    TextBlock(row.UsageText).VerticalAlignment(VerticalAlignment.Center),
                ],
                row => HStack(4, Button(resource("BtnDeleteNetwork.Content"), async () => await DeleteAsync(row.Name, disposed))
                    .AutomationId($"BtnDeleteNetwork_{row.Name}")
                    .IsEnabled(!row.IsSystem && !row.IsInUse && !state.BusyNames.Contains(row.Name))
                    .VerticalAlignment(VerticalAlignment.Center)),
                "LstNetworks", splitters,
                splitters.Select(id => resource($"{id}.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name")).ToArray()));

        return Grid(columns: [GridSize.Star()],
                rows: [GridSize.Auto, GridSize.Auto, GridSize.Auto, GridSize.Star()],
                Border(Grid(columns: [GridSize.Px(4), GridSize.Star(), GridSize.Auto], rows: [GridSize.Auto],
                    Border(TextBlock("")).ApplyStyle("WslContainersHeaderAccentStyle").Grid(row: 0, column: 0),
                    VStack(
                        TextBlock(resource("NetworksPageTitle.Text")).ApplyStyle("TitleTextBlockStyle"),
                        TextBlock(resource("NetworksPageDescription.Text"))).Grid(row: 0, column: 1),
                    Button(resource("BtnRefreshNetworks.Content"), async () => await runtime.RunFromUiAsync(runtime.RefreshAsync))
                        .AutomationId("BtnRefreshNetworks").VerticalAlignment(VerticalAlignment.Bottom).Grid(row: 0, column: 2))
                    .Set(grid => grid.ColumnSpacing = 16))
                    .ApplyStyle("WslContainersSurfaceStyle").Grid(row: 0, column: 0),
                HStack(8,
                    new TextBoxElement(PlaceholderText: resource("TxtNewNetworkName.PlaceholderText"))
                        { Header = resource("TxtNewNetworkName.Header") }
                        .Width(320).AutomationId("TxtNewNetworkName").IsEnabled(state.CanCreate).Set(_input.Apply),
                    Button(resource("BtnCreateNetwork.Content"), async () => await runtime.RunFromUiAsync(runtime.CreateAsync))
                        .AutomationId("BtnCreateNetwork").IsEnabled(state.CanCreate).VerticalAlignment(VerticalAlignment.Bottom),
                    ProgressRing().Width(24).Height(24).AutomationId("PrgCreateNetwork")
                        .IsActive(state.IsCreating).IsVisible(state.IsCreating).VerticalAlignment(VerticalAlignment.Bottom))
                    .Grid(row: 1, column: 0),
                VStack(8,
                    (InfoBar(message: state.ErrorMessage) with { IsOpen = !string.IsNullOrEmpty(state.ErrorMessage) })
                        .Error().IsClosable(false).AutomationId("InfoBarNetworkError"),
                    (InfoBar(message: state.StatusMessage) with { IsOpen = !string.IsNullOrEmpty(state.StatusMessage) })
                        .Success().IsClosable(false).AutomationId("InfoBarNetworkStatus"))
                    .Grid(row: 2, column: 0),
                Grid(columns: [GridSize.Star()], rows: [GridSize.Auto, GridSize.Star()],
                    (InfoBar(title: resource("InfoBarNoUserNetworks.Title"), message: resource("InfoBarNoUserNetworks.Message"))
                        with { IsOpen = state.IsNoUserNetworksInfoVisible })
                        .IsClosable(false).AutomationId("InfoBarNoUserNetworks").Grid(row: 0, column: 0),
                    Grid(columns: [GridSize.Star()], rows: [GridSize.Star()],
                        table.IsVisible(!state.IsEmpty),
                        Border(TextBlock(resource("TxtNetworksEmptyState.Text")).AutomationId("TxtNetworksEmptyState")
                            .HorizontalAlignment(HorizontalAlignment.Center).VerticalAlignment(VerticalAlignment.Center))
                            .ApplyStyle("WslContainersSurfaceStyle").Padding(0).AutomationId("BorderNetworksEmptyState")
                            .IsVisible(state.IsEmpty)).Grid(row: 1, column: 0))
                    .Set(grid => grid.RowSpacing = 8).Grid(row: 3, column: 0))
            .Padding(new Thickness(24, 16, 24, 16)).Set(grid => grid.RowSpacing = 16);
    }

    private async Task DeleteAsync(string name, Ref<bool> disposed)
    {
        try
        {
            if (!disposed.Current && !runtime.IsShuttingDown && await confirmDelete(name)
                && !disposed.Current && !runtime.IsShuttingDown)
                await runtime.RunFromUiAsync(() => runtime.DeleteAsync(name));
        }
        catch (Exception error)
        {
            if (disposed.Current || runtime.IsShuttingDown)
                System.Diagnostics.Trace.TraceError("Network deletion confirmation failed after host disposal: {0}", error);
            else
                runtime.Store.Dispatch(new NetworksAction.Failed(error.Message));
        }
    }
}
