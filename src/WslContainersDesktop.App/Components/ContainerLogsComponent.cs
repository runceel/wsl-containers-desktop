using System.Collections.Immutable;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Windows.ApplicationModel.DataTransfer;
using WslContainersDesktop_App.State;
using static Microsoft.UI.Reactor.Factories;

namespace WslContainersDesktop_App.Components;

/// <summary>Shared log session and host-specific window actions.</summary>
public sealed record ContainerLogsProps(ContainerLogsRuntime Runtime, Func<string, string> Resource,
    Func<Task> Close, Action? OpenWindow = null, Action<string>? WriteClipboard = null);

/// <summary>Renders shared logs inline, or in a popout when no open-window action is supplied.</summary>
public sealed class ContainerLogsComponent : Component<ContainerLogsProps>
{
    private ControlledTextInput? _search;

    /// <summary>Builds the log controls without owning the shared reader.</summary>
    public override Element Render()
    {
        ContainerLogsRuntime runtime = Props.Runtime;
        Func<string, string> resource = Props.Resource;
        Func<Task> close = Props.Close;
        Action? openWindow = Props.OpenWindow;
        ControlledTextInput search = _search ??= new(
            () => Props.Runtime.Store.GetSnapshot().SearchText,
            value =>
            {
                if (!Props.Runtime.IsShuttingDown)
                    Props.Runtime.Store.Dispatch(new ContainerLogsAction.SearchChanged(value));
            });
        ContainerLogsState state = UseExternalStore(runtime.Store.Subscribe, runtime.Store.GetSnapshot);
        UseEffect(() => () => search.Dispose(), this);
        ImmutableArray<ContainerOutputLine> visibleLines = state.VisibleLines;
        bool popout = openWindow is null;
        string prefix = popout ? "LogsWindow_" : "";
        var controls = new List<Element>
        {
            TextBlock(resource("TxtLogPanelTitle.Text")).ApplyStyle("SubtitleTextBlockStyle")
                .AutomationId("TxtLogPanelTitle").Grid(row: 0, column: 0),
        };
        int column = 1;
        if (openWindow is not null)
            controls.Add(Button(resource("BtnOpenLogsWindow.Content"), openWindow)
                .AutomationId("BtnOpenLogsWindow").Grid(row: 0, column: column++));
        controls.Add(Button(resource("BtnPauseLogs.Content"), async () => await runtime.RunFromUiAsync(runtime.PauseAsync))
            .AutomationId($"{prefix}BtnPauseLogs").IsVisible(!state.IsPaused).Grid(row: 0, column: column));
        controls.Add(Button(resource("BtnResumeLogs.Content"), async () => await runtime.RunFromUiAsync(runtime.ResumeAsync))
            .AutomationId($"{prefix}BtnResumeLogs").IsVisible(state.IsPaused).Grid(row: 0, column: column++));
        controls.Add(Button(resource("BtnClearLogs.Content"), async () => await runtime.RunFromUiAsync(runtime.ClearAsync))
            .AutomationId($"{prefix}BtnClearLogs").Grid(row: 0, column: column++));
        controls.Add(Button(resource("BtnCloseLogs.Content"), async () => await runtime.RunFromUiAsync(close))
            .AutomationId($"{prefix}BtnCloseLogs").Grid(row: 0, column: column));
        GridSize[] columns = Enumerable.Range(0, column + 1).Select(index => index == 0 ? GridSize.Star() : GridSize.Auto).ToArray();
        Element content = Grid(columns: [GridSize.Star()],
                rows: [GridSize.Auto, GridSize.Auto, GridSize.Auto, GridSize.Auto, GridSize.Auto, popout ? GridSize.Star() : GridSize.Px(220)],
                Grid(columns: columns, rows: [GridSize.Auto], controls.ToArray())
                    .Set(grid => grid.ColumnSpacing = 8).Grid(row: 0, column: 0),
                (InfoBar(message: state.StatusMessage) with { IsOpen = state.IsError })
                    .Error().IsClosable(false).AutomationId("InfoBarLogError").Grid(row: 1, column: 0),
                TextBlock(state.StatusMessage ?? "").AutomationId("TxtLogStatus")
                    .Set(text => text.TextWrapping = TextWrapping.WrapWholeWords)
                    .IsVisible(!state.IsError && !string.IsNullOrEmpty(state.StatusMessage)).Grid(row: 2, column: 0),
                Grid(columns: [GridSize.Star(), GridSize.Auto], rows: [GridSize.Auto],
                    new TextBoxElement
                        {
                            Header = resource("LogSearchHeader"),
                            PlaceholderText = resource("LogSearchPlaceholder"),
                        }
                        .AutomationId($"{prefix}TxtLogSearch").AutomationName(resource("LogSearchHeader"))
                        .Set(search.Apply).Grid(row: 0, column: 0),
                    Button(resource("LogCopyDisplayed"), async () => await runtime.RunFromUiAsync(
                            () => runtime.CopyVisibleAsync(Props.WriteClipboard ?? WriteClipboard)))
                        .AutomationId($"{prefix}BtnCopyLogs").IsEnabled(!visibleLines.IsEmpty)
                        .VerticalAlignment(VerticalAlignment.Bottom).Grid(row: 0, column: 1))
                    .Set(grid => grid.ColumnSpacing = 8).Grid(row: 3, column: 0),
                (InfoBar(message: state.CopyError is null ? resource("LogCopySucceeded") :
                    $"{resource("LogCopyFailed")} {state.CopyError}") with { IsOpen = state.CopyError is not null || state.IsCopyConfirmed })
                    .Set(bar => bar.Severity = state.CopyError is null ?
                        Microsoft.UI.Xaml.Controls.InfoBarSeverity.Success : Microsoft.UI.Xaml.Controls.InfoBarSeverity.Error)
                    .IsClosable(false).AutomationId($"{prefix}InfoBarLogCopy").Grid(row: 4, column: 0),
                Component<ContainerOutputListComponent, ContainerOutputListProps>(
                        new(visibleLines, $"{prefix}LstLogs", FollowTail: true))
                    .IsVisible(!visibleLines.IsEmpty).Grid(row: 5, column: 0),
                TextBlock(resource(state.IsEmpty ? "TxtLogEmptyState.Text" : "LogSearchNoMatches")).AutomationId("TxtLogEmptyState")
                    .Set(text => text.TextWrapping = TextWrapping.WrapWholeWords)
                    .HorizontalAlignment(HorizontalAlignment.Center).VerticalAlignment(VerticalAlignment.Center)
                    .IsVisible(visibleLines.IsEmpty).Grid(row: 5, column: 0))
            .Set(grid => grid.RowSpacing = 12);
        return popout ? content.Padding(new Thickness(24, 16, 24, 16))
            : Border(content).ApplyStyle("WslContainersAccentSurfaceStyle").AutomationId("BrdLogPanel").IsVisible(state.IsVisible);
    }

    private static void WriteClipboard(string text)
    {
        var package = new DataPackage();
        package.SetText(text);
        Clipboard.SetContent(package);
    }
}
