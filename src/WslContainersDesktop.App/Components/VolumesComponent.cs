using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App.Tables;
using static Microsoft.UI.Reactor.Factories;

namespace WslContainersDesktop_App.Components;

/// <summary>Renders shared volume state with virtualized immutable rows.</summary>
public sealed class VolumesComponent(
    VolumesRuntime runtime,
    TableColumnLayout layout,
    Func<string, string> resource,
    Func<string, Task<bool>> confirmDelete) : Component
{
    private readonly ControlledTextInput _input = new(
        () => runtime.Store.GetSnapshot().NewVolumeName,
        value =>
        {
            if (!runtime.IsShuttingDown) runtime.Store.Dispatch(new VolumesAction.InputChanged(value));
        });

    /// <summary>Builds the volume screen.</summary>
    public override Element Render()
    {
        VolumesState state = UseExternalStore(runtime.Store.Subscribe, runtime.Store.GetSnapshot);
        Ref<bool> disposed = UseRef(false);
        UseEffect(() => () =>
        {
            disposed.Current = true;
            _input.Dispose();
        }, runtime);

        Element table = Component<VirtualizedTableComponent<VolumeRowState>, VirtualizedTableProps<VolumeRowState>>(
            new(layout, state.Volumes, row => row.Name,
                new[] { "Name", "Driver", "CreatedAt", "Usage" }.Select(name => TextBlock(resource($"TxtVolumeColumn{name}.Text")).SemiBold()).ToArray(),
                row =>
                [
                    TextBlock(row.Name).VerticalAlignment(VerticalAlignment.Center),
                    TextBlock(row.Driver).VerticalAlignment(VerticalAlignment.Center),
                    TextBlock(row.CreatedAt.ToString()).VerticalAlignment(VerticalAlignment.Center),
                    TextBlock(row.UsageText).VerticalAlignment(VerticalAlignment.Center),
                ],
                row => HStack(4, Button(resource("BtnDeleteVolume.Content"), async () => await DeleteAsync(row.Name, disposed))
                    .AutomationId($"BtnDeleteVolume_{row.Name}")
                    .IsEnabled(!row.IsInUse && !state.BusyNames.Contains(row.Name))
                    .VerticalAlignment(VerticalAlignment.Center)),
                "LstVolumes",
                ["SpltVolumesNameDriver", "SpltVolumesDriverCreated", "SpltVolumesCreatedUsage"],
                new[] { "SpltVolumesNameDriver", "SpltVolumesDriverCreated", "SpltVolumesCreatedUsage" }
                    .Select(id => resource($"{id}.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name")).ToArray()));

        return Grid(columns: [GridSize.Star()],
                rows: [GridSize.Auto, GridSize.Auto, GridSize.Auto, GridSize.Star()],
                Border(Grid(columns: [GridSize.Px(4), GridSize.Star(), GridSize.Auto], rows: [GridSize.Auto],
                    Border(TextBlock("")).ApplyStyle("WslContainersHeaderAccentStyle").Grid(row: 0, column: 0),
                    VStack(
                        TextBlock(resource("VolumesPageTitle.Text")).ApplyStyle("TitleTextBlockStyle"),
                        TextBlock(resource("VolumesPageDescription.Text"))).Grid(row: 0, column: 1),
                    Button(resource("BtnRefreshVolumes.Content"), async () => await runtime.RunFromUiAsync(runtime.RefreshAsync))
                        .AutomationId("BtnRefreshVolumes").VerticalAlignment(VerticalAlignment.Bottom).Grid(row: 0, column: 2))
                    .Set(grid => grid.ColumnSpacing = 16))
                    .ApplyStyle("WslContainersSurfaceStyle").Grid(row: 0, column: 0),
                HStack(8,
                    new TextBoxElement(PlaceholderText: resource("TxtNewVolumeName.PlaceholderText"))
                        { Header = resource("TxtNewVolumeName.Header") }
                        .Width(320).AutomationId("TxtNewVolumeName").IsEnabled(state.CanCreate)
                        .Set(_input.Apply),
                    Button(resource("BtnCreateVolume.Content"), async () => await runtime.RunFromUiAsync(runtime.CreateAsync))
                        .AutomationId("BtnCreateVolume").IsEnabled(state.CanCreate).VerticalAlignment(VerticalAlignment.Bottom),
                    ProgressRing().Width(24).Height(24).AutomationId("PrgCreateVolume")
                        .IsActive(state.IsCreating).IsVisible(state.IsCreating).VerticalAlignment(VerticalAlignment.Bottom))
                    .Grid(row: 1, column: 0),
                VStack(8,
                    (InfoBar(message: state.ErrorMessage) with { IsOpen = !string.IsNullOrEmpty(state.ErrorMessage) })
                        .Error().IsClosable(false).AutomationId("InfoBarVolumeError"),
                    (InfoBar(message: state.StatusMessage) with { IsOpen = !string.IsNullOrEmpty(state.StatusMessage) })
                        .Success().IsClosable(false).AutomationId("InfoBarVolumeStatus"))
                    .Grid(row: 2, column: 0),
                Grid(columns: [GridSize.Star()], rows: [GridSize.Star()],
                    table.IsVisible(!state.IsEmpty),
                    TextBlock(resource("TxtVolumesEmptyState.Text")).AutomationId("TxtVolumesEmptyState")
                        .HorizontalAlignment(HorizontalAlignment.Center).VerticalAlignment(VerticalAlignment.Center)
                        .IsVisible(state.IsEmpty)).Grid(row: 3, column: 0))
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
                System.Diagnostics.Trace.TraceError("Volume deletion confirmation failed after host disposal: {0}", error);
            else
                runtime.Store.Dispatch(new VolumesAction.Failed(error.Message));
        }
    }
}
