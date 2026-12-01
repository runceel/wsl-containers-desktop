using WslContainersDesktop_App.State;

namespace WslContainersDesktop_App_Tests.State;

[TestClass]
public sealed class StateStoreTests
{
    [TestMethod]
    public void Dispatch_ChangedSnapshot_NotifiesBothRootsAndUnsubscribesIdempotently()
    {
        var store = new StateStore<Counter, int>(new Counter(0), (state, amount) => state with { Value = state.Value + amount });
        Counter initial = store.GetSnapshot();
        int first = 0;
        int second = 0;
        Action unsubscribe = store.Subscribe(() => first++);
        Action unsubscribeSecond = store.Subscribe(() => second++);

        store.Dispatch(1);
        Counter changed = store.GetSnapshot();
        Assert.AreSame(changed, store.GetSnapshot());
        unsubscribe();
        unsubscribe();
        store.Dispatch(1);
        unsubscribeSecond();

        Assert.AreEqual(0, initial.Value);
        Assert.AreEqual(1, changed.Value);
        Assert.AreEqual(2, store.GetSnapshot().Value);
        Assert.AreEqual(1, first);
        Assert.AreEqual(2, second);
    }

    [TestMethod]
    public void Dispatch_EqualRecord_PreservesCachedIdentityWithoutNotification()
    {
        var initial = new Counter(4);
        var store = new StateStore<Counter, int>(initial, (state, _) => state with { });
        int notifications = 0;
        store.Subscribe(() => notifications++);

        store.Dispatch(0);

        Assert.AreSame(initial, store.GetSnapshot());
        Assert.AreEqual(0, notifications);
    }

    [TestMethod]
    public void Dispatch_ListenerUnsubscribesItself_NotifiesOnlyOnce()
    {
        var store = new StateStore<Counter, int>(new Counter(0), (state, amount) => state with { Value = state.Value + amount });
        int notifications = 0;
        Action? unsubscribe = null;
        unsubscribe = store.Subscribe(() =>
        {
            notifications++;
            unsubscribe!();
        });

        store.Dispatch(1);
        store.Dispatch(1);

        Assert.AreEqual(1, notifications);
        Assert.AreEqual(2, store.GetSnapshot().Value);
    }

    [TestMethod]
    public void Dispatch_ListenerRemovedDuringNotification_DoesNotCallRemovedListener()
    {
        var store = new StateStore<Counter, int>(new Counter(0), (state, amount) => state with { Value = state.Value + amount });
        int first = 0;
        int second = 0;
        Action? removeSecond = null;
        store.Subscribe(() =>
        {
            first++;
            removeSecond!();
        });
        removeSecond = store.Subscribe(() => second++);

        store.Dispatch(1);

        Assert.AreEqual(1, first);
        Assert.AreEqual(0, second);
    }

    [TestMethod]
    public void Dispatch_ListenerDispatchesAgain_PublishesBothImmutableSnapshots()
    {
        var store = new StateStore<Counter, int>(new Counter(0), (state, amount) => state with { Value = state.Value + amount });
        var observed = new List<int>();
        store.Subscribe(() =>
        {
            int value = store.GetSnapshot().Value;
            observed.Add(value);
            if (value == 1)
            {
                store.Dispatch(1);
            }
        });

        store.Dispatch(1);

        CollectionAssert.AreEqual(new[] { 1, 2 }, observed);
    }

    [TestMethod]
    public void Dispatch_ListenerThrows_NotifiesOtherRootsAndReportsFailure()
    {
        var store = new StateStore<Counter, int>(new Counter(0), (state, amount) => state with { Value = state.Value + amount });
        store.Subscribe(() => throw new InvalidOperationException("listener failed"));
        int notifications = 0;
        store.Subscribe(() => notifications++);

        AggregateException error = Assert.ThrowsExactly<AggregateException>(() => store.Dispatch(1));

        Assert.AreEqual("listener failed", error.InnerExceptions.Single().Message);
        Assert.AreEqual(1, notifications);
        Assert.AreEqual(1, store.GetSnapshot().Value);
    }

    private sealed record Counter(int Value);
}
