using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting.AppContainer;

namespace WslContainersDesktop_App_Tests.Testing;

internal static class NativeUiTest
{
    internal static async Task UntilAsync(Func<bool> predicate, Func<string>? diagnostic = null)
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        while (!predicate() && timer.Elapsed < TimeSpan.FromSeconds(3))
        {
            await Task.Delay(20);
        }
        Assert.IsTrue(predicate(), "Expected the mounted UI condition within three seconds. " + diagnostic?.Invoke());
    }

    internal static async Task RunOnUIThreadAsync(Func<Task> action, TimeSpan? timeout = null)
    {
        DispatcherQueue? dispatcher = DispatcherQueue.GetForCurrentThread() ?? UITestMethodAttribute.DispatcherQueue;
        Assert.IsNotNull(dispatcher);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Assert.IsTrue(dispatcher.TryEnqueue(async () =>
        {
            try
            {
                await action();
                completion.TrySetResult();
            }
            catch (Exception error)
            {
                completion.TrySetException(error);
            }
        }));
        await completion.Task.WaitAsync(timeout ?? TimeSpan.FromSeconds(10));
    }

    internal static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            foreach (DependencyObject child in Descendants(VisualTreeHelper.GetChild(root, index)))
            {
                yield return child;
            }
        }
    }
}
