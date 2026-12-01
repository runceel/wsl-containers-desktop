using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WslContainersDesktop_App.State;
using static Microsoft.UI.Reactor.Factories;

namespace WslContainersDesktop_App.Components;

/// <summary>
/// Settings UI subscribed to the shared immutable session.
/// </summary>
public sealed class SettingsComponent(
    SettingsRuntime runtime,
    Func<string, string> resource,
    string appVersion,
    Func<Task<bool>> confirmReset) : Component
{
    private readonly ControlledTextInput _memoryInput = new(
        () => runtime.Store.GetSnapshot().MemoryMegabytesInput,
        value =>
        {
            if (!runtime.IsShuttingDown) runtime.Store.Dispatch(new SettingsAction.MemoryInputChanged(value));
        });
    private readonly ControlledTextInput _processorInput = new(
        () => runtime.Store.GetSnapshot().ProcessorCountInput,
        value =>
        {
            if (!runtime.IsShuttingDown) runtime.Store.Dispatch(new SettingsAction.ProcessorInputChanged(value));
        });

    /// <summary>Builds the current settings UI.</summary>
    public override Element Render()
    {
        SettingsState state = UseExternalStore(runtime.Store.Subscribe, runtime.Store.GetSnapshot);
        UseEffect(() => () =>
        {
            _memoryInput.Dispose();
            _processorInput.Dispose();
        }, runtime);
        return ScrollView(
            VStack(16,
                Surface(Grid(
                    columns: [GridSize.Px(4), GridSize.Star(), GridSize.Auto],
                    rows: [GridSize.Auto],
                    Border(TextBlock(string.Empty))
                        .ApplyStyle("WslContainersHeaderAccentStyle").Grid(row: 0, column: 0),
                    VStack(
                        TextBlock(resource("SettingsPageTitle.Text")).ApplyStyle("TitleTextBlockStyle"),
                        TextBlock(resource("SettingsPageDescription.Text")).TextWrapping())
                        .Grid(row: 0, column: 1),
                    ProgressRing().Width(24).Height(24)
                        .AutomationId("PrgSettingsLoading")
                        .IsActive(state.IsLoading).IsVisible(state.IsLoading)
                        .VerticalAlignment(VerticalAlignment.Center).Grid(row: 0, column: 2))
                    .Set(grid => grid.ColumnSpacing = 16)),
                Surface(VStack(4,
                    TextBlock(resource("SettingsAppName.Text")).ApplyStyle("SubtitleTextBlockStyle"),
                    TextBlock(resource("SettingsAppPurpose.Text")).TextWrapping(),
                    HStack(8,
                        TextBlock(resource("TxtAppVersionLabel.Text")).SemiBold(),
                        TextBlock(appVersion).AutomationId("TxtAppVersionValue")))),
                Surface(VStack(8,
                    TextBlock(resource("TxtWslIntegrationHeader.Text")).ApplyStyle("SubtitleTextBlockStyle"),
                    HStack(8,
                        TextBlock(resource("TxtWslVersionLabel.Text")).SemiBold(),
                        TextBlock(state.WslVersionText).AutomationId("TxtWslVersionValue")),
                    new CheckBoxElement(state.IsWslContainersAvailable, Label: resource("ChkWslContainersAvailable.Content"))
                        .AutomationId("ChkWslContainersAvailable")
                        .IsHitTestVisible(false).IsTabStop(false),
                    (InfoBar(resource("InfoBarRequirementsWarning.Title"), resource("InfoBarRequirementsWarning.Message"))
                        with { IsOpen = state.IsRequirementsWarningVisible })
                        .Warning().IsClosable(false).AutomationId("InfoBarRequirementsWarning"))),
                Surface(VStack(12,
                    TextBlock(resource("TxtResourceLimitsHeader.Text")).ApplyStyle("SubtitleTextBlockStyle"),
                    TextBlock(resource("TxtResourceLimitsHint.Text")).ApplyStyle("CaptionTextBlockStyle").TextWrapping(),
                    HStack(16,
                        new TextBoxElement(PlaceholderText: resource("TxtMemoryMegabytes.PlaceholderText"))
                            { Header = resource("TxtMemoryMegabytes.Header") }
                            .Width(200).AutomationId("TxtMemoryMegabytes").IsEnabled(state.CanEditResourceLimits)
                            .Set(_memoryInput.Apply),
                        new TextBoxElement(PlaceholderText: resource("TxtProcessorCount.PlaceholderText"))
                            { Header = resource("TxtProcessorCount.Header") }
                            .Width(200).AutomationId("TxtProcessorCount").IsEnabled(state.CanEditResourceLimits)
                            .Set(_processorInput.Apply)),
                    HStack(8,
                        Button(resource("BtnSaveResourceLimits.Content"), async () => await runtime.RunFromUiAsync(runtime.SaveAsync))
                            .AccentButton().AutomationId("BtnSaveResourceLimits").IsEnabled(state.CanEditResourceLimits),
                        Button(resource("BtnResetResourceLimits.Content"), async () => await ResetAsync())
                            .AutomationId("BtnResetResourceLimits").IsEnabled(state.CanEditResourceLimits)))),
                VStack(8,
                    (InfoBar(message: state.ErrorMessage) with { IsOpen = state.IsErrorMessageVisible })
                        .Error().IsClosable(false).AutomationId("InfoBarSettingsError"),
                    (InfoBar(message: state.StatusMessage) with { IsOpen = state.IsStatusMessageVisible })
                        .Success().IsClosable(false).AutomationId("InfoBarSettingsStatus")))
                .Padding(new Thickness(24, 16, 24, 16)));
    }

    private static Element Surface(Element child) =>
        Border(child).ApplyStyle("WslContainersSurfaceStyle");

    private async Task ResetAsync()
    {
        try
        {
            if (!runtime.IsShuttingDown && await confirmReset() && !runtime.IsShuttingDown)
            {
                await runtime.RunFromUiAsync(runtime.ResetAsync);
            }
        }
        catch (Exception error)
        {
            if (runtime.IsShuttingDown)
            {
                System.Diagnostics.Trace.TraceError("Settings reset confirmation failed after shutdown: {0}", error);
            }
            else
            {
                runtime.Store.Dispatch(new SettingsAction.Failed(error.Message));
            }
        }
    }
}
