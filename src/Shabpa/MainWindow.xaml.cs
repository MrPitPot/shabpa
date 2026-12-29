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

    /// <summary>In low-memory mode, free unused pages once after the window has stayed hidden.</summary>
    private readonly System.Windows.Threading.DispatcherTimer _release = new() { Interval = ReleaseFirst };
    private static readonly TimeSpan ReleaseFirst = TimeSpan.FromSeconds(8);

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

    public MainWindow()
    {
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
        InitAssistantDock();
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
            if (Shown || !hub.Settings.LowMemory) return;
            foreach (var key in _built.Keys.ToList())
                if (!ReferenceEquals(_built[key], _current) && !KeepBuilt.Contains(key))
                {
                    _built.Remove(key);
                    _leftAt.Remove(key);
                }
            // Eliminate references to obsolete decoded images. Let ordinary GC reclaim these
            // rather than forcing stop-the-world collection or trimming hot game/overlay pages.
            ThemeScene.TrimArtworkCache();
        };
        if (hub.Settings.LowMemory) _release.Start(); // can start hidden in the tray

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
        _toastTimer.Tick += (_, _) => HideToast();

        LangText.Text = L.En ? "فارسی" : "English";
        ThemeButton.Tag = Ui.Theme.Light ? "sun" : "moon";
        StateChanged += (_, _) => Root.Margin = WindowState == WindowState.Maximized ? SystemParameters.WindowResizeBorderThickness : new Thickness(0);
        NavPanel.SizeChanged += (_, _) => PlacePill(false);
        Navigate("home");
        UpdateSide();
        Loaded += (_, _) =>
        {
            PlacePill(false);
            Motion.Stagger(NavPanel.Children.Cast<UIElement>());
        };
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

    private void OnShownChanged()
    {
        Hub.I.WindowShown = Shown;
        if (!Shown) _hiddenAt ??= DateTime.UtcNow;
        else if (_hiddenAt is { } hiddenAt)
        {
            _hiddenAt = null;
            _lastShownAfter = DateTime.UtcNow - hiddenAt;
            // a window that comes back after a long time away: what a later "it does not react" report needs to know
            if (DateTime.UtcNow - hiddenAt > TimeSpan.FromMinutes(5))
            {
                var shownFrames = 0;
                EventHandler countShown = (_, _) => shownFrames++;
                System.Windows.Media.CompositionTarget.Rendering += countShown;
                var shownCheck = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                shownCheck.Tick += (_, _) =>
                {
                    shownCheck.Stop();
                    System.Windows.Media.CompositionTarget.Rendering -= countShown;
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
            PageBase.SafeRefresh(_current);
            PageBase.SafeTick(_current, Hub.I.Snapshot);
            UpdateSide();
        }
        else if (Hub.I.Settings.LowMemory) _release.Start();
    }

    private static readonly HashSet<string> KeepBuilt = ["mic", "gaming", "settings", "weather", "ping", "dns", "download"];

    private int _trimTick;
    private readonly Dictionary<string, DateTime> _leftAt = [];

    /// <summary>Drop inactive page references so the runtime can collect them. Keep the two most recent pages and pages with live operations.</summary>
    private void TrimPages()
    {
        var now = DateTime.UtcNow;
        var lowMemory = Hub.I.Settings.LowMemory;
        var recent = lowMemory ? null : _leftAt.OrderByDescending(x => x.Value).Take(2).Select(x => x.Key).ToHashSet();
        var grace = TimeSpan.FromSeconds(lowMemory ? 10 : 90);
        foreach (var (key, page) in _built.ToList())
        {
            if (ReferenceEquals(page, _current) || KeepBuilt.Contains(key) || recent?.Contains(key) == true) continue;
            if (_leftAt.TryGetValue(key, out var at) && now - at < grace) continue;
            _built.Remove(key);
            _leftAt.Remove(key);
        }
    }

    /// <summary>The page keys in the order of the list, without the tabs switched off (Ctrl+1 is the first tab that is there).</summary>
    internal IEnumerable<string> ShownKeys() => NavPanel.Children.OfType<RadioButton>()
        .Where(nav => nav.Visibility == Visibility.Visible)
        .Select(nav => _pages.First(p => ReferenceEquals(p.Value.nav, nav)).Key)
        .Where(key => !Hub.I.TabOff(key));

    /// <summary>The tabs switched off in Settings leave the list (and their pages are let go); a heading with nothing under it goes too. If the open page was switched off, Home opens.</summary>
    private void ApplyTabs()
    {
        var hub = Hub.I;
        foreach (var (key, _, _) in OptionalTabs.All)
        {
            if (!_pages.TryGetValue(key, out var entry)) continue;
            var off = hub.TabOff(key);
            entry.nav.Visibility = off ? Visibility.Collapsed : Visibility.Visible;
            if (off && _built.TryGetValue(key, out var built) && !ReferenceEquals(built, _current)) { _built.Remove(key); _leftAt.Remove(key); }
        }
        RewardsEngine.PageCount = _pages.Keys.Count(k => k != "kit" && !hub.TabOff(k));        // «open N different parts» counts the parts that are there
        // a group heading shows only while one of the tabs under it does
        TextBlock? heading = null;
        var any = false;
        void Settle() { if (heading is not null) heading.Visibility = any ? Visibility.Visible : Visibility.Collapsed; }
        foreach (var child in NavPanel.Children)
        {
            if (child is TextBlock t) { Settle(); heading = t; any = false; }
            else if (child is RadioButton r && r.Visibility == Visibility.Visible) any = true;
        }
        Settle();
        if (_current is not null && _built.FirstOrDefault(kv => ReferenceEquals(kv.Value, _current)).Key is { } openKey && hub.TabOff(openKey)) Navigate("home");
    }

    private PageBase Page(string key)
    {
        if (_built.TryGetValue(key, out var page)) return page;
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        page = _pages[key].make();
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
        var page = Page(parts[0]);
        if (parts.Length > 1 && page is TabsPage tabs) tabs.SelectPath(parts.Skip(1));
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
        if (_pages is null) return;
        TraceInput("nav-handler");
        var key = _pages.First(p => ReferenceEquals(p.Value.nav, sender)).Key;
        if (PageUse.Record(Hub.I.State.PageVisits, key)) SaveSoon();
        Show(key, Page(key));
    }

    private int _navTicket;

    private void Show(string key, PageBase page)
    {
        var previous = _current;
        _current = page;
        if (previous is not null && !ReferenceEquals(previous, page) && _built.FirstOrDefault(kv => ReferenceEquals(kv.Value, previous)).Key is { } leftKey) _leftAt[leftKey] = DateTime.UtcNow;
        _leftAt.Remove(key);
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
            var check = _navTicket;
            var frames = 0;
            EventHandler count = (_, _) => frames++;
            System.Windows.Media.CompositionTarget.Rendering += count;
            var checker = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            checker.Tick += (_, _) =>
            {
                checker.Stop();
                System.Windows.Media.CompositionTarget.Rendering -= count;
                if (check != _navTicket || !Shown || !ReferenceEquals(_current, page)) return;
                if (Motion.Enabled && frames < 40)
                    Log.Diagnostic($"slow drawing after a page change: {frames} frames in 2 s (page {page.GetType().Name}, theme {Hub.I.Settings.Theme}, hidden {(_lastShownAfter is { } slow ? (int)slow.TotalMinutes + " min" : "?")} before)");
                if (frames == 0 && Motion.Enabled)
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
            TraceInput("host-set", true);
            FitDonationPage();
            Scroller.ScrollToTop();
            PageBase.SafeRefresh(page);
            PageBase.SafeTick(page, Hub.I.Snapshot);
            PageBase.SafeSecond(page);
            Motion.Header(HeaderGrid);
            Motion.Enter(key, page, 1);
            _life?.PageChanged();
            MeasureTree();
        }
        // the old page leaves in 170 ms, then the new one rises in (the page transition of the design)
        if (previous is null || ReferenceEquals(previous, page) || !Motion.RichEnabled || !IsLoaded || !IsVisible) { _navTicket++; Swap(); return; }
        var ticket = ++_navTicket;
        Motion.Leave(PageStack, () => { if (ticket == _navTicket) Swap(); });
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

    private string ActiveKey => _pages.First(p => p.Value.nav.IsChecked == true).Key;

    /// <summary>Moves the one sliding pill to the checked nav row (spring); instant when <paramref name="animate"/> is false.</summary>
    private void PlacePill(bool animate)
    {
        var active = _pages.Values.Select(p => p.nav).FirstOrDefault(n => n.IsChecked == true);
        if (ReferenceEquals(active, NavDonate))
        {
            Pill.Opacity = 0;
            return;
        }
        if (active is null || !active.IsLoaded || active.ActualHeight <= 0) return;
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
