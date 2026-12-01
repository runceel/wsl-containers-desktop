using WslContainersDesktop_App.Navigation;
using WslContainersDesktop_App.State;

namespace WslContainersDesktop_App_Tests.State;

[TestClass]
public sealed class NavigationStateTests
{
    [TestMethod]
    public void Pane_AdaptiveChangesAndNavigation_PublishOnlyChangesAndPreserveEachOther()
    {
        var session = new NavigationSession();
        int changes = 0;
        session.Store.Subscribe(() => changes++);
        NavigationState initial = session.Store.GetSnapshot();
        session.SetPaneOpen(true);
        Assert.AreSame(initial, session.Store.GetSnapshot());
        session.SetPaneOpen(false);
        Assert.IsFalse(session.Store.GetSnapshot().IsPaneOpen);
        Assert.AreEqual(NavigationPageKey.Dashboard, session.Store.GetSnapshot().CurrentPageKey);
        Assert.AreEqual(1, changes);
        NavigationState closed = session.Store.GetSnapshot();
        session.SetPaneOpen(false);
        Assert.AreSame(closed, session.Store.GetSnapshot());
        session.NavigateTo(NavigationPageKey.Images);
        Assert.IsFalse(session.Store.GetSnapshot().IsPaneOpen);
        Assert.AreEqual(2, changes);
        session.SetPaneOpen(true);
        Assert.AreEqual(NavigationPageKey.Images, session.Store.GetSnapshot().CurrentPageKey);
        Assert.IsTrue(session.Store.GetSnapshot().IsPaneOpen);
        Assert.AreEqual(3, changes);
    }

    [TestMethod]
    public void Navigate_DefinedSelections_PublishesOnlyChangesAndRetainsLatestSnapshot()
    {
        var session = new NavigationSession();
        Assert.AreEqual(NavigationPageKey.Dashboard, session.Store.GetSnapshot().CurrentPageKey);
        int changes = 0;
        Action unsubscribe = session.Store.Subscribe(() => changes++);
        session.NavigateTo(NavigationPageKey.Settings);
        NavigationState settings = session.Store.GetSnapshot();
        Assert.AreEqual(NavigationPageKey.Settings, settings.CurrentPageKey);
        session.NavigateTo(NavigationPageKey.Settings);
        Assert.AreSame(settings, session.Store.GetSnapshot());
        Assert.AreEqual(1, changes);
        unsubscribe();
        session.NavigateTo(NavigationPageKey.Containers);
        Assert.AreEqual(NavigationPageKey.Containers, session.Store.GetSnapshot().CurrentPageKey);
        Assert.AreEqual(1, changes);
    }

    [TestMethod]
    public void Navigate_AlternateLandingAndEachDefinedPage_UsesTypedSelection()
    {
        var session = new NavigationSession(NavigationPageKey.Settings);
        Assert.AreEqual(NavigationPageKey.Settings, session.Store.GetSnapshot().CurrentPageKey);
        foreach (NavigationPageKey key in Enum.GetValues<NavigationPageKey>())
        {
            session.NavigateTo(key);
            Assert.AreEqual(key, session.Store.GetSnapshot().CurrentPageKey);
        }
    }

    [TestMethod]
    public void Navigate_UndefinedInitialOrTransition_RejectsWithoutPublishing()
    {
        var undefined = (NavigationPageKey)99;
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new NavigationSession(undefined));
        var session = new NavigationSession();
        NavigationState initial = session.Store.GetSnapshot();
        int changes = 0;
        session.Store.Subscribe(() => changes++);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => session.NavigateTo(undefined));
        Assert.AreSame(initial, session.Store.GetSnapshot());
        Assert.AreEqual(0, changes);
    }
}
