namespace WslContainersDesktop.Infrastructure.Cli;

/// <summary>A pseudoconsole process with asynchronous terminal resource teardown.</summary>
public interface IWslcTerminalProcess : IWslcInteractiveProcess
{
    /// <summary>Resizes the pseudoconsole in character cells.</summary>
    void Resize(int columns, int rows);

    /// <summary>Stops the owned process and joins input/output before releasing handles.</summary>
    Task CloseAsync();
}
