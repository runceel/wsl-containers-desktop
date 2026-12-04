namespace WslContainersDesktop.Infrastructure.Cli;

/// <summary>
/// 実際のOSプロセスを起動する <see cref="IWslcProcessFactory"/>。
/// </summary>
public sealed class WslcProcessFactory(bool usePseudoConsole = true) : IWslcProcessFactory
{
    public IWslcProcess Create(string executablePath, IReadOnlyList<string> arguments)
    {
        return new WslcProcess(executablePath, arguments);
    }

    public IWslcInteractiveProcess CreateInteractive(string executablePath, IReadOnlyList<string> arguments)
    {
        return usePseudoConsole ? new ConPtyProcess(executablePath, arguments)
            : new WslcInteractiveProcess(executablePath, arguments);
    }
}
