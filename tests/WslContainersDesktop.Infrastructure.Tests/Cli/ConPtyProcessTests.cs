using WslContainersDesktop.Infrastructure.Cli;

namespace WslContainersDesktop.Infrastructure.Tests.Cli;

[TestClass]
public sealed class ConPtyProcessTests
{
    [TestMethod]
    [Timeout(30000, CooperativeCancellation = true)]
    public async Task Output_OwnedWindowsProcess_StreamsUnicodeAndClosesAfterNaturalExit()
    {
        if (!OperatingSystem.IsWindows()) Assert.Inconclusive("ConPTY requires Windows.");
        string shell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),
            @"WindowsPowerShell\v1.0\powershell.exe");
        var process = new ConPtyProcess(shell, ["-NoLogo", "-NoProfile", "-NonInteractive", "-Command",
            "[Console]::Write('terminal-' + [char]0x65e5 + [char]0x672c + '-done')"]);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            await process.StartAsync(timeout.Token);
            string output = "";
            await foreach (string chunk in process.ReadOutputAsync(timeout.Token)) output += chunk;
            StringAssert.Contains(output, "terminal-\u65e5\u672c-done");
        }
        finally { await process.CloseAsync(); process.Dispose(); }
    }

    [TestMethod]
    [Timeout(30000, CooperativeCancellation = true)]
    public async Task Output_SupplementaryUnicode_NeverSplitsSurrogatePairsAcrossBridgeFrames()
    {
        if (!OperatingSystem.IsWindows()) Assert.Inconclusive("ConPTY requires Windows.");
        string shell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),
            @"WindowsPowerShell\v1.0\powershell.exe");
        var process = new ConPtyProcess(shell, ["-NoLogo", "-NoProfile", "-NonInteractive", "-Command",
            "[Console]::OutputEncoding=[Text.UTF8Encoding]::new($false); [Console]::Write((('x' + [char]::ConvertFromUtf32(0x1f680)) * 20000))"]);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            await process.StartAsync(timeout.Token);
            bool receivedSupplementary = false;
            await foreach (string chunk in process.ReadOutputAsync(timeout.Token))
            {
                Assert.IsFalse(char.IsHighSurrogate(chunk[^1]), "A JSON bridge frame must not end halfway through a Unicode scalar.");
                Assert.IsFalse(char.IsLowSurrogate(chunk[0]), "A JSON bridge frame must not begin halfway through a Unicode scalar.");
                receivedSupplementary |= chunk.Contains("\U0001f680", StringComparison.Ordinal);
            }
            Assert.IsTrue(receivedSupplementary, "The native process must emit the supplementary character, not a replacement.");
        }
        finally { await process.CloseAsync(); process.Dispose(); }
    }

    [TestMethod]
    [Timeout(30000, CooperativeCancellation = true)]
    public async Task Close_BlockedOutputConsumer_DrainsOwnedProcessWithoutDeadlock()
    {
        if (!OperatingSystem.IsWindows()) Assert.Inconclusive("ConPTY requires Windows.");
        string shell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),
            @"WindowsPowerShell\v1.0\powershell.exe");
        var process = new ConPtyProcess(shell, ["-NoLogo", "-NoProfile", "-NonInteractive", "-Command",
            "while ($true) { [Console]::Write(('x' * 8192)) }"]);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await process.StartAsync(timeout.Token);
        await Task.Delay(300, timeout.Token);
        await process.CloseAsync().WaitAsync(timeout.Token);
        process.Dispose();
    }

    [TestMethod]
    public async Task Start_MissingExecutable_ReportsFailureAndReleasesResources()
    {
        if (!OperatingSystem.IsWindows()) Assert.Inconclusive("ConPTY requires Windows.");
        var process = new ConPtyProcess(@"Z:\Hakonexa-does-not-exist.exe", []);
        await Assert.ThrowsExactlyAsync<System.ComponentModel.Win32Exception>(() => process.StartAsync(CancellationToken.None));
        await process.CloseAsync();
        process.Dispose();
    }
}
