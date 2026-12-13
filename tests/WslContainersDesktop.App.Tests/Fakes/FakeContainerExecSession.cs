using System.Runtime.CompilerServices;
using System.Threading.Channels;
using WslContainersDesktop.Application.Ports;

namespace WslContainersDesktop_App_Tests.Fakes;

internal sealed class FakeContainerExecSession : IContainerTerminalSession
{
    public Channel<string> Output { get; } = Channel.CreateUnbounded<string>();
    public IAsyncEnumerable<string>? OutputOverride { get; init; }
    public TaskCompletionSource? SendGate { get; init; }
    public Exception? SendException { get; set; }
    public Exception? CloseException { get; init; }
    public List<string> Sent { get; } = [];
    public List<(int Columns, int Rows)> Resizes { get; } = [];
    public bool IsClosed { get; private set; }
    public int CloseCount { get; private set; }
    public int ReadCount { get; private set; }
    public async IAsyncEnumerable<string> ReadOutputAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ReadCount++;
        IAsyncEnumerable<string> output = OutputOverride ?? Output.Reader.ReadAllAsync(cancellationToken);
        await foreach (string chunk in output) yield return chunk;
    }
    public async Task SendCommandAsync(string command, CancellationToken cancellationToken = default)
    {
        Sent.Add(command);
        if (SendGate is not null) await SendGate.Task;
        if (SendException is not null) throw SendException;
    }
    public Task CloseAsync(CancellationToken cancellationToken = default)
    {
        CloseCount++;
        IsClosed = true;
        Output.Writer.TryComplete();
        return CloseException is null ? Task.CompletedTask : Task.FromException(CloseException);
    }
    public Task WriteInputAsync(string input, CancellationToken cancellationToken = default) =>
        SendCommandAsync(input, cancellationToken);
    public Task ResizeAsync(int columns, int rows, CancellationToken cancellationToken = default)
    {
        Resizes.Add((columns, rows));
        return Task.CompletedTask;
    }
}
