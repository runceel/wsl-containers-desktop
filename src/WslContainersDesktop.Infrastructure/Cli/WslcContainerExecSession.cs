using System.Runtime.CompilerServices;
using WslContainersDesktop.Application.Ports;

namespace WslContainersDesktop.Infrastructure.Cli;

/// <summary>
/// <see cref="IWslcInteractiveProcess"/> を利用するコンテナexecセッション。
/// </summary>
public sealed class WslcContainerExecSession(IWslcInteractiveProcess process) : IContainerTerminalSession
{
    private bool _closed;
    private readonly object _closeGate = new();
    private Task? _close;

    public bool IsClosed => _closed;

    public async IAsyncEnumerable<string> ReadOutputAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var chunk in process.ReadOutputAsync(cancellationToken))
        {
            yield return chunk;
        }

        _closed = true;
    }

    public async Task SendCommandAsync(string command, CancellationToken cancellationToken = default)
    {
        await process.WriteInputAsync(command + "\n", cancellationToken);
        await process.FlushInputAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task WriteInputAsync(string input, CancellationToken cancellationToken = default)
    {
        await process.WriteInputAsync(input, cancellationToken).ConfigureAwait(false);
        await process.FlushInputAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task ResizeAsync(int columns, int rows, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (process is not IWslcTerminalProcess terminal)
            throw new NotSupportedException("This session does not provide a terminal.");
        terminal.Resize(columns, rows);
        return Task.CompletedTask;
    }

    public Task CloseAsync(CancellationToken cancellationToken = default)
    {
        lock (_closeGate) { return _close ??= CloseCoreAsync(); }
    }

    private async Task CloseCoreAsync()
    {
        try
        {
            if (process is IWslcTerminalProcess terminal)
                await terminal.CloseAsync().ConfigureAwait(false);
            else process.Kill();
        }
        finally { process.Dispose(); _closed = true; }
    }
}
