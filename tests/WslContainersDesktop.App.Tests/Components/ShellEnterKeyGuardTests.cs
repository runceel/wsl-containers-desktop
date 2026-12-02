using WslContainersDesktop_App.Components;

namespace WslContainersDesktop_App_Tests.Components;

[TestClass]
public sealed class ShellEnterKeyGuardTests
{
    [TestMethod]
    public void Enter_OrdinaryPress_SubmitsOnceOnReleaseWithoutAutoRepeat()
    {
        var guard = new ShellEnterKeyGuard();
        Assert.IsTrue(guard.KeyDown(true));
        Assert.IsTrue(guard.KeyDown(true, repeat: true));
        Assert.IsTrue(guard.KeyUp(true));
        Assert.IsFalse(guard.KeyUp(true));
        Assert.IsFalse(guard.KeyDown(true, repeat: true));
        Assert.IsFalse(guard.KeyUp(true));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Composition_EndBeforeOrAfterEnterDown_DoesNotSubmitUntilNextPress(bool endsBeforeDown)
    {
        var guard = new ShellEnterKeyGuard();
        guard.CompositionStarted();
        if (endsBeforeDown) guard.CompositionEnded();
        Assert.IsFalse(guard.KeyDown(true));
        if (!endsBeforeDown) guard.CompositionEnded();
        Assert.IsFalse(guard.KeyUp(true));
        Assert.IsTrue(guard.KeyDown(true));
        Assert.IsTrue(guard.KeyUp(true));
    }

    [TestMethod]
    public void Composition_StartAfterDownOrEndAfterUp_DoesNotSubmit()
    {
        var guard = new ShellEnterKeyGuard();
        guard.KeyDown(true);
        guard.CompositionStarted();
        Assert.IsFalse(guard.KeyUp(true));
        guard.CompositionEnded();
        Assert.IsFalse(guard.KeyDown(true));
        Assert.IsFalse(guard.KeyUp(true));
        Assert.IsTrue(guard.KeyDown(true));
        Assert.IsTrue(guard.KeyUp(true));
    }

    [TestMethod]
    public void Enter_ModifiersOtherKeysOrFocusLoss_DoNotSubmit()
    {
        var guard = new ShellEnterKeyGuard();
        Assert.IsFalse(guard.KeyDown(false));
        Assert.IsFalse(guard.KeyUp(false));
        Assert.IsFalse(guard.KeyDown(true, modified: true));
        Assert.IsFalse(guard.KeyUp(true));
        guard.KeyDown(true);
        Assert.IsFalse(guard.KeyUp(true, modified: true));
        guard.KeyDown(true);
        guard.Reset();
        Assert.IsFalse(guard.KeyUp(true));
    }
}
