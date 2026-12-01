using WslContainersDesktop_App.Dispatching;

namespace WslContainersDesktop_App_Tests.Fakes;

internal sealed class DelayedCompletionDispatcher : IUiDispatcher
{
    public bool DelayNext { get; set; }
    public TaskCompletionSource Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public void Invoke(Action action) => action();
    public Task InvokeAsync(Action action, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        action();
        if (!DelayNext) return Task.CompletedTask;
        DelayNext = false;
        return Completion.Task.WaitAsync(cancellationToken);
    }
}
