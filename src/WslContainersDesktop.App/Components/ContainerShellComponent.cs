using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App.Hosting;
using WslContainersDesktop_App.Formatting;
using static Microsoft.UI.Reactor.Factories;

namespace WslContainersDesktop_App.Components;

/// <summary>Shared exec session and host-specific window actions.</summary>
public sealed record ContainerShellProps(ContainerShellRuntime Runtime, Func<string, string> Resource,
    Func<Task> Close, Action? OpenWindow = null, Func<Task>? OpenTerminal = null);

/// <summary>Renders terminal status in the main panel and the emulator only in its dedicated Window.</summary>
public sealed class ContainerShellComponent : Component<ContainerShellProps>
{
    private ShellCommandInput? _input;
    private ShellCommandHistoryMenu? _history;
    private ShellTerminalSurface? _terminal;

    /// <summary>Builds the shell controls without owning its exec session.</summary>
    public override Element Render()
    {
        ContainerShellRuntime runtime = Props.Runtime;
        Func<string, string> resource = Props.Resource;
        ContainerShellState state = UseExternalStore(runtime.Store.Subscribe, runtime.Store.GetSnapshot);
        UseEffect(() => () => { _input?.Dispose(); _history?.Dispose(); _terminal?.Dispose(); }, this);
        if (runtime.TerminalMode) return RenderTerminalSurface(state);
        Func<Task> close = Props.Close;
        Action? openWindow = Props.OpenWindow;
        ShellCommandInput input = _input ??= new(() => Props.Runtime);
        ShellCommandHistoryMenu history = _history ??= new(() => Props.Runtime, key => Props.Resource(key));
        bool popout = openWindow is null;
        string prefix = popout ? "ShellWindow_" : "";
        var heading = new List<Element>
        {
            Button(resource("ShellHistoryButton"))
                .AutomationId($"{prefix}BtnShellHistory").AutomationName(resource("ShellHistoryButton"))
                .Set(history.Apply).Grid(row: 0, column: 1),
        };
        if (Props.OpenTerminal is { } terminal)
            heading.Add(Button(resource("BtnOpenShellWindow.Content"), async () => await terminal())
                .AutomationId("BtnOpenShellWindow").Grid(row: 0, column: 2));
        else if (openWindow is not null)
            heading.Add(Button(resource("BtnOpenShellWindow.Content"), openWindow)
                .AutomationId("BtnOpenShellWindow").Grid(row: 0, column: 2));
        Element content = Grid(columns: [GridSize.Star()],
                rows: [GridSize.Auto, GridSize.Auto, GridSize.Auto, popout ? GridSize.Star() : GridSize.Px(180), GridSize.Auto, GridSize.Auto, GridSize.Auto],
                VStack(8,
                    TextBlock(ShellTargetLabel.Format(state, false, resource)).ApplyStyle("SubtitleTextBlockStyle")
                        .Set(text => text.TextWrapping = TextWrapping.WrapWholeWords).AutomationId("TxtShellPanelTitle"),
                    Grid(columns: [GridSize.Star(), GridSize.Auto, GridSize.Auto], rows: [GridSize.Auto], heading.ToArray())
                        .Set(grid => grid.ColumnSpacing = 8)).Grid(row: 0, column: 0),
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
                    .Set(text => text.TextWrapping = TextWrapping.WrapWholeWords).Grid(row: 5, column: 0),
                TextBlock(resource("ShellIndependentConnections") + "\n" + ConnectionStatus(state, resource))
                    .ApplyStyle("CaptionTextBlockStyle").AutomationId("TxtShellConnectionState")
                    .Set(text => text.TextWrapping = TextWrapping.WrapWholeWords).Grid(row: 6, column: 0))
            .Set(grid => grid.RowSpacing = 12);
        return popout ? content.Padding(new Thickness(24, 16, 24, 16))
            : Border(content).ApplyStyle("WslContainersAccentSurfaceStyle").AutomationId("BrdShellPanel").IsVisible(state.IsVisible);
    }

    private Element RenderTerminalSurface(ContainerShellState state)
    {
        ContainerShellRuntime runtime = Props.Runtime;
        Func<string, string> resource = Props.Resource;
        if (Props.OpenWindow is { } open)
            return Border(Grid(columns: [GridSize.Star()], rows: [GridSize.Auto, GridSize.Auto, GridSize.Auto],
                TextBlock(resource("TerminalWindowDescription")).Set(text => text.TextWrapping = TextWrapping.WrapWholeWords)
                    .Grid(row: 0, column: 0),
                (InfoBar(message: state.StatusMessage) with { IsOpen = !string.IsNullOrEmpty(state.StatusMessage) })
                    .Set(info => info.Severity = state.IsError ? Microsoft.UI.Xaml.Controls.InfoBarSeverity.Error
                        : Microsoft.UI.Xaml.Controls.InfoBarSeverity.Informational)
                    .IsClosable(false).AutomationId("InfoBarShellStatus").Grid(row: 1, column: 0),
                Grid(columns: [GridSize.Star(), GridSize.Auto], rows: [GridSize.Auto],
                    Button(resource("BtnOpenShellWindow.Content"), open).AutomationId("BtnOpenShellWindow").Grid(row: 0, column: 0),
                    Button(resource("BtnCloseShell.Content"), async () => await runtime.RunFromUiAsync(Props.Close))
                        .AutomationId("BtnCloseShell").Grid(row: 0, column: 1))
                    .Set(grid => grid.ColumnSpacing = 8).Grid(row: 2, column: 0))
                .Set(grid => grid.RowSpacing = 8))
                .ApplyStyle("WslContainersAccentSurfaceStyle").AutomationId("BrdShellPanel").IsVisible(state.IsVisible);
        ShellTerminalSurface surface = _terminal ??= new(runtime, resource);
        var actions = new List<Element>
        {
            TextBlock(ShellTargetLabel.Format(state, true, resource)).ApplyStyle("SubtitleTextBlockStyle")
                .Set(text => text.TextWrapping = TextWrapping.WrapWholeWords)
                .AutomationId("TxtShellPanelTitle").Grid(row: 0, column: 0),
            Button(resource("BtnCloseShell.Content"), async () => await runtime.RunFromUiAsync(runtime.CloseAsync))
                .AutomationId("ShellWindow_BtnCloseShell").Grid(row: 0, column: 1),
            Button(resource("TerminalHide"), async () => await runtime.RunFromUiAsync(Props.Close))
                .AutomationId("ShellWindow_BtnHide").Grid(row: 0, column: 2),
        };
        Element content = Grid(columns: [GridSize.Star()],
            rows: [GridSize.Auto, GridSize.Auto, GridSize.Star(), GridSize.Auto],
            Grid(columns: [GridSize.Star(), GridSize.Auto, GridSize.Auto], rows: [GridSize.Auto], actions.ToArray())
                .Set(grid => grid.ColumnSpacing = 8).Grid(row: 0, column: 0),
            (InfoBar(message: state.StatusMessage) with { IsOpen = !string.IsNullOrEmpty(state.StatusMessage) })
                .Set(info => info.Severity = state.IsError ? Microsoft.UI.Xaml.Controls.InfoBarSeverity.Error
                    : Microsoft.UI.Xaml.Controls.InfoBarSeverity.Informational)
                .IsClosable(false).AutomationId("InfoBarShellStatus").Grid(row: 1, column: 0),
            XamlHost(() =>
            {
                return new Microsoft.UI.Xaml.Controls.Grid();
            }, element => surface.Apply((Microsoft.UI.Xaml.Controls.Grid)element), "ShellTerminalNativeHost")
                .AutomationId("ShellTerminalHost").Grid(row: 2, column: 0),
            TextBlock(ConnectionStatus(state, resource) + "\n" + resource("ShellIndependentConnections") + "\n"
                + resource("TerminalHideDescription") + "\n" + resource("TerminalPrivacy")).ApplyStyle("CaptionTextBlockStyle")
                .AutomationId("TerminalConnectionState")
                .Set(text => text.TextWrapping = TextWrapping.WrapWholeWords).Grid(row: 3, column: 0))
            .Set(grid => grid.RowSpacing = 8);
        return content.Padding(new Thickness(16));
    }

    private static string ConnectionStatus(ContainerShellState state, Func<string, string> resource) =>
        resource(state.IsOpening ? "ShellConnecting" : state.IsConnected ? "ShellConnected" : "ShellDisconnected");
}
