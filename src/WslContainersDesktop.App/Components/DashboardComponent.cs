using System.Collections.Immutable;
using System.Globalization;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using WslContainersDesktop.Domain;
using WslContainersDesktop_App.Formatting;
using WslContainersDesktop_App.Navigation;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App.Tables;
using static Microsoft.UI.Reactor.Factories;

namespace WslContainersDesktop_App.Components;

/// <summary>Renders dashboard state and dispatches typed resource navigation.</summary>
public sealed class DashboardComponent(DashboardRuntime runtime, NavigationSession navigation,
    ContainerDetailsRuntime details, ContainerLogsRuntime logs, TableColumnLayout layout,
    Func<string, string> resource) : Component
{
    /// <summary>Builds the dashboard without owning its shared operations.</summary>
    public override Element Render()
    {
        DashboardState state = UseExternalStore(runtime.Store.Subscribe, runtime.Store.GetSnapshot);
        // Hide the previous rows while loading without resetting the keyed native source.
        Ref<ImmutableArray<ContainerResourceUsage>> displayedRows = UseRef(state.ContainerStats);
        if (!state.IsStatsLoading) displayedRows.Current = state.ContainerStats;
        string[] splitters = ["SpltDashboardStatsNameCpu", "SpltDashboardStatsCpuMemory"];
        Element table = Component<VirtualizedTableComponent<ContainerResourceUsage>, VirtualizedTableProps<ContainerResourceUsage>>(
            new(layout, displayedRows.Current, row => row.ContainerId,
                new[] { "Name", "Cpu", "Memory" }
                    .Select(name => TextBlock(resource($"TxtDashboardStatsColumn{name}.Text")).SemiBold()).ToArray(),
                row =>
                {
                    var formatted = new DashboardStatsRow(row);
                    return
                    [
                        TextBlock(row.Name).VerticalAlignment(VerticalAlignment.Center),
                        TextBlock(formatted.CpuText).VerticalAlignment(VerticalAlignment.Center),
                        TextBlock(formatted.MemoryText).VerticalAlignment(VerticalAlignment.Center),
                    ];
                },
                row => HStack(8,
                    Button(resource("BtnDashboardStatsDetails.Content"), async () => await OpenDetailsAsync(row.ContainerId))
                        .AutomationId($"BtnDashboardStatsDetails_{row.ContainerId}").VerticalAlignment(VerticalAlignment.Center),
                    Button(resource("BtnDashboardStatsLogs.Content"), async () => await OpenLogsAsync(row.ContainerId))
                        .AutomationId($"BtnDashboardStatsLogs_{row.ContainerId}").VerticalAlignment(VerticalAlignment.Center)),
                "LstDashboardStats", splitters,
                splitters.Select(id => resource($"{id}.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name")).ToArray())
            {
                HeaderPadding = new(8, 4, 8, 4), RowPadding = new(8), RowSpacing = 0, HasSurface = false,
            });

        return Grid(columns: [GridSize.Star()], rows: [GridSize.Auto, GridSize.Auto, GridSize.Star()],
                Border(Grid(columns: [GridSize.Px(4), GridSize.Star(), GridSize.Auto, GridSize.Auto], rows: [GridSize.Auto],
                    Border(TextBlock("")).ApplyStyle("WslContainersHeaderAccentStyle").Grid(row: 0, column: 0),
                    VStack(
                        TextBlock(resource("DashboardPageTitle.Text")).ApplyStyle("TitleTextBlockStyle"),
                        TextBlock(resource("DashboardPageDescription.Text"))).Grid(row: 0, column: 1),
                    ProgressRing().Width(24).Height(24).AutomationId("PrgDashboardRefreshing")
                        .IsActive(state.IsRefreshing).IsVisible(state.IsRefreshing)
                        .VerticalAlignment(VerticalAlignment.Center).Grid(row: 0, column: 2),
                    Button(resource("BtnRefreshDashboard.Content"), async () => await runtime.RunFromUiAsync(runtime.RefreshAsync))
                        .AutomationId("BtnRefreshDashboard").IsEnabled(!state.IsRefreshing)
                        .VerticalAlignment(VerticalAlignment.Bottom).Grid(row: 0, column: 3))
                    .Set(grid => grid.ColumnSpacing = 16))
                    .ApplyStyle("WslContainersSurfaceStyle").Grid(row: 0, column: 0),
                Grid(columns: Enumerable.Repeat(GridSize.Star(), 5).ToArray(), rows: [GridSize.Auto],
                    CountCard("RunningContainers", state.RunningContainerCount, state.ContainerCountErrorMessage, NavigationPageKey.Containers)
                        .Grid(row: 0, column: 0),
                    CountCard("StoppedContainers", state.StoppedContainerCount, state.ContainerCountErrorMessage, NavigationPageKey.Containers)
                        .Grid(row: 0, column: 1),
                    CountCard("Images", state.ImageCount, state.ImageCountErrorMessage, NavigationPageKey.Images)
                        .Grid(row: 0, column: 2),
                    CountCard("Volumes", state.VolumeCount, state.VolumeCountErrorMessage, NavigationPageKey.Volumes)
                        .Grid(row: 0, column: 3),
                    CountCard("Networks", state.NetworkCount, state.NetworkCountErrorMessage, NavigationPageKey.Networks)
                        .Grid(row: 0, column: 4))
                    .Set(grid => grid.ColumnSpacing = 12).Grid(row: 1, column: 0),
                Border(Grid(columns: [GridSize.Star()], rows: [GridSize.Auto, GridSize.Auto, GridSize.Star()],
                    TextBlock(resource("DashboardStatsTitle.Text")).ApplyStyle("BodyStrongTextBlockStyle").Grid(row: 0, column: 0),
                    (InfoBar(message: state.StatsErrorMessage) with { IsOpen = state.StatsErrorMessage is not null })
                        .Error().IsClosable(false).AutomationId("InfoBarDashboardStatsError").Grid(row: 1, column: 0),
                    Grid(columns: [GridSize.Star()], rows: [GridSize.Star()],
                        table.IsVisible(!state.IsStatsLoading),
                        TextBlock(resource("TxtDashboardStatsEmptyState.Text")).AutomationId("TxtDashboardStatsEmptyState")
                            .HorizontalAlignment(HorizontalAlignment.Center).VerticalAlignment(VerticalAlignment.Center)
                            .IsVisible(state.IsStatsEmpty),
                        HStack(12,
                            ProgressRing().Width(20).Height(20).IsActive(state.IsStatsLoading).AutomationId("RingDashboardStatsLoading"),
                            TextBlock(resource("TxtDashboardStatsLoading.Text")).VerticalAlignment(VerticalAlignment.Center))
                            .AutomationId("PanelDashboardStatsLoading")
                            .HorizontalAlignment(HorizontalAlignment.Center).VerticalAlignment(VerticalAlignment.Center)
                            .IsVisible(state.IsStatsLoading)).Grid(row: 2, column: 0))
                    .Set(grid => grid.RowSpacing = 8))
                    .ApplyStyle("WslContainersSurfaceStyle").Grid(row: 2, column: 0))
            .Padding(new Thickness(24, 16, 24, 16)).Set(grid => grid.RowSpacing = 16);
    }

    private Element CountCard(string name, int? count, string? error, NavigationPageKey pageKey) =>
        Button(VStack(4,
                TextBlock(count?.ToString(CultureInfo.CurrentCulture) ?? "\u2014").ApplyStyle("SubtitleTextBlockStyle"),
                TextBlock(resource($"LblDashboard{name}.Text")).ApplyStyle("CaptionTextBlockStyle"),
                TextBlock(error ?? "").ApplyStyle("CaptionTextBlockStyle").Foreground(new ThemeRef("SystemFillColorCriticalBrush"))
                    .Set(text => text.TextWrapping = TextWrapping.Wrap).IsVisible(error is not null)),
                () => navigation.NavigateTo(pageKey))
            .AutomationId($"BtnDashboard{name}").Padding(16)
            .HorizontalAlignment(HorizontalAlignment.Stretch)
            .Set(button => button.HorizontalContentAlignment = HorizontalAlignment.Stretch);

    private async Task OpenDetailsAsync(string id)
    {
        navigation.NavigateTo(NavigationPageKey.Containers);
        await details.RunFromUiAsync(() => details.OpenAsync(id));
    }

    private async Task OpenLogsAsync(string id)
    {
        navigation.NavigateTo(NavigationPageKey.Containers);
        await logs.RunFromUiAsync(() => logs.OpenAsync(id));
    }
}
