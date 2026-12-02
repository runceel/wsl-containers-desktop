using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using WslContainersDesktop_App.State;
using static Microsoft.UI.Reactor.Factories;

namespace WslContainersDesktop_App.Components;

/// <summary>Shared exec session and host-specific window actions.</summary>
public sealed record ContainerShellProps(ContainerShellRuntime Runtime, Func<string, string> Resource,
    Func<Task> Close, Action? OpenWindow = null);

/// <summary>Renders the shared shell inline, or in a popout when no open-window action is supplied.</summary>
public sealed class ContainerShellComponent : Component<ContainerShellProps>
{
    private ShellCommandInput? _input;
    private ShellCommandHistoryMenu? _history;

    /// <summary>Builds the shell controls without owning its exec session.</summary>
    public override Element Render()
    {
        ContainerShellRuntime runtime = Props.Runtime;
        Func<string, string> resource = Props.Resource;
        Func<Task> close = Props.Close;
        Action? openWindow = Props.OpenWindow;
        ShellCommandInput input = _input ??= new(() => Props.Runtime);
        ShellCommandHistoryMenu history = _history ??= new(() => Props.Runtime, key => Props.Resource(key));
        ContainerShellState state = UseExternalStore(runtime.Store.Subscribe, runtime.Store.GetSnapshot);
        UseEffect(() => () => { input.Dispose(); history.Dispose(); }, this);
        bool popout = openWindow is null;
        string prefix = popout ? "ShellWindow_" : "";
        var heading = new List<Element>
        {
            TextBlock(resource("TxtShellPanelTitle.Text")).ApplyStyle("SubtitleTextBlockStyle")
                .AutomationId("TxtShellPanelTitle").Grid(row: 0, column: 0),
            Button(resource("ShellHistoryButton"))
                .AutomationId($"{prefix}BtnShellHistory").AutomationName(resource("ShellHistoryButton"))
                .Set(history.Apply).Grid(row: 0, column: 1),
        };
        if (openWindow is not null)
            heading.Add(Button(resource("BtnOpenShellWindow.Content"), openWindow)
                .AutomationId("BtnOpenShellWindow").Grid(row: 0, column: 2));
        Element content = Grid(columns: [GridSize.Star()],
                rows: [GridSize.Auto, GridSize.Auto, GridSize.Auto, popout ? GridSize.Star() : GridSize.Px(180), GridSize.Auto, GridSize.Auto],
                Grid(columns: [GridSize.Star(), GridSize.Auto, GridSize.Auto], rows: [GridSize.Auto], heading.ToArray())
                    .Set(grid => grid.ColumnSpacing = 8).Grid(row: 0, column: 0),
                (InfoBar(message: state.StatusMessage) with { IsOpen = state.IsError })
                    .Error().IsClosable(false).AutomationId("InfoBarShellError").Grid(row: 1, column: 0),
                TextBlock(state.StatusMessage ?? "").AutomationId("TxtShellStatus")
                    .Set(text => text.TextWrapping = TextWrapping.WrapWholeWords)
                    .IsVisible(!state.IsError && !string.IsNullOrEmpty(state.StatusMessage)).Grid(row: 2, column: 0),
                Component<ContainerOutputListComponent, ContainerOutputListProps>(new(state.Output, $"{prefix}LstShellOutput"))
                    .Grid(row: 3, column: 0),
                Grid(columns: [GridSize.Star(), GridSize.Auto, GridSize.Auto], rows: [GridSize.Auto],
                    new TextBoxElement { Header = resource("TxtShellCommand.Header") }
                        .AutomationId($"{prefix}TxtShellCommand").Set(input.Apply).Grid(row: 0, column: 0),
                    Button(resource("BtnSendShellCommand.Content"), async () => await runtime.RunFromUiAsync(runtime.SendAsync))
                        .AutomationId($"{prefix}BtnSendShellCommand").IsEnabled(!state.IsSending)
                        .VerticalAlignment(VerticalAlignment.Bottom).Grid(row: 0, column: 1),
                    Button(resource("BtnCloseShell.Content"), async () => await runtime.RunFromUiAsync(close))
                        .AutomationId($"{prefix}BtnCloseShell").VerticalAlignment(VerticalAlignment.Bottom).Grid(row: 0, column: 2))
                    .Set(grid => grid.ColumnSpacing = 8).Grid(row: 4, column: 0),
                TextBlock(resource("ShellHistoryPrivacy")).ApplyStyle("CaptionTextBlockStyle")
                    .AutomationId($"{prefix}TxtShellHistoryPrivacy")
                    .Set(text => text.TextWrapping = TextWrapping.WrapWholeWords).Grid(row: 5, column: 0))
            .Set(grid => grid.RowSpacing = 12);
        return popout ? content.Padding(new Thickness(24, 16, 24, 16))
            : Border(content).ApplyStyle("WslContainersAccentSurfaceStyle").AutomationId("BrdShellPanel").IsVisible(state.IsVisible);
    }
}
