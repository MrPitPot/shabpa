using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Shabpa.Core;
using Shabpa.Kit;

namespace Shabpa;

public partial class App : Application
{
    // Test aid: SHABPA_INSTANCE=<tag> gives a test run its own single-instance names, so it never
    // hands over to (or gets quit by) a real Shabpa that is already running. Unset in normal use.
    private static readonly string InstanceTag = PrivateQa.Enabled ? PrivateQa.Tag : Environment.GetEnvironmentVariable("SHABPA_INSTANCE") is { Length: > 0 } t ? "." + t : "";
    private static readonly string MutexName = "Shabpa.SingleInstance" + InstanceTag;
    private static readonly string ShowEventName = "Shabpa.Show" + InstanceTag;
    /// <summary>Set by the installer to make a running copy exit cleanly before files are replaced.</summary>
    public static readonly string QuitEventName = "Shabpa.Quit" + InstanceTag;

    private Mutex? _mutex;
    private EventWaitHandle? _showEvent;
    private Tray? _tray;
    private MainWindow? _window;
    private string[] _args = [];

    private static string? Value(string[] args, string name)
    {
        var index = Array.FindIndex(args, a => a.Equals(name, StringComparison.OrdinalIgnoreCase));
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // An independent recovery surface starts before the normal mutex, state load and all integrations.
        if (e.Args.Any(a => a.Equals("--safe-mode", StringComparison.OrdinalIgnoreCase)))
        {
            // Resolve the same profile location without constructing Store/AppState or running its recovery logic.
            var folder = PrivateQa.DataFolder ?? Environment.GetEnvironmentVariable("SHABPA_DATA") ??
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Shabpa");
            var appearance = RecoveryAppearance.ReadForStartup(folder);
            L.En = appearance.WithLanguageOverride(Value(e.Args, "--lang"));
            System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
            Motion.SafeRecovery = true;
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            // Only the compiled palette and recovery-specific static styles are loaded here.
            // No normal Theme.xaml, custom backgrounds, visual scenes, integrations or scheduled work.
            var recovery = new RecoveryWindow(folder, Palette.Find(appearance.ThemeKey));
            recovery.Closed += (_, _) => Shutdown();
            // The installer can close both copies, without the recovery window touching the normal process.
            var quitRecovery = new EventWaitHandle(false, EventResetMode.ManualReset, QuitEventName);
            new Thread(() =>
            {
                using (quitRecovery) quitRecovery.WaitOne();
                Dispatcher.BeginInvoke(() => recovery.Close());
            }) { IsBackground = true, Name = "recovery-quit-listener" }.Start();
            recovery.Show();
            return;
        }

        Kit.SmoothScroll.Install();
        // All user-facing text is formatted by hand (Fa). Without this, a Persian regional format makes
        // .NET print Jalali dates and "/" decimals into things like the Task Scheduler XML.
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        _args = e.Args;
        var args = e.Args.Select(a => a.ToLowerInvariant()).ToList();

        // The wake task's whole job: runs next to a possibly already-running instance, then exits.
        if (args.Contains("--wake"))
        {
            if (PrivateQa.Enabled) { Shutdown(1); return; }
            Log.File = Path.Combine(new Store().Folder, "shabpa.log");
            WakeScheduler.HandleWake();
            Shutdown();
            return;
        }

        if (Value(e.Args, "--diagnose") is { } report)
        {
            File.WriteAllText(report, Core.Diagnostics.Run());
            Shutdown();
            return;
        }

        // Test aid: runs the live noise suppressor on the real microphone for a few seconds and writes what it measured.
#if DEBUG || SHABPA_TESTHOOKS
        if (Value(e.Args, "--voice-test") is { } voiceReport)
        {
            var log = new System.Text.StringBuilder();
            var ins = Core.VoiceFilter.Inputs();
            var outs = Core.VoiceFilter.Outputs();
            log.AppendLine("inputs: " + string.Join(" | ", ins.Select(d => d.Name)));
            log.AppendLine("outputs: " + string.Join(" | ", outs.Select(d => d.Name)));
            log.AppendLine("virtual cable: " + (Core.VoiceFilter.VirtualCable(outs)?.Name ?? "none"));
            using var filter = new Core.VoiceFilter();
            var error = filter.Start(null, null, 0.8);
            log.AppendLine($"start error: {error ?? "none"}; running: {filter.Running}");
            double maxIn = 0, maxOut = 0, maxRed = 0;
            for (var i = 0; i < 30; i++)
            {
                Thread.Sleep(100);
                maxIn = Math.Max(maxIn, filter.InLevel);
                maxOut = Math.Max(maxOut, filter.OutLevel);
                maxRed = Math.Max(maxRed, filter.ReductionDb);
            }
            log.AppendLine($"engine: {filter.Engine}"); log.AppendLine($"levels seen (0-1): in max {maxIn:0.000}, out max {maxOut:0.000}, reduction max {maxRed:0.0} dB; still running: {filter.Running}");
            filter.Stop();
            log.AppendLine($"after stop running: {filter.Running}");
            File.WriteAllText(voiceReport, log.ToString());
            Shutdown();
            return;
        }

        // Test aid: teaches two clicks on a throw-away form, then repeats them on a fresh one, against the real mouse.
        if (Value(e.Args, "--macro-test") is { } macroReport)
        {
            _ = MacroSelfTest(macroReport);
            return;
        }

        if (Value(e.Args, "--epic-resume-test") is { } epicReport)
        {
            File.WriteAllText(epicReport, Core.EpicResume.Run().ToString());
            Shutdown();
            return;
        }

        if (Value(e.Args, "--riot-resume-test") is { } riotReport)
        {
            File.WriteAllText(riotReport, Core.RiotResume.Run().ToString());
            Shutdown();
            return;
        }

        // Test aid (needs admin): sets a DNS on the main adapter, reads it back, then restores what was there.
        if (Value(e.Args, "--dns-test") is { } dnsReport)
        {
            var log = new System.Text.StringBuilder();
            var adapters = Core.DnsConfig.Adapters();
            foreach (var a in adapters) log.AppendLine($"adapter {a.Name} #{a.Index} main={a.IsLikelyMain} auto={a.IsAutomatic} dns=[{string.Join(", ", a.Servers)}]");
            var main = adapters.FirstOrDefault(a => a.IsLikelyMain) ?? adapters.FirstOrDefault();
            if (main is null) log.AppendLine("no adapter");
            else
            {
                var before = main;
                var pings = Core.DnsCatalog.All.Take(12).Select(d => (d, ms: Task.Run(() => Core.DnsProbe.PingAsync(d.Primary)).GetAwaiter().GetResult())).ToList();
                foreach (var (d, ms) in pings) log.AppendLine($"ping {d.Name} {d.Primary}: {(ms is null ? "timeout" : $"{ms:0} ms")}");
                log.AppendLine($"elevated={Core.Elevation.IsElevated}");
                log.AppendLine("apply 1.1.1.1/1.0.0.1: " + (Core.DnsConfig.Apply(main, "1.1.1.1", "1.0.0.1") ?? "OK (read back)"));
                var mid = Core.DnsConfig.Adapters().First(a => a.Index == main.Index);
                log.AppendLine($"now: auto={mid.IsAutomatic} dns=[{string.Join(", ", mid.Servers)}]");
                var restore = before.IsAutomatic ? [] : before.Servers;
                log.AppendLine("restore: " + (Core.DnsConfig.Apply(main, restore) ?? "OK (read back)"));
                var after = Core.DnsConfig.Adapters().First(a => a.Index == main.Index);
                log.AppendLine($"after: auto={after.IsAutomatic} dns=[{string.Join(", ", after.Servers)}]");
            }
            File.WriteAllText(dnsReport, log.ToString());
            Shutdown();
            return;
        }

        // Test aid: dims the screen, measures how much darker a few screen pixels got (only numbers are written, no picture),
        // then presses the toggle shortcut for real and measures again.
        if (Value(e.Args, "--dim-test") is { } dimReport)
        {
            RunDimTest(dimReport);
            return;
        }

        // Test aid: lists program updates through winget and graphics drivers, read-only, and writes a summary.
        if (Value(e.Args, "--updates-test") is { } updReport)
        {
            var log = new System.Text.StringBuilder();
            log.AppendLine($"winget available: {Core.Winget.IsAvailable()}");
            try
            {
                var apps = Task.Run(() => Core.Winget.ListUpgradesAsync()).GetAwaiter().GetResult();
                log.AppendLine($"updates found: {apps.Count}");
                foreach (var a in apps.Take(25)) log.AppendLine($"  {a.Name} | {a.Id} | {a.Installed} -> {a.Available} | {a.Source}");
            }
            catch (Exception ex) { log.AppendLine("winget list failed: " + ex.GetType().Name + " " + ex.Message); }
            foreach (var g in Core.Drivers.Gpus()) log.AppendLine($"gpu: {g.Name} | {g.Vendor} | {g.Version} -> {g.FriendlyVersion} | {g.Date:yyyy-MM-dd} | {g.DownloadPage}");
            try
            {
                var offers = Task.Run(() => Core.Drivers.WindowsUpdateOffersAsync()).GetAwaiter().GetResult();
                log.AppendLine($"driver offers: {offers.Count}");
                foreach (var o in offers.Take(10)) log.AppendLine($"  {o.Title} | {o.Manufacturer} | {o.Class}");
            }
            catch (Exception ex) { log.AppendLine("driver search failed: " + ex.GetType().Name + " " + ex.Message); }
            File.WriteAllText(updReport, log.ToString());
            Shutdown();
            return;
        }

        // Test aid: reads the default microphone and listens for 2 seconds; only loudness numbers are written.
        if (Value(e.Args, "--mic-test") is { } micReport)
        {
            var log = new System.Text.StringBuilder();
            log.AppendLine($"device: {Core.Microphone.DeviceName()}");
            log.AppendLine($"level/muted: {Core.Microphone.Read()}");
            log.AppendLine($"desktop apps allowed: {Core.Microphone.DesktopAppsAllowed()}");
            log.AppendLine($"recent apps: {string.Join(", ", Core.Microphone.RecentApps().Take(5).Select(a => a.Name))}");
            var values = new List<double>();
            var error = Core.Microphone.Listen(2000, (rms, peak) => values.Add(rms));
            log.AppendLine($"listen error: {error ?? "none"}; blocks: {values.Count}; rms min {(values.Count > 0 ? values.Min() : 0):0.0} max {(values.Count > 0 ? values.Max() : 0):0.0} avg {(values.Count > 0 ? values.Average() : 0):0.0} dB");
            log.AppendLine($"verdict for the average: {(values.Count > 0 ? Core.Microphone.Judge(values.Average()) : Core.MicVerdict.Silent)}");
            File.WriteAllText(micReport, log.ToString());
            Shutdown();
            return;
        }

        // Test aid: switches game mode on and off against the real power plan and writes what it saw.
        if (Value(e.Args, "--gamemode-test") is { } gameReport)
        {
            var log = new System.Text.StringBuilder();
            var gHub = new Hub(new Store { ReadOnly = true }, true, false);
            gHub.Settings.Comfort.GameModeOn = true;
            gHub.Settings.Comfort.GameModeRam = false;
            var before = Core.PowerPlan.Active();
            log.AppendLine($"installed plans: {string.Join(", ", Core.PowerPlan.Installed())}");
            log.AppendLine($"plan before: {before}");
            gHub.GameModeStep(true);
            gHub.WaitForPowerPlan();
            log.AppendLine($"plan during game mode: {Core.PowerPlan.Active()} (active flag {gHub.GameModeActive}, remembered {gHub.Settings.Comfort.PendingPowerPlan})");
            gHub.GameModeStep(false);
            gHub.WaitForPowerPlan();
            log.AppendLine($"plan after: {Core.PowerPlan.Active()} (active flag {gHub.GameModeActive}, remembered '{gHub.Settings.Comfort.PendingPowerPlan}')");
            log.AppendLine($"restored exactly: {Core.PowerPlan.Active() == before}");
            File.WriteAllText(gameReport, log.ToString());
            Shutdown();
            return;
        }

        // Test aid: sends the app the kinds of commands the bot server can send and records the answers.
        if (Value(e.Args, "--remote-test") is { } remoteReport)
        {
            var log = new System.Text.StringBuilder();
            var rHub = new Hub(new Store { ReadOnly = true }, true, false);
            rHub.Tasks.Add("secret doctor appointment", DateTime.Now.AddHours(1));
            rHub.State.Profiles.Add(new Core.WorkProfile { Name = "Sleepy", Actions = [new Core.ProfileAction { Kind = Core.ActionKinds.PowerLater, Value = 10, Value2 = 0 }] });
            rHub.State.Profiles.Add(new Core.WorkProfile { Name = "Calm", Actions = [new Core.ProfileAction { Kind = Core.ActionKinds.Breaks, Value = 0 }] });
            rHub.Settings.ProfilesSeeded = true;
            System.Text.Json.JsonElement Args(string json) => System.Text.Json.JsonDocument.Parse(json).RootElement.Clone();
            void Try(string type, string json)
            {
                var r = rHub.ExecuteRemote(type, Args(json));
                log.AppendLine($"{type} {json} -> ok={r.Ok} | {r.En.Replace('\n', ' ')}");
            }
            Try("tasks", "{}");
            rHub.Settings.TasksToBot = true;
            Try("tasks", "{}");
            rHub.Settings.TasksToBot = false;
            Try("profile", "{\"name\":\"Sleepy\"}");
            Try("profile", "{\"name\":\"Calm\"}");
            Try("profile", "{\"name\":\"nope\"}");
            Try("power", "{\"action\":\"format-disk\",\"delaySeconds\":0}");
            Try("volume", "{}");
            Try("run-program", "{\"path\":\"calc.exe\"}");
            Try("focus", "{\"action\":\"stop\"}");
            // free text: a clear reading runs through the commands above, an unclear one only answers with choices
            Try("text", "{\"text\":\"۳۰ دقیقه دیگه خاموش کن\"}");
            Try("text", "{\"text\":\"shut down at 2\"}");
            Try("text", "{\"text\":\"لغو\"}");
            Try("text", "{\"text\":\"hello\"}");
            File.WriteAllText(remoteReport, log.ToString());
            Shutdown();
            return;
        }

        // Test aid: runs a profile against the real volume control, then undoes it, and writes what happened.
        if (Value(e.Args, "--profile-test") is { } profileReport)
        {
            var log = new System.Text.StringBuilder();
            var testHub = new Hub(new Store { ReadOnly = true }, true, false);
            var before = Core.MasterVolume.Get();
            log.AppendLine($"volume before: {before:0.00}");
            var profile = new Core.WorkProfile
            {
                Name = "test",
                Actions =
                [
                    new Core.ProfileAction { Kind = Core.ActionKinds.Volume, Value = 17 },
                    new Core.ProfileAction { Kind = Core.ActionKinds.Breaks, Value = 1 },
                    new Core.ProfileAction { Kind = Core.ActionKinds.Dim, Value = 50, Value2 = 1 },
                    new Core.ProfileAction { Kind = Core.ActionKinds.Notify, Text = "hi" },
                ],
            };
            testHub.Settings.Comfort.BreakOn = false;
            var outcome = testHub.RunProfile(profile, "manual");
            Thread.Sleep(500); // the volume is set by a background worker
            log.AppendLine($"ok={outcome.Ok} steps={string.Join(" | ", outcome.Steps)}");
            log.AppendLine($"volume after run: {Core.MasterVolume.Get():0.00} (expected 0.17), breaks on: {testHub.Settings.Comfort.BreakOn}, dim on: {testHub.Settings.Comfort.DimOn} level {testHub.Settings.Comfort.DimLevel:0.00}");
            log.AppendLine($"undo available: {testHub.CanUndoProfile}");
            testHub.UndoProfile();
            Thread.Sleep(500);
            log.AppendLine($"volume after undo: {Core.MasterVolume.Get():0.00} (expected {before:0.00}), breaks on: {testHub.Settings.Comfort.BreakOn}, dim on: {testHub.Settings.Comfort.DimOn}");
            log.AppendLine($"run log entries: {testHub.State.RunLog.Count}");
            File.WriteAllText(profileReport, log.ToString());
            Shutdown();
            return;
        }

        // Test aid: builds the health report for this PC (redacted) so it can be read.
        if (Value(e.Args, "--health-test") is { } healthReport)
        {
            var reg = new Core.WindowsRegistryProbe();
            var health = new List<Core.HealthCheck>();
            health.AddRange(Core.Health.DisksNow());
            health.Add(Core.Health.PendingReboot(reg));
            health.Add(Core.Health.WindowsUpdate(reg, DateTime.UtcNow));
            health.AddRange(Core.Health.Services(reg, Core.Health.ServiceStateNow));
            var text = Core.HealthReport.Build(health, Core.Health.RecentErrors(), Core.Health.Security(reg, Core.Health.ServiceStateNow, false),
                Core.Health.Startup(reg, Core.Health.StartupFolders()), Core.Updater.Current.ToString(3), Environment.OSVersion.VersionString, DateTime.Now);
            File.WriteAllText(healthReport, Core.Redactor.Redact(text));
            Shutdown();
            return;
        }

        // Test aid: links a throwaway device to the real bot server, waits for its code, then removes it again.
        if (Value(e.Args, "--bot-test") is { } botReport)
        {
            _ = RunBotTest(botReport);
            return;
        }

        // Test aid: draws the overlay with groups placed apart and writes where each overlay window ended up.
        if (Value(e.Args, "--blocks-test") is { } blocksReport)
        {
            Resources.MergedDictionaries.Add(Ui.Resources(Palette.Find(null)));
            Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Shabpa;component/Theme.xaml", UriKind.Relative) });
            var bs = new Store { ReadOnly = true };
            var bh = new Hub(bs, true, true);
            var oo = bh.Settings.Overlay;
            oo.Mode = OverlayMode.Always;
            oo.Items = ["fps", "gpu", "gputemp", "cpu", "ram", "ping", "clock"];
            oo.Places.Add(new GroupPlace { Group = "gpu", Anchor = "tr" });
            oo.Places.Add(new GroupPlace { Group = "cpu", Anchor = "tr" });
            oo.Places.Add(new GroupPlace { Group = "ram", Anchor = "bl" });
            var win = new OverlayWindow(bh);
            new System.Windows.Interop.WindowInteropHelper(win).EnsureHandle();
            win.Evaluate();
            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
            t.Tick += (_, _) =>
            {
                t.Stop();
                var lines = Windows.OfType<Window>().Where(w => w.IsVisible)
                    .Select(w => $"{w.Title}: x={w.Left:0} y={w.Top:0} w={w.ActualWidth:0} h={w.ActualHeight:0}");
                File.WriteAllText(blocksReport, string.Join(Environment.NewLine, lines));
                Shutdown();
            };
            t.Start();
            return;
        }
#endif

        // Used by the installer: switch start-with-Windows on or off for this exe, then exit.
        if (Value(e.Args, "--autostart") is { } autostart)
        {
            if (PrivateQa.Enabled) { Shutdown(1); return; }
            Log.File = Path.Combine(new Store().Folder, "shabpa.log");
            var error = Autostart.Set(autostart == "on", Hub.ExePath, Elevation.IsElevated);
            if (error is not null) Log.Write($"autostart: {error}");
            Shutdown(error is null ? 0 : 1);
            return;
        }

#if DEBUG || SHABPA_TESTHOOKS
        if (Value(e.Args, "--weather-code") is { } wc && int.TryParse(wc, out var code)) Pages.WeatherPage.DemoCode = code;
        Pages.WeatherPage.DemoNight = args.Contains("--weather-night");

        var shots = Value(e.Args, "--screenshots");
#else
        string? shots = null;
#endif
        // --live keeps real sensors and the real graphics card in a screenshot run (nothing is saved or executed).
        var demo = args.Contains("--demo") || (shots is not null && !args.Contains("--live"));
        var dryRun = PrivateQa.Enabled || args.Contains("--dry-run") || demo;

        if (shots is null)
        {
            _mutex = new Mutex(true, MutexName, out var first);
            if (!first && args.Contains("--restart"))
            {
                // The instance that launched us (language/theme change, or elevation) is still shutting down.
                try { first = _mutex.WaitOne(TimeSpan.FromSeconds(25)); }
                catch (AbandonedMutexException) { first = true; }
            }
            if (!first)
            {
                // Already running: ask that instance to come forward, then leave.
                try { EventWaitHandle.OpenExisting(ShowEventName).Set(); } catch { /* it is shutting down */ }
                Shutdown();
                return;
            }
            _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
            new Thread(() =>
            {
                while (_showEvent.WaitOne())
                    Dispatcher.BeginInvoke(ShowWindow);
            }) { IsBackground = true, Name = "show-listener" }.Start();
            var quitEvent = new EventWaitHandle(false, EventResetMode.ManualReset, QuitEventName);
            new Thread(() =>
            {
                quitEvent.WaitOne();
                Dispatcher.BeginInvoke(Quit);
            }) { IsBackground = true, Name = "quit-listener" }.Start();
        }

        DispatcherUnhandledException += (_, ex) =>
        {
            Log.Critical($"unhandled: {ex.Exception}");
            ex.Handled = true;
        };

        var store = new Store();
        Log.File = Path.Combine(store.Folder, "shabpa.log");
        Core.CrashLog.Install();
        if (demo) store.ReadOnly = true;
        else
        {
            if (shots is not null) store.ReadOnly = true;
            store.Load();
            if (!dryRun && !store.ReadOnly && (store.RecoveryNeeded || args.Contains("--recover-profile"))) ChooseLocalRecovery(store);
        }

        // Language and theme are fixed for the lifetime of the process (command line wins, for screenshots).
        var settings = store.State.Settings;
        if (PrivateQa.Enabled) { settings.AutoUpdateCheck = false; settings.AssistantKey = ""; }
        if (args.Contains("--software-render")) settings.LowMemory = true; // test aid (screenshot runs never save)
#if DEBUG || SHABPA_TESTHOOKS
        // Isolate the renderer in the restore probe without also turning off animations.
        if (demo && shots is not null && args.Contains("--restore-test") && args.Contains("--restore-software"))
            settings.SoftwareRender = true;
#endif
        // "Use less RAM": no graphics-card device at all (that is where the memory goes); the small overlay and dim
        // windows are cheap to draw either way.
        if (settings.LowMemory || settings.SoftwareRender) System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        if (shots is null)
        {
            // one line per run: what a support log needs to put a stall next to a machine (no names, no paths, nothing personal)
            try
            {
                Log.Write($"start {System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(3)} · Windows {Environment.OSVersion.Version} · .NET {Environment.Version} · "
                          + $"admin={Elevation.IsElevated} · render tier {System.Windows.Media.RenderCapability.Tier >> 16} · low-memory={settings.LowMemory} software-render={settings.SoftwareRender}");
            }
            catch { /* the log line is optional */ }
            // a breadcrumb for runs that end without a goodbye; a clean exit removes it (see OnExit)
            if (!demo) Core.RunMarker.Begin(store.Folder, System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "", () => _window?.CurrentPage ?? "");
        }
        L.En = (Value(e.Args, "--lang") ?? settings.Language) == "en";
        // Windows 10 (and early Windows 11) cannot do the glass backdrop well: whoever picked it goes back to the normal theme
        if (!Ui.GlassSupported() && settings.Glass != "off") { settings.Glass = "off"; if (!dryRun) store.Save(); }
        if (shots is not null && Value(e.Args, "--theme") is { } forced) settings.Theme = Palette.Find(forced).Key; // screenshot runs never save
        var startTheme = Palette.Find(settings.Theme);
        if (Birthday.LookFor(settings.Birthday, Birthday.Now())) startTheme = Birthday.Tint(startTheme);
        else if (settings.Halloween && Halloween.InSeason(Birthday.Now())) startTheme = Halloween.Tint(startTheme); // the festive look, for this day only
        Resources.MergedDictionaries.Add(Ui.Resources(startTheme, settings.LowMemory ? "off" : Value(e.Args, "--glass") ?? settings.Glass, settings.GlassLevel));
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Shabpa;component/Theme.xaml", UriKind.Relative) });

        if (PrivateQa.ResourceTraceAllowed && args.Contains("--resource-route-log")) VisualResourceTrace.Enable(store.Folder);
        var hub = new Hub(store, dryRun, demo);
        if (demo) hub.FillDemo();
        if (demo && args.Contains("--empty-games")) hub.GameLog.Seed([]); // test aid: the empty state of the Playtime page
        hub.Start();
        hub.Rewards.MedalEarned += MedalToast.Show;
#if DEBUG || SHABPA_TESTHOOKS
        if (Value(e.Args, "--picker-test") is { } pickerOut)
        {
            StoryPicker.Preview(RewardsCatalog.Find(Value(e.Args, "--medal") ?? "marathon")!, pickerOut);
            Shutdown();
            return;
        }
        if (Value(e.Args, "--story-test") is { } storyDir)
        {
            // test aid: draw every story design of a medal (--medal id) into the folder and quit
            var medal = RewardsCatalog.Find(Value(e.Args, "--medal") ?? "marathon")!;
            var data = MedalStory.DataFor(medal, DateTime.Now);
            MedalStory.SaveSheet(data, System.IO.Path.Combine(storyDir, $"sheet-{(L.En ? "en" : "fa")}.png"));
            foreach (var design in MedalStory.Designs)
                MedalStory.Save(MedalStory.Build(design.Key, data), System.IO.Path.Combine(storyDir, $"story-{design.Key}-{(L.En ? "en" : "fa")}.png"));
            Shutdown();
            return;
        }
        if (Value(e.Args, "--toast-test") is { } toastOut)
        {
            // test aid: draw the medal notice into a PNG and quit (no window is shown)
            MedalToast.RenderPreview(RewardsCatalog.Find(Value(e.Args, "--medal") ?? "marathon")!, toastOut);
            Shutdown();
            return;
        }
        // test aid: --demo-games writes fake sessions into the data folder, but only into a scratch one (SHABPA_DATA), never the real %AppData%
        if (!demo && args.Contains("--demo-games") && Environment.GetEnvironmentVariable("SHABPA_DATA") is { Length: > 0 }) hub.SeedGameLog(DateTime.Now, save: true);
#endif

        var startHidden = StartupVisuals.ShouldDefer(args.Contains("--minimized"), args.Contains("--updated"), args.Contains("--restart"), shots is not null);
        _window = new MainWindow(startHidden);
        bool traceInput = args.Contains("--input-trace");
        bool traceWindow = traceInput || args.Contains("--window-trace");
#if DEBUG || SHABPA_TESTHOOKS
        traceWindow |= args.Contains("--restore-test");
#endif
        if (traceWindow)
        {
            TrayTrace.Attach(_window, store.Folder);
            if (traceInput) _window.EnableInputTrace();
        }
        UiSound.Install();
        UiWatchdog.CaptureStacks = traceWindow;
        if (shots is null) UiWatchdog.Start(Dispatcher, () => _window?.CurrentPage ?? "");
#if DEBUG || SHABPA_TESTHOOKS
        // test aid: --stall-test blocks the window thread for a few seconds and quits, to see what the watchdog writes (use SHABPA_DATA)
        if (shots is null && Value(e.Args, "--stall-test") is { } stallSeconds && int.TryParse(stallSeconds, out var stallFor))
        {
            var stall = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            stall.Tick += (_, _) =>
            {
                stall.Stop();
                Core.StallTestSpot.Block(TimeSpan.FromSeconds(stallFor));
                new System.Windows.Threading.DispatcherTimer(TimeSpan.FromSeconds(2), System.Windows.Threading.DispatcherPriority.Normal, (_, _) => Shutdown(), Dispatcher).Start();
            };
            stall.Start();
        }
#endif
        Motion.Install();
        // test aid: --size 960x620 shows the window at its smallest, to check nothing is cut off
        if (Value(e.Args, "--size") is { } size && size.Split('x') is [var w, var h] && double.TryParse(w, out var width) && double.TryParse(h, out var height))
        {
            _window.Width = width;
            _window.Height = height;
        }
        if (Value(e.Args, "--page") is { } page) _window.Navigate(page);
#if DEBUG || SHABPA_TESTHOOKS
        if (shots is not null)
        {
#if DEBUG || SHABPA_TESTHOOKS
#if SHABPA_TESTHOOKS
            if (demo && Value(e.Args, "--rain-check") is { } rain)
            {
                ShowWindow();
                _ = ThemeScene.RainCheck(this, _window, rain, Save);
                return;
            }
            if (demo && Value(e.Args, "--boofi-check") is { } output)
            {
                _window.Title = "Shabpa Boofi QA";
                ShowWindow();
                _ = DesktopBoofi.Probe(this, _window, output, OpenBoofiPage);
                return;
            }
#endif
            if (demo && Value(e.Args, "--restore-test") is { } restoreReport)
            {
                _window.Title = "Shabpa restore test";
#if SHABPA_TESTHOOKS
                if (args.Contains("--qa-no-motion")) hub.Settings.Animations = false;
                if (args.Contains("--qa-overlay"))
                {
                    hub.Settings.Overlay.Mode = OverlayMode.Always;
                    hub.Settings.Overlay.Items = ["ping", "clock"];
                    hub.Overlay = new OverlayWindow(hub);
                    hub.Overlay.Evaluate();
                    File.AppendAllText(restoreReport, $"overlay visible={hub.Overlay.IsVisible}\n");
                }
                if (args.Contains("--with-boofi"))
                {
                    _desktopBoofi = new DesktopBoofi(OpenBoofiPage, () => { });
                    _desktopBoofi.Activated += (_, _) => File.AppendAllText(restoreReport, "FAIL desktop Boofi activated\n");
                    _desktopBoofi.Start();
                }
#endif
                ShowWindow();
                _ = Pages.WindowRestoreProbe.Run(this, _window, restoreReport,
                    int.TryParse(Value(e.Args, "--rounds"), out var rounds) ? Math.Clamp(rounds, 1, 100) : 6,
                    int.TryParse(Value(e.Args, "--hidden-ms"), out var hiddenMs) ? Math.Clamp(hiddenMs, 200, 600_000) : 500,
                    int.TryParse(Value(e.Args, "--inspect-ms"), out var inspectMs) ? Math.Clamp(inspectMs, 0, 120_000) : 0,
                    checkPresent: args.Contains("--check-present"), checkCompatibility: args.Contains("--check-compatibility"));
                return;
            }
#endif
            // screenshot runs render the window's own visual tree; the window itself sits far off-screen and never takes focus
            _window.WindowStartupLocation = WindowStartupLocation.Manual;
            _window.Left = -30000;
            _window.Top = -30000;
            _window.ShowActivated = false;
            _window.ShowInTaskbar = false;
            _window.Show();
            // --interactive: just show the window (real sensors, nothing saved) so it can be driven by hand or by a test.
            if (Value(e.Args, "--toast") is { } toast) // test aid: shows an in-app notice for the screenshot
                Dispatcher.BeginInvoke(() => _window.ShowToast(toast.Split('|')[0], toast.Split('|').ElementAtOrDefault(1) ?? ""), DispatcherPriority.ApplicationIdle);
            if (Value(e.Args, "--overlay-gallery") is { } galleryDir) _ = OverlayGallery(galleryDir);
            else if (Value(e.Args, "--theme-reveal-test") is { } revealDir) _ = RevealProbe(revealDir);
            else if (Value(e.Args, "--motion-test") is { } motionReport) _ = MotionProbe(shots, motionReport);
#if DEBUG || SHABPA_TESTHOOKS
            else if (Value(e.Args, "--assistant-probe") is { } assistantDir) _ = AssistantProbe(assistantDir);
            else if (Value(e.Args, "--birthday-probe") is { } birthdayDir) _ = Pages.BirthdayProbe.Run(_window, birthdayDir, Save);
#if DEBUG || SHABPA_TESTHOOKS
            else if (Value(e.Args, "--rgb-bench") is { } benchReport) _ = Pages.RgbBench.Run(benchReport, int.TryParse(Value(e.Args, "--seconds"), out var benchSeconds) ? benchSeconds : 6);
            else if (Value(e.Args, "--halloween-probe") is { } halloweenDir) _ = Pages.HalloweenProbe.Run(_window, halloweenDir, Save);
#endif
#endif
#if DEBUG || SHABPA_TESTHOOKS
            else if (Value(e.Args, "--delete-test") is { } deleteReport) _ = Pages.DeleteProbe.Run(_window, deleteReport);
#endif
            else if (Value(e.Args, "--tour-test") is { } tourReport) _ = Tour.TourProbe.Run(_window, tourReport, shots, Save);
            else if (Value(e.Args, "--glass-test") is { } glassReport) _ = Pages.GlassProbe.Run(_window, glassReport);
            else if (Value(e.Args, "--tabs-test") is { } tabsReport) _ = Pages.TabsProbe.Run(_window, tabsReport, shots, Save);
#if DEBUG || SHABPA_TESTHOOKS
            else if (Value(e.Args, "--overlay-stable-test") is { } stableReport) _ = Pages.OverlayStableProbe.Run(stableReport);
#endif
            else if (Value(e.Args, "--nav-stress") is { } navReport) _ = Pages.NavStressProbe.Run(_window, navReport, int.TryParse(Value(e.Args, "--rounds"), out var navRounds) ? navRounds : 1000);
            else if (Value(e.Args, "--page-timing") is { } timingReport) _ = Pages.PageTimingProbe.Run(_window, timingReport, int.TryParse(Value(e.Args, "--seconds"), out var timingSeconds) ? timingSeconds : 6);
            else if (Value(e.Args, "--tick-test") is { } tickReport) _ = Pages.TickProbe.Run(_window, tickReport, shots, Save);
            else if (Value(e.Args, "--motion-audit") is { } auditReport) _ = Pages.MotionAudit.Run(_window, auditReport, shots, Save);
            else if (!args.Contains("--interactive")) _ = CaptureAll(shots, Value(e.Args, "--only"));
            if (Value(e.Args, "--mem-report") is { } memReport)
            {
                // Test aid: where the memory goes, 20 s after start (managed heap vs the rest, and what is loaded).
                var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
                timer.Tick += (_, _) =>
                {
                    timer.Stop();
                    var info = GC.GetGCMemoryInfo();
                    using var self = System.Diagnostics.Process.GetCurrentProcess();
                    var asm = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetName().Name ?? "").OrderBy(n => n).ToList();
                    File.WriteAllText(memReport,
                        $"heap {info.HeapSizeBytes >> 20} MB, committed {info.TotalCommittedBytes >> 20} MB, fragmented {info.FragmentedBytes >> 20} MB\n" +
                        $"private bytes {self.PrivateMemorySize64 >> 20} MB, working set {self.WorkingSet64 >> 20} MB, threads {self.Threads.Count}\n" +
                        $"modules {self.Modules.Count}, assemblies {asm.Count}:\n{string.Join("\n", asm)}\n\nnative modules:\n" +
                        string.Join("\n", self.Modules.Cast<System.Diagnostics.ProcessModule>().OrderByDescending(m => m.ModuleMemorySize).Take(25).Select(m => $"{m.ModuleMemorySize >> 10,7} KB {m.ModuleName}")));
                };
                timer.Start();
            }
            if (Value(e.Args, "--hide-at") is { } hideAt && int.TryParse(hideAt, out var hideSeconds))
            {
                // Test aid: hides the window after a while, as closing it to the tray does (memory measurements).
                var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(hideSeconds) };
                timer.Tick += (_, _) => { timer.Stop(); _window.Hide(); };
                timer.Start();
            }
            return;
        }
#endif

        if (!demo)
        {
            var overlay = new OverlayWindow(hub);
            new System.Windows.Interop.WindowInteropHelper(overlay).EnsureHandle(); // registers the hotkeys while hidden
            hub.Overlay = overlay;
            overlay.Evaluate();
        }

        if (!demo && settings.DesktopBoofiEnabled) SetDesktopBoofi(true);
        _tray = new Tray(ShowWindow, Quit, Motion.ProcessSoftwareRendering ? null : ToggleDisplayCompatibility);
        hub.Notified += (title, text) =>
        {
            if (_window?.ShowToast(title, text) == true) return;
            _tray?.Balloon(title, text);
            UiSound.Play(UiSound.Kind.Notice);              // the Windows balloon is silent when the window is closed to the tray
        };
        hub.AlarmRaised += (title, text, snooze) => Dispatcher.BeginInvoke(() => AlarmWindow.Show(title, text, snooze));
        hub.Changed += () => _tray.Refresh();
        _tray.Refresh();

        // Just updated: always come to the front and say so, even if the app normally starts hidden in the tray.
        var updated = args.Contains("--updated");
        if (startHidden) { _window.ScheduleResourceSample("cold-tray"); return; }      // only the start at Windows login stays in the tray; opening Shabpa (or installing it) always shows the window
        ShowWindow();
        if (updated)
        {
            // started by the installer, which has no window: without this Windows may only flash the taskbar button
            _window.Topmost = true;
            _window.Topmost = false;
            var version = Updater.Current.ToString(3);
            hub.Notify(L.T("شب‌پا به‌روز شد", "Shabpa is up to date"),
                L.T($"نسخه‌ی {Fa.Digits(version)} نصب شد و همه‌ی تنظیماتت سر جاشه.", $"Version {version} is installed and all your settings are kept."));
        }
    }

    internal void ToggleDisplayCompatibility()
    {
        ShowWindow();
        _window?.ToggleRenderCompatibility();
    }

    public void ShowWindow()
    {
        if (_window is null) return;
        TrayTrace.Begin(_window);
        _window.PrepareFirstShow();
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
        // Started by the installer or from the tray while another window has focus: Windows may only flash the taskbar button,
        // so the window is lifted above the others once (not kept there).
        _window.Topmost = true;
        _window.Topmost = false;
        TrayTrace.End(_window);
        _window.OfferDesktopBoofi();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (Motion.SafeRecovery)
        {
            // No normal modules (including diagnostics, tray or run marker) were started in this process.
            base.OnExit(e);
            return;
        }
        Core.DiskDiagnostics.RequestStop(); Core.DiskDiagnostics.WaitForStop();
        TrayTrace.Stop();
        Core.RunMarker.End();
        base.OnExit(e);
    }

    public void Quit()
    {
        Core.DiskDiagnostics.RequestStop();
        try
        {
            if (_window is { IsVisible: true }) _window.SavePlacement();
            _desktopBoofi?.Close();
            _desktopBoofi = null;
            _tray?.Dispose();
            _window?.Hide();
            Hub.I.Shutdown();
        }
        catch (Exception ex)
        {
            // a step of the goodbye failed: the exit still happens, and it is still a clean one (not "previous run ended unexpectedly")
            Log.Critical($"quit: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            try { _mutex?.ReleaseMutex(); } catch { /* not owned */ }
            Core.RunMarker.End();
        }
        Shutdown();
    }

    /// <summary>Starts a fresh copy and hands over to it. With <paramref name="elevated"/> Windows asks for
    /// admin rights first; returns false if the user said no.</summary>
    private static void ChooseLocalRecovery(Store store)
    {
        bool en = store.State.Settings.Language == "en";
        string T(string fa,string english) => en ? english : fa;
        var candidates = store.RecoveryCandidates();
        if (candidates.Count == 0)
        {
            MessageBox.Show(T("نسخهٔ معتبر محلی پیدا نشد. اطلاعات فعلی دست‌نخورده می‌ماند.", "No valid local recovery copy was found. Current data is unchanged."), "Shabpa");
            return;
        }
        var window = new Window
        {
            Title = T("بازیابی اطلاعات محلی شب‌پا", "Shabpa local recovery"), Width = 620, Height = 490,
            WindowStartupLocation = WindowStartupLocation.CenterScreen, ResizeMode = ResizeMode.CanResize,
            FlowDirection = en ? FlowDirection.LeftToRight : FlowDirection.RightToLeft
        };
        var panel = new StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(new TextBlock
        {
            Text = T("یک نسخه را خودت انتخاب کن. اطلاعات فعلی ابتدا محفوظ می‌ماند؛ اعتبار حساب از نسخهٔ محلی به سرور اضافه نمی‌شود. نسخه‌های قدیمی فقط تنظیمات و پیشرفت را برمی‌گردانند و تاریخچه بازی/اینترنت موجود را دست نمی‌زنند. زمان‌بندی‌های قدیمی برق و دانلود دوباره فعال نمی‌شن؛ نسخهٔ اصلی محفوظ می‌مونه.",
                "Choose one copy yourself. Current data is preserved first; a local recovery never adds server credit. Legacy copies restore settings and progress only, leaving existing game and internet history untouched. Old automatic power/download actions are not reactivated; the original snapshot is kept."),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,0,0,10)
        });
        var list = new ListBox { Height = 275 };
        var identities = candidates.Select(c => c.Identity).Distinct().ToList();
        foreach (var c in candidates)
        {
            var level = RewardsCatalog.LevelFor(c.State.Rewards.TotalFeathers).Level;
            var linked = c.Identity == "local" ? T("محلی", "Local") : T("حساب مرتبط", "Linked profile") + " " + (identities.IndexOf(c.Identity) + 1);
            var name = c.State.Settings.Birthday.Name;
            var mode = c.Snapshot is null ? T("فقط وضعیت", "State only") : T("نسخهٔ کامل", "Full checkpoint");
            list.Items.Add(new ListBoxItem { Tag = c, Content = $"{c.Written:yyyy-MM-dd HH:mm} | {Path.GetFileName(c.StateFile)} | {T("سطح", "Level")} {level} | {linked} | {mode}" + (string.IsNullOrWhiteSpace(name) ? "" : $" | {name}") });
        }
        panel.Children.Add(list);
        var buttons = new WrapPanel { Margin = new Thickness(0,14,0,0) };
        var restore = new Button { Content = T("بازیابی نسخهٔ انتخاب‌شده", "Restore selected copy"), IsEnabled = false, Padding = new Thickness(12,7,12,7), Margin = new Thickness(5) };
        var cancel = new Button { Content = T("انصراف", "Cancel"), Padding = new Thickness(12,7,12,7), Margin = new Thickness(5), IsCancel = true };
        list.SelectionChanged += (_,_) => restore.IsEnabled = list.SelectedItem is ListBoxItem;
        restore.Click += (_,_) =>
        {
            if (list.SelectedItem is not ListBoxItem { Tag: RecoveryCandidate chosen }) return;
            if (MessageBox.Show(window, T("نسخهٔ انتخاب‌شده جایگزین وضعیت فعلی شود؟ نسخهٔ فعلی قبل از تغییر حفظ می‌شود.", "Replace your current profile with this selected copy? The current profile is first preserved."), "Shabpa", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            if (store.RestoreProfile(chosen,explicitChoice:true)) window.DialogResult = true;
            else MessageBox.Show(window,T("بازیابی انجام نشد. نسخه‌های قبلی دست‌نخورده‌اند.", "Recovery failed. Earlier copies remain preserved."),"Shabpa");
        };
        cancel.Click += (_,_) => window.DialogResult = false;
        buttons.Children.Add(restore); buttons.Children.Add(cancel); panel.Children.Add(buttons);
        window.Content = new ScrollViewer { Content = panel };
        window.ShowDialog();
    }

    public bool Restart(bool elevated = false, string? page = null, bool recoverProfile = false)
    {
        // Keep the mode flags the app was started with (--dry-run, --demo), drop one-shot ones.
        var keep = _args.Where(a => a.ToLowerInvariant() is "--dry-run" or "--demo").ToList();
        keep.Add("--restart");
        if (page is not null) keep.AddRange(["--page", page]);
        if (recoverProfile) keep.Add("--recover-profile");
        try
        {
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Hub.ExePath, string.Join(' ', keep))
            {
                UseShellExecute = true,
                Verb = elevated ? "runas" : "",
            });
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
        Quit();
        return true;
    }

#if DEBUG || SHABPA_TESTHOOKS
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);

    private void RunDimTest(string report)
    {
        var log = new System.Text.StringBuilder();
        var store = new Store { ReadOnly = true };
        var hub = new Hub(store, true, false);
        var comfort = hub.Settings.Comfort;
        comfort.DimOn = false;
        comfort.DimLevel = 0.7;
        comfort.DimWarm = false;
        comfort.DimKey = "Ctrl+Alt+F11";
        var dim = new DimController(hub);

        static double Brightness()
        {
            var bounds = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
            using var bmp = new System.Drawing.Bitmap(1, 1);
            using var g = System.Drawing.Graphics.FromImage(bmp);
            double sum = 0;
            var points = new[] { (0.2, 0.3), (0.5, 0.5), (0.8, 0.7), (0.3, 0.8), (0.7, 0.2) };
            foreach (var (fx, fy) in points)
            {
                g.CopyFromScreen(bounds.X + (int)(bounds.Width * fx), bounds.Y + (int)(bounds.Height * fy), 0, 0, new System.Drawing.Size(1, 1));
                var c = bmp.GetPixel(0, 0);
                sum += 0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B;
            }
            return sum / points.Length;
        }

        void Press()
        {
            keybd_event(0x11, 0, 0, UIntPtr.Zero);   // Ctrl
            keybd_event(0x12, 0, 0, UIntPtr.Zero);   // Alt
            keybd_event(0x7A, 0, 0, UIntPtr.Zero);   // F11
            keybd_event(0x7A, 0, 2, UIntPtr.Zero);
            keybd_event(0x12, 0, 2, UIntPtr.Zero);
            keybd_event(0x11, 0, 2, UIntPtr.Zero);
        }

        var steps = new Queue<Action>();
        double before = 0, dimmed = 0;
        steps.Enqueue(() => { before = Brightness(); dim.Apply(); log.AppendLine($"hotkey failed: [{string.Join(",", dim.FailedHotkeys)}]"); });
        steps.Enqueue(() => { Press(); });          // toggles on (it was off)
        steps.Enqueue(() => { var built = dim.Builds; dim.Apply(); dim.Apply(); dim.Apply(); log.AppendLine($"flicker check: builds {built} -> {dim.Builds} after 3 more Apply calls (must be equal)"); });
        steps.Enqueue(() => { dimmed = Brightness(); log.AppendLine($"active after hotkey={dim.Active} before={before:0.0} dimmed={dimmed:0.0}"); Press(); }); // toggles off
        steps.Enqueue(() => { var back = Brightness(); log.AppendLine($"active after second hotkey={dim.Active} back={back:0.0}"); });
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        timer.Tick += (_, _) =>
        {
            if (steps.Count > 0)
            {
                steps.Dequeue()();
                return;
            }
            timer.Stop();
            dim.Dispose();
            File.WriteAllText(report, log.ToString());
            Shutdown();
        };
        timer.Start();
    }

    private async Task RunBotTest(string report)
    {
        var log = new System.Text.StringBuilder();
        var settings = new Settings();
        using var link = new BotLink(() => settings, () => { }, new BotHost { Execute = (_, _) => RemoteReply.Fail("", "") });
        link.Changed += () => { lock (log) log.AppendLine($"{DateTime.Now:HH:mm:ss.fff} state={link.State} code={(link.Code.Length > 0 ? "yes" : "none")} chats={link.Chats} {link.Detail}"); };
        link.Enable();
        for (var i = 0; i < 100 && link.State is BotState.Connecting; i++) await Task.Delay(100);
        lock (log)
            log.AppendLine($"code shape ok: {System.Text.RegularExpressions.Regex.IsMatch(link.Code, "^[A-Z2-9]{4}-[A-Z2-9]{4}$")}, " +
                           $"device id set: {settings.BotDeviceId.Length > 0}, secret stored encrypted: {settings.BotSecretProtected.Length > 0}");
        var first = link.Code;
        link.NewCode();
        for (var i = 0; i < 100 && (link.Code.Length == 0 || link.Code == first); i++) await Task.Delay(100);
        lock (log) log.AppendLine($"new code issued: {link.Code.Length > 0 && link.Code != first}");
        await link.RemoveAsync();
        lock (log) log.AppendLine($"removed: state={link.State} device id cleared: {settings.BotDeviceId.Length == 0}");
        File.WriteAllText(report, log.ToString());
        Shutdown();
    }
#endif

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        Hub.I?.Store.Save();
        base.OnSessionEnding(e);
        // Windows may kill the process right after this without ever calling OnExit: the run flag keeps the reason
        if (!e.Cancel)
        {
            Core.RunMarker.NoteExit(Core.RunMarker.ExitSession);
            Log.Critical($"session ending ({e.ReasonSessionEnding})");
        }
    }

#if DEBUG || SHABPA_TESTHOOKS
    // ---- self-screenshots: lets the UI be reviewed without touching the real desktop ---------

    /// <summary>Test aid: opens every tab and samples how far its first block has faded in, 30 ms, 200 ms and 1.5 s later.</summary>
    private async Task MacroSelfTest(string report)
    {
        var log = new System.Text.StringBuilder();
        var clicks = Path.Combine(Path.GetTempPath(), "shabpa-macro-test.txt");
        System.Diagnostics.Process? form = null;
        // A form whose whole surface is one button; each click appends a line to a file.
        var script = "Add-Type -AssemblyName System.Windows.Forms;" +
            "$f=New-Object Windows.Forms.Form;$f.Text='ShabpaMacroTest';$f.StartPosition='Manual';$f.Location=New-Object Drawing.Point(300,200);$f.Size=New-Object Drawing.Size(520,360);$f.TopMost=$true;" +
            "$b=New-Object Windows.Forms.Button;$b.Dock='Fill';$b.Text='click';$b.Add_Click({Add-Content -Path '" + clicks + "' -Value 'x'});$f.Controls.Add($b);" +
            "$f.ShowDialog()|Out-Null";
        async Task<IntPtr> Open()
        {
            File.Delete(clicks);
            form = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("powershell.exe", $"-NoProfile -WindowStyle Hidden -Command \"{script}\"") { UseShellExecute = false, CreateNoWindow = true });
            for (var i = 0; i < 80; i++)
            {
                await Task.Delay(250);
                foreach (var proc in System.Diagnostics.Process.GetProcessesByName("powershell"))
                    if (proc.MainWindowTitle == "ShabpaMacroTest") return proc.MainWindowHandle;
            }
            return IntPtr.Zero;
        }
        int Lines() => File.Exists(clicks) ? File.ReadAllLines(clicks).Length : 0;
        try
        {
            var window = await Open();
            log.AppendLine($"form found: {window != IntPtr.Zero}");
            Core.MacroNative.GetWindowRect(window, out var r);
            var cx = (r.Left + r.Right) / 2;
            var cy = (r.Top + r.Bottom) / 2;
            Core.MacroNative.Foreground(window);
            await Task.Delay(600);

            var recorder = new Core.MacroRecorder("test");
            log.AppendLine($"hook installed: {recorder.Start()}");
            foreach (var (dx, dy) in new[] { (0, 0), (-60, 40) })
            {
                Core.MacroNative.SetCursorPos(cx + dx, cy + dy);
                await Task.Delay(500);
                Core.MacroNative.mouse_event(Core.MacroNative.MouseLeftDown, 0, 0, 0, UIntPtr.Zero);
                await Task.Delay(60);
                Core.MacroNative.mouse_event(Core.MacroNative.MouseLeftUp, 0, 0, 0, UIntPtr.Zero);
                await Task.Delay(900);
            }
            var macro = recorder.Stop();
            log.AppendLine($"recorded steps: {macro?.Steps.Count} process: {macro?.WindowProcess} class: {macro?.WindowClass} size: {macro?.Width}x{macro?.Height}");
            if (macro is not null) foreach (var st in macro.Steps) log.AppendLine($"  step {st.Button} dx={st.Dx} dy={st.Dy} wait={st.WaitMs}");
            await Task.Delay(1500);
            log.AppendLine($"form got {Lines()} clicks while teaching (expected 2); window rect {r.Left},{r.Top}-{r.Right},{r.Bottom}");
            try { form?.Kill(entireProcessTree: true); } catch { }
            await Task.Delay(800);

            if (macro is not null)
            {
                window = await Open();
                // moved a little, as a real launcher window would be
                Core.MacroNative.SetWindowPos(window, IntPtr.Zero, 380, 260, 0, 0, 0x1 | 0x4);
                await Task.Delay(500);
                var outcome = await Task.Run(() => Core.MacroPlayer.Run(macro, null, 30));
                await Task.Delay(1500); // the form's handler writes its line a moment after the last click
                log.AppendLine($"replay outcome: {outcome}; form got {Lines()} clicks (expected 2)");
                log.AppendLine("result: " + (Lines() >= macro.Steps.Count && macro.Steps.Count >= 2 && outcome == Core.MacroOutcome.Done ? "PASS (stray clicks by a person using the mouse are counted too)" : "FAIL"));
            }
        }
        catch (Exception ex)
        {
            log.AppendLine("error: " + ex);
        }
        finally
        {
            try { form?.Kill(entireProcessTree: true); } catch { }
            File.WriteAllText(report, log.ToString());
            Shutdown();
        }
    }

    /// <summary>Test aid (--screenshots x --overlay-gallery dir): draws every overlay layout over several plates, sizes and metric counts.</summary>
    private async Task OverlayGallery(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            await Task.Delay(1500);
            MetricView M(string key, string label, string value, string unit, double? f, int level = 0) => new(key, label, value, unit, f, level);
            var all = new List<MetricView>
            {
                M("fps", "FPS", "156", "", 0.8), M("gpu", "GPU", "64", "%", 0.64), M("hotspot", "HOT", "84", "°C", 0.84, 1), M("gputemp", "GPU", "96", "°C", 0.96, 2),
                M("gpufan", "FAN", "46", "%", 0.46), M("vram", "VRAM", "9.2", "GB", 0.58), M("cpu", "CPU", "32", "%", 0.32),
                M("ram", "RAM", "100", "%", 1.0, 2), M("cputemp", "CPU", "1.4k", "", 0.3), M("frame", "FT", "8.3", "ms", null), M("ping", "PING", "23", "ms", null),
                M("low1", "1%", "118", "", 0.6), M("gpupower", "PWR", "1234", "W", 0.5),
            };
            var persian = all.Take(7).Select(m => m with { Value = Fa.Digits(m.Value) }).ToList();
            var sets = new (string name, List<MetricView> items)[] { ("1", all.Take(1).ToList()), ("3", all.Take(3).ToList()), ("7", all.Take(7).ToList()), ("many", all.ToList()), ("fa-digits", persian) };
            var looks = new (string name, string look, string back)[] { ("theme", "theme", ""), ("sunset", "sunset", ""), ("mono", "mono", ""), ("custom-light", "custom", "F4F4F6") };
            var layouts = new[] { "card", "bar", "compact", "minimal", "rings", "graph" };
            var history = Enumerable.Range(0, 60).Select(i => new TelemetrySample { Fps = 100 + 50 * Math.Sin(i / 6.0) }).ToList();
            var tag = L.En ? "en" : "fa";
            foreach (var layout in layouts)
            {
                var sheet = new System.Windows.Controls.StackPanel { Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(70, 90, 70)), FlowDirection = FlowDirection.LeftToRight };
                foreach (var (lname, look, back) in looks)
                {
                    var row = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, Margin = new Thickness(8) };
                    foreach (var (name, items) in sets)
                    {
                        var o = new OverlaySettings { Layout = layout, Look = look, Scale = 1 };
                        if (back.Length > 0) { o.CustomBack = back; o.CustomText = "1A1A1A"; o.CustomAccent = "2563EB"; }
                        var view = OverlayRenderer.Build(o, items, history);
                        view.Margin = new Thickness(0, 0, 14, 0);
                        view.VerticalAlignment = VerticalAlignment.Top;
                        row.Children.Add(view);
                    }
                    sheet.Children.Add(row);
                }
                SaveSheet(sheet, Path.Combine(folder, $"{layout}-{tag}.png"));
            }
            var scaleSheet = new System.Windows.Controls.StackPanel { Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(70, 90, 70)), FlowDirection = FlowDirection.LeftToRight, Orientation = System.Windows.Controls.Orientation.Horizontal };
            foreach (var scale in new[] { 0.5, 1, 1.5, 2.5 })
            {
                var o = new OverlaySettings { Layout = "rings", Look = "sunset", Scale = scale };
                var view = OverlayRenderer.Build(o, all.Take(7).ToList());
                view.Margin = new Thickness(8);
                view.VerticalAlignment = VerticalAlignment.Top;
                scaleSheet.Children.Add(view);
            }
            SaveSheet(scaleSheet, Path.Combine(folder, $"rings-scales-{tag}.png"));
        }
        catch (Exception ex) { File.WriteAllText(Path.Combine(folder, "error.txt"), ex.ToString()); }
        Shutdown();
    }

    private static void SaveSheet(FrameworkElement sheet, string file)
    {
        sheet.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        sheet.Arrange(new Rect(sheet.DesiredSize));
        sheet.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(sheet.DesiredSize.Width * 2), (int)Math.Ceiling(sheet.DesiredSize.Height * 2), 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(sheet);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(file);
        encoder.Save(stream);
    }

    /// <summary>Test aid (--screenshots x --theme-reveal-test dir): toggles the theme with the reveal and saves frames at
    /// 0/150/300/450/700 ms, then toggles 20 more times and reports the memory before and after.</summary>
    private async Task RevealProbe(string folder)
    {
        var log = new System.Text.StringBuilder();
        try
        {
            Directory.CreateDirectory(folder);
            await Task.Delay(3000);
            Hub.I.Settings.Animations = true;
            var tag = L.En ? "en" : "fa";
            var button = (FrameworkElement)_window!.FindName("ThemeButton");
            string Mem()
            {
                GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                using var p = System.Diagnostics.Process.GetCurrentProcess();
                return $"workingSet={p.WorkingSet64 / 1048576.0:F1}MB private={p.PrivateMemorySize64 / 1048576.0:F1}MB managed={GC.GetTotalMemory(true) / 1048576.0:F1}MB";
            }
            var pid0 = Environment.ProcessId; var win0 = _window.GetHashCode();
            log.AppendLine($"pid at start: {pid0}");
            log.AppendLine($"theme at start: {Ui.Theme.Key} (light={Ui.Theme.Light}) lang={tag} glass={Ui.Glass}");
            foreach (var key in new[] { "system", "ping", "gaming", "weather", "dns", "download", "comfort", "support", "update", "settings", "home" }) { _window.Navigate(key); await Task.Delay(250); }
            var gaps = new List<long>(); var gapWatch = System.Diagnostics.Stopwatch.StartNew(); var last = 0L;
            var gapTimer = new System.Windows.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(8), System.Windows.Threading.DispatcherPriority.Render, (_, _) => { var n = gapWatch.ElapsedMilliseconds; gaps.Add(n - last); last = n; }, Dispatcher);
            gapTimer.Start();
            for (var i = 0; i < 6; i++) { _window.SwitchTheme(Ui.Theme.Light ? "night" : "white", button); await Task.Delay(800); } // warm-up: first-use caches
            gapTimer.Stop(); log.AppendLine($"UI-thread gaps over 6 toggles with all pages built: max {gaps.Max()} ms, over 50 ms: {gaps.Count(g => g > 50)}, list>50: {string.Join(',', gaps.Where(g => g > 50))}");
            log.AppendLine("memory before (after 6 warm-up toggles): " + Mem());
            foreach (var step in new[] { 0, 1 })
            {
                var from = Ui.Theme.Light ? "light" : "dark";
                var swSync = System.Diagnostics.Stopwatch.StartNew();
                _window.SwitchTheme(Ui.Theme.Light ? "night" : "white", button);
                log.AppendLine($"{from}->: SwitchTheme blocked the UI thread for {swSync.ElapsedMilliseconds} ms (page={_window.CurrentPage})");
                var sw = System.Diagnostics.Stopwatch.StartNew();
                foreach (var at in new[] { 0, 150, 300, 450, 700 })
                {
                    while (sw.ElapsedMilliseconds < at) await Task.Delay(5);
                    var t = sw.ElapsedMilliseconds;
                    Save(_window.CaptureRoot, Path.Combine(folder, $"reveal-{tag}-{from}-to-{(from == "dark" ? "light" : "dark")}-{at:000}ms.png"));
                    log.AppendLine($"{from}->: frame {at} ms taken at {t} ms, circle radius {_window.RevealRadius:F0}, running={_window.RevealRunning}");
                }
                await Task.Delay(300);
                log.AppendLine($"after animation: running={_window.RevealRunning}");
            }
            for (var i = 0; i < 20; i++)
            {
                _window.SwitchTheme(Ui.Theme.Light ? "night" : "white", button);
                await Task.Delay(800);
            }
            await Task.Delay(500);
            log.AppendLine($"after 20 toggles: running={_window.RevealRunning} theme={Ui.Theme.Key}");
            log.AppendLine("memory after: " + Mem());
            log.AppendLine($"pid at end: {Environment.ProcessId} (same={Environment.ProcessId == pid0}), same window object={win0 == _window.GetHashCode()}, window visible={_window.IsVisible}");
            Hub.I.Settings.Animations = false;
            _window.SwitchTheme(Ui.Theme.Light ? "night" : "white", button);
            log.AppendLine($"animations off: running={_window.RevealRunning} theme={Ui.Theme.Key}");
        }
        catch (Exception ex) { log.AppendLine("error: " + ex); }
        File.WriteAllText(Path.Combine(folder, $"report-{(L.En ? "en" : "fa")}.txt"), log.ToString());
        Shutdown();
    }

    private async Task MotionProbe(string folder, string report)
    {
        var log = new System.Text.StringBuilder();
        try
        {
            Directory.CreateDirectory(folder);
            await Task.Delay(2500);
            Hub.I.Settings.Animations = true;
            foreach (var key in new[] { "home", "system", "ping", "gaming", "weather", "dns", "download", "comfort", "support", "update", "settings", "home" })
            {
                _window!.Navigate(key);
                await Task.Delay(30);
                var a = _window.FirstBlockOpacity();
                await Task.Delay(170);
                var b = _window.FirstBlockOpacity();
                if (key is "home" or "support" or "weather" or "settings" or "download") Save(_window.CaptureRoot, Path.Combine(folder, $"motion-{key}.png"));
                await Task.Delay(1300);
                var c = _window.FirstBlockOpacity();
                var transform = _window.FirstBlockHasTransform();
                log.AppendLine($"{key}: opacity {a:0.00} -> {b:0.00} -> {c:0.00}, transform left: {transform}");
            }
            await PowerTabsMotion(folder, log);
            await SettingsGroupMotion(folder, log);
            await Pages.GroupDProbe.Run(_window!, log, folder, Save);
            await Pages.GroupCProbe.Run(_window!, log, folder, Save);
        }
        catch (Exception ex)
        {
            log.AppendLine("error: " + ex);
        }
        File.WriteAllText(report, log.ToString());
        Shutdown();
    }

    /// <summary>Motion probe for the power tabs (Power, Rules, Energy, Wake-up): each tab enters, then a queue row and a wake-up are
    /// added and removed with motion on; screenshots are taken in the middle of the motion. Any exception ends up in the report.</summary>
    private async Task PowerTabsMotion(string folder, System.Text.StringBuilder log)
    {
        try
        {
            foreach (var key in new[] { "system:power", "system:rules", "system:energy", "system:wake" })
            {
                _window!.Navigate(key);
                await Task.Delay(320);
                Save(_window.CaptureRoot, Path.Combine(folder, $"motion-{key.Replace(':', '-')}.png"));
                await Task.Delay(1400);
                log.AppendLine($"{key}: entered");
            }
            _window!.Navigate("system:power");
            await Task.Delay(1500);
            Hub.I.AddCommand(PowerAction.Restart, DateTime.Now.AddMinutes(47));
            await Task.Delay(200);
            Save(_window.CaptureRoot, Path.Combine(folder, "motion-power-add.png"));
            await Task.Delay(900);
            if (Hub.I.Queue.Items.OrderBy(c => c.DueAt).LastOrDefault() is { } last) Hub.I.RemoveCommand(last.Id);
            await Task.Delay(400);
            log.AppendLine("power: queue add/remove ok");
            _window.Navigate("system:wake");
            await Task.Delay(1500);
            var wake = new WakeSchedule { Hour = 6, Minute = 45, Days = [] };
            Hub.I.AddWake(wake);
            await Task.Delay(200);
            Save(_window.CaptureRoot, Path.Combine(folder, "motion-wake-add.png"));
            await Task.Delay(900);
            Hub.I.RemoveWake(wake.Id);
            await Task.Delay(400);
            log.AppendLine("wake: add/remove ok");
        }
        catch (Exception ex)
        {
            log.AppendLine("power tabs motion error: " + ex);
        }
    }

#if DEBUG || SHABPA_TESTHOOKS
    /// <summary>Test aid (--screenshots x --assistant-probe dir): the corner owl, the open bubble, a confirmation card, an unclear
    /// question and a sheet of every mood. The language and theme come from --lang/--theme as for every screenshot run.</summary>
    private async Task AssistantProbe(string folder)
    {
        try
        {
            Hub.I.Settings.Animations = false;
            Directory.CreateDirectory(folder);
            await Task.Delay(1500);
            _window!.Navigate("home");
            await Task.Delay(900);
            Save(_window.CaptureRoot, Path.Combine(folder, "1-dock.png"));
            _window.OpenAssistant();
            await Task.Delay(500);
            Save(_window.CaptureRoot, Path.Combine(folder, "2-open.png"));
            _window.AssistantPanelForProbe!.Submit(L.En ? "shut down at 2am" : "ساعت ۲ شب خاموش کن");
            await Task.Delay(400);
            Save(_window.CaptureRoot, Path.Combine(folder, "3-confirm.png"));
            _window.AssistantPanelForProbe.Submit(L.En ? "shut down at 7" : "ساعت ۷ خاموش کن");
            await Task.Delay(400);
            Save(_window.CaptureRoot, Path.Combine(folder, "4-choices.png"));
            _window.AssistantPanelForProbe.Submit("asdf qwer");
            await Task.Delay(400);
            Save(_window.CaptureRoot, Path.Combine(folder, "5-unknown.png"));
            _window.CloseAssistant();
            await Task.Delay(300);
            var row = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, Margin = new Thickness(16) };
            foreach (var mood in Enum.GetValues<Core.BidarMood>())
            {
                var owl = new Kit.BidarOwl { Width = 90, Height = 108, Margin = new Thickness(4) };
                owl.SetMood(mood);
                row.Children.Add(owl);
            }
            var sheet = new System.Windows.Controls.Border { Child = row };
            sheet.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "Bg");
            SaveSheet(sheet, Path.Combine(folder, "6-moods.png"));

            // every pose of the sheet, wrapped in rows of eight
            var grid = new System.Windows.Controls.StackPanel { Margin = new Thickness(12) };
            var moods = Enum.GetValues<Core.BidarMood>();
            for (var start = 0; start < moods.Length; start += 8)
            {
                var line = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
                foreach (var mood in moods.Skip(start).Take(8))
                {
                    var cell = new System.Windows.Controls.StackPanel { Margin = new Thickness(2) };
                    var owl = new Kit.BidarOwl { Width = 90, Height = 108 };
                    owl.SetMood(mood);
                    cell.Children.Add(owl);
                    var name = new System.Windows.Controls.TextBlock { Text = mood.ToString(), FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center };
                    name.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "Muted");
                    cell.Children.Add(name);
                    line.Children.Add(cell);
                }
                grid.Children.Add(line);
            }
            var poses = new System.Windows.Controls.Border { Child = grid };
            poses.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "Bg");
            SaveSheet(poses, Path.Combine(folder, "7-poses.png"));

            // one flight drawn as a ghost trail: the owl at 12 moments of the same flight (frames come from the same maths the app uses)
            var area = new Core.Box(0, 0, 760, 300);
            var plan = Core.FlightPlanner.Plan(new Core.Pt(30, 220), new Core.Pt(680, 30), 50, 60, area, [], new Random(3))!;
            var stage = new System.Windows.Controls.Canvas { Width = area.W, Height = area.H };
            stage.SetResourceReference(System.Windows.Controls.Panel.BackgroundProperty, "Bg");
            var total = Core.FlightMotion.Total(plan);
            for (var i = 0; i <= 11; i++)
            {
                var frame = Core.FlightMotion.Frame(plan, total * i / 11.0 * 0.999);
                var ghost = new Kit.BidarOwl { Width = 50, Height = 60, Opacity = 0.35 + 0.65 * i / 11.0 };
                ghost.SetMood(Core.BidarMood.Fly);
                ghost.ApplyFlight(frame);
                System.Windows.Controls.Canvas.SetLeft(ghost, frame.Pos.X);
                System.Windows.Controls.Canvas.SetTop(ghost, frame.Pos.Y);
                stage.Children.Add(ghost);
            }
            SaveSheet(stage, Path.Combine(folder, "8-flight-trail.png"));

            // idle acts caught at their strongest moment: hat fidget, peek, wing wave, stretch, spin, yawn
            var actRow = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, Margin = new Thickness(12) };
            void Act(string title, Action<Kit.BidarOwl> pose)
            {
                var cell = new System.Windows.Controls.StackPanel { Margin = new Thickness(6) };
                var owl = new Kit.BidarOwl { Width = 100, Height = 120 };
                pose(owl);
                cell.Children.Add(owl);
                var caption = new System.Windows.Controls.TextBlock { Text = title, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center };
                caption.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "Muted");
                cell.Children.Add(caption);
                actRow.Children.Add(cell);
            }
            Act("hat fidget", o => { o.WingR = 150; o.HatLift = -5; o.HatTilt = 12; });
            Act("peek", o => { o.Slide = 14; o.Tilt = 14; o.LookX = -3.2; });
            Act("wave", o => { o.SetMood(Core.BidarMood.Hello); o.WingR = 125; });
            Act("lantern low", o => o.Glow = 0.3);
            Act("spin 120", o => { o.Spin = 120; o.SetMood(Core.BidarMood.Love); });
            Act("curious", o => { o.Tilt = 11; o.LookX = 3.2; o.SetMood(Core.BidarMood.Surprised); o.Tilt = 11; });
            var acts = new System.Windows.Controls.Border { Child = actRow };
            acts.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "Bg");
            SaveSheet(acts, Path.Combine(folder, "9-acts.png"));

            // the real window: the corner owl in mid-flight over a real page
            _window.Navigate("home");
            await Task.Delay(700);
            var life = _window.LifeForProbe!;
            if (life.FlyNow())
            {
                life.Seek(Core.FlightMotion.Crouch + life.Plan!.Seconds * 0.45);
                Save(_window.CaptureRoot, Path.Combine(folder, "10-midflight.png"));
                life.LandNow();
                Save(_window.CaptureRoot, Path.Combine(folder, "11-landed.png"));
            }
            else
            {
                var (noGo, area2) = _window.NoGoForProbe();
                var lines = new List<string> { $"no flight. area {area2} nogo {noGo.Count} rest {life.Rest}" };
                foreach (var p in Core.Perches.Candidates(area2, 50, 60, false))
                {
                    var clear = Core.Perches.IsClear(p, 50, 60, area2, noGo);
                    var plan2 = clear ? Core.FlightPlanner.Plan(life.Rest, p, 50, 60, area2, noGo, new Random(1)) : null;
                    lines.Add($"{p} clear={clear} plan={plan2 is not null}");
                }
                File.WriteAllLines(Path.Combine(folder, "10-no-flight.txt"), lines);
            }
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(folder, "error.txt"), ex.ToString());
        }
        finally
        {
            Shutdown();
        }
    }
#endif

    private async Task CaptureAll(string folder, string? only)
    {
        Hub.I.Settings.Animations = false; // screenshots show the settled page
        try
        {
            Directory.CreateDirectory(folder);
            await Task.Delay(5000); // two sensor ticks so the live numbers are real
            foreach (var page in _window!.CaptureKeys.Where(k => only is null || only.Split(',').Contains(k)))
            {
                _window.Navigate(page);
                await Task.Delay(page == "gaming" ? 2500 : 900);
                var name = page.Replace(':', '-');
                Save(_window.CaptureRoot, Path.Combine(folder, $"{name}.png"));
                var extra = 0;
                while ((only is null || page is "gaming" or "kit" or "settings" or "support" or "playtime:eldenring") && _window.ScrollPage())
                {
                    await Task.Delay(300);
                    Save(_window.CaptureRoot, Path.Combine(folder, $"{name}-{++extra}.png"));
                }
            }

            if (only is null || only.Split(',').Contains("dialogs"))
            {
              if (only is null)
              {
                _window.Navigate("ping");
                await Task.Delay(8000); // a few ping samples for the chart
                _window.OpenFirstPingEditor();
                await Task.Delay(500);
                Save(_window.CaptureRoot, Path.Combine(folder, "ping-editor.png"));

                Hub.I.ActivateRule(new Rule { Kind = RuleKind.Network, WaitForStart = false, HoldMinutes = 5, Action = PowerAction.Sleep });
                _window.Navigate("system:rules");
                await Task.Delay(4000);
                Save(_window.CaptureRoot, Path.Combine(folder, "rules-active.png"));
              }

                var countdown = new CountdownWindow(PowerAction.Shutdown, L.T("دستور زمان‌بندی‌شده", "Scheduled command"), 30);
                countdown.Show();
                await Task.Delay(1500);
                Save((FrameworkElement)countdown.Content, Path.Combine(folder, "countdown.png"));
                countdown.Finish(CountdownOutcome.Cancel);

                var due = DateTime.Now.AddMinutes(30);
                var confirm = ConfirmWindow.Preview(L.T("این زمان‌بندی ثبت بشه؟", "Schedule this?"),
                    L.T("سیستم خاموش می‌شه. ۳۰ ثانیه قبلش شمارش معکوس می‌بینی و می‌تونی لغوش کنی. هر وقت خواستی از لیست «بعدی چیه؟» با دکمه‌ی حذف پاکش کن.",
                        "The PC shuts down. You get a 30-second countdown first and can cancel. Delete it any time from the “What's next?” list."),
                    L.T("تایید و ثبت", "Confirm and schedule"), L.T("انصراف", "Cancel"), false,
                    L.T($"شروع: امروز ساعت {Fa.Clock(due)} (۳۰ دقیقه دیگه)", $"Runs: today at {Fa.Clock(due)} (in 30 minutes)"));
                await Task.Delay(600);
                Save((FrameworkElement)confirm.Content, Path.Combine(folder, "confirm.png"));
                confirm.Close();
                var del = ConfirmWindow.Preview(L.T("این دستور حذف بشه؟", "Delete this command?"),
                    L.T("برای همیشه از لیست پاک می‌شه و اجرا نمی‌شه؛ هیچ شمارش معکوسی هم نمی‌بینی.", "It is removed from the list for good and will not run; no countdown will appear either."),
                    L.T("حذف کن", "Delete"), L.T("انصراف", "Cancel"), true, L.T("خاموش کردن · امروز ساعت ۰۱:۳۰", "Shut down · today at 01:30"));
                await Task.Delay(600);
                Save((FrameworkElement)del.Content, Path.Combine(folder, "confirm-delete.png"));
                del.Close();
                TrayMenuShot(folder);
            }

            if (Environment.GetCommandLineArgs().Contains("--overlay-test"))
                await OverlaySelfTest(folder);
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(folder, "error.txt"), ex.ToString());
        }
        Hub.I.Shutdown();
        Shutdown();
    }

    /// <summary>Shows the real overlay window for a moment and photographs that part of the screen.</summary>
    private async Task OverlaySelfTest(string folder)
    {
        var hub = Hub.I;
        var report = new System.Text.StringBuilder();
        var previous = hub.Settings.Overlay.Mode;
        hub.Settings.Overlay.Mode = OverlayMode.Always;
        hub.Settings.Overlay.Anchor = "tr";
        var window = new OverlayWindow(hub);
        new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle();
        hub.Overlay = window;
        window.Evaluate();
        await Task.Delay(3500);
        report.AppendLine($"visible={window.IsVisible} left={window.Left:0} top={window.Top:0} width={window.ActualWidth:0} height={window.ActualHeight:0}");
        report.AppendLine($"topmost={window.Topmost} source={hub.Telemetry.Latest.Gpu.Name} fps={hub.Telemetry.Latest.Fps:0}");

        var dpi = VisualTreeHelper.GetDpi(window);
        var rect = new System.Drawing.Rectangle((int)(window.Left * dpi.DpiScaleX), (int)(window.Top * dpi.DpiScaleY),
            (int)(window.ActualWidth * dpi.DpiScaleX), (int)(window.ActualHeight * dpi.DpiScaleY));
        if (rect.Width > 0 && rect.Height > 0)
        {
            using var bitmap = new System.Drawing.Bitmap(rect.Width, rect.Height);
            using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
                graphics.CopyFromScreen(rect.Location, System.Drawing.Point.Empty, rect.Size);
            bitmap.Save(Path.Combine(folder, "overlay-on-screen.png"));
        }

        // Click-through: the window must not be what a click at its centre lands on.
        var centre = new System.Drawing.Point(rect.Left + rect.Width / 2, rect.Top + rect.Height / 2);
        var hit = WindowFromPoint(centre.X, centre.Y);
        var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        report.AppendLine($"click-through={(hit != handle)} (window at centre: 0x{hit:X}, overlay: 0x{handle:X})");

        window.SetMoveMode(true);
        await Task.Delay(300);
        var movingHit = WindowFromPoint(centre.X, centre.Y);
        report.AppendLine($"move-mode catches clicks={(movingHit == handle)}");
        window.SetMoveMode(false);
        hub.Settings.Overlay.Mode = previous;
        window.Close();
        File.WriteAllText(Path.Combine(folder, "overlay-test.txt"), report.ToString());
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(System.Drawing.Point point);

    private static IntPtr WindowFromPoint(int x, int y) => WindowFromPoint(new System.Drawing.Point(x, y));

    private static void Save(FrameworkElement element, string file)
    {
        element.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
        var dpi = VisualTreeHelper.GetDpi(element);
        var bitmap = new RenderTargetBitmap(
            (int)Math.Ceiling(element.ActualWidth * dpi.DpiScaleX), (int)Math.Ceiling(element.ActualHeight * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var encoder = new PngBitmapEncoder();
        // Rendering a right-to-left element off-screen skips the mirroring its window applies, so undo it here.
        BitmapSource image = element is not Window && element.FlowDirection == FlowDirection.RightToLeft
            ? new TransformedBitmap(bitmap, new ScaleTransform(-1, 1))
            : bitmap;
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = File.Create(file);
        encoder.Save(stream);
    }
#endif
}
