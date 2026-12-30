using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Shabpa.Core;
using Shabpa.Kit;

namespace Shabpa.Pages;

/// <summary>A sidebar entry whose tabs each hold one page (the same idea as «کنترل سیستم», built in code).</summary>
public abstract class TabsPage : PageBase
{
    // The tab strip is the design's segmented control: a track with one thumb that springs to the chosen tab.
    private readonly StackPanel _tabs = new() { Orientation = Orientation.Horizontal, FlowDirection = Ui.Flow };
    private readonly Grid _thumb = new() { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
    private readonly TranslateTransform _thumbMove = new();
    private readonly Grid _strip = new() { FlowDirection = FlowDirection.LeftToRight };
    private readonly ContentControl _host = new() { Focusable = false };
    private sealed class TabEntry(RadioButton tab, Type pageType, Func<PageBase> make, bool discardable)
    {
        internal RadioButton Tab { get; } = tab;
        internal Type PageType { get; } = pageType;
        internal LazyTab<PageBase> Lifetime { get; } = new(make, discardable);
        internal Action? HeaderHandler;
    }
    private readonly Dictionary<string, TabEntry> _entries = [];
    private TabEntry? _selected;
    private readonly string _group = "tabs" + Guid.NewGuid().ToString("N");
    private PageBase? _current;
    // When restoring an audited root directly onto a later tab, the earlier tab
    // need not be built just because it is registered first.
    protected string? InitialTabKey { get; set; }

    protected TabsPage()
    {
        _thumb.RenderTransform = _thumbMove;
        _thumb.Children.Add(Shadow.Themed(new Shadow { Radius = 9, Blur = 10, Spread = -4, OffsetY = 4, Layers = 4 }, "ShadowSoftC"));
        _thumb.Children.Add(new Border { CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1), Background = Res("Card2Fill"), BorderBrush = Res("CardRim") });
        _strip.Children.Add(_thumb);
        _strip.Children.Add(_tabs);
        var bar = new Border
        {
            Background = Res("Line"),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(4),
            Margin = new Thickness(0, 0, 0, 14),
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = _strip,
        };
        var stack = new StackPanel();
        stack.Children.Add(bar);
        stack.Children.Add(_host);
        Content = stack;
        _tabs.SizeChanged += (_, _) => PlaceThumb(false);
        Loaded += (_, _) => PlaceThumb(false);
        IsVisibleChanged += (_, e) => { if (e.NewValue is true) PlaceThumb(false); };
        // Whatever moved a tab or the page without a size change (language, font, a page re-attached, a monitor change),
        // the thumb is put back under the chosen tab as soon as no spring is running.
        // Only while the page is in the window: LayoutUpdated is a global event that keeps a subscriber alive, so a page that was
        // thrown away and rebuilt (low-memory mode) would otherwise stay in memory and keep healing a thumb nobody sees.
        Loaded += (_, _) => { LayoutUpdated -= OnLayoutUpdated; LayoutUpdated += OnLayoutUpdated; };
        Unloaded += (_, _) => LayoutUpdated -= OnLayoutUpdated;
    }

    private void OnLayoutUpdated(object? sender, EventArgs e) => Heal();

    private long _springUntil;

    private void Heal()
    {
        StackGauge.Sample("tabs.heal");
        if (Environment.TickCount64 < _springUntil || !IsVisible) return;
        var tab = CheckedTab;
        if (tab is null || !tab.IsLoaded || tab.ActualWidth <= 0 || !_strip.IsLoaded) return;
        var x = Fx.Slot(_tabs, tab).X;
        if (Math.Abs(_thumbMove.X - x) > 0.5 || Math.Abs(_thumb.Width - tab.ActualWidth) > 0.5 || Math.Abs(_thumb.Height - tab.ActualHeight) > 0.5) PlaceThumb(false);
    }

    private RadioButton? CheckedTab => _entries.Values.Select(e => e.Tab).FirstOrDefault(t => t.IsChecked == true);

    /// <summary>Puts the thumb behind the chosen tab (animated with the spring when asked and motion is on).</summary>
    private void PlaceThumb(bool animate)
    {
        var tab = CheckedTab;
        if (tab is null || !tab.IsLoaded || tab.ActualWidth <= 0 || !_strip.IsLoaded) return;
        var x = Fx.Slot(_tabs, tab).X;
        _thumb.Height = tab.ActualHeight;
        if (!animate || !Fx.Enabled || double.IsNaN(_thumb.Width))
        {
            _thumb.Width = tab.ActualWidth;
            _thumbMove.BeginAnimation(TranslateTransform.XProperty, null);
            _thumbMove.X = x;
            return;
        }
        _springUntil = Environment.TickCount64 + 700;
        var from = _thumb.Width;
        _thumb.Width = tab.ActualWidth;
        _thumb.BeginAnimation(FrameworkElement.WidthProperty, new DoubleAnimation(from, tab.ActualWidth, TimeSpan.FromMilliseconds(520)) { EasingFunction = SpringEase.I, FillBehavior = FillBehavior.Stop });
        Fx.Anim(_thumbMove, TranslateTransform.XProperty, x);
    }

    protected PageBase Current => _current ?? GetPage(_entries.Values.First());

    public override string PageSubtitle => Current.PageSubtitle;
    /// <summary>The open tab's header accessory (for example Health's "scan again") shows in the shell header.</summary>
    public override UIElement? HeaderAccessory => Current.HeaderAccessory;

    // Factory overload: non-selected subpages are not constructed at registration.
    protected void Add<T>(string key, string title, Func<T> make, string? icon = null, bool discardable = false) where T : PageBase =>
        AddCore(key, title, typeof(T), () => make(), icon, discardable);

    // Preserve callers supplying an already-built page (test/design helpers).
    protected void Add(string key, string title, PageBase page, string? icon = null) =>
        AddCore(key, title, page.GetType(), () => page, icon, false);

    private void AddCore(string key, string title, Type pageType, Func<PageBase> make, string? icon, bool discardable)
    {
        var content = new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center };
        var tab = new RadioButton { Style = St("SegTab"), GroupName = _group };
        if (icon is null)
        {
            tab.Content = content;
        }
        else
        {
            tab.Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children = { new Icon(icon, 14, null) { Margin = new Thickness(0, 0, 6, 0) }, content },
            };
            System.Windows.Automation.AutomationProperties.SetName(tab, title);
        }
        // the thumb springs first; the new tab's own work (Refresh may read the registry, list files...) follows in the next idle
        // slot so a click never waits for it, and clicks in quick succession only do the work of the last one
        var entry = new TabEntry(tab, pageType, make, discardable);
        _entries[key] = entry;
        tab.Checked += (_, _) => { PlaceThumb(true); Show(entry); };
        _tabs.Children.Add(tab);
        if (_current is null && (InitialTabKey is null || InitialTabKey == key))
        {
            tab.IsChecked = true; // only the first, genuinely selected page is built
            if (_current is null) Show(entry);
        }
    }

    private PageBase GetPage(TabEntry entry)
    {
        if (entry.Lifetime.Value is { } existing) return existing;
        var page = entry.Lifetime.Get(Environment.TickCount64);
        entry.HeaderHandler = () => { if (ReferenceEquals(page, _current)) RaiseHeaderChanged(); };
        page.HeaderChanged += entry.HeaderHandler;
        return page;
    }

    internal bool TrimInactiveTabs(long now)
    {
        var trimmed = false;
        foreach (var entry in _entries.Values)
        {
            if (entry.Lifetime.Value is TabsPage nested) trimmed |= nested.TrimInactiveTabs(now);
            if (entry.Lifetime.Value is not { } page) continue;
            // Active, loaded or stateful subpages (forms, operations, selections) are never evicted.
            var attached = ReferenceEquals(entry, _selected) || page.IsLoaded || page.IsVisible;
            if (entry.Lifetime.IsDetachedIdle(now, attached))
                trimmed |= SafeReleaseProjection(page, hidden: false);
            if (entry.Lifetime.TakeIdle(now, attached) is not { } released) continue;
            if (entry.HeaderHandler is { } handler) released.HeaderChanged -= handler;
            entry.HeaderHandler = null;
            trimmed = true;
        }
        return trimmed;
    }

    internal override bool ReleaseHiddenVisuals() => _current is { } page && SafeReleaseProjection(page, hidden: true);
    internal override object? ProjectionStateKey => _current?.ProjectionStateKey;

    internal override int DerivedVisualSets =>
        _entries.Values.Sum(e => e.Lifetime.Value?.DerivedVisualSets ?? 0);

    internal override bool ReleaseDetachedVisuals()
    {
        if (IsLoaded || IsVisible) return false;
        var released = false;
        // The containing root has already been detached for the idle interval; its selected
        // child is also detached. Keep tab objects (including draft editors), drop only audited views.
        foreach (var entry in _entries.Values)
            if (entry.Lifetime.Value is { } page && !page.IsLoaded && !page.IsVisible)
                released |= SafeReleaseProjection(page, hidden: false);
        return released;
    }

    /// <summary>Old tab keys that now live inside another tab (two tabs were merged into one page): the old key still opens the right place
    /// (commands, the tour, saved links).</summary>
    protected Dictionary<string, string> Aliases { get; } = [];

    public void Select(string key)
    {
        SelectPath([key]);
    }

    /// <summary>Preserves the original single-tab aliases and supports nested diagnostic links.
    /// An invalid suffix never switches to an unrelated page.</summary>
    internal void SelectPath(IEnumerable<string> path)
    {
        using var keys = path.GetEnumerator();
        if (!keys.MoveNext()) return;
        var key = keys.Current;
        if (Aliases.TryGetValue(key, out var now)) key = now;
        if (!_entries.TryGetValue(key, out var entry)) return;
        entry.Tab.IsChecked = true;
        if (GetPage(entry) is TabsPage nested)
        {
            var rest = new List<string>();
            while (keys.MoveNext()) rest.Add(keys.Current);
            nested.SelectPath(rest);
        }
    }

    /// <summary>The actual named tab button, independent of its position in the strip.</summary>
    internal FrameworkElement? TourTab(string key) =>
        _entries.TryGetValue(key, out var entry) ? entry.Tab : null;

    internal string? SelectedKey => _entries.FirstOrDefault(e => e.Value.Tab.IsChecked == true).Key;

    /// <summary>Test aid (<see cref="TabsProbe"/>): where the thumb is drawn and where the chosen tab sits, both in the strip's left-to-right space.</summary>
    internal (double thumbX, double thumbW, double tabX, double tabW, bool animatingX, bool animatingW) ProbeThumb()
    {
        var tab = CheckedTab;
        if (tab is null) return (0, 0, 0, 0, false, false);
        var thumbAt = _thumb.TransformToAncestor(_strip).Transform(new Point(0, 0)).X;
        // a mirrored (right-to-left) element has its origin at its right edge: take the left one of the two corners
        var map = tab.TransformToAncestor(_strip);
        var tabAt = Math.Min(map.Transform(new Point(0, 0)).X, map.Transform(new Point(tab.ActualWidth, 0)).X);
        return (thumbAt, _thumb.ActualWidth, tabAt, tab.ActualWidth,
            DependencyPropertyHelper.GetValueSource(_thumbMove, TranslateTransform.XProperty).IsAnimated,
            DependencyPropertyHelper.GetValueSource(_thumb, FrameworkElement.WidthProperty).IsAnimated);
    }

    internal string ProbeDump()
    {
        var sb = new System.Text.StringBuilder($"tabsW={_tabs.ActualWidth:0.#} stripW={_strip.ActualWidth:0.#} flow={_tabs.FlowDirection} thumbMoveX={_thumbMove.X:0.#};");
        foreach (var e in _entries)
            sb.Append($" [{e.Key} w={e.Value.Tab.ActualWidth:0.#} x={e.Value.Tab.TransformToAncestor(_strip).Transform(new Point(0, 0)).X:0.#} slot={Fx.Slot(_tabs, e.Value.Tab).X:0.#}]");
        return sb.ToString();
    }

    internal IReadOnlyList<string> Keys => [.. _entries.Keys];
    internal int MaterializedTabs => _entries.Values.Sum(e => e.Lifetime.Value switch
    {
        TabsPage nested => 1 + nested.MaterializedTabs,
        null => 0,
        _ => 1
    });
    internal string ResourceSubroute
    {
        get
        {
            var key = _entries.FirstOrDefault(e => ReferenceEquals(e.Value, _selected)).Key ?? "";
            return _current is TabsPage nested && nested.ResourceSubroute is { Length: > 0 } suffix ? key + ":" + suffix : key;
        }
    }

    // Inspection never allocates a subpage just to decide if it may sleep.
    protected T? ExistingPage<T>() where T : PageBase =>
        _entries.Values.Select(e => e.Lifetime.Value).OfType<T>().FirstOrDefault();

    // Explicit access (e.g. OpenFirstPingEditor) may materialize the requested type only.
    public T? PageOf<T>() where T : PageBase
    {
        var entry = _entries.Values.FirstOrDefault(e => typeof(T).IsAssignableFrom(e.PageType));
        return entry is null ? null : GetPage(entry) as T;
    }

    private void Show(TabEntry entry)
    {
        var main = IsLoaded && IsVisible ? Window.GetWindow(this) as MainWindow : null;
        if (!ReferenceEquals(_selected, entry)) main?.RememberRouteScroll();
        var page = GetPage(entry);
        if (!ReferenceEquals(_selected, entry)) _selected?.Lifetime.Leave(Environment.TickCount64);
        _selected = entry;
        entry.Lifetime.Select();
        _current = page;
        _host.Content = page;
        main?.RecordActualRoute(this);
        main?.RestoreRouteScroll();
        main?.ScheduleResourceSample("subtab");
        RunMarker.Note($"tab {GetType().Name}/{page.GetType().Name}");
        RaiseHeaderChanged();
        if (!IsLoaded) return;
        var ticket = ++_showTicket;
        Dispatcher.BeginInvoke(() =>
        {
            if (ticket != _showTicket || !ReferenceEquals(_current, page)) return;   // another tab was chosen meanwhile
            StackGauge.Sample("tabs.show");
            SafeRefresh(page);
            SafeTick(page, Hub.Snapshot);
            SafeSecond(page);
            // a tab with several blocks: they rise one after another; otherwise the whole page does
            if (page.Content is Panel { Children.Count: > 1 }) Motion.Enter("", page);
            else Motion.Switch(page);
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    private int _showTicket;

    public override void Refresh() => SafeRefresh(Current);
    public override void OnTick(SensorSnapshot s) => SafeTick(Current, s);
    public override void OnSecond() => SafeSecond(Current);
}

/// <summary>«پایداری پینگ»: live traffic and limits, plus the usage history.</summary>
public sealed class NetworkPage : TabsPage
{
    public static readonly string[] TabKeys = ["live", "diagnostics", "usage"];

    public override string PageTitle => L.T("شبکه و پینگ", "Network & ping");

    internal sealed record ViewState(string Tab, PingPage.ViewState Live, UsagePage.ViewState? Usage);
    private readonly UsagePage.ViewState? _retainedUsage;
    private readonly PingPage.ViewState? _retainedLive;

    internal ViewState? CaptureViewState()
    {
        // Diagnostics has an editable target, in-flight cancellation and results. Keep
        // that actual instance if ever opened; do not silently rerun a probe on restore.
        if (ExistingPage<ConnectionDiagnosticsPage>() is not null) return null;
        var livePage = ExistingPage<PingPage>();
        var live = livePage is not null ? livePage.CaptureViewState() : _retainedLive ?? new(false);
        if (live is null) return null;
        return new(SelectedKey ?? "live", live, ExistingPage<UsagePage>()?.CaptureViewState() ?? _retainedUsage);
    }

    public NetworkPage() : this(null) { }

    internal NetworkPage(ViewState? state)
    {
        _retainedUsage = state?.Usage;
        _retainedLive = state?.Live;
        InitialTabKey = state?.Tab is "usage" ? "usage" : null;
        Add("live", L.T("وضعیت زنده", "Live"), () => new PingPage(_retainedLive), "system-ping");
        Add("diagnostics", L.T("عیب‌یابی اتصال", "Connection diagnostics"), () => new ConnectionDiagnosticsPage(), "system-connection-check");
        Add("usage", L.T("تاریخچه‌ی مصرف", "Usage history"), () => new UsagePage(_retainedUsage), "system-usage");
        // Don't construct the inactive Usage tab merely to restore its selection.
        // Its factory retains the small value snapshot until the next real visit.
        if (state is not null) Select(state.Tab);
        InitialTabKey = null;
    }
}
