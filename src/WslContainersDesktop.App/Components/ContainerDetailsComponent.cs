using System.Globalization;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WslContainersDesktop_App.State;
using static Microsoft.UI.Reactor.Factories;

namespace WslContainersDesktop_App.Components;

/// <summary>Inputs shared by an inline detail host and its parent screen.</summary>
public sealed record ContainerDetailsProps(ContainerDetailsRuntime Runtime, Func<string, string> Resource);

/// <summary>Renders the shared detail selection without owning its request lifetime.</summary>
public sealed class ContainerDetailsComponent : Component<ContainerDetailsProps>
{
    /// <summary>Builds the inline detail panel.</summary>
    public override Element Render()
    {
        ContainerDetailsRuntime runtime = Props.Runtime;
        Func<string, string> resource = Props.Resource;
        ContainerDetailsState state = UseExternalStore(runtime.Store.Subscribe, runtime.Store.GetSnapshot);
        ContainerOutputLine[] lines = state.Lines.Select((text, index) => new ContainerOutputLine(index, text)).ToArray();
        return Border(Grid(
                columns: [GridSize.Star()], rows: [GridSize.Auto, GridSize.Auto, GridSize.Auto],
                Grid(columns: [GridSize.Star(), GridSize.Auto], rows: [GridSize.Auto],
                    TextBlock(resource("TxtDetailPanelTitle.Text")).ApplyStyle("SubtitleTextBlockStyle")
                        .AutomationId("TxtDetailPanelTitle").Grid(row: 0, column: 0),
                    Button(resource("BtnCloseDetails.Content"), async () => await runtime.RunFromUiAsync(runtime.CloseAsync))
                        .AutomationId("BtnCloseDetails").Grid(row: 0, column: 1))
                    .Set(grid => grid.ColumnSpacing = 8).Grid(row: 0, column: 0),
                (InfoBar(message: state.ErrorMessage) with { IsOpen = !string.IsNullOrEmpty(state.ErrorMessage) })
                    .Error().IsClosable(false).AutomationId("InfoBarDetailError").Grid(row: 1, column: 0),
                ListView(lines, line => line.Sequence.ToString(CultureInfo.InvariantCulture), (line, _) => TextBlock(line.Text))
                    .AutomationId("LstContainerDetails").Height(180)
                    .OnMount(element => ((ListView)element).SelectionMode = ListViewSelectionMode.None)
                    .Grid(row: 2, column: 0))
                .Set(grid => grid.RowSpacing = 12))
            .ApplyStyle("WslContainersAccentSurfaceStyle").AutomationId("BrdDetailPanel").IsVisible(state.IsVisible);
    }
}
