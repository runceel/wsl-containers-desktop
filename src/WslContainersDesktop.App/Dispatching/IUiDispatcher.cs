namespace WslContainersDesktop_App.Dispatching;

/// <summary>
/// Presentationの状態更新をUIスレッドで行うための抽象。
/// </summary>
public interface IUiDispatcher
{
    /// <summary>
    /// 指定された処理をUIスレッドで実行する。
    /// </summary>
    /// <param name="action">実行する処理。</param>
    void Invoke(Action action);

    /// <summary>
    /// Executes a UI mutation and observes its completion or failure.
    /// </summary>
    async Task InvokeAsync(Action action, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        cancellationToken.ThrowIfCancellationRequested();
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // Cancellation may discard queued work, but must still wait for a running mutation.
        int phase = 0;
        using CancellationTokenRegistration registration = cancellationToken.Register(() =>
        {
            if (Interlocked.CompareExchange(ref phase, 2, 0) == 0)
            {
                completion.TrySetCanceled(cancellationToken);
            }
        });
        try
        {
            Invoke(() =>
            {
                if (Interlocked.CompareExchange(ref phase, 1, 0) != 0)
                {
                    return;
                }

                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    action();
                    if (cancellationToken.IsCancellationRequested)
                    {
                        completion.TrySetCanceled(cancellationToken);
                    }
                    else
                    {
                        completion.TrySetResult();
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    completion.TrySetCanceled(cancellationToken);
                }
                catch (Exception error)
                {
                    completion.TrySetException(error);
                }
                finally
                {
                    Volatile.Write(ref phase, 2);
                }
            });
        }
        catch (Exception error)
        {
            completion.TrySetException(error);
        }

        await completion.Task.ConfigureAwait(false);
    }
}
