using WslContainersDesktop.Application.Exceptions;
using WslContainersDesktop.Domain;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App_Tests.Fakes;

namespace WslContainersDesktop_App_Tests.State;

[TestClass]
public sealed class SettingsRuntimeCompatibilityTests
{
    private static FakeSettingsService MetService(WslResourceLimits? limits = null) => new()
    {
        Status = new WslIntegrationStatus("2.9.3", true, true),
        Limits = limits ?? WslResourceLimits.Defaults,
    };

    private static async Task<(SettingsRuntime Runtime, FakeSettingsService Service)> CreateRefreshedMetAsync(
        WslResourceLimits? limits = null)
    {
        var service = MetService(limits);
        var runtime = new SettingsRuntime(service);
        await runtime.RefreshAsync();
        return (runtime, service);
    }

    private static void SetInputs(SettingsRuntime runtime, string memory, string processors)
    {
        runtime.Store.Dispatch(new SettingsAction.MemoryInputChanged(memory));
        runtime.Store.Dispatch(new SettingsAction.ProcessorInputChanged(processors));
    }

    [TestMethod]
    public async Task RefreshAsync_MeetsRequirements_PopulatesStatusAndEnablesEditing()
    {
        var sut = new SettingsRuntime(MetService(new WslResourceLimits(4096, 2)));
        await sut.RefreshAsync();
        SettingsState state = sut.Store.GetSnapshot();
        Assert.AreEqual("2.9.3", state.WslVersionText);
        Assert.IsTrue(state.IsWslContainersAvailable);
        Assert.IsTrue(state.MeetsRequirements);
        Assert.IsTrue(state.IsWslDetected);
        Assert.IsTrue(state.CanEditResourceLimits);
        Assert.IsFalse(state.IsRequirementsWarningVisible);
        Assert.AreEqual("4096", state.MemoryMegabytesInput);
        Assert.AreEqual("2", state.ProcessorCountInput);
    }

    [TestMethod]
    public async Task RefreshAsync_LimitsAreDefault_LeavesInputsEmpty()
    {
        var (sut, _) = await CreateRefreshedMetAsync();
        Assert.AreEqual(string.Empty, sut.Store.GetSnapshot().MemoryMegabytesInput);
        Assert.AreEqual(string.Empty, sut.Store.GetSnapshot().ProcessorCountInput);
    }

    [TestMethod]
    public async Task RefreshAsync_WslVersionNull_WslVersionTextIsNotDetected()
    {
        var sut = new SettingsRuntime(new FakeSettingsService { Status = new(null, false, false) });
        await sut.RefreshAsync();
        Assert.AreEqual("Not detected", sut.Store.GetSnapshot().WslVersionText);
        Assert.IsFalse(sut.Store.GetSnapshot().IsWslDetected);
    }

    [TestMethod]
    public async Task RefreshAsync_RequirementsNotMet_ShowsWarningAndDisablesEditing()
    {
        var sut = new SettingsRuntime(new FakeSettingsService { Status = new("2.9.2", true, false) });
        await sut.RefreshAsync();
        Assert.IsFalse(sut.Store.GetSnapshot().MeetsRequirements);
        Assert.IsTrue(sut.Store.GetSnapshot().IsRequirementsWarningVisible);
        Assert.IsFalse(sut.Store.GetSnapshot().CanEditResourceLimits);
    }

    [TestMethod]
    public async Task RefreshAsync_ServiceThrows_SetsErrorMessage()
    {
        var sut = new SettingsRuntime(new FakeSettingsService
        {
            GetStatusException = new WslSettingsAccessException("probe failed"),
        });
        await sut.RefreshAsync();
        Assert.AreEqual("probe failed", sut.Store.GetSnapshot().ErrorMessage);
        Assert.IsTrue(sut.Store.GetSnapshot().IsErrorMessageVisible);
        Assert.IsFalse(sut.Store.GetSnapshot().IsLoading);
    }

    [TestMethod]
    public async Task RefreshAsync_GetResourceLimitsThrows_SetsErrorMessage()
    {
        var service = MetService();
        service.GetLimitsException = new WslSettingsAccessException("cannot read .wslconfig");
        var sut = new SettingsRuntime(service);
        await sut.RefreshAsync();
        Assert.AreEqual("cannot read .wslconfig", sut.Store.GetSnapshot().ErrorMessage);
        Assert.IsTrue(sut.Store.GetSnapshot().IsErrorMessageVisible);
        Assert.IsFalse(sut.Store.GetSnapshot().IsLoading);
    }

    [TestMethod]
    public async Task RefreshAsync_GetResourceLimitsThrows_DisablesResourceEditing()
    {
        var service = MetService();
        service.GetLimitsException = new WslSettingsAccessException("cannot read .wslconfig");
        var sut = new SettingsRuntime(service);
        await sut.RefreshAsync();
        Assert.IsTrue(sut.Store.GetSnapshot().MeetsRequirements);
        Assert.IsFalse(sut.Store.GetSnapshot().CanEditResourceLimits);
    }

    [TestMethod]
    public async Task SaveAsync_ValidInputs_CallsServiceAndSetsSavedStatus()
    {
        var (sut, service) = await CreateRefreshedMetAsync();
        SetInputs(sut, "4096", "2");
        await sut.SaveAsync();
        Assert.HasCount(1, service.SaveCalls);
        Assert.AreEqual(4096, service.SaveCalls[0].MemoryMegabytes);
        Assert.AreEqual(2, service.SaveCalls[0].ProcessorCount);
        Assert.AreEqual(SettingsMessages.Saved, sut.Store.GetSnapshot().StatusMessage);
        Assert.IsTrue(sut.Store.GetSnapshot().IsStatusMessageVisible);
        Assert.IsNull(sut.Store.GetSnapshot().ErrorMessage);
        Assert.IsFalse(sut.Store.GetSnapshot().IsSaving);
    }

    [TestMethod]
    public async Task SaveAsync_BlankInputs_SavesDefaultLimits()
    {
        var (sut, service) = await CreateRefreshedMetAsync();
        SetInputs(sut, string.Empty, "   ");
        await sut.SaveAsync();
        Assert.HasCount(1, service.SaveCalls);
        Assert.IsTrue(service.SaveCalls[0].IsDefault);
        Assert.AreEqual(SettingsMessages.Saved, sut.Store.GetSnapshot().StatusMessage);
    }

    [TestMethod]
    public async Task SaveAsync_Success_ReloadsInputsFromStore()
    {
        var (sut, service) = await CreateRefreshedMetAsync();
        int reloadsBeforeSave = service.GetLimitsCalls;
        SetInputs(sut, "08192", "04");
        await sut.SaveAsync();
        Assert.AreEqual("8192", sut.Store.GetSnapshot().MemoryMegabytesInput);
        Assert.AreEqual("4", sut.Store.GetSnapshot().ProcessorCountInput);
        Assert.IsGreaterThanOrEqualTo(reloadsBeforeSave + 1, service.GetLimitsCalls);
    }

    [TestMethod]
    public async Task SaveAsync_ThenReopenWithNewRuntime_ShowsPersistedValues()
    {
        var (sut, service) = await CreateRefreshedMetAsync();
        SetInputs(sut, "4096", "2");
        await sut.SaveAsync();
        var reopened = new SettingsRuntime(service);
        await reopened.RefreshAsync();
        Assert.AreEqual("4096", reopened.Store.GetSnapshot().MemoryMegabytesInput);
        Assert.AreEqual("2", reopened.Store.GetSnapshot().ProcessorCountInput);
    }

    [TestMethod]
    [DataRow("abc")]
    [DataRow("0")]
    [DataRow("-1")]
    [DataRow("3.5")]
    public async Task SaveAsync_InvalidMemoryInput_ShowsInvalidInputAndDoesNotCallService(string memory)
    {
        var (sut, service) = await CreateRefreshedMetAsync();
        SetInputs(sut, memory, "2");
        await sut.SaveAsync();
        Assert.AreEqual(SettingsMessages.InvalidInput, sut.Store.GetSnapshot().ErrorMessage);
        Assert.IsEmpty(service.SaveCalls);
    }

    [TestMethod]
    [DataRow("abc")]
    [DataRow("0")]
    [DataRow("-2")]
    public async Task SaveAsync_InvalidProcessorInput_ShowsInvalidInputAndDoesNotCallService(string processors)
    {
        var (sut, service) = await CreateRefreshedMetAsync();
        SetInputs(sut, "4096", processors);
        await sut.SaveAsync();
        Assert.AreEqual(SettingsMessages.InvalidInput, sut.Store.GetSnapshot().ErrorMessage);
        Assert.IsEmpty(service.SaveCalls);
    }

    [TestMethod]
    public async Task SaveAsync_RequirementsNotMet_ShowsErrorAndDoesNotCallService()
    {
        var service = new FakeSettingsService { Status = new("2.9.2", true, false) };
        var sut = new SettingsRuntime(service);
        await sut.RefreshAsync();
        SetInputs(sut, "4096", string.Empty);
        await sut.SaveAsync();
        Assert.AreEqual(SettingsMessages.RequirementsNotMet, sut.Store.GetSnapshot().ErrorMessage);
        Assert.IsEmpty(service.SaveCalls);
    }

    [TestMethod]
    public async Task SaveAsync_ServiceThrows_SetsErrorMessageFromException()
    {
        var (sut, service) = await CreateRefreshedMetAsync();
        service.SaveException = new WslSettingsAccessException("cannot write .wslconfig");
        SetInputs(sut, "4096", string.Empty);
        await sut.SaveAsync();
        Assert.AreEqual("cannot write .wslconfig", sut.Store.GetSnapshot().ErrorMessage);
        Assert.IsNull(sut.Store.GetSnapshot().StatusMessage);
        Assert.IsFalse(sut.Store.GetSnapshot().IsSaving);
    }

    [TestMethod]
    public async Task SaveAsync_WhileRunning_IsSavingIsTrueThenFalse()
    {
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (sut, service) = await CreateRefreshedMetAsync();
        service.SaveGate = gate;
        SetInputs(sut, "4096", string.Empty);
        Task saveTask = sut.SaveAsync();
        try
        {
            Assert.IsTrue(sut.Store.GetSnapshot().IsSaving);
            Assert.IsFalse(sut.Store.GetSnapshot().CanEditResourceLimits);
        }
        finally
        {
            gate.SetResult(true);
            await saveTask;
        }
        Assert.IsFalse(sut.Store.GetSnapshot().IsSaving);
        Assert.IsTrue(sut.Store.GetSnapshot().CanEditResourceLimits);
    }

    [TestMethod]
    public async Task ResetAsync_MeetsRequirements_CallsServiceClearsInputsAndSetsResetStatus()
    {
        var (sut, service) = await CreateRefreshedMetAsync(new WslResourceLimits(4096, 2));
        await sut.ResetAsync();
        Assert.AreEqual(1, service.ResetCalls);
        Assert.AreEqual(string.Empty, sut.Store.GetSnapshot().MemoryMegabytesInput);
        Assert.AreEqual(string.Empty, sut.Store.GetSnapshot().ProcessorCountInput);
        Assert.AreEqual(SettingsMessages.Reset, sut.Store.GetSnapshot().StatusMessage);
    }

    [TestMethod]
    public async Task ResetAsync_RequirementsNotMet_ShowsErrorAndDoesNotCallService()
    {
        var service = new FakeSettingsService { Status = new("2.9.2", true, false) };
        var sut = new SettingsRuntime(service);
        await sut.RefreshAsync();
        await sut.ResetAsync();
        Assert.AreEqual(SettingsMessages.RequirementsNotMet, sut.Store.GetSnapshot().ErrorMessage);
        Assert.AreEqual(0, service.ResetCalls);
    }

    [TestMethod]
    public async Task ResetAsync_ServiceThrows_SetsErrorMessageFromException()
    {
        var (sut, service) = await CreateRefreshedMetAsync(new WslResourceLimits(4096, 2));
        service.ResetException = new WslSettingsAccessException("cannot write .wslconfig");
        await sut.ResetAsync();
        Assert.AreEqual("cannot write .wslconfig", sut.Store.GetSnapshot().ErrorMessage);
        Assert.IsNull(sut.Store.GetSnapshot().StatusMessage);
    }

    [TestMethod]
    public async Task SaveAsync_Success_AnnouncesRestartRequirement()
    {
        var (sut, _) = await CreateRefreshedMetAsync();
        await sut.SaveAsync();
        StringAssert.Contains(sut.Store.GetSnapshot().StatusMessage, "wsl --shutdown");
    }

    [TestMethod]
    public async Task ResetAsync_Success_AnnouncesRestartRequirement()
    {
        var (sut, _) = await CreateRefreshedMetAsync();
        await sut.ResetAsync();
        StringAssert.Contains(sut.Store.GetSnapshot().StatusMessage, "wsl --shutdown");
    }
}
