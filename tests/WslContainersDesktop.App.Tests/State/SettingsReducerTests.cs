using WslContainersDesktop.Domain;
using WslContainersDesktop_App.State;

namespace WslContainersDesktop_App_Tests.State;

[TestClass]
public sealed class SettingsReducerTests
{
    [TestMethod]
    public void Reduce_LoadStarted_RetainsInputsAndDisablesEditingUntilReloaded()
    {
        var before = new SettingsState
        {
            MeetsRequirements = true,
            HasLoadedResourceLimits = true,
            MemoryMegabytesInput = "08192",
            ProcessorCountInput = "04",
            ErrorMessage = "old error",
            StatusMessage = "old status",
        };

        SettingsState after = SettingsReducer.Reduce(before, new SettingsAction.LoadStarted());

        Assert.IsTrue(after.IsLoading);
        Assert.IsFalse(after.CanEditResourceLimits);
        Assert.AreEqual("08192", after.MemoryMegabytesInput);
        Assert.AreEqual("04", after.ProcessorCountInput);
        Assert.IsNull(after.ErrorMessage);
        Assert.IsNull(after.StatusMessage);
        Assert.IsTrue(before.HasLoadedResourceLimits);
    }

    [TestMethod]
    public void Reduce_IntegrationAndLimitsLoaded_PopulatesStatusAndNormalizedInputs()
    {
        var state = new SettingsState();

        state = SettingsReducer.Reduce(state, new SettingsAction.IntegrationLoaded(new WslIntegrationStatus("2.9.3", true, true)));
        state = SettingsReducer.Reduce(state, new SettingsAction.LimitsLoaded(new WslResourceLimits(4096, 2)));
        state = SettingsReducer.Reduce(state, new SettingsAction.LoadCompleted());

        Assert.AreEqual("2.9.3", state.WslVersionText);
        Assert.IsTrue(state.IsWslDetected);
        Assert.IsTrue(state.IsWslContainersAvailable);
        Assert.IsTrue(state.HasCheckedRequirements);
        Assert.IsTrue(state.CanEditResourceLimits);
        Assert.IsFalse(state.IsRequirementsWarningVisible);
        Assert.AreEqual("4096", state.MemoryMegabytesInput);
        Assert.AreEqual("2", state.ProcessorCountInput);
        Assert.IsFalse(state.IsLoading);
    }

    [TestMethod]
    public void Reduce_LoadFailed_ShowsErrorWithoutEnablingStaleInputs()
    {
        var state = new SettingsState { MeetsRequirements = true, HasLoadedResourceLimits = true, MemoryMegabytesInput = "4096" };
        state = SettingsReducer.Reduce(state, new SettingsAction.LoadStarted());

        state = SettingsReducer.Reduce(state, new SettingsAction.Failed("cannot read .wslconfig"));

        Assert.AreEqual("cannot read .wslconfig", state.ErrorMessage);
        Assert.IsTrue(state.IsErrorMessageVisible);
        Assert.IsFalse(state.CanEditResourceLimits);
        Assert.IsFalse(state.IsLoading);
        Assert.AreEqual("4096", state.MemoryMegabytesInput);
    }

    [TestMethod]
    public void Reduce_WriteStartedAndCompleted_DisablesEditingUntilSuccessfulReload()
    {
        var state = new SettingsState { MeetsRequirements = true, HasLoadedResourceLimits = true, MemoryMegabytesInput = "08192" };

        state = SettingsReducer.Reduce(state, new SettingsAction.WriteStarted());
        Assert.IsTrue(state.IsSaving);
        Assert.IsFalse(state.CanEditResourceLimits);
        state = SettingsReducer.Reduce(state, new SettingsAction.LimitsLoaded(new WslResourceLimits(8192, 4)));
        Assert.IsFalse(state.CanEditResourceLimits);
        state = SettingsReducer.Reduce(state, new SettingsAction.WriteCompleted("saved; restart WSL"));

        Assert.IsFalse(state.IsSaving);
        Assert.IsTrue(state.CanEditResourceLimits);
        Assert.AreEqual("8192", state.MemoryMegabytesInput);
        Assert.AreEqual("4", state.ProcessorCountInput);
        Assert.AreEqual("saved; restart WSL", state.StatusMessage);
        Assert.IsTrue(state.IsStatusMessageVisible);
    }

    [TestMethod]
    public void Reduce_InputChanges_PreservesTypedTextUntilStoreReload()
    {
        var state = new SettingsState();

        state = SettingsReducer.Reduce(state, new SettingsAction.MemoryInputChanged("08192"));
        state = SettingsReducer.Reduce(state, new SettingsAction.ProcessorInputChanged("   "));

        Assert.AreEqual("08192", state.MemoryMegabytesInput);
        Assert.AreEqual("   ", state.ProcessorCountInput);
        state = SettingsReducer.Reduce(state, new SettingsAction.LimitsLoaded(WslResourceLimits.Defaults));
        Assert.AreEqual(string.Empty, state.MemoryMegabytesInput);
        Assert.AreEqual(string.Empty, state.ProcessorCountInput);
    }
}
