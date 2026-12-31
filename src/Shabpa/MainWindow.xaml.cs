using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using Shabpa.Core;
using Shabpa.Pages;
using Shabpa.Kit;

namespace Shabpa;

public partial class MainWindow : Window
{
    private System.Windows.Threading.DispatcherTimer? _saveTimer;

    /// <summary>Writes the state a moment after the last click instead of during it: the file write (and anything holding the file, like a virus scanner) must never delay a page switch.</summary>
    private void SaveSoon()
    {
        _saveTimer ??= new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
        _saveTimer.Tick -= OnSaveSoon;
        _saveTimer.Tick += OnSaveSoon;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void OnSaveSoon(object? sender, EventArgs e)
    {
        _saveTimer?.Stop();
        Hub.I.Store.Save();
    }

    // Pages are built the first time they are opened: most sessions only ever look at a few of them.
    private readonly Dictionary<string, (RadioButton nav, Func<PageBase> make)> _pages;
    private readonly double _standardPageWidth;
    private readonly Dictionary<string, PageBase> _built = [];
    private PageBase? _current;
    private readonly Dictionary<string, object> _rootSnapshots = [];
    private string? _sleepingMainKey, _sleepingMainRoute;
    private readonly Dictionary<string, double> _routeOffsets = [];
    private readonly StartupVisuals _startupVisuals;

    /// <summary>Release unused visual resources after sustained hide; audited roots may hibernate with explicit view state.</summary>
    private readonly System.Windows.Threading.DispatcherTimer _release = new(System.Windows.Threading.DispatcherPriority.Background);
    private static readonly TimeSpan ReleaseFirst = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan ReleaseNormal = TimeSpan.FromMinutes(2);
    private readonly System.Windows.Threading.DispatcherTimer _deepRelease = new(System.Windows.Threading.DispatcherPriority.Background);
    private long? _hiddenSinceTick;
    private (string Route, PageBase Page, object? StateKey, double Offset)? _hiddenProjectionScroll;

    private void QueueHiddenRelease()
    {
        if (_startupVisuals.Pending) return; // no first-window visual resources exist yet
        _release.Stop();
        _release.Interval = Hub.I.Settings.LowMemory ? ReleaseFirst : ReleaseNormal;
        _release.Start();
        _hiddenSinceTick ??= Environment.TickCount64;
        if (!_deepRelease.IsEnabled)
        {
            _deepRelease.Interval = TimeSpan.FromMilliseconds(VisualLifetime.HiddenIdleMs);
            _deepRelease.Start();
        }
    }

    private void ReleaseDeepHiddenVisuals()
    {
        _deepRelease.Stop();
        if (Shown || _startupVisuals.Pending) return;
        var busy = !IsEnabled || _inTick || _refreshing || _popupOpen || _tour is not null ||
            _potioOverlay is not null || _birthday is not null || _halloween is not null || _reveal is not null ||
            OwnedWindows.OfType<Window>().Any(w => w.IsVisible) ||
            Application.Current.Windows.OfType<ConfirmWindow>().Any(w => w.IsVisible) ||
            System.Windows.Input.Mouse.Captured is not null;
        var hiddenMs = Environment.TickCount64 - (_hiddenSinceTick ?? Environment.TickCount64);
        if (!VisualLifetime.CanReleaseHidden(Shown, busy, hiddenMs))
        {
            _deepRelease.Interval = TimeSpan.FromSeconds(30);
            _deepRelease.Start();
            return;
        }
        // Audited roots can now release even their fixed cards and templates. All other
        // pages retain the instance, drafts and scene poster.
        var pendingRoot = HibernateAuditedRoots();
        if (pendingRoot)
        {
            _deepRelease.Interval = TimeSpan.FromSeconds(30);
            _deepRelease.Start();
        }
        // Keep the page instance, drafts and scene poster. An audited active report/gallery
        // can drop just its derived chart/list/particle visuals after saving its exact route
        // and offset. The window's existing visible refresh reconstructs them.
        if (_current is { } shownPage && ReferenceEquals(Host.Content, shownPage))
        {
            var route = DisplayedRoute();
            var offset = Scroller.VerticalOffset;
            var stateKey = shownPage.ProjectionStateKey;
            if (PageBase.SafeReleaseProjection(shownPage, hidden: true)) _hiddenProjectionScroll = (route, shownPage, stateKey, offset);
        }
        Motion.ReleaseHiddenRises(this);
        _scene?.ReleaseHiddenVideo();
        foreach (var page in _built.Values.OfType<RewardsPage>())
            page.TrimVisualViews(Environment.TickCount64, true, ReferenceEquals(page, _current) ? Scroller.VerticalOffset : null);
        DashboardArt.TrimInactive(includeHiddenWindow: true);
        ThemeScene.TrimArtworkCache();
        BoofiArt.Trim();
        ShadowBake.TrimInactive();
        Log.Diagnostic("long-hidden decorative resources released");
        ScheduleResourceSample("deep-hidden");
    }

    private bool HibernateAuditedRoots()
    {
        // A navigation transition may still be pending: never detach the wrong page.
        if (_current is not null && !ReferenceEquals(Host.Content, _current)) return true;
        var pending = false;
        foreach (var (key, page) in _built.ToArray())
        {
            var active = ReferenceEquals(page, _current);
            object? snapshot = page switch
            {
                HomePage home => home.CaptureViewState(),
                GameLogPage log => log.CaptureViewState(),
                NetworkPage net => net.CaptureViewState(),
                RewardsPage rewards => rewards.CaptureViewState(),
                _ => null,
            };
            if (!VisualLifetime.CanHibernateRoot(key, !Shown, false, snapshot is not null,
                    active, page.IsLoaded || page.IsVisible))
            {
                // Network drafts/diagnostics intentionally retain the root until next
                // session/hide. Do not wake the timer every 30 s just for those editors.
                if (key is "home" or "playtime" || page is RewardsPage { ViewBusy: true }) pending = true;
                continue;
            }
            if (active)
            {
                _sleepingMainRoute = DisplayedRoute();
                var offset = Scroller.VerticalOffset;
                if (page is RewardsPage reward && reward.HiddenActiveScroll is { } rewardOffset)
                    offset = rewardOffset;
                else if (_hiddenProjectionScroll is { } saved && saved.Route == _sleepingMainRoute &&
                    ReferenceEquals(saved.Page, page) && Equals(saved.StateKey, page.ProjectionStateKey))
                    offset = saved.Offset;
                _routeOffsets[_sleepingMainRoute] = offset;
                // Clear the header accessory as well as the visual host: both own controls.
                Motion.ReleaseHiddenRises(this);
                _sleepingMainKey = key;
                _current = null;
                Host.Content = null;
                HeaderExtra.Content = null;
                _hiddenProjectionScroll = null;
                _navTicket++;
            }
            if (page is RewardsPage releasedRewards) releasedRewards.DetachRootVisualResources();
            _rootSnapshots[key] = snapshot!;
            _built.Remove(key);
            _leftAt.Remove(key);
            Log.Diagnostic($"root visual hibernated: {key}");
        }
        return pending;
    }

    private void WakeAuditedRoot()
    {
        if (_sleepingMainKey is not { } key) return;
        _sleepingMainKey = null;
        _sleepingMainRoute = null;
        if (Hub.I.TabOff(key)) { Navigate("home"); return; }
        // Reattach without recording a repeat page visit or triggering page navigation animations.
        var page = Page(key);
        _current = page;
        UpdateHeader();
        PageStack.MaxWidth = page switch { HomePage => double.PositiveInfinity, RewardsPage => 1460, _ => 1640 };
        Host.Content = page;
        if (page is HomePage home) home.WindowVisibilityChanged(Shown);
        Scroller.ScrollToTop();
        RestoreRouteScroll();
        PageBase.SafeSecond(page);
        _life?.PageChanged();
        ScheduleResourceSample("root-wake");
    }

    /// <summary>Every screen worth a screenshot, including the tabs inside «کنترل سیستم».</summary>
    public IEnumerable<string> CaptureKeys =>
        ["home", .. SystemPage.TabKeys.Select(t => $"system:{t}"), .. NetworkPage.TabKeys.Select(t => $"ping:{t}"), "gaming", "playtime", "playtime:eldenring", "weather", "dns", "download", "rgb", "comfort", "rewards", "tasks", .. TasksPage.TabKeys.Select(t => $"tasks:{t}"), "files", .. FilesPage.TabKeys.Select(t => $"files:{t}"), "health", .. HealthPage.TabKeys.Select(t => $"health:{t}"), .. DiagnosticsPage.TabKeys.Select(t => $"health:diagnostics:{t}"), "profiles", .. ProfilesPage.TabKeys.Select(t => $"profiles:{t}"), "mic", "support", "donate", "update", "settings", "kit"];

    public FrameworkElement CaptureRoot => Root;

    /// <summary>The name of the page that is open, for the stall log.</summary>
    public string CurrentPage => _current?.GetType().Name ?? "";
    internal PageBase? CurrentPageObject => _current;

    private FrameworkElement? FirstBlock =>
        Host.Content is ContentControl { Content: Panel panel } ? panel.Children.OfType<FrameworkElement>().FirstOrDefault() : Host.Content as FrameworkElement;

    /// <summary>Test aid: how visible the first block of the current page is (0 to 1).</summary>
    public double FirstBlockOpacity() => FirstBlock?.Opacity ?? -1;

    public bool FirstBlockHasTransform() => FirstBlock?.RenderTransform is { } t && t != System.Windows.Media.Transform.Identity;

    /// <summary>Test aid (--motion-audit): opacity of the whole page stack (the exit animation fades it) and of every top-level block of the open page.</summary>
    public double PageStackOpacity => PageStack.Opacity;
    public List<FrameworkElement> PageBlocks() => Host.Content is ContentControl { Content: Panel panel } ? panel.Children.OfType<FrameworkElement>().Where(c => c.Visibility == Visibility.Visible).ToList() : [];
    public FrameworkElement PageHost => Host;
    public FrameworkElement ShellHeader => HeaderGrid;
    public FrameworkElement ShellToast => Toast;
    public FrameworkElement ShellNav => NavPanel;

    public MainWindow() : this(false) { }

    internal MainWindow(bool deferVisuals)
    {
        _startupVisuals = new StartupVisuals(deferVisuals);
        InitializeComponent();
        _standardPageWidth = PageStack.MaxWidth;
        Scroller.ScrollChanged += (_, change) =>
        {
            if (change.ViewportHeightChange != 0) FitDonationPage();
        };
        HeaderGrid.SizeChanged += (_, change) =>
        {
            if (change.HeightChanged) FitDonationPage();
        };
        FlowDirection = Ui.Flow;
        if (Application.Current is { } app)
        {
            // the night-dim cover is a window too and opens before this one: WPF would keep it as the "main window"
            if (app.MainWindow is { } first && !ReferenceEquals(first, this)) Log.Diagnostic("main window: " + first.GetType().Name + " \"" + first.Title + "\" opened first; this window takes its place");
            MainWindowClaim.Adopt(app, this);
        }
        if (!_startupVisuals.Pending) InitAssistantDock();
        _pages = new Dictionary<string, (RadioButton, Func<PageBase>)>
        {
            ["home"] = (NavHome, () => new HomePage()),
            ["system"] = (NavSystem, () => new SystemPage()),
            ["comfort"] = (NavComfort, () => new ComfortPage()),
            ["profiles"] = (NavProfiles, () => new ProfilesPage()),
            ["gaming"] = (NavGaming, () => new OverlayPage()),
            ["playtime"] = (NavPlaytime, () => new GameLogPage()),
            ["ping"] = (NavPing, () => new NetworkPage()),
            ["dns"] = (NavDns, () => new DnsPage()),
            ["download"] = (NavDownload, () => new DownloadsPage()),
            ["rgb"] = (NavRgb, () => new RgbPage()),
            ["files"] = (NavFiles, () => new FilesPage()),
            ["health"] = (NavHealth, () => new HealthPage()),
            ["tasks"] = (NavTasks, () => new TasksPage()),
            ["rewards"] = (NavRewards, () => new RewardsPage()),
            ["mic"] = (NavMic, () => new MicrophonePage()),
            ["weather"] = (NavWeather, () => new WeatherPage()),
            ["support"] = (NavSupport, () => new SupportPage()),
            ["donate"] = (NavDonate, () => new DonatePage()),
            ["update"] = (NavUpdate, () => new UpdatePage()),
            ["settings"] = (NavSettings, () => new SettingsPage()),
            ["kit"] = (NavKit, () => new KitPage()),
        };

        BuildFeatureNavigation();
        RewardsEngine.PageCount = _pages.Count - 1; // every page but the hidden design kit
        var hub = Hub.I;
        DryRunPill.Visibility = hub.DryRun ? Visibility.Visible : Visibility.Collapsed;
        // Nobody sees a hidden window, so it is not redrawn every second; showing it again refreshes everything.
        hub.OpenPage += Navigate;
        hub.TabsChanged += ApplyTabs;
        ApplyTabs();
        hub.Changed += OnHubChanged;
        hub.Tick += s => { if (!Shown || _inTick) return; _inTick = true; var t0 = System.Diagnostics.Stopwatch.GetTimestamp(); try { StackGauge.Sample("hub.tick"); PageBase.SafeTick(_current, s); UpdateSide(s); } finally { _inTick = false; PageTiming.Record("hub.tick (page + side)", System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds); } };
        hub.Second += () =>
        {
            if (!Shown) return;
            RefreshUpdateOffer();
            CheckRenderHealth();
            PageBase.SafeSecond(_current);
            UpdateSide();
            if (++_trimTick % 30 == 0) TrimPages();
        };
        Activated += (_, _) => OnRenderActivated();
        Closed += (_, _) => _renderRetry?.Stop();
        hub.BirthdayChanged += OnBirthdayChanged;
        hub.BirthdayGreet += () => ShowBirthdayGreeting();
        hub.HalloweenGreet += () => Dispatcher.BeginInvoke(() => ShowHalloween());
        UpdateBirthdayDecor();
        UpdateScene();
        InitTour();
        InitPotioPromo();
        IsVisibleChanged += (_, _) => OnShownChanged();
        StateChanged += (_, _) => OnShownChanged();
        _release.Tick += (_, _) =>
        {
            _release.Stop();
            if (Shown) return;
            TrimPages(); // audited pages only: never discard an editor or pending operation
            // Eliminate references to obsolete decoded images. Let ordinary GC reclaim these
            // rather than forcing stop-the-world collection or trimming hot game/overlay pages.
            ThemeScene.TrimArtworkCache();
            DashboardArt.Trim();
            BoofiArt.Trim();
        };
        _deepRelease.Tick += (_, _) => ReleaseDeepHiddenVisuals();
        _resourceSample.Tick += (_, _) => { _resourceSample.Stop(); CaptureResourceSample(_samplePhase); };
        Closed += (_, _) => { _deepRelease.Stop(); _release.Stop(); _resourceSample.Stop(); StopDrawingProbes(); };
        QueueHiddenRelease(); // can start hidden in the tray

        var version = Updater.Current;
        var shown = version.Revision > 0 ? version.ToString(4) : version.Build == 0 ? version.ToString(2) : version.ToString(3);
        VersionText.Text = L.T($"ساخته‌ی PitPot Studio · نسخه‌ی {Fa.Digits(shown).Replace('.', '٫')}", $"Made by PitPot Studio · v{shown}");
#if SHABPA_PRIVATE_NORMAL
        VersionText.Text += L.T(" · آزمایشی", " · Experimental");
        Title += L.T(" · آزمایشی", " · Experimental");
#endif
        if (PrivateQa.Enabled) { VersionText.Text += L.T(" · آزمایشی", " · Private QA"); Title += L.T(" · آزمایشی خصوصی", " · Private QA"); }

        RestorePlacement();
        PreviewKeyDown += OnShortcut;
        PreviewMouseDown += OnBackMouse;
        _toastTimer.Tick += (_, _) => HideToast();

        LangText.Text = L.En ? "فارسی" : "English";
        ThemeButton.Tag = Ui.Theme.Light ? "sun" : "moon";
        StateChanged += (_, _) => Root.Margin = WindowState == WindowState.Maximized ? SystemParameters.WindowResizeBorderThickness : new Thickness(0);
        NavPanel.SizeChanged += (_, _) => PlacePill(false);
        if (!_startupVisuals.Pending)
        {
            Navigate("home");
            UpdateSide();
        }
        Loaded += (_, _) =>
        {
            PlacePill(false);
            Motion.Stagger(NavPanel.Children.Cast<UIElement>());
        };
    }

    // At login keep the shell and service/IPC hooks alive, but do not create
    // Home, artwork, the in-window owl or scene until the first real Show.
    internal void PrepareFirstShow()
    {
        if (_startupVisuals.TakeRoute() is not { } route) return;
        InitAssistantDock();
        UpdateBirthdayDecor();
        UpdateScene();
        if (Hub.I.TabOff(route.Split(':')[0])) route = "home";
        Navigate(route);
        UpdateSide();
    }

    // ---- window placement: it opens where it was left -----------------------------------------

    private void RestorePlacement()
    {
        var parts = Hub.I.Settings.WindowPlacement.Split(',');
        if (parts.Length != 5 || !double.TryParse(parts[0], System.Globalization.CultureInfo.InvariantCulture, out var left)
            || !double.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out var top)
            || !double.TryParse(parts[2], System.Globalization.CultureInfo.InvariantCulture, out var width)
            || !double.TryParse(parts[3], System.Globalization.CultureInfo.InvariantCulture, out var height)) return;
        // Only if it still fits on the screens there are now (a monitor may have been unplugged).
        var area = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        var title = new Rect(left + 40, top, Math.Max(10, width - 80), 30);
        if (!area.IntersectsWith(title) || width < MinWidth || height < MinHeight) return;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = left;
        Top = top;
        Width = width;
        Height = height;
        if (parts[4] == "1") WindowState = WindowState.Maximized;
    }

    public void SavePlacement()
    {
        var b = WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
        if (b.IsEmpty || double.IsNaN(b.Left)) return;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        Hub.I.Settings.WindowPlacement = string.Join(',', b.Left.ToString("0", inv), b.Top.ToString("0", inv), b.Width.ToString("0", inv), b.Height.ToString("0", inv),
            WindowState == WindowState.Maximized ? "1" : "0");
        Hub.I.Store.Save();
    }

    // ---- keyboard: Ctrl+1…9 opens the sections in order, Ctrl+, the settings ----------------------

    private void OnShortcut(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (_potioOverlay is not null)
        {
            if (e.Key == System.Windows.Input.Key.Escape) { ClosePotioPromo(); e.Handled = true; }
            return; // leave Tab/Enter/copy to the focused control within the modal
        }
        if (e.Handled || TryBackKey(e)) return;
        // hidden: Ctrl+Shift+K opens the design kit
        if (e.Key == System.Windows.Input.Key.K && System.Windows.Input.Keyboard.Modifiers == (System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift))
        {
            Navigate("kit");
            e.Handled = true;
            return;
        }
        if (System.Windows.Input.Keyboard.Modifiers != System.Windows.Input.ModifierKeys.Control) return;
        string? key = e.Key switch
        {
            >= System.Windows.Input.Key.D1 and <= System.Windows.Input.Key.D9 => ShownKeys().ElementAtOrDefault(e.Key - System.Windows.Input.Key.D1),
            >= System.Windows.Input.Key.NumPad1 and <= System.Windows.Input.Key.NumPad9 => ShownKeys().ElementAtOrDefault(e.Key - System.Windows.Input.Key.NumPad1),
            System.Windows.Input.Key.OemComma => "settings",
            _ => null,
        };
        if (key is null) return;
        TraceShortcut();
        Navigate(key);
        e.Handled = true;
    }

    // ---- in-app notices ----------------------------------------------------------------------------

    private readonly System.Windows.Threading.DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(5) };

    /// <summary>True when the notice was shown here (the window is open); otherwise the caller uses the tray.</summary>
    public bool ShowToast(string title, string text)
    {
        if (!Shown) return false;
        ToastTitle.Text = title;
        ToastText.Text = text;
        ToastText.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        InputLayer.Show(Toast);
        UiSound.Play(UiSound.Kind.Notice);
        _toastTimer.Stop();
        _toastTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(3 + text.Length / 25.0, 4, 9)); // longer texts stay longer
        _toastTimer.Start();
        ToastMove.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, null);
        ToastMove.Y = 0;
        ToastScale.ScaleX = ToastScale.ScaleY = 1;
        Toast.RenderTransformOrigin = new Point(0.5, 1);
        Toast.BeginAnimation(OpacityProperty, null);
        Toast.Opacity = 1;
        ToastTick.Replay(180); // the tick draws left to right after the pill has sprung in (finished tick when motion is off)
        if (Motion.Enabled)
        {
            var stop = System.Windows.Media.Animation.FillBehavior.Stop;
            Toast.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)) { FillBehavior = stop });
            ToastMove.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, new System.Windows.Media.Animation.DoubleAnimation(30, 0, TimeSpan.FromMilliseconds(600)) { EasingFunction = SpringEase.I, FillBehavior = stop });
            ToastScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, new System.Windows.Media.Animation.DoubleAnimation(0.9, 1, TimeSpan.FromMilliseconds(600)) { EasingFunction = SpringEase.I, FillBehavior = stop });
            ToastScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, new System.Windows.Media.Animation.DoubleAnimation(0.9, 1, TimeSpan.FromMilliseconds(600)) { EasingFunction = SpringEase.I, FillBehavior = stop });
        }
        return true;
    }

    private void HideToast()
    {
        _toastTimer.Stop();
        if (!InputLayer.BeginClose(Toast)) return;
        if (!Motion.Enabled)
        {
            Toast.Visibility = Visibility.Collapsed;
            return;
        }
        var fade = new System.Windows.Media.Animation.DoubleAnimation(0, TimeSpan.FromMilliseconds(200));
        fade.Completed += (_, _) =>
        {
            if (_toastTimer.IsEnabled) return;
            Toast.BeginAnimation(OpacityProperty, null);
            Toast.Opacity = 1;
            Toast.Visibility = Visibility.Collapsed;
        };
        Toast.BeginAnimation(OpacityProperty, fade);
        ToastMove.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 14, TimeSpan.FromMilliseconds(200)));
    }

    private void OnToastClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (!Toast.IsHitTestVisible) return;
        HideToast();
        Hub.I.OpenNoticeTarget();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        InitPrintScreenFallback();
        Ui.Chrome(this);
        // the window frame is rebuilt once the custom title bar takes over: ask for the rounded corners again when the window is up (Windows 11)
        Loaded += (_, _) => { if (Ui.RoundedCornersSupported()) Ui.Chrome(this); };
        ApplyIcon();
        DpiChanged += (_, _) => ApplyIcon();
    }

    /// <summary>The title-bar icon. WPF would stretch the first (16 px) frame of the .ico on a scaled screen and look
    /// pixelated, so the frame that matches 16 DIP at this screen's scaling is picked by hand.</summary>
    private void ApplyIcon()
    {
        try
        {
            var wanted = (int)Math.Round(16 * System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleX);
            var decoder = System.Windows.Media.Imaging.BitmapDecoder.Create(new Uri("pack://application:,,,/Assets/shabpa.ico"),
                System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
            Icon = decoder.Frames.OrderBy(f => f.PixelWidth < wanted ? int.MaxValue - f.PixelWidth : f.PixelWidth - wanted).First();
        }
        catch
        {
            // keep the icon from the XAML
        }
    }

    // A page's Refresh can pump messages (a slow call kept responsive) or change the hub itself; the change that arrives meanwhile
    // must not start a second Refresh on top of the first. It is remembered and done once after the first returns.
    private bool _refreshing, _refreshAgain, _inTick;

    private void OnHubChanged()
    {
        if (!Shown) return;
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(OnHubChanged); return; }
        if (_refreshing) { _refreshAgain = true; return; }
        _refreshing = true;
        try
        {
            for (var round = 0; round < 3; round++)
            {
                _refreshAgain = false;
                StackGauge.Sample("hub.changed");
                PageBase.SafeRefresh(_current);
                UpdateSide();
                if (!_refreshAgain) break;
            }
        }
        finally
        {
            _refreshing = false;
        }
    }

    private bool Shown => IsVisible && WindowState != WindowState.Minimized;
    private DateTime? _hiddenAt;
    private TimeSpan? _lastShownAfter;
    private Action? _stopNavigationDrawingProbe, _stopShowDrawingProbe;

    private void StopDrawingProbes()
    {
        var nav = _stopNavigationDrawingProbe; _stopNavigationDrawingProbe = null; nav?.Invoke();
        var show = _stopShowDrawingProbe; _stopShowDrawingProbe = null; show?.Invoke();
    }

    private void OnShownChanged()
    {
        Hub.I.WindowShown = Shown;
        Hub.I.Telemetry.SetWindowShown(Shown);
        if (!Shown) { Motion.ReleaseHiddenRises(this); FinishDrawerTransitions(); SettleDisclosureArrows(); StopDrawingProbes(); }
        if (_current is GameLogPage log) log.WindowVisibilityChanged(Shown);
        if (_current is HomePage home) home.WindowVisibilityChanged(Shown);
        if (!Shown) _hiddenAt ??= DateTime.UtcNow;
        else if (_hiddenAt is { } hiddenAt)
        {
            _hiddenAt = null;
            _lastShownAfter = DateTime.UtcNow - hiddenAt;
            // a window that comes back after a long time away: what a later "it does not react" report needs to know
            if (Motion.Enabled && DateTime.UtcNow - hiddenAt > TimeSpan.FromMinutes(5))
            {
                _stopShowDrawingProbe?.Invoke();
                var shownFrames = 0;
                EventHandler countShown = (_, _) => shownFrames++;
                System.Windows.Media.CompositionTarget.Rendering += countShown;
                var shownCheck = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                void StopShow() { shownCheck.Stop(); System.Windows.Media.CompositionTarget.Rendering -= countShown; }
                _stopShowDrawingProbe = StopShow;
                shownCheck.Tick += (_, _) =>
                {
                    StopShow();
                    if (_stopShowDrawingProbe != StopShow) return;
                    _stopShowDrawingProbe = null;
                    if (!Shown) return;
                    Log.Diagnostic($"drawing after {(int)(DateTime.UtcNow - hiddenAt).TotalMinutes} min hidden: {shownFrames} frames in the first 3 s (theme {Hub.I.Settings.Theme})");
                };
                shownCheck.Start();
            }
            if (DateTime.UtcNow - hiddenAt > TimeSpan.FromMinutes(5))
                Log.Diagnostic($"window shown after {(int)(DateTime.UtcNow - hiddenAt).TotalMinutes} min hidden: enabled={IsEnabled} owned-windows={OwnedWindows.Count} mouse-captured={System.Windows.Input.Mouse.Captured?.GetType().Name ?? "none"} page={_current?.GetType().Name ?? "?"} render-tier={System.Windows.Media.RenderCapability.Tier >> 16}");
        }
        if (Shown)
        {
            _release.Stop();
            _deepRelease.Stop();
            _hiddenSinceTick = null;
            PrepareFirstShow(); // direct Show() callers also materialize the initial visuals
            WakeAuditedRoot();
            PageBase.SafeRefresh(_current);
            PageBase.SafeTick(_current, Hub.I.Snapshot);
            if (_hiddenProjectionScroll is { } saved)
            {
                _hiddenProjectionScroll = null;
                // Do not restore an old report's offset if a different route was opened while hidden.
                if (DisplayedRoute() == saved.Route && ReferenceEquals(Host.Content, saved.Page) &&
                    Equals(saved.Page.ProjectionStateKey, saved.StateKey))
                {
                    _routeOffsets[saved.Route] = saved.Offset;
                    RestoreRouteScroll();
                }
            }
            UpdateSide();
        }
        else QueueHiddenRelease();
        ScheduleResourceSample(Shown ? "show" : "hide");
    }

    private static readonly HashSet<string> KeepBuilt = ["mic", "gaming", "settings", "weather", "ping", "dns", "download"];

    private int _trimTick;
    private readonly Dictionary<string, DateTime> _leftAt = [];

    /// <summary>Trim only audited stateless inactive pages and detached decoration; keep forms and ongoing operations.</summary>
    private void TrimPages()
    {
        var now = DateTime.UtcNow;
        var tick = Environment.TickCount64;
        // Stateful pages retain their controls/drafts. Audited read-only charts and lists
        // may drop derived visuals, but no whole page with editor/operation state is discarded.
        var trimmed = false;
        foreach (var (key, page) in _built.ToList())
        {
            if (page is TabsPage tabs) trimmed |= tabs.TrimInactiveTabs(tick);
            if (page is RewardsPage rewards) trimmed |= rewards.TrimVisualViews(tick, false, null);
            if (ReferenceEquals(page, _current) || page.IsLoaded || page.IsVisible) continue;
            if (!_leftAt.TryGetValue(key, out var at) || (now - at).TotalMilliseconds < VisualLifetime.TabIdleMs) continue;
            trimmed |= PageBase.SafeReleaseProjection(page, hidden: false);
            if (!VisualLifetime.CanDiscardMainPage(key)) continue;
            _built.Remove(key);
            _leftAt.Remove(key);
        }
        DashboardArt.TrimInactive(includeHiddenWindow: false);
        if (trimmed) ScheduleResourceSample("trim-detached");
    }

    internal void OpenFeatureGuide(bool modules=false) => new FeatureGuideWindow(this,Hub.I,modules).ShowDialog();

    /// <summary>The page keys in the order of the list, without the tabs switched off (Ctrl+1 is the first tab that is there).</summary>
    internal IEnumerable<string> ShownKeys() => FeatureNavigationState.EnabledKeys(Hub.I.TabOff);

    /// <summary>The tabs switched off in Settings leave the list (and their pages are let go); a heading with nothing under it goes too. If the open page was switched off, Home opens.</summary>
    private void ApplyTabs()
    {
        var hub = Hub.I;
        foreach (var (key, _, _) in OptionalTabs.All)
        {
            if (!_pages.TryGetValue(key, out var entry)) continue;
            var off = hub.TabOff(key);
            if (off && key != _sleepingMainKey) _rootSnapshots.Remove(key);
            if (off && _built.TryGetValue(key, out var built))
            {
                if (built is WeatherPage weather) weather.DisableModule();
                if (!ReferenceEquals(built, _current)) { _built.Remove(key); _leftAt.Remove(key); }
            }
        }
        RewardsEngine.PageCount = _pages.Keys.Count(k => k != "kit" && !hub.TabOff(k));        // «open N different parts» counts the parts that are there
        RefreshFeatureNavigation();
        if (_current is not null && _built.FirstOrDefault(kv => ReferenceEquals(kv.Value, _current)).Key is { } openKey && hub.TabOff(openKey))
        {
            Navigate("home");
            if (openKey == "weather") { _built.Remove(openKey); _leftAt.Remove(openKey); }
        }
    }

    private PageBase Page(string key)
    {
        if (_built.TryGetValue(key, out var page)) return page;
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        page = _rootSnapshots.TryGetValue(key, out var state) ? state switch
        {
            HomePage.ViewState home => new HomePage(home),
            GameLogPage.ViewState log => new GameLogPage(log),
            NetworkPage.ViewState net => new NetworkPage(net),
            RewardsPage.ViewState rewards => new RewardsPage(rewards),
            _ => _pages[key].make(),
        } : _pages[key].make();
        _rootSnapshots.Remove(key);
        PageTiming.Record("build:" + page.GetType().Name, System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        page.HeaderChanged += () => { if (ReferenceEquals(page, _current)) UpdateHeader(); };
        _built[key] = page;
        return page;
    }

    private string? _offeredVersion;
    private string? _reviewedVersion;
    private void RefreshUpdateOffer()
    {
        var hub = Hub.I;
        var version = hub.Updater.Available?.Version.ToString();
        bool show = !hub.Demo && _current is not UpdatePage &&
            Updater.ShouldOffer(hub.Settings, hub.Updater.State, version, _reviewedVersion);
        if (show && _offeredVersion != version)
            UpdateOfferText.Text = L.T($"نسخهٔ {Fa.Digits(version!)} شب‌پا آمادهٔ نصب است.", $"Shabpa {version} is available.");
        _offeredVersion = show ? version : null;
        UpdateOffer.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ReviewOfferedUpdate(object sender, RoutedEventArgs e)
    {
        _reviewedVersion = _offeredVersion;
        Navigate("update");
        UpdateOffer.Visibility = Visibility.Collapsed;
    }

    private void DismissOfferedUpdate(object sender, RoutedEventArgs e)
    {
        if (_offeredVersion is null) return;
        Hub.I.Settings.DismissedUpdateOffer = _offeredVersion;
        Hub.I.Store.Save();
        RefreshUpdateOffer();
    }

    public void Navigate(string key)
    {
        var parts = key.Split(':');
        if (!_pages.TryGetValue(parts[0], out var entry)) return;
        if (Hub.I.TabOff(parts[0])) return;                    // switched off in Settings
        if (_startupVisuals.QueueIfPending(key)) return; // preserve the full route until the first Show
        RevealFeatureNavigation(parts[0]);
        var page = Page(parts[0]);
        _routeNavigationDepth++;
        try
        {
            if (parts.Length > 1 && page is TabsPage tabs) tabs.SelectPath(parts.Skip(1));
            if (parts.Length > 1 && page is RewardsPage rewards) rewards.SelectRoute(parts[1]);
        }
        finally { _routeNavigationDepth--; }
        if (page is GameLogPage log) log.Open(parts.Length > 1 ? parts[1] : null);
        if (entry.nav.IsChecked != true)
        {
            entry.nav.IsChecked = true; // re-enters through OnNav
            return;
        }
        Show(parts[0], page);
    }

    private void OnNav(object sender, RoutedEventArgs e)
    {
        if (_pages is null || _startupVisuals.Pending) return;
        TraceInput("nav-handler");
        var key = _pages.First(p => ReferenceEquals(p.Value.nav, sender)).Key;
        if (Hub.I.TabOff(key)) return;
        if (PageUse.Record(Hub.I.State.PageVisits, key)) SaveSoon();
        Show(key, Page(key));
    }

    private int _navTicket;

    private void Show(string key, PageBase page)
    {
        // Only the latest navigation may own a render probe. In a series of rapid
        // clicks older 2-second Rendering subscriptions would keep drawing redundantly.
        _stopNavigationDrawingProbe?.Invoke();
        _stopNavigationDrawingProbe = null;
        _sleepingMainKey = null;
        _sleepingMainRoute = null;
        if (Host.Content is PageBase displayed && !ReferenceEquals(displayed, page)) RememberRouteScroll();
        var previous = _current;
        _current = page;
        if (previous is not null && !ReferenceEquals(previous, page) && _built.FirstOrDefault(kv => ReferenceEquals(kv.Value, previous)).Key is { } leftKey) _leftAt[leftKey] = DateTime.UtcNow;
        _leftAt.Remove(key);
        RefreshFeatureNavigation();
        Hub.I.Rewards.Visit(key);
        RunMarker.Note($"page {key}");
        _tour?.PageOpened(key);
        PlacePill(true);
        void Swap()
        {
            var swapStart = System.Diagnostics.Stopwatch.GetTimestamp();
            try { SwapNow(); }
            finally { PageTiming.Record("swap:" + page.GetType().Name, System.Diagnostics.Stopwatch.GetElapsedTime(swapStart).TotalMilliseconds); }
            // layout, rendering and the enter animation happen after the swap returns: the time until the window thread is idle again is what a person feels as "the tab is slow"
            Dispatcher.BeginInvoke(() => PageTiming.Record("settle:" + page.GetType().Name, System.Diagnostics.Stopwatch.GetElapsedTime(swapStart).TotalMilliseconds), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            // a tab click that should have shown the page: if two seconds later it is not what the window shows, that is written down (the window answered, the page did not appear)
            if (!Shown) return;
            var check = _navTicket;
            var frames = 0;
            var measureMotion = Motion.Enabled;
            EventHandler count = (_, _) => frames++;
            if (measureMotion) System.Windows.Media.CompositionTarget.Rendering += count;
            var checker = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            void StopNav() { checker.Stop(); if (measureMotion) System.Windows.Media.CompositionTarget.Rendering -= count; }
            _stopNavigationDrawingProbe = StopNav;
            checker.Tick += (_, _) =>
            {
                StopNav();
                if (_stopNavigationDrawingProbe != StopNav) return;
                _stopNavigationDrawingProbe = null;
                if (check != _navTicket || !Shown || !ReferenceEquals(_current, page)) return;
                if (measureMotion && Motion.Enabled && frames < 40)
                    Log.Diagnostic($"slow drawing after a page change: {frames} frames in 2 s (page {page.GetType().Name}, theme {Hub.I.Settings.Theme}, hidden {(_lastShownAfter is { } slow ? (int)slow.TotalMinutes + " min" : "?")} before)");
                if (measureMotion && frames == 0 && Motion.Enabled)
                    Log.Diagnostic($"no frame was drawn in 2 s after a page change (page={page.GetType().Name}, hidden for {(_lastShownAfter is { } m ? (int)m.TotalMinutes + " min" : "?")} before)");
                if (!ReferenceEquals(Host.Content, page) || !page.IsVisible || page.ActualHeight <= 0 || PageStack.Opacity < 0.5)
                    Log.Diagnostic($"page change did not settle: page={page.GetType().Name} in-host={ReferenceEquals(Host.Content, page)} visible={page.IsVisible} height={page.ActualHeight:0} stack-opacity={PageStack.Opacity:0.00} enabled={IsEnabled}");
            };
            checker.Start();
        }
        void SwapNow()
        {
            StackGauge.Sample("nav.swap");
            UpdateHeader();
            PageStack.MaxWidth = page switch
            {
                HomePage or DonatePage or WeatherPage => double.PositiveInfinity,
                SystemPage or ComfortPage or ProfilesPage or OverlayPage or GameLogPage or NetworkPage => 1640,
                DnsPage or DownloadsPage or RgbPage or FilesPage or HealthPage or TasksPage or RewardsPage
                    or MicrophonePage or SupportPage or UpdatePage or SettingsPage => 1460,
                _ => _standardPageWidth,
            };
            Host.Content = page;
            RecordActualRoute();
            TraceInput("host-set", true);
            FitDonationPage();
            Scroller.ScrollToTop();
            RestoreRouteScroll();
            PageBase.SafeRefresh(page);
            PageBase.SafeTick(page, Hub.I.Snapshot);
            PageBase.SafeSecond(page);
            Motion.Header(HeaderGrid);
            Motion.Enter(key, page, 1);
            _life?.PageChanged();
            MeasureTree();
            ScheduleResourceSample("page");
        }
        // the old page leaves in 170 ms, then the new one rises in (the page transition of the design)
        if (previous is null || ReferenceEquals(previous, page) || !Motion.RichEnabled || !IsLoaded || !IsVisible) { _navTicket++; Swap(); return; }
        var ticket = ++_navTicket;
        Motion.Leave(PageStack, () => { if (ticket == _navTicket) Swap(); });
    }

    private readonly System.Windows.Threading.DispatcherTimer _resourceSample = new(System.Windows.Threading.DispatcherPriority.Background)
        { Interval = TimeSpan.FromSeconds(2) };
    private string _samplePhase = "startup";
    internal double PreviewScrollOffset => Scroller.VerticalOffset;
    internal void RestorePreviewScroll(PageBase page, double offset, Func<bool> stillSelected)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (Shown && ReferenceEquals(Host.Content, page) && stillSelected()) Scroller.ScrollToVerticalOffset(offset);
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    internal void ScheduleResourceSample(string phase)
    {
        if (!VisualResourceTrace.Enabled) return;
        _samplePhase = phase;
        _resourceSample.Stop();
        _resourceSample.Start();
    }

    private string DisplayedRoute()
    {
        var page = Host.Content as PageBase;
        if (page is null && _sleepingMainRoute is { } sleepingRoute) return sleepingRoute;
        var key = _built.FirstOrDefault(p => ReferenceEquals(p.Value, page)).Key ?? _sleepingMainKey ?? "none";
        var suffix = page switch { TabsPage tabs => tabs.ResourceSubroute, RewardsPage rewards => rewards.ResourceSubroute, _ => "" };
        return suffix.Length == 0 ? key : key + ":" + suffix;
    }

    internal void RememberRouteScroll()
    {
        if (!Shown || _tour is not null || Host.Content is not PageBase) return;
        _routeOffsets[DisplayedRoute()] = Scroller.VerticalOffset;
    }

    internal void RestoreRouteScroll()
    {
        if (_tour is not null) return;
        var route = DisplayedRoute();
        if (!_routeOffsets.TryGetValue(route, out var offset)) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (Shown && _tour is null && DisplayedRoute() == route) Scroller.ScrollToVerticalOffset(offset);
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void CaptureResourceSample(string phase)
    {
        var key = DisplayedRoute();
        var nested = _built.Values.Sum(p => p switch { TabsPage tabs => tabs.MaterializedTabs, RewardsPage rewards => rewards.MaterializedVisualViews, _ => 0 });
        VisualResourceTrace.Sample(phase, key, _built.Count, nested, _built.Values.Sum(p => p.DerivedVisualSets));
    }

    private int _treeTicket;

    private void FitDonationPage()
    {
        if (Host.Content is DonatePage donate)
            donate.FitViewport(Math.Max(0, Scroller.ViewportHeight - PageStack.Margin.Top - PageStack.Margin.Bottom
                - HeaderGrid.ActualHeight - HeaderGrid.Margin.Top - HeaderGrid.Margin.Bottom));
    }

    /// <summary>After the page has settled in, measures the visual tree once and gives it to the run marker (the crash breadcrumb).
    /// Burst-proof: only the last switch of a quick series measures.</summary>
    internal void MeasureTree()
    {
        var ticket = ++_treeTicket;
        Dispatcher.BeginInvoke(() =>
        {
            if (ticket != _treeTicket) return;
            var r = VisualStats.Measure(Host);
            RunMarker.NoteTree(r.Depth, r.Count);
        }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    private string ActiveKey => _pages.FirstOrDefault(p => p.Value.nav.IsChecked == true).Key ?? "home";

    /// <summary>Moves the one sliding pill to the checked nav row (spring); instant when <paramref name="animate"/> is false.</summary>
    private void PlacePill(bool animate)
    {
        var active = _pages.Values.Select(p => p.nav).FirstOrDefault(n => n.IsChecked == true);
        if (ReferenceEquals(active, NavDonate))
        {
            Pill.Opacity = 0;
            return;
        }
        if (active is null || !active.IsLoaded || active.Visibility != Visibility.Visible || active.ActualHeight <= 0)
        {
            Pill.Opacity = 0;
            return;
        }
        // Each drawer child paints its own selected row above the recessed glass surface.
        // The separate original sliding pill remains for Home only.
        if (!ReferenceEquals(active, NavHome))
        {
            Pill.Opacity = 0;
            if (active.IsVisible && !_drawerApplyingMotion && _drawerMotionReleases.Count == 0) active.BringIntoView();
            return;
        }
        Pill.Margin = new Thickness(0, 1, 0, 0);
        var y = active.TransformToAncestor(NavHost).Transform(new Point(0, 0)).Y - active.Margin.Top;
        Pill.Opacity = 1;
        if (animate) Fx.Anim(PillMove, System.Windows.Media.TranslateTransform.YProperty, y, null, 600);
        else
        {
            PillMove.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, null);
            PillMove.Y = y;
        }
        active.BringIntoView();
    }

    public void OpenFirstPingEditor() => ((NetworkPage)Page("ping")).PageOf<PingPage>()?.OpenFirst();

    private void UpdateHeader()
    {
        PageTitle.TextWrapping = _current is HomePage ? TextWrapping.Wrap : TextWrapping.NoWrap;
        ColorEmoji.Fill(PageTitle, _current?.PageTitle ?? "");
        PageSub.Text = _current?.PageSubtitle ?? "";
        PageSub.Visibility = PageSub.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        HeaderExtra.Content = _current?.HeaderAccessory;
    }

    // ---- title bar, theme and language -----------------------------------------------------------

    private void OnMinimize(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);

    private void OnMaximize(object sender, RoutedEventArgs e)
    {
        TraceInput("size-handler");
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    /// <summary>Dark / light: switches live with the reveal growing out of this button (no restart).</summary>
    private void OnThemeClick(object sender, RoutedEventArgs e) => SwitchTheme(Ui.Theme.Light ? "night" : "white", ThemeButton);

    private void OnLangClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (!ConfirmWindow.AskAlways(L.T("تغییر زبان", "Change language"),
                L.T("زبان عوض می‌شه و برنامه یه لحظه بسته و دوباره باز می‌شه. چیزی از دست نمی‌ره.", "The language changes and the app restarts for a moment. Nothing is lost."),
                L.T("عوض کن", "Change"), L.T("بیخیال", "Cancel"))) return;
        Hub.I.Settings.Language = L.En ? "fa" : "en";
        Hub.I.Store.Save();
        if (Hub.I.Store.ReadOnly) return;
        (Application.Current as App)?.Restart(page: ActiveKey);
    }

    /// <summary>Scrolls one viewport down; false when already at the bottom. Used by the screenshot run.</summary>
    public bool ScrollPage()
    {
        UpdateLayout();
        if (Scroller.VerticalOffset >= Scroller.ScrollableHeight - 1) return false;
        Scroller.ScrollToVerticalOffset(Math.Min(Scroller.ScrollableHeight, Scroller.VerticalOffset + Scroller.ViewportHeight - 60));
        UpdateLayout();
        return true;
    }

    private void UpdateSide(SensorSnapshot? sample = null)
    {
        var s = sample ?? Hub.I.Snapshot;
        var power = Hub.I.PowerFor(s, Environment.TickCount64);
        var input = power?.Compact;
        var hint = power?.Estimated == true ? power.Description : input != null
            ? L.T("توان ورودی کل سیستم از کنتور ویندوز", "System input measured by the Windows power meter")
            : L.T("خوانش معتبر کنتور ورودی کل سیستم در دسترس نیست.", "No verified system input meter reading.");
        if (!Equals(SideWattRow.ToolTip, hint)) SideWattRow.ToolTip = hint;
        static void Set(System.Windows.Controls.TextBlock block, string text)
        {
            if (block.Text != text) block.Text = text;
        }
        Set(SideWatts, input ?? "—");
        SideWattRow.Visibility = Hub.I.Settings.ShowSideWatts ? Visibility.Visible : Visibility.Collapsed;
        Set(SideNext, Hub.I.NextText());
        // the game that is running, and for how long
        if (s.GameName.Length > 0 && s.GameSince is { } since)
        {
            SideGame.Visibility = Visibility.Visible;
            Set(SideGameName, s.GameName);
            Set(SideGameTime, "▶ " + GameRules.Elapsed(DateTime.Now - since));
        }
        else SideGame.Visibility = Visibility.Collapsed;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Closing the window keeps the app running in the tray; schedules and rules need it alive.
        var hub = Hub.I;
        e.Cancel = true;
        ResetPotioVisibility();
        TrayTrace.Hiding();
        DismissBoofi();
        SavePlacement();
        Hide();
        if (!hub.Settings.TrayNoticeShown)
        {
            hub.Settings.TrayNoticeShown = true;
            hub.Store.Save();
            hub.Notify(L.T("شب‌پا هنوز بیداره", "Shabpa is still running"),
                L.T("برنامه کنار ساعت ویندوز می‌مونه تا زمان‌بندی‌ها اجرا بشن. برای بستن کامل، روی آیکونش راست‌کلیک کن.",
                    "It stays next to the Windows clock so schedules keep working. Right-click its icon to exit completely."));
        }
        base.OnClosing(e);
    }
}
