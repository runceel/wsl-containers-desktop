using System.Collections.Specialized;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Hosting;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting.AppContainer;
using WslContainersDesktop_App.Components;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App.Tables;
using WslContainersDesktop_App_Tests.Testing;
using static WslContainersDesktop_App_Tests.Testing.NativeUiTest;

namespace WslContainersDesktop_App_Tests.Components;

[TestClass]
[DoNotParallelize]
public sealed class VirtualizedTableComponentTests
{
    [UITestMethod]
    public async Task Render_FivePresets_PreserveGeometryResizeAndTerminalCleanup()
    {
        await RunOnUIThreadAsync(async () =>
        {
            foreach (TableLayoutPreset preset in Enum.GetValues<TableLayoutPreset>())
            {
                TableColumnLayout layout = TableColumnLayoutCatalog.Create(preset);
                var store = new RowStore();
                using var fixture = new Fixture(store, layout);
                await UntilAsync(() => fixture.Host.IsLoaded);
                ListView? candidate = Find<ListView>(fixture.Host, "Rows");
                Assert.IsNotNull(candidate);
                ListView list = candidate;
                await UntilAsync(() => list.ContainerFromIndex(0) is not null);
                Grid header = DataGrid(fixture.Host, layout, TableLayoutRole.Header);
                Grid row = DataGrid((DependencyObject)list.ContainerFromIndex(0), layout, TableLayoutRole.Row);
                Assert.IsFalse(Descendants(list).Contains(header));
                Assert.AreEqual(ListViewSelectionMode.None, list.SelectionMode);
                Assert.AreEqual(layout.ColumnCount * 2 - 1, header.ColumnDefinitions.Count);
                Assert.IsNotNull(header.Clip);
                Assert.IsNotNull(row.Clip);
                AssertGeometry(header, row, layout);
                var splitter = Descendants(header).OfType<TableColumnSplitter>().First();
                Assert.AreEqual(8d, splitter.KeyboardIncrement);
                Assert.IsTrue(splitter.IsTabStop);
                Assert.IsFalse(string.IsNullOrWhiteSpace(AutomationProperties.GetName(splitter)));
                Assert.IsTrue(splitter.ResizeColumns(40));
                await Task.Delay(40);
                fixture.Host.UpdateLayout();
                GridLength[] resized = Enumerable.Range(0, layout.ColumnCount).Select(layout.GetWidth).ToArray();
                store.UpdateFirst();
                await UntilAsync(() => Find<TextBlock>(fixture.Host, "Name:r0")?.Text == "updated:True");
                fixture.Host.UpdateLayout();
                Assert.AreSame(header, DataGrid(fixture.Host, layout, TableLayoutRole.Header));
                for (int index = 0; index < resized.Length; index++)
                {
                    Assert.AreEqual(resized[index], layout.GetWidth(index));
                    Assert.AreEqual(resized[index], header.ColumnDefinitions[index * 2].Width);
                }
                AssertGeometry(header, row, layout);
                fixture.Dispose();
                Assert.IsNull(TableLayoutBehavior.GetLayout(header));
                Assert.IsNull(TableLayoutBehavior.GetLayout(row));
                Assert.IsNull(header.Clip);
                Assert.IsNull(row.Clip);
                Assert.AreEqual(0, store.Subscriptions);
                GridLength detachedWidth = header.ColumnDefinitions[0].Width;
                layout.SetWidth(0, new GridLength(300));
                Assert.AreEqual(detachedWidth, header.ColumnDefinitions[0].Width);
            }
        });
    }

    [UITestMethod]
    public async Task Render_KeyedChangesAndRecycle_PreserveSourceAndUseLatestRowActions()
    {
        await RunOnUIThreadAsync(async () =>
        {
            var store = new RowStore();
            using var fixture = new Fixture(store, TableColumnLayoutCatalog.Create(TableLayoutPreset.Volumes));
            await UntilAsync(() => fixture.Host.IsLoaded);
            ListView? candidate = Find<ListView>(fixture.Host, "Rows");
            Assert.IsNotNull(candidate);
            ListView list = candidate;
            await UntilAsync(() => list.ContainerFromIndex(0) is not null);
            object source = list.ItemsSource;
            int resets = 0;
            var observed = (INotifyCollectionChanged)source;
            NotifyCollectionChangedEventHandler changed = (_, args) =>
            {
                if (args.Action == NotifyCollectionChangedAction.Reset) resets++;
            };
            observed.CollectionChanged += changed;
            var observedGrids = new HashSet<Grid>();
            void CaptureGrids()
            {
                foreach (Grid grid in Descendants(fixture.Host).OfType<Grid>()
                    .Where(grid => TableLayoutBehavior.GetLayout(grid) is not null))
                {
                    observedGrids.Add(grid);
                }
            }
            try
            {
                AssertVirtualized(list);
                CaptureGrids();
                TextBlock original = Find<TextBlock>(fixture.Host, "Name:r0")!;
                store.UpdateFirst();
                await UntilAsync(() => Find<TextBlock>(fixture.Host, "Name:r0")?.Text == "updated:True");
                Assert.AreSame(original, Find<TextBlock>(fixture.Host, "Name:r0"));
                Button firstAction = Find<Button>(fixture.Host, "Action:r0")!;
                ((IInvokeProvider)new ButtonAutomationPeer(firstAction).GetPattern(PatternInterface.Invoke)).Invoke();
                Assert.AreEqual(store.Snapshot().Rows[0], fixture.LastAction);
                TestRow[] rows = store.Snapshot().Rows.Where(row => row.Id != "r1").ToArray();
                var reordered = rows.Skip(1).ToList();
                reordered.Insert(2, rows[0]);
                reordered.Insert(0, new TestRow("new", "added", false));
                reordered[^1] = reordered[^1] with { Name = "recycled-latest", Busy = true };
                store.Set(reordered.ToArray());
                await UntilAsync(() => Find<TextBlock>(fixture.Host, "Name:new")?.Text == "added:False");
                Assert.AreSame(source, list.ItemsSource);
                Assert.AreEqual(0, resets);
                Assert.IsNotNull(Find<TextBlock>(fixture.Host, "Name:r0"));
                Assert.AreEqual(1000, list.Items.Count);
                TestRow last = reordered[^1];
                list.ScrollIntoView(list.Items[list.Items.Count - 1]);
                await UntilAsync(() => Find<TextBlock>(fixture.Host, "Name:" + last.Id)?.Text == "recycled-latest:True");
                CaptureGrids();
                Button action = Find<Button>(fixture.Host, "Action:" + last.Id)!;
                ((IInvokeProvider)new ButtonAutomationPeer(action).GetPattern(PatternInterface.Invoke)).Invoke();
                Assert.AreEqual(last, fixture.LastAction);
                AssertVirtualized(list);
                Assert.AreEqual(0, resets);
                ScrollViewer scroll = Descendants(list).OfType<ScrollViewer>().First();
                double offset = scroll.VerticalOffset;
                TestRow[] lastUpdate = (TestRow[])store.Snapshot().Rows.Clone();
                lastUpdate[^1] = lastUpdate[^1] with { Name = "viewport-retained" };
                store.Set(lastUpdate);
                await UntilAsync(() => Find<TextBlock>(fixture.Host, "Name:" + last.Id)?.Text == "viewport-retained:True");
                Assert.AreEqual(offset, scroll.VerticalOffset, 1d);
                fixture.Dispose();
                var widths = observedGrids.ToDictionary(grid => grid, grid => grid.ColumnDefinitions[0].Width);
                foreach (Grid grid in observedGrids)
                {
                    Assert.IsNull(TableLayoutBehavior.GetLayout(grid));
                    Assert.IsNull(grid.Clip);
                }
                fixture.Layout.SetWidth(0, new GridLength(420));
                foreach ((Grid grid, GridLength width) in widths)
                {
                    Assert.AreEqual(width, grid.ColumnDefinitions[0].Width);
                }
            }
            finally
            {
                observed.CollectionChanged -= changed;
            }
        });
    }

    [UITestMethod]
    public async Task Render_TemporaryUnloadAndNarrowViewport_PreservesSharedLayoutAndFixedRail()
    {
        await RunOnUIThreadAsync(async () =>
        {
            TableColumnLayout layout = TableColumnLayoutCatalog.Create(TableLayoutPreset.Volumes);
            var store = new RowStore();
            using var fixture = new Fixture(store, layout);
            await UntilAsync(() => Find<ListView>(fixture.Host, "Rows")?.ContainerFromIndex(0) is not null);
            ListView list = Find<ListView>(fixture.Host, "Rows")!;
            Grid header = DataGrid(fixture.Host, layout, TableLayoutRole.Header);
            Grid row = DataGrid((DependencyObject)list.ContainerFromIndex(0), layout, TableLayoutRole.Row);
            layout.SetWidth(0, new GridLength(310));
            await UntilAsync(() => row.ColumnDefinitions[0].Width.Value == 310);
            fixture.Detach();
            await UntilAsync(() => !fixture.Host.IsLoaded);
            Assert.AreEqual(1, store.Subscriptions);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            fixture.Attach();
            fixture.Host.Width = 380;
            await UntilAsync(() => fixture.Host.IsLoaded && header.ActualWidth > 0);
            fixture.Host.UpdateLayout();
            Assert.AreSame(list, Find<ListView>(fixture.Host, "Rows"));
            Assert.AreSame(header, DataGrid(fixture.Host, layout, TableLayoutRole.Header));
            Assert.AreEqual(310d, layout.GetWidth(0).Value);
            AssertGeometry(header, row, layout);
            Assert.IsNotNull(header.Clip);
            double headerWidth = header.ColumnDefinitions[0].Width.Value;
            fixture.Dispose();
            Assert.AreEqual(0, store.Subscriptions);
            Assert.IsNull(TableLayoutBehavior.GetLayout(header));
            layout.SetWidth(0, new GridLength(400));
            Assert.AreEqual(headerWidth, header.ColumnDefinitions[0].Width.Value);
        });
    }

    [UITestMethod]
    public async Task Render_ChangedPreset_RebuildsNativeTracksForNewSchema()
    {
        await RunOnUIThreadAsync(async () =>
        {
            var store = new RowStore();
            using var fixture = new Fixture(store, TableColumnLayoutCatalog.Create(TableLayoutPreset.Volumes));
            await UntilAsync(() => Find<ListView>(fixture.Host, "Rows")?.ContainerFromIndex(0) is not null);
            ListView list = Find<ListView>(fixture.Host, "Rows")!;
            var next = TableColumnLayoutCatalog.Create(TableLayoutPreset.Networks);
            fixture.Layout = next;
            store.UpdateFirst();
            await UntilAsync(() => ReferenceEquals(TableLayoutBehavior.GetLayout(
                Descendants(fixture.Host).OfType<Grid>().First(grid =>
                    TableLayoutBehavior.GetRole(grid) == TableLayoutRole.Header
                    && TableLayoutBehavior.GetLayout(grid) is not null)), next));
            Grid header = DataGrid(fixture.Host, next, TableLayoutRole.Header);
            Grid row = DataGrid((DependencyObject)list.ContainerFromIndex(0), next, TableLayoutRole.Row);
            Assert.AreEqual(next.ColumnCount * 2 - 1, header.ColumnDefinitions.Count);
            Assert.AreEqual(next.ColumnCount * 2 - 1, row.ColumnDefinitions.Count);
            fixture.Host.UpdateLayout();
            AssertGeometry(header, row, next);
        });
    }

    [UITestMethod]
    public void Render_DuplicateIdentity_RejectsRowsBeforeReactorFallbackReset()
    {
        var props = new VirtualizedTableProps<TestRow>(TableColumnLayoutCatalog.Create(TableLayoutPreset.Volumes),
                [new("same", "first", false), new("same", "second", true)], static row => row.Id,
                Enumerable.Range(0, 4).Select(_ => (Element)Factories.TextBlock("Header")).ToArray(),
                static _ => [], static _ => Factories.TextBlock(""), "Rows",
                ["Split1", "Split2", "Split3"], ["Resize1", "Resize2", "Resize3"]);

        ArgumentException error = Assert.ThrowsExactly<ArgumentException>(props.ValidateRowKeys);
        StringAssert.Contains(error.Message, "unique");
    }

    private static void AssertVirtualized(ListView list)
    {
        int realized = Enumerable.Range(0, list.Items.Count).Count(index => list.ContainerFromIndex(index) is not null);
        Assert.IsTrue(realized > 0 && realized < 100, $"Expected bounded virtualization; realized {realized} rows.");
    }

    private static void AssertGeometry(Grid header, Grid row, TableColumnLayout layout)
    {
        for (int index = 0; index < layout.ColumnCount; index++)
        {
            ColumnDefinition headerColumn = header.ColumnDefinitions[index * 2];
            ColumnDefinition rowColumn = row.ColumnDefinitions[index * 2];
            Assert.AreEqual(layout.GetWidth(index).GridUnitType, headerColumn.Width.GridUnitType);
            Assert.AreEqual(headerColumn.ActualWidth, rowColumn.ActualWidth, 0.5);
            Assert.AreEqual(layout.GetMinWidth(index), rowColumn.MinWidth);
        }
        foreach (Grid data in new[] { header, row })
        {
            var outer = (Grid)data.Parent;
            Assert.AreEqual(layout.ActionRailWidth, outer.ColumnDefinitions[1].ActualWidth, 0.5);
        }
    }

    private static Grid DataGrid(DependencyObject root, TableColumnLayout layout, TableLayoutRole role) =>
        Descendants(root).OfType<Grid>().First(grid =>
            ReferenceEquals(TableLayoutBehavior.GetLayout(grid), layout) && TableLayoutBehavior.GetRole(grid) == role);

    private static T? Find<T>(DependencyObject root, string id) where T : FrameworkElement =>
        Descendants(root).OfType<T>().FirstOrDefault(element => AutomationProperties.GetAutomationId(element) == id);

    private sealed record TestRow(string Id, string Name, bool Busy);
    private sealed record Snapshot(TestRow[] Rows);

    private sealed class RowStore
    {
        private readonly StateStore<Snapshot, Snapshot> _store = new(
            new Snapshot(Enumerable.Range(0, 1000).Select(index => new TestRow("r" + index, "row" + index, false)).ToArray()),
            static (_, next) => next);
        internal int Subscriptions { get; private set; }
        internal Snapshot Snapshot() => _store.GetSnapshot();
        internal Action Subscribe(Action listener)
        {
            Subscriptions++;
            Action unsubscribe = _store.Subscribe(listener);
            bool active = true;
            return () =>
            {
                if (!active) return;
                active = false;
                unsubscribe();
                Subscriptions--;
            };
        }
        internal void Set(TestRow[] rows) => _store.Dispatch(new Snapshot(rows));
        internal void UpdateFirst()
        {
            TestRow[] rows = (TestRow[])Snapshot().Rows.Clone();
            rows[0] = rows[0] with { Name = "updated", Busy = true };
            Set(rows);
        }
    }

    private sealed class Harness(RowStore store, Func<TableColumnLayout> getLayout, Action<TestRow> onAction) : Component
    {
        public override Element Render()
        {
            Snapshot state = UseExternalStore(store.Subscribe, store.Snapshot);
            TableColumnLayout layout = getLayout();
            return Factories.Component<VirtualizedTableComponent<TestRow>, VirtualizedTableProps<TestRow>>(new(
                layout, state.Rows, static row => row.Id,
                Enumerable.Range(0, layout.ColumnCount).Select(index => (Element)Factories.TextBlock("Column" + index)).ToArray(),
                row => Enumerable.Range(0, layout.ColumnCount).Select(index => (Element)Factories.TextBlock(
                    index == 0 ? $"{row.Name}:{row.Busy}" : "Cell" + index).AutomationId(index == 0 ? "Name:" + row.Id : "")).ToArray(),
                row => Factories.Button("Act", () => onAction(row)).AutomationId("Action:" + row.Id),
                "Rows",
                Enumerable.Range(0, layout.ColumnCount - 1).Select(index => "Splitter" + index).ToArray(),
                Enumerable.Range(0, layout.ColumnCount - 1).Select(index => "Resize column " + index).ToArray()));
        }
    }

    private sealed class Fixture : IDisposable
    {
        private readonly ThemeResourceFixture _resources = new();
        private readonly Window _window;
        private readonly Grid _panel = new();
        private bool _disposed;
        internal ReactorHostControl Host { get; } = new();
        internal TestRow? LastAction { get; private set; }
        internal TableColumnLayout Layout { get; set; }
        internal Fixture(RowStore store, TableColumnLayout layout)
        {
            Layout = layout;
            Host.Mount(new Harness(store, () => Layout, row => LastAction = row));
            _panel.Children.Add(Host);
            _window = new Window { Content = _panel };
            _window.AppWindow.Resize(new global::Windows.Graphics.SizeInt32(1200, 400));
            _window.Activate();
            _window.AppWindow.Hide();
        }
        internal void Detach() => _panel.Children.Remove(Host);
        internal void Attach() => _panel.Children.Add(Host);
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Host.Dispose();
            _window.Close();
            _resources.Dispose();
        }
    }
}
