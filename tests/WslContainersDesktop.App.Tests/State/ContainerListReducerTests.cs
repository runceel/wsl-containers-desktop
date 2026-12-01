using WslContainersDesktop.Domain;
using WslContainersDesktop_App.State;

namespace WslContainersDesktop_App_Tests.State;

[TestClass]
public sealed class ContainerListReducerTests
{
    private static Container Row(string id = "a", ContainerState state = ContainerState.Stopped) =>
        new(id, $"name-{id}", "ubuntu:latest", state, DateTimeOffset.UnixEpoch);

    [TestMethod]
    public void Identity_MetadataDefinesLogicalRow_ExcludesLifecycleAndPreservesUtcInstant()
    {
        Container row = Row();
        Assert.AreEqual(ContainerIdentity.Key(row), ContainerIdentity.Key(row with { State = ContainerState.Running }));
        Assert.AreEqual(ContainerIdentity.Key(row), ContainerIdentity.Key(row with { CreatedAt = row.CreatedAt.ToOffset(TimeSpan.FromHours(9)) }));
        Assert.AreNotEqual(ContainerIdentity.Key(row), ContainerIdentity.Key(row with { Name = "renamed" }));
        Assert.AreNotEqual(ContainerIdentity.Key(row), ContainerIdentity.Key(row with { Image = "debian:latest" }));
        Assert.AreNotEqual(ContainerIdentity.Key(row), ContainerIdentity.Key(row with { CreatedAt = row.CreatedAt.AddTicks(1) }));
    }

    [TestMethod]
    public void Loaded_EquivalentRowsReuseArray_ChangesUpdateOnlyAffectedRecords()
    {
        var state = new ContainerListState { Containers = [Row("a"), Row("b")] };
        var original = state.Containers;
        state = ContainerListReducer.Reduce(state, new ContainerListAction.Loaded([Row("a"), Row("b")]));
        Assert.IsTrue(original == state.Containers);
        state = ContainerListReducer.Reduce(state, new ContainerListAction.Loaded([Row("b", ContainerState.Running), Row("a"), Row("c")]));
        Assert.HasCount(3, state.Containers);
        Assert.AreSame(original[0], state.Containers[1]);
        Assert.AreNotSame(original[1], state.Containers[0]);
        Assert.AreEqual(ContainerState.Running, state.Containers[0].State);
        Assert.AreEqual(ContainerIdentity.Key(original[1]), ContainerIdentity.Key(state.Containers[0]));
    }

    [TestMethod]
    public void Started_MetadataRefresh_OperationOwnershipSurvivesRowReplacement()
    {
        var state = new ContainerListState { Containers = [Row()] };
        state = ContainerListReducer.Reduce(state, new ContainerListAction.OperationStarted("a", ContainerRowOperation.Starting));
        state = ContainerListReducer.Reduce(state, new ContainerListAction.Loaded([Row() with { Name = "renamed" }]));
        Assert.AreEqual("renamed", state.Containers.Single().Name);
        Assert.AreEqual(ContainerRowOperation.Starting, state.PendingOperations["a"]);
        state = ContainerListReducer.Reduce(state, new ContainerListAction.OperationFinished("a"));
        Assert.IsEmpty(state.PendingOperations);
    }

    [TestMethod]
    public void PendingDelete_ConcurrentQueryExcludesRow_FailedRecoveryCanRestoreItWithoutDuplicate()
    {
        Container row = Row();
        var state = new ContainerListState { Containers = [row] };
        state = ContainerListReducer.Reduce(state, new ContainerListAction.OperationStarted("a", ContainerRowOperation.Deleting));
        Assert.HasCount(1, state.Containers);
        state = ContainerListReducer.Reduce(state, new ContainerListAction.Loaded([row]));
        Assert.IsTrue(state.IsEmpty);
        state = ContainerListReducer.Reduce(state, new ContainerListAction.OperationFinished("a"));
        state = ContainerListReducer.Reduce(state, new ContainerListAction.RestoreDeleted(row));
        Assert.AreSame(row, state.Containers.Single());
        var restored = state;
        state = ContainerListReducer.Reduce(state, new ContainerListAction.RestoreDeleted(row));
        Assert.AreSame(restored, state);
        Assert.IsEmpty(state.PendingOperations);
    }

    [TestMethod]
    public void OperationApplied_UsesLiveRow_ReleasesBusyBeforeRecoveryAndPreservesOtherRows()
    {
        Container a = Row("a");
        Container b = Row("b");
        var state = new ContainerListState { Containers = [a, b] };
        state = ContainerListReducer.Reduce(state, new ContainerListAction.OperationStarted("a", ContainerRowOperation.Starting));
        state = ContainerListReducer.Reduce(state, new ContainerListAction.OperationApplied(a with { State = ContainerState.Running }));
        Assert.AreEqual(ContainerState.Running, state.Containers[0].State);
        Assert.AreSame(b, state.Containers[1]);
        Assert.IsEmpty(state.PendingOperations);
        var missing = new ContainerListState();
        missing = ContainerListReducer.Reduce(missing, new ContainerListAction.OperationApplied(a));
        Assert.IsTrue(missing.IsEmpty);
    }

    [TestMethod]
    public void Deleted_OnlyTargetRemoved_ReleasesOnlyItsBusyIdentity()
    {
        var state = new ContainerListState { Containers = [Row("a"), Row("b")] };
        state = ContainerListReducer.Reduce(state, new ContainerListAction.OperationStarted("a", ContainerRowOperation.Deleting));
        state = ContainerListReducer.Reduce(state, new ContainerListAction.OperationStarted("b", ContainerRowOperation.Starting));
        state = ContainerListReducer.Reduce(state, new ContainerListAction.Deleted("a"));
        Assert.AreEqual("b", state.Containers.Single().Id);
        Assert.AreEqual(ContainerRowOperation.Starting, state.PendingOperations.Single().Value);
    }

    [TestMethod]
    public void Failed_ErrorOwnershipAndQueryLifetime_PreserveNewerFailuresThroughUnrelatedSuccess()
    {
        var state = new ContainerListState { Containers = [Row()] };
        state = ContainerListReducer.Reduce(state, new ContainerListAction.LoadStarted());
        Assert.IsTrue(state.IsLoading);
        state = ContainerListReducer.Reduce(state, new ContainerListAction.Failed("other write failed"));
        Assert.IsFalse(state.IsLoading);
        long revision = state.ErrorRevision;
        Assert.IsGreaterThan(0, revision);
        state = ContainerListReducer.Reduce(state, new ContainerListAction.OperationApplied(Row(state: ContainerState.Running), ClearError: false));
        state = ContainerListReducer.Reduce(state, new ContainerListAction.Loaded([Row(state: ContainerState.Running)], ClearError: false));
        Assert.AreEqual("other write failed", state.ErrorMessage);
        Assert.AreEqual(revision, state.ErrorRevision);
        state = ContainerListReducer.Reduce(state, new ContainerListAction.Loaded([Row()]));
        Assert.IsNull(state.ErrorMessage);
    }
}
