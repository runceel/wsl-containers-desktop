using WslContainersDesktop_App.State;

namespace WslContainersDesktop_App_Tests.State;

[TestClass]
public sealed class RuntimeOperationsTests
{
    [TestMethod]
    public async Task ShutdownAsync_UnrelatedCancellationFailure_PreservesFailureRatherThanTreatingAsOwnedStop()
    {
        var owner = new RuntimeOperations();
        using var unrelated = new CancellationTokenSource();
        unrelated.Cancel();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var failure = new OperationCanceledException("different owner", unrelated.Token);
        Task work = owner.RunAsync("query", async _ =>
        {
            await gate.Task;
            throw failure;
        });
        Task shutdown = owner.ShutdownAsync();
        gate.SetResult();
        try { await work; } catch (OperationCanceledException) { }
        Assert.AreSame(failure, await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => shutdown));
    }

    [TestMethod]
    public async Task RunAsync_DistinctKeys_ExecuteConcurrentlyAndRejectDuplicateKey()
    {
        var owner = new RuntimeOperations();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        Task Operation(CancellationToken token)
        {
            Interlocked.Increment(ref calls);
            return gate.Task.WaitAsync(token);
        }
        Task first = owner.RunAsync("a", Operation);
        Task second = owner.RunAsync("b", Operation);
        await owner.RunAsync("a", Operation);
        try
        {
            Assert.AreEqual(2, calls);
            Assert.IsFalse(first.IsCompleted);
            Assert.IsFalse(second.IsCompleted);
        }
        finally
        {
            gate.TrySetResult();
            await Task.WhenAll(first, second);
            await owner.ShutdownAsync();
        }
    }

    [TestMethod]
    public async Task ShutdownAsync_FailedAndPendingOperations_StillCancelsAndJoinsEveryOperation()
    {
        var owner = new RuntimeOperations();
        var failingGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var lateGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var failure = new InvalidOperationException("first failed");
        CancellationToken lastToken = default;
        Task first = owner.RunAsync("first", async _ =>
        {
            await failingGate.Task;
            throw failure;
        });
        Task second = owner.RunAsync("last", token =>
        {
            lastToken = token;
            return lateGate.Task;
        });
        Task shutdown = owner.ShutdownAsync();
        try
        {
            Assert.IsTrue(lastToken.IsCancellationRequested);
            failingGate.SetResult();
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => first);
            Assert.IsFalse(shutdown.IsCompleted);
            lateGate.SetResult();
            await Assert.ThrowsAsync<OperationCanceledException>(() => second);
            Assert.AreSame(failure, await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => shutdown));
            await Assert.ThrowsExactlyAsync<ObjectDisposedException>(() => owner.RunAsync("new", _ => Task.CompletedTask));
        }
        finally
        {
            failingGate.TrySetResult();
            lateGate.TrySetResult();
            try { await Task.WhenAll(first, second, shutdown); } catch (Exception) when (shutdown.IsFaulted) { }
        }
    }
}
