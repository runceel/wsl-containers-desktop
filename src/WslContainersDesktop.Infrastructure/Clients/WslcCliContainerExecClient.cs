using WslContainersDesktop.Application.Ports;
using WslContainersDesktop.Infrastructure.Cli;

namespace WslContainersDesktop.Infrastructure.Clients;

/// <summary>
/// <c>wslc</c> CLIを利用してコンテナexecポートを実装する。
/// </summary>
public sealed class WslcCliContainerExecClient(IWslcCliRunner cliRunner, bool terminalMode = true) : IContainerExecClient
{
    private readonly WslcCliCommandExecutor _executor = new(cliRunner);

    /// <inheritdoc/>
    public Task<IContainerExecSession> OpenExecSessionAsync(string containerId, CancellationToken cancellationToken = default)
    {
        return _executor.OpenInteractiveAsync(
            terminalMode ? ["container", "exec", "-i", "-t", "-e", "TERM=xterm-256color", containerId, "/bin/sh"]
                : ["container", "exec", "-i", containerId, "/bin/sh"], cancellationToken);
    }
}
