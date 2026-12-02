using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WslContainersDesktop_App.State;
using static Microsoft.UI.Reactor.Factories;

namespace WslContainersDesktop_App.Components;

/// <summary>Inputs for the explicitly selected container actions.</summary>
public sealed record ContainerBulkActionsProps(ContainerListRuntime Runtime, Func<string, string> Resource,
    Func<ContainerBulkRequest, Task<bool>>? ConfirmStop);

/// <summary>Renders batch commands and retained per-target outcomes.</summary>
public sealed class ContainerBulkActionsComponent : Component<ContainerBulkActionsProps>
{
    private bool _disposed;
    private bool _confirming;

    /// <summary>Builds commands without giving native rows ownership of batch work.</summary>
    public override Element Render()
    {
        ContainerListState state = UseExternalStore(Props.Runtime.Store.Subscribe, Props.Runtime.Store.GetSnapshot);
        UseEffect(() => () => _disposed = true, this);
        string Text(string key) => Props.Resource(key);
        return VStack(4,
            HStack(8,
                TextBlock(string.Format(Text("ContainersSelectedCount"), state.SelectedIds.Count))
                    .AutomationId("TxtContainerSelection").VerticalAlignment(VerticalAlignment.Center),
                Button(Text("ContainersBulkStart"), async () => await ExecuteAsync(ContainerRowOperation.Starting))
                    .AutomationId("BtnBulkStart").IsEnabled(!state.IsBulkRunning
                        && !state.PrepareBulk(ContainerRowOperation.Starting).Rows.IsEmpty),
                Button(Text("ContainersBulkStop"), async () => await ExecuteAsync(ContainerRowOperation.Stopping))
                    .AutomationId("BtnBulkStop").IsEnabled(!state.IsBulkRunning
                        && !state.PrepareBulk(ContainerRowOperation.Stopping).Rows.IsEmpty),
                Button(Text("ContainersClearSelection"), () => Props.Runtime.Store.Dispatch(new ContainerListAction.SelectionCleared()))
                    .AutomationId("BtnClearContainerSelection").IsEnabled(!state.IsBulkRunning && !state.SelectedIds.IsEmpty)),
            TextBlock(Text("ContainersSelectionHint")).ApplyStyle("CaptionTextBlockStyle").TextWrapping(),
            (ListView(state.BulkResults, result => result.Container.Id, (result, _) =>
                TextBlock($"{result.Container.Name} ({result.Container.Id}): {Text($"ContainersBulk{result.Outcome}")}"
                    + (result.ErrorMessage is null ? "" : $" — {result.ErrorMessage}")).TextWrapping())
                with { SelectionMode = ListViewSelectionMode.None })
                .AutomationId("LstContainerBulkResults").AutomationName(Text("ContainersBulkResults"))
                .Height(100).IsVisible(!state.BulkResults.IsEmpty));
    }

    private async Task ExecuteAsync(ContainerRowOperation operation)
    {
        if (_disposed || _confirming || Props.Runtime.IsShuttingDown) return;
        ContainerBulkRequest request = Props.Runtime.Store.GetSnapshot().PrepareBulk(operation);
        if (request.Rows.IsEmpty) return;
        try
        {
            if (operation == ContainerRowOperation.Stopping)
            {
                _confirming = true;
                if (Props.ConfirmStop is null || !await Props.ConfirmStop(request)) return;
            }
            if (!_disposed && !Props.Runtime.IsShuttingDown)
                await Props.Runtime.RunFromUiAsync(() => Props.Runtime.ExecuteBulkAsync(request));
        }
        catch (Exception error)
        {
            if (_disposed || Props.Runtime.IsShuttingDown)
                System.Diagnostics.Trace.TraceError("Container batch confirmation failed after host disposal: {0}", error);
            else
                Props.Runtime.Store.Dispatch(new ContainerListAction.Failed(error.Message));
        }
        finally { _confirming = false; }
    }
}
