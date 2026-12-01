using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using WslContainersDesktop_App.State;
using static Microsoft.UI.Reactor.Factories;

namespace WslContainersDesktop_App.Components;

/// <summary>Renders durable image-run inputs independently of native dialog lifetime.</summary>
public sealed class ImageRunInputsComponent(ImagesRuntime runtime, Func<string, string> resource) : Component
{
    private readonly ControlledTextInput _name = new(
        () => runtime.Store.GetSnapshot().RunInputs.ContainerName,
        value => Change(runtime, inputs => inputs with { ContainerName = value }));
    private readonly ControlledTextInput _ports = new(
        () => runtime.Store.GetSnapshot().RunInputs.PortMappingsText,
        value => Change(runtime, inputs => inputs with { PortMappingsText = value }));
    private readonly ControlledTextInput _environment = new(
        () => runtime.Store.GetSnapshot().RunInputs.EnvironmentVariablesText,
        value => Change(runtime, inputs => inputs with { EnvironmentVariablesText = value }));
    private readonly ControlledTextInput _command = new(
        () => runtime.Store.GetSnapshot().RunInputs.CommandText,
        value => Change(runtime, inputs => inputs with { CommandText = value }));
    private readonly ControlledToggleInput _remove = new(
        () => runtime.Store.GetSnapshot().RunInputs.RemoveWhenStopped,
        value => Change(runtime, inputs => inputs with { RemoveWhenStopped = value }));

    /// <summary>Builds the run input editor.</summary>
    public override Element Render()
    {
        UseExternalStore(runtime.Store.Subscribe, runtime.Store.GetSnapshot);
        UseEffect(() => () =>
        {
            _name.Dispose();
            _ports.Dispose();
            _environment.Dispose();
            _command.Dispose();
            _remove.Dispose();
        }, runtime);

        return VStack(12,
            TextInput("TxtRunContainerName", _name),
            ToggleSwitch().AutomationId("TglRunRemoveWhenStopped").Set(toggle =>
            {
                toggle.Header = resource("TglRunRemoveWhenStopped.Header");
                _remove.Apply(toggle);
            }),
            TextInput("TxtRunPortMappings", _ports, multiline: true, height: 96),
            TextInput("TxtRunEnvironmentVariables", _environment, multiline: true, height: 96),
            TextInput("TxtRunCommand", _command, multiline: true));
    }

    private Element TextInput(string id, ControlledTextInput input, bool multiline = false, double? height = null) =>
        new TextBoxElement(PlaceholderText: resource($"{id}.PlaceholderText")) { Header = resource($"{id}.Header") }
            .AutomationId(id).Set(box =>
            {
                box.AcceptsReturn = multiline;
                if (height is not null) box.Height = height.Value;
                input.Apply(box);
            });

    private static void Change(ImagesRuntime runtime, Func<ImageRunInputs, ImageRunInputs> update)
    {
        if (!runtime.IsShuttingDown)
            runtime.Store.Dispatch(new ImagesAction.RunInputsChanged(update(runtime.Store.GetSnapshot().RunInputs)));
    }
}
