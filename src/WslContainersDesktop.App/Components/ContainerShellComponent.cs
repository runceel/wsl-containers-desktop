using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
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
    private ShellOutputTail? _tail;

    /// <summary>Builds the shell controls without owning its exec session.</summary>
    public override Element Render()
    {
        ContainerShellRuntime runtime = Props.Runtime;
        Func<string, string> resource = Props.Resource;
        ContainerShellState state = UseExternalStore(runtime.Store.Subscribe, runtime.Store.GetSnapshot);
        UseEffect(() => () => { _input?.Dispose(); _history?.Dispose(); _terminal?.Dispose(); _tail?.Dispose(); }, this);
        if (runtime.TerminalMode) return RenderTerminalSurface(state);
        Func<Task> close = Props.Close;
        Action? openWindow = Props.OpenWindow;
        ShellCommandInput input = _input ??= new(() => Props.Runtime);
        ShellCommandHistoryMenu history = _history ??= new(() => Props.Runtime, key => Props.Resource(key));
        ShellOutputTail tail = _tail ??= new();
        bool popout = openWindow is null;
        string prefix = popout ? "ShellWindow_" : "";
        string target = state.SelectedName ?? state.SelectedId ?? resource("SimpleShellModeName");
        Element actions = Flyout(
            Button(Icon(Symbol.More)).AutomationId($"{prefix}BtnShellActions").AutomationName(resource("ShellActions"))
                .Set(button => ToolTipService.SetToolTip(button, resource("ShellActions"))),
            Factories.ScrollViewer(VStack(12,
                Button(resource("ShellHistoryButton")).AutomationId($"{prefix}BtnShellHistory")
                    .AutomationName(resource("ShellHistoryButton")).Set(history.Apply),
                Button(resource("ShellHidePanel"), () => runtime.Store.Dispatch(new ContainerShellAction.VisibilityChanged(false)))
                    .AutomationId($"{prefix}BtnHideShellPanel"),
                Button(resource("BtnCloseShell.Content"), async () => await runtime.RunFromUiAsync(close))
                    .AutomationId($"{prefix}BtnCloseShell"),
                TextBlock(resource("ShellIndependentConnections")).Set(text => text.TextWrapping = TextWrapping.Wrap),
                TextBlock(resource("ShellHistoryPrivacy")).Set(text => text.TextWrapping = TextWrapping.Wrap)))
                .Set(view => { view.MaxWidth = 300; view.MaxHeight = 260; })
                .Padding(12));
        Element terminalButton = Button(resource("ShellTerminalAction"), async () =>
            {
                if (Props.OpenTerminal is { } terminal) await terminal();
                else openWindow?.Invoke();
            })
            .AutomationId("BtnOpenShellWindow").AutomationName(resource("ShellTerminalSeparate"))
            .Set(button => ToolTipService.SetToolTip(button, resource("ShellTerminalSeparate")))
            .IsVisible(Props.OpenTerminal is not null || openWindow is not null);
        Element error = Grid(columns: [GridSize.Star(), GridSize.Auto], rows: [GridSize.Auto],
            TextBlock(state.StatusMessage ?? "").AutomationId("InfoBarShellError")
                .Set(text =>
                {
                    text.TextWrapping = TextWrapping.Wrap;
                    text.MaxLines = 2;
                    text.TextTrimming = TextTrimming.CharacterEllipsis;
                    Microsoft.UI.Xaml.Automation.AutomationProperties.SetLiveSetting(text,
                        Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Assertive);
                }).Grid(row: 0, column: 0),
            Flyout(Button(resource("ShellErrorDetails")).AutomationId("BtnShellErrorDetails"),
                Factories.ScrollViewer(TextBlock(state.StatusMessage ?? "")
                    .Set(text => { text.TextWrapping = TextWrapping.Wrap; text.IsTextSelectionEnabled = true; }))
                    .Set(view => { view.MaxWidth = 320; view.MaxHeight = 260; }).Padding(12))
                .Grid(row: 0, column: 1))
            .Set(grid => grid.ColumnSpacing = 8).IsVisible(state.IsError);
        Element content = Grid(columns: [GridSize.Star()],
                rows: [GridSize.Auto, GridSize.Star(), GridSize.Auto],
                VStack(4,
                    Grid(columns: [GridSize.Star(), GridSize.Auto, GridSize.Auto], rows: [GridSize.Auto],
                        VStack(
                            TextBlock(target).SemiBold().AutomationId("TxtShellPanelTitle")
                                .Set(text =>
                                {
                                    text.TextTrimming = TextTrimming.CharacterEllipsis;
                                    string identity = string.Format(resource("ShellTargetIdentity"), target, state.SelectedId);
                                    ToolTipService.SetToolTip(text, identity);
                                    Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(text, identity);
                                }),
                            TextBlock(ConnectionStatus(state, resource)).ApplyStyle("CaptionTextBlockStyle")
                                .AutomationId("TxtShellConnectionState")),
                        terminalButton.Grid(row: 0, column: 1), actions.Grid(row: 0, column: 2))
                        .Set(grid => grid.ColumnSpacing = 8),
                    error).Grid(row: 0, column: 0),
                Grid(columns: [GridSize.Star()], rows: [GridSize.Star()],
                    (Component<ContainerOutputListComponent, ContainerOutputListProps>(new(state.Output, $"{prefix}LstShellOutput",
                        FollowTail: true, FormatLine: line => line.Kind switch
                        {
                            ContainerOutputKind.Command => $"> {line.Text}",
                            ContainerOutputKind.CommandSending => string.Format(resource("ShellCommandSending"), line.Text),
                            ContainerOutputKind.CommandFailed => string.Format(resource("ShellCommandSendFailed"), line.Text),
                            _ => line.Text,
                        }, Configure: list => tail.Apply(list, state.SelectedId, state.TailRequestRevision, state.Output)))
                        with { Key = state.SelectedId ?? "no-shell-target" }),
                    Button(resource("ShellLatestOutput"), tail.Resume)
                        .AutomationId($"{prefix}BtnShellLatest").AutomationName(resource("ShellLatestOutput"))
                        .HorizontalAlignment(HorizontalAlignment.Right).VerticalAlignment(VerticalAlignment.Bottom)
                        .Margin(8).Set(tail.ApplyLatest))
                    .Grid(row: 1, column: 0),
                Grid(columns: [GridSize.Star(), GridSize.Auto], rows: [GridSize.Auto],
                    new TextBoxElement { Header = resource("TxtShellCommand.Header") }
                        .AutomationId($"{prefix}TxtShellCommand").Set(input.Apply).Grid(row: 0, column: 0),
                    Button(resource("BtnSendShellCommand.Content"), async () => await runtime.RunFromUiAsync(runtime.SendAsync))
                        .AutomationId($"{prefix}BtnSendShellCommand").IsEnabled(!state.IsSending)
                        .VerticalAlignment(VerticalAlignment.Bottom).Grid(row: 0, column: 1))
                    .Set(grid => grid.ColumnSpacing = 8).AutomationId("ShellCommandFooter").Grid(row: 2, column: 0))
            .Set(grid => grid.RowSpacing = 8);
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
