using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using WslContainersDesktop.Domain;
using WslContainersDesktop_App.Formatting;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App.Tables;
using static Microsoft.UI.Reactor.Factories;

namespace WslContainersDesktop_App.Components;

/// <summary>Renders container rows and the shared auxiliary sessions.</summary>
public sealed class ContainersComponent(ContainerListRuntime runtime, ContainerDetailsRuntime details,
    ContainerLogsRuntime logs, ContainerShellRuntime shell, TableColumnLayout layout,
    Func<string, string> resource, Func<Container, Task<bool>> confirmDelete,
    Action openLogsWindow, Action openShellWindow, Func<ContainerBulkRequest, Task<bool>>? confirmBulkStop = null,
    Func<Container, Task>? openSimpleShell = null, Func<Container, Task>? openTerminal = null) : Component
{
    private readonly ControlledTextInput _search = new(
        () => runtime.Store.GetSnapshot().SearchText,
        text => runtime.Store.Dispatch(new ContainerListAction.SearchChanged(text)));

    /// <summary>Builds the container screen.</summary>
    public override Element Render()
    {
        ContainerListState state = UseExternalStore(runtime.Store.Subscribe, runtime.Store.GetSnapshot);
        UseEffect(() => () => _search.Dispose(), this);
        var visible = state.VisibleContainers;
        string DisplayState(Container row)
        {
            string key = ContainerDisplayStateResourceKeySelector.GetResourceKey(
                new(row.State, state.PendingOperations.GetValueOrDefault(row.Id)));
            return key.Length == 0 ? "" : resource(key);
        }
        string[] splitters = ["SpltContainersNameImage", "SpltContainersImageState", "SpltContainersStateCreated"];
        Element table = Component<VirtualizedTableComponent<Container>, VirtualizedTableProps<Container>>(
            new(layout, visible, ContainerIdentity.Key,
                new[] { "Name", "Image", "State", "CreatedAt" }
                    .Select(name => TextBlock(resource($"TxtColumnHeader{name}.Text")).SemiBold()).ToArray(),
                row =>
                [
                    Grid(columns: [GridSize.Auto, GridSize.Star()], rows: [GridSize.Auto],
                        new CheckBoxElement(state.SelectedIds.Contains(row.Id),
                            selected => runtime.Store.Dispatch(new ContainerListAction.SelectionChanged(row.Id, selected)))
                            .AutomationId($"ChkContainer_{row.Id}")
                            .AutomationName(string.Format(resource("ContainersSelectRow"), row.Name, row.Id))
                            .IsEnabled(!state.IsBulkRunning && !state.PendingOperations.ContainsKey(row.Id))
                            .Width(40).Set(control => control.MinWidth = 40).Grid(row: 0, column: 0),
                        Cell(row.Name).Grid(row: 0, column: 1)).Set(grid => grid.ColumnSpacing = 8),
                    Cell(row.Image),
                    Cell(DisplayState(row)),
                    Cell(row.CreatedAt.LocalDateTime.ToString("yyyy-MM-dd HH:mm")),
                ],
                row => Component<ContainerActionsComponent, ContainerActionsProps>(
                    new(row, state.PendingOperations.GetValueOrDefault(row.Id), runtime, details, logs, shell, resource, confirmDelete,
                        state.IsBulkRunning, openSimpleShell, openTerminal)),
                "LstContainers", splitters,
                splitters.Select(id => resource($"{id}.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name")).ToArray()));
        Element panel = Component<ContainerPanelsComponent, ContainerPanelsProps>(
            new(details, logs, shell, resource, openLogsWindow, openShellWindow, openTerminal));
        return Grid(columns: [GridSize.Star()], rows: [GridSize.Auto, GridSize.Auto, GridSize.Auto, GridSize.Star()],
                Border(Grid(columns: [GridSize.Px(4), GridSize.Star(), GridSize.Auto], rows: [GridSize.Auto],
                        Border(TextBlock("")).ApplyStyle("WslContainersHeaderAccentStyle").Grid(row: 0, column: 0),
                        VStack(
                            TextBlock(resource("ContainersPageTitle.Text")).AutomationId("TxtPageTitle").ApplyStyle("TitleTextBlockStyle"),
                            TextBlock(resource("ContainersPageDescription.Text")).AutomationId("TxtPageDescription")).Grid(row: 0, column: 1),
                        Button(resource("BtnRefresh.Content"), async () => await runtime.RunFromUiAsync(runtime.RefreshAsync))
                            .AutomationId("BtnRefresh").VerticalAlignment(VerticalAlignment.Bottom).Grid(row: 0, column: 2))
                    .Set(grid => grid.ColumnSpacing = 16))
                    .ApplyStyle("WslContainersSurfaceStyle").Grid(row: 0, column: 0),
                Grid(columns: [GridSize.Star(), GridSize.Auto, GridSize.Auto], rows: [GridSize.Auto],
                    new TextBoxElement(PlaceholderText: resource("ContainersSearchPlaceholder"))
                        { Header = resource("ContainersSearchLabel") }
                        .AutomationId("TxtContainerSearch").AutomationName(resource("ContainersSearchLabel"))
                        .IsEnabled(!state.IsBulkRunning).Set(_search.Apply).Grid(row: 0, column: 0),
                    VStack(4, TextBlock(resource("ContainersFilterLabel")),
                        new ComboBoxElement(Enum.GetNames<ContainerStateFilter>().Select(value => resource($"ContainersFilter{value}")).ToArray(),
                            (int)state.StateFilter, index =>
                            {
                                if (index >= 0) runtime.Store.Dispatch(new ContainerListAction.FilterChanged((ContainerStateFilter)index));
                            }).AutomationId("CmbContainerStateFilter").AutomationName(resource("ContainersFilterLabel"))
                            .IsEnabled(!state.IsBulkRunning))
                        .Grid(row: 0, column: 1),
                    VStack(4, TextBlock(resource("ContainersSortLabel")),
                        new ComboBoxElement(Enum.GetNames<ContainerSortOrder>().Select(value => resource($"ContainersSort{value}")).ToArray(),
                            (int)state.SortOrder, index =>
                            {
                                if (index >= 0) runtime.Store.Dispatch(new ContainerListAction.SortChanged((ContainerSortOrder)index));
                            }).AutomationId("CmbContainerSort").AutomationName(resource("ContainersSortLabel")))
                        .Grid(row: 0, column: 2))
                    .Set(grid => grid.ColumnSpacing = 8).Grid(row: 1, column: 0),
                VStack(4,
                    Component<ContainerBulkActionsComponent, ContainerBulkActionsProps>(new(runtime, resource, confirmBulkStop)),
                    (InfoBar(message: state.ErrorMessage) with { IsOpen = !string.IsNullOrEmpty(state.ErrorMessage) })
                        .Error().IsClosable(false).AutomationId("InfoBarError")).Grid(row: 2, column: 0),
                Grid(columns: [GridSize.Star(), GridSize.Auto], rows: [GridSize.Star()],
                        table.IsVisible(visible.Length > 0).Grid(row: 0, column: 0),
                        TextBlock(resource("ContainersNoMatches")).AutomationId("TxtContainerNoMatches")
                            .HorizontalAlignment(HorizontalAlignment.Center).VerticalAlignment(VerticalAlignment.Center)
                            .IsVisible(!state.IsEmpty && visible.IsEmpty).Grid(row: 0, column: 0),
                        Border(VStack(8,
                                TextBlock(resource("TxtEmptyStateTitle.Text")).AutomationId("TxtEmptyStateTitle")
                                    .HorizontalAlignment(HorizontalAlignment.Center).ApplyStyle("SubtitleTextBlockStyle"),
                                TextBlock(resource("TxtEmptyStateDescription.Text")).AutomationId("TxtEmptyStateDescription")
                                    .HorizontalAlignment(HorizontalAlignment.Center)))
                            .ApplyStyle("WslContainersSurfaceStyle").Padding(24)
                            .HorizontalAlignment(HorizontalAlignment.Center).VerticalAlignment(VerticalAlignment.Center)
                            .IsVisible(state.IsEmpty).Grid(row: 0, column: 0),
                        panel.Grid(row: 0, column: 1))
                    .Set(grid => grid.ColumnSpacing = 16).Grid(row: 3, column: 0))
            .Padding(new Thickness(24, 16, 24, 16)).Set(grid => grid.RowSpacing = 16);
    }

    private static Element Cell(string text) => TextBlock(text).VerticalAlignment(VerticalAlignment.Center)
        .Set(block => block.TextTrimming = TextTrimming.CharacterEllipsis);
}

/// <summary>Shared sessions and native window actions for the auxiliary column.</summary>
public sealed record ContainerPanelsProps(ContainerDetailsRuntime Details, ContainerLogsRuntime Logs, ContainerShellRuntime Shell,
    Func<string, string> Resource, Action OpenLogsWindow, Action OpenShellWindow, Func<Container, Task>? OpenTerminal = null);

/// <summary>Keeps auxiliary output updates outside the container table's render lifetime.</summary>
public sealed class ContainerPanelsComponent : Component<ContainerPanelsProps>
{
    /// <summary>Builds the fixed-width inline column without owning shared readers.</summary>
    public override Element Render()
    {
        ContainerDetailsState details = UseExternalStore(Props.Details.Store.Subscribe, Props.Details.Store.GetSnapshot);
        ContainerLogsState logs = UseExternalStore(Props.Logs.Store.Subscribe, Props.Logs.Store.GetSnapshot);
        ContainerShellState shell = UseExternalStore(Props.Shell.Store.Subscribe, Props.Shell.Store.GetSnapshot);
        return Factories.ScrollViewer(VStack(16,
                Component<ContainerDetailsComponent, ContainerDetailsProps>(new(Props.Details, Props.Resource)),
                Component<ContainerShellComponent, ContainerShellProps>(
                    new(Props.Shell, Props.Resource, Props.Shell.CloseAsync, Props.OpenShellWindow,
                        Props.OpenTerminal is null ? null : () =>
                        {
                            ContainerShellState state = Props.Shell.Store.GetSnapshot();
                            return state.SelectedId is { } id ? Props.OpenTerminal(new Container(id, state.SelectedName ?? id,
                                "", ContainerState.Running, DateTimeOffset.UnixEpoch)) : Task.CompletedTask;
                        })),
                Component<ContainerLogsComponent, ContainerLogsProps>(
                    new(Props.Logs, Props.Resource, Props.Logs.CloseAsync, Props.OpenLogsWindow))))
            .Width(420).IsVisible(details.IsVisible || logs.IsVisible || shell.IsVisible)
            .Set(view => view.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled);
    }
}

/// <summary>Immutable row inputs for ID-dispatched container actions.</summary>
public sealed record ContainerActionsProps(Container Row, ContainerRowOperation Operation,
    ContainerListRuntime List, ContainerDetailsRuntime Details, ContainerLogsRuntime Logs, ContainerShellRuntime Shell,
    Func<string, string> Resource, Func<Container, Task<bool>> ConfirmDelete, bool IsBulkRunning = false,
    Func<Container, Task>? OpenSimpleShell = null, Func<Container, Task>? OpenTerminal = null);

/// <summary>Owns the small native menu adapter needed to preserve menu-item AutomationIds.</summary>
public sealed class ContainerActionsComponent : Component<ContainerActionsProps>
{
    private readonly Microsoft.UI.Xaml.Controls.MenuFlyout _menu = new();
    private readonly List<(MenuFlyoutItem Item, RoutedEventHandler Handler)> _items = [];
    private Microsoft.UI.Xaml.Controls.Button? _button;
    private bool _disposed;

    /// <summary>Builds native icon actions without giving rows ownership of shared operations.</summary>
    public override Element Render()
    {
        UseEffect(() => () =>
        {
            _disposed = true;
            _menu.Hide();
            if (_button?.Flyout == _menu) _button.Flyout = null;
            foreach (var binding in _items) binding.Item.Click -= binding.Handler;
            _items.Clear();
        }, this);
        bool busy = Props.IsBulkRunning || Props.Operation != ContainerRowOperation.None;
        bool running = Props.Row.State == ContainerState.Running;
        bool stopped = Props.Row.State == ContainerState.Stopped;
        bool startVisible = Props.Operation == ContainerRowOperation.Starting
            || Props.Operation is not (ContainerRowOperation.Stopping or ContainerRowOperation.Restarting) && stopped;
        bool stopVisible = Props.Operation is ContainerRowOperation.Stopping or ContainerRowOperation.Restarting
            || Props.Operation != ContainerRowOperation.Starting && running;
        return HStack(4,
            IconAction("BtnStart", Symbol.Play, () => Props.List.StartAsync(Props.Row.Id))
                .IsEnabled(stopped && !busy).IsVisible(startVisible),
            IconAction("BtnStop", Symbol.Stop, () => Props.List.StopAsync(Props.Row.Id))
                .IsEnabled(running && !busy).IsVisible(stopVisible),
            Button(Props.Resource("BtnMoreActions.Content")).AutomationId($"BtnMoreActions_{Props.Row.Id}")
                .VerticalAlignment(VerticalAlignment.Center)
                .Set(button =>
                {
                    Accessible(button, "BtnMoreActions");
                    if (_items.Count == 0)
                    {
                        Add("MenuDetails", () => Props.Details.RunFromUiAsync(() => Props.Details.OpenAsync(Props.Row.Id)));
                        Add("MenuShell", () => Props.OpenSimpleShell is { } open ? open(Props.Row) : Props.Shell.RunFromUiAsync(async () =>
                        {
                            await Props.Shell.RequestOpenAsync(Props.Row, (_, _) => Task.FromResult(false));
                        }));
                        Add("MenuLogs", () => Props.Logs.RunFromUiAsync(() => Props.Logs.OpenAsync(Props.Row.Id)));
                        Add("MenuRestart", () => Props.List.RunFromUiAsync(() => Props.List.RestartAsync(Props.Row.Id)));
                        Add("MenuDelete", DeleteAsync);
                        Add("MenuTerminal", () => Props.OpenTerminal?.Invoke(Props.Row) ?? Task.CompletedTask);
                    }
                    string[] names = ["MenuDetails", "MenuShell", "MenuLogs", "MenuRestart", "MenuDelete", "MenuTerminal"];
                    for (int index = 0; index < names.Length; index++)
                    {
                        MenuFlyoutItem item = _items[index].Item;
                        item.Text = Props.Resource($"{names[index]}.Text");
                        AutomationProperties.SetAutomationId(item, $"{names[index]}_{Props.Row.Id}");
                    }
                    _items[3].Item.Visibility = running && !busy ? Visibility.Visible : Visibility.Collapsed;
                    _items[4].Item.Visibility = stopped && !busy ? Visibility.Visible : Visibility.Collapsed;
                    _items[5].Item.Visibility = Props.OpenTerminal is null ? Visibility.Collapsed : Visibility.Visible;
                    if (_button is not null && _button != button && _button.Flyout == _menu) _button.Flyout = null;
                    _button = button;
                    button.Flyout = _menu;
                }));
    }

    private Element IconAction(string name, Symbol symbol, Func<Task> action) =>
        Button(Icon(symbol), async () =>
            {
                if (!_disposed) await Props.List.RunFromUiAsync(action);
            })
            .AutomationId($"{name}_{Props.Row.Id}").VerticalAlignment(VerticalAlignment.Center)
            .Set(button => Accessible(button, name));

    private void Accessible(Microsoft.UI.Xaml.Controls.Button button, string name)
    {
        button.MinWidth = 40;
        button.MinHeight = 40;
        AutomationProperties.SetName(button, Props.Resource($"{name}.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name"));
        ToolTipService.SetToolTip(button, Props.Resource($"{name}.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip"));
    }

    private void Add(string name, Func<Task> action)
    {
        var item = new MenuFlyoutItem { Name = name };
        RoutedEventHandler handler = async (_, _) =>
        {
            if (!_disposed) await action();
        };
        item.Click += handler;
        _items.Add((item, handler));
        _menu.Items.Add(item);
    }

    private async Task DeleteAsync()
    {
        Container row = Props.Row;
        try
        {
            if (!_disposed && !Props.List.IsShuttingDown && await Props.ConfirmDelete(row)
                && !_disposed && !Props.List.IsShuttingDown)
                await Props.List.RunFromUiAsync(() => Props.List.DeleteAsync(row.Id));
        }
        catch (Exception error)
        {
            if (_disposed || Props.List.IsShuttingDown)
                System.Diagnostics.Trace.TraceError("Container delete confirmation failed after host disposal: {0}", error);
            else
                Props.List.Store.Dispatch(new ContainerListAction.Failed(error.Message));
        }
    }
}
