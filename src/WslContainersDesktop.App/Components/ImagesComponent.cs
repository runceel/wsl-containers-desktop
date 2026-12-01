using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using WslContainersDesktop.Domain;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App.Tables;
using static Microsoft.UI.Reactor.Factories;

namespace WslContainersDesktop_App.Components;

/// <summary>Renders immutable image rows and dispatches confirmed operations by logical identity.</summary>
public sealed class ImagesComponent(ImagesRuntime runtime, TableColumnLayout layout,
    Func<string, string> resource, Func<ContainerImage, Task<bool>> confirmDelete,
    Func<ContainerImage, Task<bool>> confirmRun) : Component
{
    private readonly ControlledTextInput _input = new(
        () => runtime.Store.GetSnapshot().PullReference,
        value =>
        {
            if (!runtime.IsShuttingDown) runtime.Store.Dispatch(new ImagesAction.PullInputChanged(value));
        });

    /// <summary>Builds the image screen.</summary>
    public override Element Render()
    {
        ImagesState state = UseExternalStore(runtime.Store.Subscribe, runtime.Store.GetSnapshot);
        Ref<bool> disposed = UseRef(false);
        UseEffect(() => () =>
        {
            disposed.Current = true;
            _input.Dispose();
        }, runtime);

        string[] splitters = ["SpltImagesNameId", "SpltImagesIdSize", "SpltImagesSizeCreated"];
        Element table = Component<VirtualizedTableComponent<ContainerImage>, VirtualizedTableProps<ContainerImage>>(
            new(layout, state.Images, ImageIdentity.Key,
                new[] { "Name", "Id", "Size", "CreatedAt" }
                    .Select(name => TextBlock(resource($"TxtImageColumn{name}.Text")).SemiBold()).ToArray(),
                row =>
                [
                    TextBlock(row.DisplayName).VerticalAlignment(VerticalAlignment.Center),
                    TextBlock(row.Id).VerticalAlignment(VerticalAlignment.Center),
                    TextBlock(row.SizeBytes.ToString()).VerticalAlignment(VerticalAlignment.Center),
                    TextBlock(row.CreatedAt.LocalDateTime.ToString("yyyy-MM-dd HH:mm")).VerticalAlignment(VerticalAlignment.Center),
                ],
                row => HStack(8,
                    Button(resource("BtnRunImage.Content"),
                        async () => await ConfirmAsync(row, confirmRun, runtime.RunAsync, disposed))
                        .AutomationId($"BtnRunImage_{row.Id}").IsEnabled(!state.IsRunningImage)
                        .VerticalAlignment(VerticalAlignment.Center),
                    Button(resource("BtnDeleteImage.Content"),
                        async () => await ConfirmAsync(row, confirmDelete, runtime.DeleteAsync, disposed))
                        .AutomationId($"BtnDeleteImage_{row.Id}").IsEnabled(!state.BusyIds.Contains(row.Id))
                        .VerticalAlignment(VerticalAlignment.Center)),
                "LstImages", splitters,
                splitters.Select(id => resource($"{id}.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name")).ToArray()));

        return Grid(columns: [GridSize.Star()],
                rows: [GridSize.Auto, GridSize.Auto, GridSize.Auto, GridSize.Star()],
                Border(Grid(columns: [GridSize.Px(4), GridSize.Star(), GridSize.Auto], rows: [GridSize.Auto],
                    Border(TextBlock("")).ApplyStyle("WslContainersHeaderAccentStyle").Grid(row: 0, column: 0),
                    VStack(
                        TextBlock(resource("ImagesPageTitle.Text")).ApplyStyle("TitleTextBlockStyle"),
                        TextBlock(resource("ImagesPageDescription.Text"))).Grid(row: 0, column: 1),
                    Button(resource("BtnRefreshImages.Content"), async () => await runtime.RunFromUiAsync(runtime.RefreshAsync))
                        .AutomationId("BtnRefreshImages").VerticalAlignment(VerticalAlignment.Bottom).Grid(row: 0, column: 2))
                    .Set(grid => grid.ColumnSpacing = 16))
                    .ApplyStyle("WslContainersSurfaceStyle").Grid(row: 0, column: 0),
                HStack(8,
                    new TextBoxElement(PlaceholderText: resource("TxtPullReference.PlaceholderText"))
                        { Header = resource("TxtPullReference.Header") }
                        .Width(320).AutomationId("TxtPullReference").IsEnabled(!state.IsPulling).Set(_input.Apply),
                    Button(resource("BtnPullImage.Content"), async () => await runtime.RunFromUiAsync(runtime.PullAsync))
                        .AutomationId("BtnPullImage").IsEnabled(!state.IsPulling).VerticalAlignment(VerticalAlignment.Bottom),
                    ProgressRing().Width(24).Height(24).AutomationId("PrgPullImage")
                        .IsActive(state.IsPulling).IsVisible(state.IsPulling).VerticalAlignment(VerticalAlignment.Bottom))
                    .Grid(row: 1, column: 0),
                VStack(8,
                    (InfoBar(message: state.ErrorMessage) with { IsOpen = !string.IsNullOrEmpty(state.ErrorMessage) })
                        .Error().IsClosable(false).AutomationId("InfoBarImageError"),
                    (InfoBar(message: state.StatusMessage) with { IsOpen = !string.IsNullOrEmpty(state.StatusMessage) })
                        .Success().IsClosable(false).AutomationId("InfoBarImageStatus")).Grid(row: 2, column: 0),
                Grid(columns: [GridSize.Star()], rows: [GridSize.Star()],
                    table.IsVisible(!state.IsEmpty),
                    TextBlock(resource("TxtImagesEmptyState.Text")).AutomationId("TxtImagesEmptyState")
                        .HorizontalAlignment(HorizontalAlignment.Center).VerticalAlignment(VerticalAlignment.Center)
                        .IsVisible(state.IsEmpty)).Grid(row: 3, column: 0))
            .Padding(new Thickness(24, 16, 24, 16)).Set(grid => grid.RowSpacing = 16);
    }

    private async Task ConfirmAsync(ContainerImage image, Func<ContainerImage, Task<bool>> confirm,
        Func<string, Task> execute, Ref<bool> disposed)
    {
        try
        {
            if (!disposed.Current && !runtime.IsShuttingDown && await confirm(image)
                && !disposed.Current && !runtime.IsShuttingDown)
                await runtime.RunFromUiAsync(() => execute(ImageIdentity.Key(image)));
        }
        catch (Exception error)
        {
            if (disposed.Current || runtime.IsShuttingDown)
                System.Diagnostics.Trace.TraceError("Image operation confirmation failed after host disposal: {0}", error);
            else
                runtime.Store.Dispatch(new ImagesAction.Failed(error.Message));
        }
    }
}
