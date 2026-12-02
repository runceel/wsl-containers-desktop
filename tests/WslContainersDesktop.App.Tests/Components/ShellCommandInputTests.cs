using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting.AppContainer;
using WslContainersDesktop_App.Components;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App_Tests.Fakes;
using static WslContainersDesktop_App_Tests.Testing.NativeUiTest;

namespace WslContainersDesktop_App_Tests.Components;

[TestClass]
[DoNotParallelize]
public sealed class ShellCommandInputTests
{
    [UITestMethod]
    public Task KeyCycle_NativeEditorAndFakeExec_CompositionCommitDoesNotSendButNextEnterSendsOnce() => RunOnUIThreadAsync(async () =>
    {
        var session = new FakeContainerExecSession { SendGate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var runtime = new ContainerShellRuntime(new FakeContainerManagementService { ExecSession = session });
        await runtime.OpenAsync("a");
        using var input = new ShellCommandInput(() => runtime);
        var editor = new TextBox();
        input.Apply(editor);
        input.CompositionStarted();
        editor.Text = "echo 日本語";
        editor.Select(2, 0);
        input.Apply(editor);
        Assert.AreEqual(2, editor.SelectionStart);
        input.CompositionEnded();
        input.KeyDown(true);
        await input.KeyUpAsync(true);
        Assert.IsEmpty(session.Sent);
        input.KeyDown(true);
        Task sending = input.KeyUpAsync(true);
        input.KeyDown(true, repeat: true);
        await input.KeyUpAsync(true);
        CollectionAssert.AreEqual(new[] { "echo 日本語" }, session.Sent.ToArray());
        editor.Text = "next draft";
        session.SendGate.SetResult();
        await sending;
        input.Apply(editor);
        Assert.AreEqual("next draft", editor.Text);
        Assert.HasCount(1, runtime.Store.GetSnapshot().CommandHistory);
        input.Dispose();
        editor.Text = "detached";
        Assert.AreEqual("next draft", runtime.Store.GetSnapshot().CommandText);
        input.KeyDown(true);
        await input.KeyUpAsync(true);
        Assert.HasCount(1, session.Sent);
        await runtime.ShutdownAsync();
    });

    [UITestMethod]
    public Task KeyCycle_TargetChangesOrDisconnects_DoesNotSendToNewTarget() => RunOnUIThreadAsync(async () =>
    {
        var first = new FakeContainerExecSession();
        var second = new FakeContainerExecSession();
        var service = new FakeContainerManagementService();
        service.OpenExecSessionResults.Enqueue(first);
        service.OpenExecSessionResults.Enqueue(second);
        var runtime = new ContainerShellRuntime(service);
        await runtime.OpenAsync("a");
        using var input = new ShellCommandInput(() => runtime);
        var editor = new TextBox();
        input.Apply(editor);
        editor.Text = "do not run";
        input.KeyDown(true);
        await runtime.OpenAsync("b");
        await input.KeyUpAsync(true);
        Assert.IsEmpty(first.Sent);
        Assert.IsEmpty(second.Sent);
        input.KeyDown(true);
        await runtime.CloseAsync();
        await input.KeyUpAsync(true);
        Assert.IsEmpty(second.Sent);
        await runtime.ShutdownAsync();
    });
}
