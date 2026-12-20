using System.IO;
using System.Reflection;
using Shabpa.Core;
using Xunit;

namespace Shabpa.Tests;

/// <summary>The scheduled-download flow through the real hub (dry run: no launcher is really opened).</summary>
public class DownloadPlanTests
{
    private static void OnSta(Action test)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { test(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) throw new Exception("STA test failed", error);
    }

    private static (Hub hub, Action<DateTime> run) NewHub()
    {
        var hub = new Hub(new Store(Path.Combine(Path.GetTempPath(), "shabpa-dl-" + Guid.NewGuid().ToString("N"))), dryRun: true, demo: false);
        var method = typeof(Hub).GetMethod("RunDownloadPlans", BindingFlags.Instance | BindingFlags.NonPublic)!;
        return (hub, now => method.Invoke(hub, [now]));
    }

    private static readonly LauncherInfo Other = new() { Key = "epic", Name = "Epic", ExePath = @"C:\epic.exe", Process = "epic" };

    [Fact]
    public void Upgrade_keeps_the_ordinary_plan_and_ignores_saved_Steam_work()
    {
        OnSta(() =>
        {
            var temp = Directory.CreateTempSubdirectory("shabpa-upgrade-");
            try
            {
                var store = new Store(temp.FullName);
                var fixture = Environment.GetEnvironmentVariable("SHABPA_UPGRADE_FIXTURE");
                if (!string.IsNullOrEmpty(fixture))
                    File.Copy(fixture, Path.Combine(temp.FullName, "state.json"));
                else
                {
                    var due = DateTime.Now.AddMinutes(5);
                    store.State.Settings.Theme = "rainglass";
                    store.State.Settings.DesktopBoofiEnabled = true;
                    store.State.Rewards.Owned.Add("theme:rainglass");
                    store.State.DownloadPlans = [
                        new() { LauncherKey="steam", LauncherName="Steam", SteamMode=SteamPlanMode.ExistingQueue,
                            NightGames=[], StartAt=due, WakeUp=true, ShutdownAfterVerified=true, ActAtEnd=true },
                        new() { LauncherKey="epic", LauncherName="Epic Games", StartAt=due.AddMinutes(10),
                            Action=PowerAction.Sleep, QuietMinutes=7, WakeUp=true }
                    ];
                    store.Save();
                    store.Flush();
                }
                store.Load();
                var hub = new Hub(store, dryRun:true, demo:false);
                hub.RetireDisabledDownloads();
                var steam = Assert.Single(hub.State.DownloadPlans, p=>p.LauncherKey=="steam");
                var normal = Assert.Single(hub.State.DownloadPlans, p=>p.LauncherKey=="epic");
                Assert.Equal(SteamPlanMode.ExistingQueue,steam.SteamMode);
                Assert.Empty(steam.NightGames!);
                Assert.True(steam.Disabled && steam.WakeUp && steam.ActAtEnd && steam.ShutdownAfterVerified);
                Assert.Equal(normal.StartAt.AddMinutes(-1),hub.NextWakeForDownloads(steam.StartAt.AddMinutes(-4)));
                void Run(DateTime at) => typeof(Hub).GetMethod("RunDownloadPlans",
                    BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(hub,[at]);
                Run(steam.StartAt);
                Assert.Null(hub.State.ActiveRule);
                Assert.Null(steam.StartedAt);
                Assert.False(hub.CountdownActive);
                Run(normal.StartAt);
                Assert.Equal(PlanState.Running,normal.State);
                Assert.Equal(PowerAction.Sleep,hub.State.ActiveRule!.Action);
                Assert.Equal(7,hub.State.ActiveRule.HoldMinutes);
                Assert.Null(hub.NextWakeForDownloads(normal.StartAt));
                hub.DeactivateRule();
                Run(normal.StartAt.AddSeconds(1));
                Assert.Same(steam,Assert.Single(hub.State.DownloadPlans));
                Assert.Equal(PlanState.Waiting,steam.State);
                Assert.Null(steam.StartedAt);
                Assert.False(hub.CountdownActive);
                Assert.Empty(Assert.IsType<DryRunPowerExecutor>(hub.Executor).Executed);
                store.Flush();
                store.Load();
                Assert.Equal("rainglass",store.State.Settings.Theme);
                Assert.True(store.State.Settings.DesktopBoofiEnabled);
                Assert.Contains("theme:rainglass",store.State.Rewards.Owned);
                Assert.True(Assert.Single(store.State.DownloadPlans).Disabled);
            }
            finally { temp.Delete(true); }
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Retire_only_the_matching_old_traffic_rule(bool matching)
    {
        OnSta(() =>
        {
            var (hub, run) = NewHub();
            var old = new DownloadPlan { LauncherKey="steam", State=PlanState.Running, ActAtEnd=true,
                EndAt=DateTime.Now.AddMinutes(-1), StartedAt=DateTime.Now.AddHours(-1) };
            hub.State.DownloadPlans.Add(old);
            var active = new Rule { Kind=RuleKind.Network, ThresholdMbps=matching ? .2 : 5,
                Action=PowerAction.Shutdown, WaitForStart=true, HoldMinutes=10, ExceptRecording=false };
            hub.State.ActiveRule = active;
            hub.RetireDisabledDownloads();
            run(DateTime.Now);
            Assert.Null(old.StartedAt);
            Assert.Null(old.EndAt);
            Assert.False(hub.CountdownActive);
            Assert.Empty(Assert.IsType<DryRunPowerExecutor>(hub.Executor).Executed);
            if (matching) Assert.Null(hub.State.ActiveRule);
            else Assert.Same(active,hub.State.ActiveRule);
        });
    }

    [Fact]
    public void SteamNeverUsesQuietTrafficOrClicksToStart()
    {
        OnSta(() =>
        {
            var (hub, run) = NewHub();
            var legacy = new DownloadPlan { LauncherKey="steam", StartAt=DateTime.Now.AddSeconds(-1) };
            Assert.False(hub.AddDownloadPlan(legacy));
            Assert.False(hub.AddDownloadPlan(new DownloadPlan { LauncherKey="Steam", OpenOnly=true }));
            Assert.False(hub.AddDownloadPlan(new DownloadPlan { LauncherKey="manual", ExePath=@"C:\Steam\Steam.exe", OpenOnly=true }));
            hub.State.DownloadPlans.Add(legacy);
            run(DateTime.Now);
            Assert.Null(hub.State.ActiveRule);
            var night = new DownloadPlan { LauncherKey="steam", SteamMode=SteamPlanMode.ExistingQueue,
                NightGames=[], ShutdownAfterVerified=true, StartAt=DateTime.Now.AddMinutes(2) };
            Assert.False(hub.AddDownloadPlan(night));
            night.OpenOnly = true;
            Assert.False(hub.AddDownloadPlan(night));
            night.WakeUp = true;
            hub.State.DownloadPlans.Add(night);
            Assert.Null(hub.NextWakeForDownloads(DateTime.Now));
            run(night.StartAt);
            Assert.Equal(2, hub.State.DownloadPlans.Count);
            Assert.All(hub.State.DownloadPlans, p=>Assert.Null(p.StartedAt));
            Assert.False(hub.CountdownActive);
            Assert.False(hub.AddDownloadPlan(new DownloadPlan { NightGames=[new(7,"Old",1,2)] }));
            Assert.False(hub.AddDownloadPlan(new LauncherInfo { Key="STEAM" }, DateTime.Now,PowerAction.Sleep,5));
            Assert.Null(hub.State.ActiveRule);
        });
    }

    [Fact]
    public void Due_plan_starts_the_download_rule_and_clears_when_the_rule_ends()
    {
        OnSta(() =>
        {
            var (hub, run) = NewHub();
            var due = DateTime.Now.AddSeconds(-5);
            Assert.True(hub.AddDownloadPlan(Other, due, PowerAction.Shutdown, 12));
            Assert.False(hub.AddDownloadPlan(Other, due, PowerAction.Shutdown, 12)); // same plan twice

            run(due.AddSeconds(-1)); // not due yet: nothing
            Assert.Null(hub.State.ActiveRule);

            run(DateTime.Now);
            var plan = Assert.Single(hub.State.DownloadPlans);
            Assert.Equal(PlanState.Running, plan.State);
            var rule = hub.State.ActiveRule;
            Assert.NotNull(rule);
            Assert.Equal(RuleKind.Network, rule!.Kind);
            Assert.Equal(PowerAction.Shutdown, rule.Action);
            Assert.Equal(12, rule.HoldMinutes);
            Assert.True(rule.WaitForStart);

            // The user cancels the rule (or it fired): the plan is cleaned up.
            hub.DeactivateRule();
            run(DateTime.Now);
            Assert.Empty(hub.State.DownloadPlans);
        });
    }

    [Fact]
    public void Plan_missed_by_minutes_is_dropped_not_started_late()
    {
        OnSta(() =>
        {
            var (hub, run) = NewHub();
            hub.AddDownloadPlan(Other, DateTime.Now.AddMinutes(-20), PowerAction.Shutdown, 10);
            run(DateTime.Now);
            Assert.Empty(hub.State.DownloadPlans);
            Assert.Null(hub.State.ActiveRule);
        });
    }

    [Fact]
    public void Existing_rule_is_never_replaced_by_a_plan()
    {
        OnSta(() =>
        {
            var (hub, run) = NewHub();
            hub.ActivateRule(new Rule { Kind = RuleKind.Load, Action = PowerAction.Sleep });
            hub.AddDownloadPlan(Other, DateTime.Now.AddSeconds(-1), PowerAction.Shutdown, 10);
            run(DateTime.Now);
            Assert.Equal(RuleKind.Load, hub.State.ActiveRule!.Kind);
            Assert.Equal(PlanState.Waiting, Assert.Single(hub.State.DownloadPlans).State);
        });
    }

    [Fact]
    public void Removing_a_running_plan_stops_its_watch()
    {
        OnSta(() =>
        {
            var (hub, run) = NewHub();
            hub.AddDownloadPlan(Other, DateTime.Now.AddSeconds(-1), PowerAction.Shutdown, 10);
            run(DateTime.Now);
            Assert.NotNull(hub.State.ActiveRule);
            hub.RemoveDownloadPlan(hub.State.DownloadPlans[0].Id);
            Assert.Null(hub.State.ActiveRule);
            Assert.Empty(hub.State.DownloadPlans);
        });
    }

    [Fact]
    public void Repeating_plan_waits_for_its_next_day_instead_of_disappearing()
    {
        OnSta(() =>
        {
            var (hub, run) = NewHub();
            var due = DateTime.Now.AddSeconds(-2);
            Assert.True(hub.AddDownloadPlan(new DownloadPlan
            {
                LauncherKey = "epic", LauncherName = "Epic", ExePath = @"C:\epic.exe", StartAt = due,
                RepeatDays = [.. Enum.GetValues<DayOfWeek>()], ThresholdMbps = 3, QuietMinutes = 7,
            }));
            run(DateTime.Now);
            Assert.Equal(3, hub.State.ActiveRule!.ThresholdMbps);
            hub.DeactivateRule();
            run(DateTime.Now);
            var plan = Assert.Single(hub.State.DownloadPlans);
            Assert.Equal(PlanState.Waiting, plan.State);
            Assert.True(plan.StartAt > DateTime.Now);
            Assert.Equal(due.Hour, plan.StartAt.Hour);
            Assert.Equal(due.Minute, plan.StartAt.Minute);
        });
    }

    [Fact]
    public void Open_only_plan_opens_the_launcher_and_sets_no_rule()
    {
        OnSta(() =>
        {
            var (hub, run) = NewHub();
            hub.AddDownloadPlan(new DownloadPlan { LauncherKey = "epic", LauncherName = "Epic", ExePath = @"C:\e.exe", StartAt = DateTime.Now.AddSeconds(-1), OpenOnly = true });
            run(DateTime.Now);
            Assert.Null(hub.State.ActiveRule);
            Assert.Empty(hub.State.DownloadPlans);
        });
    }
}

public class DownloadWindowTests
{
    [Fact]
    public void End_is_the_first_matching_time_after_the_start()
    {
        var start = new DateTime(2026, 10, 22, 23, 0, 0);
        Assert.Equal(new DateTime(2026, 10, 23, 6, 0, 0), Shabpa.Core.DownloadPlan.EndAfter(start, 6 * 60));
        Assert.Equal(new DateTime(2026, 10, 22, 23, 30, 0), Shabpa.Core.DownloadPlan.EndAfter(start, 23 * 60 + 30));
        Assert.Null(Shabpa.Core.DownloadPlan.EndAfter(start, null));
    }
}

public class SupportFilterTests
{
    [Theory]
    [InlineData("all", "closed", true)]
    [InlineData("open", "reviewing", true)]
    [InlineData("open", "answered", false)]
    [InlineData("closed", "closed", true)]
    [InlineData("answered", "open", false)]
    public void Ticket_filters(string filter, string status, bool expected) => Assert.Equal(expected, Shabpa.Core.SupportInfo.Matches(filter, status));
}
