using System.IO;
using System.Windows;
using System.Windows.Controls;
using Shabpa.Kit;
using Shabpa.Pages;
using Xunit;

namespace Shabpa.Tests;

/// <summary>"Specified element is already the logical child of another element" killed a rebuild in the real log (the permission list of
/// the security page, only when running as administrator). Every page is built and refreshed over and over, in both elevation modes,
/// without catching anything: a page that throws here would throw in front of the user.</summary>
[Collection("Wpf")]
public class PageRebuildTests
{
    private static readonly (string name, Func<PageBase> make)[] Pages =
    [
        ("home", () => new HomePage()), ("system", () => new SystemPage()), ("comfort", () => new ComfortPage()), ("profiles", () => new ProfilesPage()),
        ("overlay", () => new OverlayPage()), ("playtime", () => new GameLogPage()), ("network", () => new NetworkPage()), ("dns", () => new DnsPage()),
        ("downloads", () => new DownloadsPage()), ("files", () => new FilesPage()), ("health", () => new HealthPage()), ("tasks", () => new TasksPage()),
        ("mic", () => new MicrophonePage()), ("weather", () => new WeatherPage()), ("support", () => new SupportPage()), ("donate", () => new DonatePage()), ("update", () => new UpdatePage()),
        ("settings", () => new SettingsPage()), ("kit", () => new KitPage()), ("rewards", () => new RewardsPage()),
        // leaves that sit inside the tab pages above, built on their own as well
        ("diagnostics", () => new DiagnosticsPage()), ("game-diagnostics", () => new GameDiagnosticsPage()),
        ("disk-diagnostics", () => new DiskDiagnosticsPage()), ("connection-diagnostics", () => new ConnectionDiagnosticsPage()),
        ("security", () => new SecurityPage()), ("health-overview", () => new HealthOverviewPage()), ("health-report", () => new HealthReportPage()),
        ("energy", () => new EnergyPage()), ("history", () => new HistoryPage()), ("memory", () => new MemoryPage()), ("power", () => new PowerPage()),
        ("remote", () => new RemotePage()), ("rules", () => new RulesPage()), ("wake", () => new WakePage()), ("usage", () => new UsagePage()),
        ("ping", () => new PingPage()), ("space", () => new SpacePage()), ("duplicates", () => new DuplicatesPage()), ("backup", () => new BackupPage()),
        ("cleanup", () => new CleanupPage()), ("todo", () => new TodoPage()), ("focus", () => new FocusPage()), ("weekly", () => new WeeklyReportPage()),
        ("profile-list", () => new ProfileListPage()), ("automation", () => new AutomationPage()), ("run-history", () => new RunHistoryPage()),
        ("app-updates", () => new AppUpdatesPage()), ("drivers", () => new DriversPage()), ("game-tune", () => new GameTunePage()), ("rgb", () => new RgbPage()),
    ];

    private static Window OffScreen(UIElement content) => new()
    {
        Content = content, Width = 900, Height = 700, ShowActivated = false, ShowInTaskbar = false,
        WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = -30000,
    };

    private static void Prepare()
    {
        StaRunner.EnsureApp();
        _ = new Hub(new Store(Path.Combine(Path.GetTempPath(), "shabpa-rebuild-" + Guid.NewGuid().ToString("N"))), dryRun: true, demo: true);
    }

    [Fact]
    public void Network_and_rewards_root_snapshots_preserve_filters_without_business_side_effects()
    {
        StaRunner.Run(() =>
        {
            Prepare();
            var usage = new UsagePage.ViewState(UsagePage.Span.Month, "saved-app");
            var live = new PingPage.ViewState(true);
            var state = new NetworkPage.ViewState("usage", live, usage);
            var net = new NetworkPage(state);
            var snapshot = Assert.IsType<NetworkPage.ViewState>(net.CaptureViewState());
            Assert.Equal(state, snapshot);
            Assert.Equal("usage", net.ResourceSubroute);
            Assert.Equal(1, net.MaterializedTabs); // restored straight to Usage, no Live visual allocation
            Assert.Equal(live, net.CaptureViewState()!.Live);
            var inactive = new NetworkPage(state with { Tab = "live" });
            Assert.Equal(1, inactive.MaterializedTabs);
            Assert.Equal(usage, inactive.CaptureViewState()!.Usage); // sleep again before Usage opened
            inactive.Select("diagnostics");
            Assert.Null(inactive.CaptureViewState()); // preserve draft/probe/results
            var fresh = new NetworkPage();
            var page = Assert.IsType<PingPage>(fresh.PageOf<PingPage>());
            var target = AllDescendants(page).OfType<TextBox>().First();
            target.Text = "unsaved.example";
            Assert.Null(fresh.CaptureViewState());
            Assert.Equal("unsaved.example", target.Text);

            var rewardsEngine = Hub.I.Rewards;
            var feathers = rewardsEngine.State.Feathers;
            var owned = rewardsEngine.State.Owned.ToArray();
            var shop = new Shabpa.Core.BoofiShopState("", "", "", "cheap");
            var part = Shabpa.Core.BoofiCatalog.All.First(p => p.Slot == "hat");
            var wardrobe = new Shabpa.Core.BoofiWardrobeState(part.Slot, part.Id);
            var rewardState = new RewardsPage.ViewState(1, RewardsPage.Filter.Locked, shop,
                wardrobe, Shabpa.Core.PremiumTheme.All[0].Key, ["seen"], true, new() { [0] = 96, [1] = 48 });
            var reward = new RewardsPage(rewardState);
            var captured = Assert.IsType<RewardsPage.ViewState>(reward.CaptureViewState());
            Assert.Equal("shop", reward.ResourceSubroute);
            Assert.Equal(rewardState.Shop, captured.Shop);
            Assert.Equal(rewardState.MedalFilter, captured.MedalFilter);
            Assert.Equal(rewardState.Wardrobe, captured.Wardrobe);
            Assert.Equal(rewardState.ThemeKey, captured.ThemeKey);
            Assert.Equal(rewardState.Seen, captured.Seen);
            Assert.Equal(96, captured.Offsets[0]);
            Assert.Equal(48, captured.Offsets[1]);
            Assert.Equal(feathers, rewardsEngine.State.Feathers);
            Assert.Equal(owned, rewardsEngine.State.Owned.ToArray());
            var preview = new RewardsPage(rewardState with { Tab = 2 });
            Assert.Equal(wardrobe, preview.CaptureViewState()!.Wardrobe);
        });
    }

    private static IEnumerable<DependencyObject> AllDescendants(DependencyObject root)
    {
        yield return root;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach (var item in AllDescendants(child)) yield return item;
    }

    [Fact]
    public void Root_snapshots_restore_user_selection_without_sharing_visuals()
    {
        StaRunner.Run(() =>
        {
            Prepare();
            var history = new Dictionary<string, double[]>
            {
                ["cpu"] = [11, 22], ["ram"] = [33], ["gpu"] = [44], ["net"] = [55],
            };
            var originalState = new HomePage.ViewState(Shabpa.Core.PowerAction.Hibernate, 120, DateTime.Now,
                "last-cleaned", 12, history, null, null, DateTime.MinValue, "");
            var home = new HomePage(originalState);
            var captured = Assert.IsType<HomePage.ViewState>(home.CaptureViewState());
            var restoredHome = new HomePage(captured);
            var restored = Assert.IsType<HomePage.ViewState>(restoredHome.CaptureViewState());
            Assert.NotSame(home.Content, restoredHome.Content);
            Assert.Equal(originalState.Action, restored.Action);
            Assert.Equal(120, restored.Delay);
            Assert.Equal("last-cleaned", restored.RamNote);
            Assert.Equal(originalState.OnSince, restored.OnSince);
            Assert.Equal(originalState.Seconds, restored.Seconds);
            Assert.Equal(history["cpu"], restored.History["cpu"]);
            Assert.NotSame(history["cpu"], restored.History["cpu"]);

            var gameState = new GameLogPage.ViewState(Shabpa.Core.PlaySpan.Month, "saved-game", "saved-session");
            var playtime = new GameLogPage(gameState);
            var restoredPlaytime = new GameLogPage(playtime.CaptureViewState());
            Assert.NotSame(playtime.Content, restoredPlaytime.Content);
            Assert.Equal(gameState, restoredPlaytime.CaptureViewState());
        });
    }

    [Fact]
    public void Derived_cabinet_and_history_views_rebuild_after_release_without_recreating_pages()
    {
        StaRunner.Run(() =>
        {
            Prepare();

            var rewards = new RewardsPage();
            rewards.Refresh();
            Assert.Equal(1, rewards.DerivedVisualSets);
            var root = Assert.IsType<StackPanel>(rewards.Content);
            var tabs = Assert.IsType<StackPanel>(root.Children[0]);
            void Select(int index)
            {
                if (tabs.Children.OfType<Segmented>().SingleOrDefault() is { } segmented) segmented.Select(index);
                else tabs.Children.OfType<RadioButton>().ElementAt(index).IsChecked = true;
            }

            Select(1); // open Shop and allow the no-longer-visible cabinet to age out
            Assert.Equal("shop", rewards.ResourceSubroute);
            Assert.True(rewards.TrimVisualViews(Environment.TickCount64 + 90_000, false, null));
            Assert.Equal(0, rewards.DerivedVisualSets);
            rewards.Refresh(); // a reward change while Shop is selected must not rebuild cabinet
            Assert.Equal(0, rewards.DerivedVisualSets);
            Select(0);
            Assert.Equal("medals", rewards.ResourceSubroute);
            Assert.Equal(1, rewards.DerivedVisualSets);
            Assert.True(rewards.TrimVisualViews(Environment.TickCount64 + 180_000, true, 0));
            Assert.Equal(0, rewards.DerivedVisualSets);
            rewards.Refresh();
            Assert.Equal(1, rewards.DerivedVisualSets);

            var network = new NetworkPage();
            network.Select("usage");
            var usage = Assert.IsType<UsagePage>(network.PageOf<UsagePage>());
            usage.Refresh();
            Assert.Equal(1, usage.DerivedVisualSets);
            network.Select("live");
            Assert.True(network.TrimInactiveTabs(Environment.TickCount64 + 60_000));
            Assert.Equal(0, usage.DerivedVisualSets);
            network.Select("usage");
            Assert.Same(usage, network.PageOf<UsagePage>());
            usage.Refresh();
            Assert.Equal(1, usage.DerivedVisualSets);

            var playtime = new GameLogPage();
            playtime.Refresh();
            Assert.Equal(1, playtime.DerivedVisualSets);
            Assert.True(playtime.ReleaseDetachedVisuals());
            Assert.Equal(0, playtime.DerivedVisualSets);
            Assert.False(playtime.ReleaseDetachedVisuals());
            playtime.Refresh();
            Assert.Equal(1, playtime.DerivedVisualSets);
        });
    }

    [Fact]
    public void Theme_store_and_owned_gallery_release_visuals_without_discarding_owned_items()
    {
        StaRunner.Run(() =>
        {
            Prepare();
            var store = new ThemeStoreView(Hub.I);
            Assert.True(store.HasVisuals);
            Assert.True(store.ReleaseInactiveVisuals());
            Assert.False(store.HasVisuals);
            Assert.False(store.ReleaseInactiveVisuals());
            store.Refresh();
            Assert.True(store.HasVisuals);
            var theme = PremiumTheme.All[0];
            Hub.I.Rewards.State.Owned.Add(theme.OwnedId);
            var owned = new OwnedThemeGallery(Hub.I);
            Assert.True(owned.Refresh());
            Assert.True(owned.MaterializedTiles > 0);
            Assert.True(owned.ReleaseInactiveVisuals());
            Assert.Equal(0, owned.MaterializedTiles);
            Assert.Contains(theme.OwnedId, Hub.I.Rewards.State.Owned);
            Assert.True(owned.Refresh());
            Assert.True(owned.MaterializedTiles > 0);
        });
    }

    [Fact]
    public void File_rows_explain_why_an_installed_app_is_protected()
    {
        StaRunner.Run(() =>
        {
            Prepare();
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var app = new CheckBox();
            var download = new CheckBox();
            var installedRow = RecycleFeedback.FileRow(app, Path.Combine(local, "Programs", "GapGPT", "resources", "bin", "gapcode.exe"),
                "", true, out var installed);
            RecycleFeedback.FileRow(download, Path.Combine(home, "Downloads", "GapGPT-Setup.exe"), "", false, out var installer);

            Assert.True(installed);
            Assert.False(app.IsEnabled);
            var texts = Assert.Single(installedRow.Children.OfType<StackPanel>());
            Assert.Contains(texts.Children.OfType<TextBlock>(),
                text => text.Text is "Part of an installed app" or "بخشی از برنامهٔ نصب‌شده");
            Assert.False(installer);
            Assert.True(download.IsEnabled);
        });
    }

    [Fact]
    public void Legacy_navigation_keys_open_the_combined_system_and_update_tabs()
    {
        StaRunner.Run(() =>
        {
            Prepare();
            var system = new SystemPage();
            Check(system, "rules", typeof(PowerPage), typeof(RulesPage));
            Check(system, "wake", typeof(HistoryPage), typeof(WakePage));
            Check(system, "memory", typeof(MemoryPage), typeof(GameTunePage));
            Check(system, "tune", typeof(MemoryPage), typeof(GameTunePage));

            var health = new HealthPage();
            Check(health, "apps", typeof(AppUpdatesPage), typeof(DriversPage));
            Check(health, "drivers", typeof(AppUpdatesPage), typeof(DriversPage));
        });

        static void Check(TabsPage page, string key, Type first, Type second)
        {
            // Start on another tab so the legacy path has to select its target.
            page.Select(page is SystemPage ? "energy" : "overview");
            page.Select(key);
            var layout = Assert.IsType<StackPanel>(page.Content);
            var host = Assert.Single(layout.Children.OfType<ContentControl>());
            var combined = Assert.IsType<StackedPage>(host.Content);
            var parts = Assert.IsType<StackPanel>(combined.Content).Children.OfType<PageBase>();
            Assert.Equal([first, second], parts.Select(part => part.GetType()));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Diagnostic_routes_select_native_pages_in_both_languages(bool english)
    {
        StaRunner.Run(() =>
        {
            Prepare();
            var old = L.En;
            try
            {
                L.En = english;
                Check(new HealthPage(), "diagnostics", typeof(DiagnosticsPage));
                Check(new NetworkPage(), "diagnostics", typeof(ConnectionDiagnosticsPage));
                Check(new FilesPage(), "activity", typeof(DiskDiagnosticsPage));
            }
            finally { L.En = old; }
        });
        static void Check(TabsPage page, string key, Type expected)
        {
            page.Select(key);
            var layout = Assert.IsType<StackPanel>(page.Content);
            Assert.IsType(expected, Assert.Single(layout.Children.OfType<ContentControl>()).Content);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Comfort_cards_are_compact_independent_stacks_in_both_languages(bool english)
    {
        StaRunner.Run(() =>
        {
            Prepare();
            var old = L.En;
            try
            {
                L.En = english;
                var page = new ComfortPage
                {
                    FlowDirection = english ? FlowDirection.LeftToRight : FlowDirection.RightToLeft,
                };
                var root = Assert.IsType<BlockGrid>(page.Content);
                var groups = root.Children.OfType<StackPanel>().ToArray();
                Assert.Equal(2, groups.Length);
                Assert.Equal(2, groups[0].Children.Count);
                Assert.Equal(4, groups[1].Children.Count);
                var keys = Assert.IsType<GlassCard>(groups[1].Children[2]);
                var game = Assert.IsType<GlassCard>(groups[1].Children[3]);
                Assert.Equal(english ? "Shortcuts" : "میانبرها",
                    ((TextBlock)((StackPanel)keys.Child).Children[0]).Text);
                var rows = ((StackPanel)keys.Child).Children.OfType<Grid>().ToArray();
                Assert.Equal(3, rows.Length);
                Assert.All(rows, row =>
                {
                    Assert.Equal(36d, row.MinHeight);
                    Assert.Single(row.Children.OfType<HotkeyBox>());
                });
                // Exercise the same responsive Grid used by the actual page, not a
                // separate model. Resize twice with the same control instances.
                var host = OffScreen(new ScrollViewer { Content = page, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
                try
                {
                    host.Width = 1200;
                    host.Show();
                    void Layout(double width)
                    {
                        host.Width = width;
                        host.UpdateLayout();
                        StaRunner.Pump(100);
                        host.UpdateLayout();
                    }
                    Layout(1200);
                    Assert.Equal(0, Grid.GetRow(groups[1]));
                    Assert.Equal(7, Grid.GetColumn(groups[1]));
                    Assert.Equal(5, Grid.GetColumnSpan(groups[1]));
                    Assert.Equal(16d, game.TranslatePoint(new Point(0, 0), groups[1]).Y
                        - (keys.TranslatePoint(new Point(0, 0), groups[1]).Y + keys.ActualHeight), 2);
                    Layout(650);
                    Assert.Equal(1, Grid.GetRow(groups[1]));
                    Assert.Equal(0, Grid.GetColumn(groups[1]));
                    Assert.Equal(12, Grid.GetColumnSpan(groups[1]));
                    Assert.Same(keys, groups[1].Children[2]);
                    Assert.Same(game, groups[1].Children[3]);
                    Layout(1200);
                    Assert.Equal(7, Grid.GetColumn(groups[1]));
                }
                finally { host.Close(); }
            }
            finally { L.En = old; }
        });
    }

    [Fact]
    public void Every_page_class_is_in_the_list_above()
    {
        StaRunner.Run(() =>
        {
            Prepare();
            var types = Pages.Select(p => p.make().GetType()).ToHashSet();
            var all = typeof(PageBase).Assembly.GetTypes().Where(t => typeof(PageBase).IsAssignableFrom(t) && t != typeof(PageBase) && !t.IsAbstract && t.IsPublic && t.GetConstructor(Type.EmptyTypes) is not null);
            var missing = all.Where(t => !types.Contains(t)).Select(t => t.Name).ToList();
            Assert.True(missing.Count == 0, "pages not covered by the rebuild test: " + string.Join(", ", missing));
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Every_page_survives_being_shown_and_refreshed_again_and_again(bool admin)
    {
        var failures = new List<string>();
        StaRunner.Run(() =>
        {
            Prepare();
            Elevation.TestOverride = admin;
            Motion.TestOverride = false;
            try
            {
                foreach (var (name, make) in Pages)
                {
                    Window? window = null;
                    try
                    {
                        var page = make();
                        window = OffScreen(page);
                        window.Show();
                        for (var i = 0; i < 4; i++)
                        {
                            page.Refresh();
                            page.OnTick(Hub.I.Snapshot);
                            page.OnSecond();
                            window.UpdateLayout();
                            StaRunner.Pump(5);
                        }
                        // the tab pages: every tab is shown, and again
                        if (page is TabsPage tabs)
                            for (var round = 0; round < 2; round++)
                                foreach (var key in tabs.Keys)
                                {
                                    tabs.Select(key);
                                    page.Refresh();
                                    window.UpdateLayout();
                                    StaRunner.Pump(5);
                                }
                    }
                    catch (Exception ex) { failures.Add($"{name} (admin={admin}): {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}"); }
                    finally { try { window?.Close(); } catch { /* gone */ } }
                }
            }
            finally
            {
                Elevation.TestOverride = null;
                Motion.TestOverride = null;
            }
        });
        Assert.True(failures.Count == 0, string.Join("\n---\n", failures));
    }

    [Fact]
    public void Detach_lets_go_of_the_old_parent_so_the_element_can_move()
    {
        StaRunner.Run(() =>
        {
            var text = new TextBlock { Text = "x" };
            var border = new Border { Child = text };
            var panel = new StackPanel();
            Assert.ThrowsAny<InvalidOperationException>(() => panel.Children.Add(text)); // the failure the log showed
            Reparent.AddTo(panel, text);
            Assert.Null(border.Child);
            Assert.Same(panel, text.Parent);
            var grid = new Grid();
            Reparent.AddTo(grid, text);                    // panel to panel
            Assert.Empty(panel.Children);
            Assert.Single(grid.Children);
            var holder = new ContentControl();
            holder.Content = Reparent.Detach(text);        // panel to content control
            Assert.Same(text, holder.Content);
            Assert.Empty(grid.Children);
            Reparent.AddTo(panel, text);                   // content control to panel
            Assert.Null(holder.Content);
        });
    }

    [Fact]
    public void A_page_step_that_throws_is_logged_once_and_swallowed()
    {
        StaRunner.Run(() =>
        {
            var folder = Path.Combine(Path.GetTempPath(), "shabpa-safe-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            var saved = Log.File;
            Log.File = Path.Combine(folder, "shabpa.log");
            try
            {
                var page = new Throwing();
                Assert.False(PageBase.SafeRefresh(page));
                Assert.False(PageBase.SafeRefresh(page));   // the same failure again within a minute is not logged again
                Assert.False(PageBase.SafeSecond(page));
                Assert.True(PageBase.SafeTick(page, new SensorSnapshot()));
                var log = File.ReadAllText(Log.File);
                Assert.Contains("Throwing.Refresh failed", log);
                Assert.Contains("Throwing.OnSecond failed", log);
                Assert.Equal(1, log.Split("Throwing.Refresh failed").Length - 1);
            }
            finally { Log.File = saved; try { Directory.Delete(folder, true); } catch { /* temp */ } }
        });
    }

    private sealed class Throwing : PageBase
    {
        public override void Refresh() => throw new InvalidOperationException("Specified element is already the logical child of another element");
        public override void OnSecond() => throw new InvalidOperationException("boom");
    }
}
