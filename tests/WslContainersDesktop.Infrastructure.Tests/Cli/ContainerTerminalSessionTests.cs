using System.Runtime.CompilerServices;
using WslContainersDesktop.Infrastructure.Cli;

namespace WslContainersDesktop.Infrastructure.Tests.Cli;

[TestClass]
public sealed class ContainerTerminalSessionTests
{
    [TestMethod]
    public async Task WriteInput_ControlCharactersAndWhitespace_PreservesExactInput()
    {
        var process = new TerminalProcess();
        var session = new WslcContainerExecSession(process);
        await session.WriteInputAsync(" \u001b[A\t\u0003\u0004\r");
        Assert.AreEqual(" \u001b[A\t\u0003\u0004\r", process.Input);
    }

    [TestMethod]
    public async Task Resize_CharacterDimensions_ForwardsColumnsAndRows()
    {
        var process = new TerminalProcess();
        var session = new WslcContainerExecSession(process);
        await session.ResizeAsync(120, 40);
        Assert.AreEqual((120, 40), process.Size);
    }

    [TestMethod]
    public async Task IsClosed_ProcessExitedBeforeOutputDrained_RemainsOpenUntilEof()
    {
        var process = new TerminalProcess { HasExited = true };
        var session = new WslcContainerExecSession(process);

        Assert.IsFalse(session.IsClosed, "Pending terminal output must drain before the runtime replaces this session.");
        await foreach (string _ in session.ReadOutputAsync()) { }
        Assert.IsTrue(session.IsClosed);
        await session.CloseAsync();
    }

    [TestMethod]
    public async Task Close_AfterOutputEnded_StillJoinsAndReleasesTerminalOnce()
    {
        var process = new TerminalProcess();
        var session = new WslcContainerExecSession(process);
        await foreach (string _ in session.ReadOutputAsync()) { }
        await session.CloseAsync();
        await session.CloseAsync();
        Assert.AreEqual(1, process.CloseCount);
    }

    private sealed class TerminalProcess : IWslcTerminalProcess
    {
        public string Input { get; private set; } = "";
        public (int, int) Size { get; private set; }
        public int CloseCount { get; private set; }
        public bool HasExited { get; set; }
        public int ExitCode => 0;
        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public async IAsyncEnumerable<string> ReadOutputAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield break;
        }
        public Task WriteInputAsync(string input, CancellationToken cancellationToken)
        {
            Input += input;
            return Task.CompletedTask;
        }
        public Task FlushInputAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public void Resize(int columns, int rows) => Size = (columns, rows);
        public Task CloseAsync() { CloseCount++; return Task.CompletedTask; }
        public void Kill() => Assert.Fail("Terminal close must use asynchronous teardown.");
        public void Dispose() { }
    }
}
