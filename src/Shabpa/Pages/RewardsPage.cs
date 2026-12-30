using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Shabpa.Core;
using Shabpa.Kit;

namespace Shabpa.Pages;

/// <summary>«مدال‌ها و مأموریت‌ها»: Bidar's level and feathers, today's quests, the night streak and the 30 medals.</summary>
public sealed class RewardsPage : PageBase
{
    internal enum Filter { All, Earned, Locked }

    private TextBlock _shopFeathers = new();

    private readonly StackPanel _root = new();
    private readonly StackPanel _hero = new(), _quests = new(), _cloud = new();
    private FrameworkElement _cloudCard = new();
    private BoofiStoreView? _storeView;
    private BoofiWardrobeView? _wardView;
    private ThemeStoreView? _themeView;
    private BoofiShopState _shopState = new();
    private BoofiWardrobeState _wardState = new();
    private Action<BoofiPart>? _previewHandler;
    private int _activeView;
    private Action<int>? _selectRoute;
    internal void SelectRoute(string key)
    {
        var tab = key switch { "medals" => 0, "shop" => 1, "wardrobe" => 2, "themes" => 3, _ => -1 };
        if (tab >= 0 && tab != _activeView) _selectRoute?.Invoke(tab);
    }
    private long? _cabinetLeftAt, _shopLeftAt, _wardLeftAt, _themeLeftAt, _parentLeftAt;
    private bool _cabinetBuilt, _cabinetReleased;
    private MedalVisualKey[]? _medalKeys;
    private bool _medalLanguageEn;
    private bool _visualRestoreQueued;
    private double? _hiddenViewOffset;
    private int _hiddenViewTab;
    internal override int DerivedVisualSets => _cabinetBuilt ? 1 : 0;
    internal string ResourceSubroute => _activeView switch { 1 => "shop", 2 => "wardrobe", 3 => "themes", _ => "medals" };
    internal int MaterializedVisualViews => (_storeView is null ? 0 : 1) + (_wardView is null ? 0 : 1) + (_themeView?.HasVisuals == true ? 1 : 0);
    private CancellationTokenSource? _loginCts;
    private readonly WrapPanel _medals = new() { Margin = new Thickness(-6, 8, -6, 0) };
    private readonly StackPanel _filterHost = new();
    private readonly TextBlock _count = new() { Style = (Style)Application.Current.Resources["Label"] };
    private Filter _filter = Filter.All;
    private readonly HashSet<string> _seen = [];
    private bool _primed;
    private readonly Dictionary<int, double> _offsets = [];
    private string? _themeKey;
    private readonly VisualOperationGate _loginOperation = new();

    internal sealed record ViewState(int Tab, Filter MedalFilter, BoofiShopState Shop, BoofiWardrobeState Wardrobe,
        string? ThemeKey, string[] Seen, bool Primed, Dictionary<int, double> Offsets);

    internal double? HiddenActiveScroll => _hiddenViewTab == _activeView ? _hiddenViewOffset : null;

    internal bool ViewBusy => _loginOperation.Busy || _loginCts is not null || _visualRestoreQueued ||
        _storeView?.Busy == true || _themeView?.Busy == true;

    internal ViewState? CaptureViewState()
    {
        if (ViewBusy) return null;
        var offsets = new Dictionary<int, double>(_offsets);
        if (_hiddenViewOffset is { } offset) offsets[_hiddenViewTab] = offset;
        return new(_activeView, _filter, _storeView?.Snapshot() ?? _shopState,
            _wardView?.Snapshot() ?? _wardState, _themeView?.SelectedKey ?? _themeKey,
            _seen.ToArray(), _primed, offsets);
    }

    internal void DetachRootVisualResources()
    {
        // CaptureViewState and the main-window modal gate have already succeeded.
        // A closed Popup still owns its placement target/content; sever those refs,
        // and remove the preview callback so the old shop cannot keep the page alive.
        if (_storeView is { } shop)
        {
            if (_previewHandler is { } preview) shop.PreviewRequested -= preview;
            _previewHandler = null;
            shop.CloseVisuals();
        }
    }

    public override string PageTitle => L.T("مدال‌ها و مأموریت‌ها", "Medals & quests");
    public override string PageSubtitle => L.T("هر کاری که با شبپا می‌کنی پَر و مدال می‌ده. همه‌چیزش روی همین کامپیوتره، مگه اینکه خودت ذخیره‌ی ابری رو روشن کنی.",
        "Everything you do with Shabpa earns feathers and medals. It all stays on this PC unless you turn on cloud save yourself.");

    public RewardsPage() : this(null) { }

    internal RewardsPage(ViewState? state)
    {
        if (state is not null)
        {
            _filter = state.MedalFilter;
            _shopState = state.Shop;
            _wardState = state.Wardrobe;
            _themeKey = state.ThemeKey;
            _seen.UnionWith(state.Seen);
            _primed = state.Primed;
            foreach (var (tab, offset) in state.Offsets) _offsets[tab] = offset;
        }
        Unloaded += (_, _) => BoofiArt.Trim();
        Content = _root;
        // two tabs: the cabinet (level, quests, medals) and the shop, which is not open yet
        var tabs = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
        _root.Children.Add(tabs);
        var (heroCard, heroBody) = K.Card(null, null);
        heroBody.Children.Add(_hero);
        _root.Children.Add(SectionArtwork.Apply(heroCard, "rewards", .57));

        var (qCard, qBody) = K.Card(L.T("مأموریت‌ها", "Quests"),
            L.T("هر روز سه تا مأموریت کوچیک و هر هفته سه تا مأموریت (آسون، متوسط، سخت). اگه همه‌شون رو انجام بدی پَر هدیه هم می‌گیری.",
                "Three small quests a day and three a week (easy, medium, hard). Finish them all and you get bonus feathers."));
        qCard.Margin = new Thickness(0, 16, 0, 0);
        qBody.Children.Add(_quests);
        _root.Children.Add(qCard);

        var (mCard, mBody) = K.Card(L.T("مدال‌ها", "Medals"),
            L.T("از برنزی تا افسانه‌ای، هر رده سخت‌تر از قبلی. چند مدال مخفی هم هست که تا نگیری معلوم نمی‌شن.", "From bronze to legendary, each rung harder than the last. Some hidden medals stay a secret until you earn them."));
        mCard.Margin = new Thickness(0, 16, 0, 0);
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        _count.VerticalAlignment = VerticalAlignment.Center;
        _count.Margin = new Thickness(14, 0, 0, 0);
        bar.Children.Add(_filterHost);
        bar.Children.Add(_count);
        mBody.Children.Add(bar);
        mBody.Children.Add(_medals);

        SectionArtwork.Heading(mBody, "rewards", "HueC");
        _root.Children.Add(mCard);

        // the feather store and Boofi's wardrobe
        var (shopCard, shopBody) = K.Card(L.T("فروشگاه پَر", "Feather shop"),
            L.T("با پَرهایی که جمع کردی برای بوفی کلاه، عینک، ساعت، فانوس و رنگ پر بخر. خرج کردن سطحت رو پایین نمی‌آره.",
                "Spend your feathers on hats, glasses, watches, lanterns and fur colours for Boofi. Spending never lowers your level."));
        // the three views below are built the first time their tab opens: they are hidden at first, and building them (every tile, every picture) was most of the page's opening time
        SectionArtwork.Card(shopCard, shopBody, "reward-shop", "HueC");
        shopCard.Visibility = Visibility.Collapsed;
        _root.Children.Add(shopCard);
        var (wardCard, wardBody) = K.Card(L.T("بوفی من", "My Boofi"),
            L.T("هر چی خریدی رو اینجا تنش کن یا دربیار. هر تغییر خودکار ذخیره می‌شه.", "Put on or take off whatever you bought. Every change is saved by itself."));
        SectionArtwork.Card(wardCard, wardBody, "reward-wardrobe", "HueD");
        wardCard.Visibility = Visibility.Collapsed;
        _root.Children.Add(wardCard);

        var (themeCard, themeBody) = K.Card(L.T("تم‌های ویژه", "Special themes"),
            L.T("تم‌هایی با پس‌زمینه‌ی متحرک و رنگ‌بندی مخصوص خودشون. فقط ظاهرن و با پَر خریده می‌شن.",
                "Themes with their own moving backdrop and colours. Purely cosmetic, bought with feathers."));
        SectionArtwork.Card(themeCard, themeBody, "reward-themes", "HueB");
        themeCard.Visibility = Visibility.Collapsed;
        _root.Children.Add(themeCard);

        // Explain the difference between the Telegram remote-control link and the optional account.
        var (cloudCard, cloudBody) = K.Card(L.T("وضعیت ذخیرهٔ پیشرفت", "Progress backup status"),
            L.T("اتصال ربات تلگرام و ذخیرهٔ ابری پیشرفت دو قابلیت جدا هستند.", "Telegram remote control and cloud progress backup are separate features."));
        cloudCard.Margin = new Thickness(0, 16, 0, 0);
        cloudBody.Children.Add(_cloud);
        cloudCard.Visibility = Visibility.Visible;
        _root.Children.Insert(_root.Children.IndexOf(qCard), cloudCard);
        _cloudCard = cloudCard;
        While<Action>(h => Hub.Account.Changed += h, h => Hub.Account.Changed -= h,
            () =>
            {
                if (!Hub.WindowShown) return;
                Dispatcher.BeginInvoke(() => { if (IsLoaded && IsVisible && Hub.WindowShown && _activeView == 0) BuildCloud(); });
            });

        var cabinet = new FrameworkElement[] { heroCard, cloudCard, qCard, mCard };
        var tabList = new[] { (0, L.T("مدال و مأموریت", "Medals & quests")), (1, L.T("فروشگاه", "Shop")), (2, L.T("بوفی من", "My Boofi")), (3, L.T("تم‌ها", "Themes")) };
        Action<int> showTab = null!;
        BoofiWardrobeView Wardrobe()
        {
            if (_wardView is null) { _wardView = new BoofiWardrobeView(Hub, _wardState); wardBody.Children.Add(_wardView); }
            return _wardView;
        }
        BoofiStoreView Store()
        {
            if (_storeView is null)
            {
                _storeView = new BoofiStoreView(Hub, _shopState);
                shopBody.Children.Add(_storeView);
                _previewHandler = part => { Wardrobe().Preview(part); Chips(tabs, tabList, 2, showTab); showTab(2); };
                _storeView.PreviewRequested += _previewHandler;
            }
            return _storeView;
        }
        void ShowTab(int tab)
        {
            var now = Environment.TickCount64;
            var previous = _activeView;
            var main = Window.GetWindow(this) as MainWindow;
            if (previous != tab)
            {
                if (IsVisible && main is not null)
                {
                    if (_hiddenViewOffset is { } saved && _hiddenViewTab == previous) _offsets[previous] = saved;
                    else _offsets[previous] = main.PreviewScrollOffset;
                    _hiddenViewOffset = null;
                }
                if (previous == 0) _cabinetLeftAt = now;
                if (previous == 1) _shopLeftAt = now;
                if (previous == 2) _wardLeftAt = now;
                if (previous == 3) _themeLeftAt = now;
            }
            _activeView = tab;
            if (tab == 0) _cabinetLeftAt = null;
            if (tab == 1) _shopLeftAt = null;
            if (tab == 2) _wardLeftAt = null;
            if (tab == 3) _themeLeftAt = null;
            foreach (var c in cabinet) c.Visibility = tab == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (tab == 0 && (previous != tab || !_cabinetBuilt)) RefreshCabinet();
            shopCard.Visibility = tab == 1 ? Visibility.Visible : Visibility.Collapsed;
            wardCard.Visibility = tab == 2 ? Visibility.Visible : Visibility.Collapsed;
            if (tab == 1) { Store().Refresh(); Motion.Pop(shopCard); }
            themeCard.Visibility = tab == 3 ? Visibility.Visible : Visibility.Collapsed;
            if (tab == 2) { Wardrobe().Refresh(); Motion.Pop(wardCard); }
            if (tab == 3)
            {
                if (_themeView is null) { _themeView = new ThemeStoreView(Hub, _themeKey); themeBody.Children.Add(_themeView); }
                _themeView.Refresh();
                Motion.Pop(themeCard);
            }
            if (IsVisible && main is not null)
            {
                if (_hiddenViewOffset is { } saved && _hiddenViewTab == tab)
                {
                    main.RestorePreviewScroll(this, saved, () => _activeView == tab);
                    _hiddenViewOffset = null;
                }
                else if (previous != tab && _offsets.TryGetValue(tab, out var offset))
                    main.RestorePreviewScroll(this, offset, () => _activeView == tab);
                main.RecordActualRoute(this);
                main.ScheduleResourceSample("rewards-tab");
            }
        }
        void RestoreActiveWhenVisible()
        {
            if (!IsVisible || _visualRestoreQueued) return;
            var missing = _activeView switch { 0 => _cabinetReleased, 1 => _storeView is null, 2 => _wardView is null,
                3 => _themeView is { HasVisuals: false }, _ => false };
            if (!missing && !(_hiddenViewOffset.HasValue && _hiddenViewTab == _activeView)) return;
            _visualRestoreQueued = true;
            Dispatcher.BeginInvoke(() =>
            {
                _visualRestoreQueued = false;
                if (!IsVisible) return;
                if (_activeView == 0) { if (!_cabinetBuilt) RefreshCabinet(); }
                else if (_activeView == 1 && _storeView is null) Store().Refresh();
                else if (_activeView == 2 && _wardView is null) Wardrobe().Refresh();
                else if (_activeView == 3 && _themeView is { HasVisuals: false } themes) themes.Refresh();
                else if (!(_hiddenViewOffset.HasValue && _hiddenViewTab == _activeView)) return;
                if (Window.GetWindow(this) is MainWindow window)
                {
                    var tab = _activeView;
                    if (_hiddenViewOffset is { } offset && _hiddenViewTab == tab)
                        window.RestorePreviewScroll(this, offset, () => _activeView == tab);
                    else window.RestoreRouteScroll();
                    window.ScheduleResourceSample("rewards-rebuild");
                }
                _hiddenViewOffset = null;
            }, System.Windows.Threading.DispatcherPriority.Background);
        }
        Loaded += (_, _) => RestoreActiveWhenVisible();
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) { _parentLeftAt ??= Environment.TickCount64; return; }
            _parentLeftAt = null;
            RestoreActiveWhenVisible();
        };
        Unloaded += (_, _) => _parentLeftAt ??= Environment.TickCount64;
        showTab = ShowTab;
        _selectRoute = tab => { Chips(tabs, tabList, tab, showTab); showTab(tab); };
        var initialTab = state?.Tab ?? 0;
        if (state is null && Hub.Demo)
        {
            if (PowerUi.Shot("rewards:shop")) initialTab = 1;
            else if (PowerUi.Shot("rewards:wardrobe")) initialTab = 2;
            else if (PowerUi.Shot("rewards:themes")) initialTab = 3;
        }
        Chips(tabs, tabList, initialTab, ShowTab);
        if (initialTab != 0) ShowTab(initialTab);

        // test aid (screenshots of the medal grid on a short window): SHABPA_RW_ONLY=medals hides the two cards above it
        if (Environment.GetEnvironmentVariable("SHABPA_RW_ONLY") == "medals") { heroCard.Visibility = Visibility.Collapsed; qCard.Visibility = Visibility.Collapsed; }

        While<Action>(h => Hub.Rewards.Changed += h, h => Hub.Rewards.Changed -= h, () =>
        {
            if (!Hub.WindowShown) return;
            Dispatcher.BeginInvoke(() =>
            {
                if (!IsLoaded || !IsVisible || !Hub.WindowShown) return;
                Refresh();
            });
        });
    }

    // Keep data/filters/preview id; drop derived cabinet and graphics-heavy shop/wardrobe visuals.
    // The small cloud card and in-flight login stay intact; theme store keeps the selected key
    // and does not trim until modal preview, purchase and downloads have all completed.
    internal bool TrimVisualViews(long now, bool longHidden, double? activeScroll)
    {
        var released = false;
        var releasedBoofiArt = false;
        var cabinetVisible = _activeView == 0 && IsVisible;
        if (_cabinetBuilt && RewardViewLifetime.CanRelease(cabinetVisible, cabinetVisible, _loginOperation.Busy || _loginCts is not null,
                longHidden, _cabinetLeftAt ?? _parentLeftAt, now))
        {
            if (_activeView == 0 && activeScroll is { } offset) { _hiddenViewOffset = offset; _hiddenViewTab = 0; }
            // Derived visuals only, never the cloud login controls or RewardsEngine data.
            _hero.Children.Clear();
            _quests.Children.Clear();
            _medals.Children.Clear();
            _filterHost.Children.Clear();
            _medalKeys = null;
            _cabinetBuilt = false;
            _cabinetReleased = true;
            released = true;
        }
        if (_storeView is { } shop && RewardViewLifetime.CanRelease(_activeView == 1 && IsVisible, shop.IsVisible,
                shop.Busy, longHidden, _shopLeftAt ?? _parentLeftAt, now))
        {
            _shopState = shop.Snapshot();
            if (_activeView == 1 && activeScroll is { } shopOffset) { _hiddenViewOffset = shopOffset; _hiddenViewTab = 1; }
            if (_previewHandler is { } preview) shop.PreviewRequested -= preview;
            _previewHandler = null;
            shop.CloseVisuals();
            (shop.Parent as Panel)?.Children.Remove(shop);
            _storeView = null;
            released = releasedBoofiArt = true;
        }
        if (_wardView is { } ward && RewardViewLifetime.CanRelease(_activeView == 2 && IsVisible, ward.IsVisible,
                false, longHidden, _wardLeftAt ?? _parentLeftAt, now))
        {
            _wardState = ward.Snapshot();
            if (_activeView == 2 && activeScroll is { } wardOffset) { _hiddenViewOffset = wardOffset; _hiddenViewTab = 2; }
            (ward.Parent as Panel)?.Children.Remove(ward);
            _wardView = null;
            released = releasedBoofiArt = true;
        }
        if (_themeView is { } themes && RewardViewLifetime.CanRelease(_activeView == 3 && IsVisible,
                themes.IsVisible, themes.Busy, longHidden, _themeLeftAt ?? _parentLeftAt, now) && themes.ReleaseInactiveVisuals())
        {
            if (_activeView == 3 && activeScroll is { } themeOffset) { _hiddenViewOffset = themeOffset; _hiddenViewTab = 3; }
            ThemeScene.TrimArtworkCache();
            released = true;
        }
        if (releasedBoofiArt) BoofiArt.Trim();
        return released;
    }

    // ---- drawing -----------------------------------------------------------------------------------------------

    public override void Refresh()
    {
        // Store/wardrobe/theme updates cannot make the hidden 82-tile cabinet materialize.
        if (_activeView == 0) RefreshCabinet();
        if (_storeView?.IsVisible == true) _storeView.Refresh();
        if (_wardView?.IsVisible == true) _wardView.Refresh();
        if (_themeView?.IsVisible == true) _themeView.Refresh();
    }

    private void RefreshCabinet()
    {
        var engine = Hub.Rewards;
        BuildHero(engine);
        BuildQuests(engine);
        BuildCloud();
        if (_filterHost.Children.Count == 0) BuildFilter();
        BuildMedals(engine);
        _cabinetBuilt = true;
        _cabinetReleased = false;
        _primed = true;
    }

    private void BuildHero(RewardsEngine engine)
    {
        var r = engine.State;
        var level = engine.Level;
        var next = engine.NextLevel;
        _hero.Children.Clear();

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());

        var ringHost = new Grid { Width = 104, Height = 104 };
        var ring = new RingGauge { Width = 104, Height = 104, ViewSize = 120, RingRadius = 48, Thickness = 8, Ticks = false, Knob = false };
        var fraction = next is null ? 1 : (double)(r.TotalFeathers - level.From) / (next.From - level.From);
        ring.AnimateTo(Math.Clamp(fraction, 0, 1), 900);
        ringHost.Children.Add(ring);
        ringHost.Children.Add(new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
            Children =
            {
                new TextBlock { Text = Fa.N(level.Level), FontSize = 30, FontWeight = FontWeights.Bold, Foreground = Res("Text"), HorizontalAlignment = HorizontalAlignment.Center },
                new TextBlock { Text = L.T("سطح", "level"), Style = St("Tip"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, -4, 0, 0) },
            },
        });
        grid.Children.Add(ringHost);

        var text = new StackPanel { Margin = new Thickness(22, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(text, 1);
        text.Children.Add(new TextBlock { Text = L.T($"بوفی «{level.Name}»", $"Boofi the “{level.Name}”"), Style = St("H1"), FontSize = 22 });
        text.Children.Add(new TextBlock
        {
            Text = next is null
                ? L.T("به بالاترین سطح رسیدی. دمت گرم!", "You reached the top level. Well done!")
                : L.T($"{Fa.N(next.From - r.TotalFeathers)} پَر دیگه تا سطح «{next.Name}»", $"{Fa.N(next.From - r.TotalFeathers)} more feathers to “{next.Name}”"),
            Style = St("Body"), Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap,
        });

        var chips = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
        chips.Children.Add(Pill("feather", "Accent", $"{Fa.N(r.Feathers)} {L.T("پَر", "feathers")}"));
        chips.Children.Add(Pill("flame", "HueC", L.T($"{Fa.N(engine.Streak)} شب پیاپی", $"{Fa.N(engine.Streak)}-night streak")));
        chips.Children.Add(Pill("medal", "Gold", L.T($"{Fa.N(r.Medals.Count)} از {Fa.N(RewardsCatalog.Medals.Count)} مدال", $"{r.Medals.Count} of {RewardsCatalog.Medals.Count} medals")));
        text.Children.Add(chips);
        grid.Children.Add(text);
        _hero.Children.Add(grid);

        if (engine.Streak >= 1 && engine.Streak < 7)
            _hero.Children.Add(new TextBlock
            {
                Text = L.T($"شب‌های پیاپی: {Fa.N(engine.Streak)} از ۷. با هفت شب پیاپی ۱۰ پَر هدیه می‌گیری.", $"Streak: {engine.Streak} of 7. Seven nights in a row gives 10 feathers."),
                Style = St("Tip"), Margin = new Thickness(0, 14, 0, 0), TextWrapping = TextWrapping.Wrap,
            });
    }

    private static Border Pill(string icon, string tint, string text)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new Icon(icon, 16, K.Brush(tint), 1.8) { VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(new TextBlock { Text = text, Style = St("Label"), FontWeight = FontWeights.SemiBold, Foreground = K.Brush("Text"), Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        return new Border
        {
            Background = K.Brush(tint + "Soft"), CornerRadius = new CornerRadius(14), Padding = new Thickness(11, 6, 12, 6), Margin = new Thickness(0, 0, 8, 6), Child = row,
        };
    }

    private void BuildCloud()
    {
        var account = Hub.Account;
        _cloudCard.Visibility = _activeView == 0 ? Visibility.Visible : Visibility.Collapsed;
        _cloud.Children.Clear();
        _cloud.Margin = new Thickness(0, 10, 0, 0);
        void Line(string text, Brush? brush = null) => _cloud.Children.Add(new TextBlock { Text = text, Style = St("Body"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8), Foreground = brush ?? Res("Muted") });
        if (!account.Available)
        {
            Line(L.T("ذخیرهٔ ابری هنوز روی سرور فعال نیست. اتصال تلگرام به‌تنهایی پشتیبانِ پَرها، خرید‌ها، سطح یا تاریخچه نیست.",
                "Cloud progress backup is not enabled on the server. Linking Telegram alone does not back up feathers, purchases, levels or history."), Res("Gold"));
            Line(L.T("برای حفظ اطلاعات و خریدها از پشتیبان محلی استفاده کن.", "Use a local backup to keep your information and purchases."));
            return;
        }
        Line(L.T("همگام‌سازی فقط برای سطح، مدال و نشان‌های مأموریت است؛ موجودی پَر و لباس/تمِ خریداری‌شده هنوز فقط محلی‌اند.",
            "Sync covers levels, medals and quest markers only. The feather balance and purchased wardrobe/themes are still local."), Res("Gold"));
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        Button Btn(string text, Action click, bool primary = false)
        {
            var b = new Button { Style = St(primary ? "BtnPrimary" : "Btn"), Content = text, Margin = new Thickness(0, 0, 8, 0) };
            b.Click += (_, _) => click();
            row.Children.Add(b);
            return b;
        }
        if (account.SignedIn)
        {
            Line(account.LastSync is { } at
                ? L.T($"سطح و مدال‌ها ذخیره شدند. آخرین همگام‌سازی: {Fa.Clock(at)}", $"Level and medals backed up. Last sync: {at:HH:mm}")
                : L.T("وارد شدی؛ همگام‌سازی در راهه…", "Logged in; syncing…"), Res("Green"));
            if (account.Problem.Length > 0) Line(account.Problem, Res("Gold"));
            Line(L.T("نام، تاریخ تولد، مسیر فایل‌ها، نام بازی‌ها، تاریخچهٔ مصرف و زمان بازی ارسال نمی‌شوند.", "Names, birthdays, file paths, game names, usage history and play-time records are not sent."));
            Btn(L.T("همگام‌سازی الان", "Sync now"), () => _ = account.SyncAsync(), primary: true);
            Btn(L.T("خروج", "Log out"), () => _ = account.SignOut());
            Btn(L.T("حذف حساب و داده‌های سرور", "Delete account and server data"), () =>
            {
                if (Ask(L.T("حساب و داده‌های ابری حذف بشه؟", "Delete the account and cloud data?"),
                        L.T("همه‌چیز از سرور پاک می‌شه. پیشرفت روی این کامپیوتر می‌مونه.", "Everything is removed from the server. The progress on this PC stays."), L.T("حذف کن", "Delete"), danger: true))
                    _ = account.DeleteAccount();
            });
        }
        else if (_loginCts is not null)
        {
            Line(L.T("تلگرام باز شد. توی بات «Start» رو بزن؛ همین‌جا منتظرم…", "Telegram opened. Press Start in the bot; I am waiting here…"), Res("Gold"));
            Btn(L.T("انصراف", "Cancel"), () => { _loginCts?.Cancel(); _loginCts = null; BuildCloud(); });
        }
        else
        {
            if (account.Problem.Length > 0) Line(account.Problem, Res("Gold"));
            Line(L.T("با تلگرام وارد می‌شی، بدون ایمیل و رمز. هر وقت خواستی می‌تونی بیرون بیای یا همه‌چیز رو از سرور پاک کنی.", "You log in with Telegram, no email or password. You can log out or erase everything from the server at any time."));
            Btn(L.T("ورود با تلگرام", "Log in with Telegram"), StartLogin, primary: true);
        }
        _cloud.Children.Add(row);
    }

    private async void StartLogin()
    {
        // BeginLogin itself is asynchronous. Protect the entire operation, including
        // the interval before a cancellation source exists and after Cancel was clicked.
        if (_loginOperation.Busy) return;
        using var operation = _loginOperation.Enter();
        var account = Hub.Account;
        var begin = await account.BeginLogin();
        if (begin is null) { BuildCloud(); return; }
        try { Process.Start(new ProcessStartInfo(begin.Value.Url) { UseShellExecute = true }); }
        catch { /* the link is also shown below if Telegram cannot be opened */ }
        _loginCts = new CancellationTokenSource();
        var cts = _loginCts;
        BuildCloud();
        var ok = await account.FinishLogin(begin.Value.Code, cts.Token);
        if (ReferenceEquals(_loginCts, cts)) _loginCts = null;
        if (ok) Hub.Notify(L.T("ذخیرهٔ سطح و مدال‌ها فعال شد", "Level and medal backup is on"),
            L.T("موجودی پَر و خریدها هنوز فقط در این کامپیوتر نگه داشته می‌شن.", "Feathers and purchases remain local to this PC."), "rewards");
        BuildCloud();
    }

    private void BuildQuests(RewardsEngine engine)
    {
        var ctx = engine.Context;
        var now = ctx.Now;
        _quests.Children.Clear();
        _quests.Margin = new Thickness(0, 10, 0, 0);
        void Section(string title)
        {
            _quests.Children.Add(new TextBlock { Text = title, Style = St("Section"), Margin = new Thickness(0, _quests.Children.Count == 0 ? 0 : 14, 0, 4) });
        }
        Section(L.T("امروز", "Today"));
        foreach (var q in RewardsCatalog.DailyFor(now)) _quests.Children.Add(QuestRow(q, ctx));
        Section(L.T("این هفته", "This week"));
        foreach (var q in RewardsCatalog.WeeklyFor(now)) _quests.Children.Add(QuestRow(q, ctx));
        var open = RewardsCatalog.Once.Where(q => !ctx.R.Claimed.Contains(q.Id)).ToList();
        if (open.Count > 0)
        {
            Section(L.T("یه‌بار برای همیشه", "One-time"));
            foreach (var q in open) _quests.Children.Add(QuestRow(q, ctx));
        }
    }

    private static Grid QuestRow(QuestDef q, RewardsContext ctx)
    {
        var claimed = ctx.R.Claimed.Contains(RewardsCatalog.ClaimKey(q, ctx.Now));
        var value = Math.Min(q.Value(ctx), q.Target);
        var grid = new Grid { Margin = new Thickness(0, 6, 0, 6) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(Badge(claimed ? "chk" : q.Kind == QuestKind.Weekly ? "medal" : "feather", claimed ? "Green" : "Accent", 38));
        var mid = new StackPanel { Margin = new Thickness(14, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
        mid.Children.Add(new TextBlock { Text = q.Text, Style = St("H2"), FontSize = 14, TextWrapping = TextWrapping.Wrap });
        var bar = new ProgressBar { Style = St("Bar"), Minimum = 0, Maximum = q.Target, Value = claimed ? q.Target : value, Height = 6, Margin = new Thickness(0, 7, 0, 0) };
        mid.Children.Add(bar);
        Grid.SetColumn(mid, 1);
        grid.Children.Add(mid);
        var reward = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        reward.Children.Add(new TextBlock
        {
            Text = claimed ? L.T("انجام شد", "Done") : $"{Fa.N(value, 0)} / {Fa.N(q.Target, 0)}", Style = St("Label"), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center,
            Foreground = claimed ? Res("Green") : Res("Muted"),
        });
        reward.Children.Add(new TextBlock { Text = $"+{Fa.N(q.Reward)}", FontWeight = FontWeights.Bold, Foreground = Res("Accent"), VerticalAlignment = VerticalAlignment.Center });
        reward.Children.Add(new Icon("feather", 16, Res("Accent"), 1.8) { Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(reward, 2);
        grid.Children.Add(reward);
        return grid;
    }

    private void BuildFilter()
    {
        Chips(_filterHost, new[] { (Filter.All, L.T("همه", "All")), (Filter.Earned, L.T("گرفته‌شده", "Earned")), (Filter.Locked, L.T("قفل‌شده", "Locked")) }, _filter, f =>
        {
            _filter = f;
            BuildMedals(Hub.Rewards);
        });
    }

    private void BuildMedals(RewardsEngine engine)
    {
        var ctx = engine.Context;
        _count.Text = L.T($"{Fa.N(ctx.R.Medals.Count)} از {Fa.N(RewardsCatalog.Medals.Count)}", $"{ctx.R.Medals.Count} of {RewardsCatalog.Medals.Count}");
        _shopFeathers.Text = L.T($"الان {Fa.N(ctx.R.Feathers)} پَر داری.", $"You have {ctx.R.Feathers} feathers.");
        var visible = new List<(MedalDef Medal, MedalVisualKey Key)>();
        foreach (var m in RewardsCatalog.Medals.OrderBy(m => m.Tier == MedalTier.Special ? 99 : (int)m.Tier))
        {
            var earned = ctx.R.Medals.TryGetValue(m.Id, out var earnedAt);
            if (_filter == Filter.Earned && !earned || _filter == Filter.Locked && earned) continue;
            var (cur, target) = !earned && !m.Hidden ? m.Progress(ctx) : (0d, 0d);
            visible.Add((m, MedalVisualKey.Of(m.Id, earned ? earnedAt : null, m.Hidden, cur, target)));
        }
        var keys = visible.Select(v => v.Key).ToArray();
        if (_medalLanguageEn == L.En && _medalKeys is { } previous && previous.SequenceEqual(keys)) return;
        _medalKeys = null;
        _medals.Children.Clear();
        var fresh = new List<FrameworkElement>();
        foreach (var (m, value) in visible)
        {
            var tile = Tile(m, value);
            _medals.Children.Add(tile);
            if (_primed && _seen.Add(m.Id)) fresh.Add(tile);
            else _seen.Add(m.Id);
        }
        foreach (var t in fresh) Motion.Pop(t);
        _medalKeys = keys;
        _medalLanguageEn = L.En;
    }

    private FrameworkElement Tile(MedalDef m, MedalVisualKey value)
    {
        var earned = value.EarnedAt.HasValue;
        var body = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        var glyph = new MedalGlyph(m, earned, 78) { HorizontalAlignment = HorizontalAlignment.Center, Opacity = earned ? 1 : 0.7 };
        body.Children.Add(glyph);
        var name = new TextBlock
        {
            Text = (!earned && m.Hidden ? "🔒 " : "") + m.Name, Style = St("H2"), FontSize = 14.5, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0),
            TextAlignment = TextAlignment.Center,
        };
        body.Children.Add(name);
        body.Children.Add(new TextBlock
        {
            Text = m.Desc, Style = St("Tip"), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0), MinHeight = 34,
        });
        var footer = new Grid { Margin = new Thickness(0, 8, 0, 0), Height = 22 };
        if (earned)
        {
            footer.Children.Add(new TextBlock { Text = m.TierName, Style = St("Tip"), FontWeight = FontWeights.SemiBold, Foreground = TierBrush(m.Tier), HorizontalAlignment = HorizontalAlignment.Center });
        }
        else
        {
            if (value.Target > 1 && !m.Hidden)
            {
                footer.Children.Add(new ProgressBar { Style = St("Bar"), Minimum = 0, Maximum = value.Target, Value = value.Progress, Height = 5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 14, 0) });
            }
            else footer.Children.Add(new TextBlock { Text = m.TierName, Style = St("Tip"), Foreground = TierBrush(m.Tier), HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0.7 });
        }
        body.Children.Add(footer);

        var card = new Border
        {
            Width = 172, Margin = new Thickness(6), Padding = new Thickness(12, 16, 12, 12), CornerRadius = new CornerRadius(18), Background = Res("Panel2"),
            BorderBrush = earned ? TierBrush(m.Tier) : Res("Line"), BorderThickness = new Thickness(1), Child = body, Opacity = earned ? 1 : 0.85, Cursor = earned ? System.Windows.Input.Cursors.Hand : System.Windows.Input.Cursors.Arrow,
            ToolTip = earned ? L.T("بزن تا از این مدال یه استوری بسازی", "Click to make a story picture of this medal") : null,
        };
        if (value.EarnedAt is { } when) card.MouseLeftButtonUp += (_, _) => MakeCard(m, when);
        return card;
    }

    private static Brush TierBrush(MedalTier tier) => tier switch
    {
        MedalTier.Bronze => new SolidColorBrush(Color.FromRgb(0xF0, 0xA3, 0x5E)),
        MedalTier.Silver => new SolidColorBrush(Color.FromRgb(0xC8, 0xCC, 0xF0)),
        MedalTier.Gold => new SolidColorBrush(Color.FromRgb(0xFF, 0xD5, 0x6E)),
        MedalTier.Platinum => new SolidColorBrush(Color.FromRgb(0x9F, 0xF3, 0xFF)),
        MedalTier.Diamond => new SolidColorBrush(Color.FromRgb(0x8F, 0xB4, 0xFF)),
        MedalTier.Legendary => new SolidColorBrush(Color.FromRgb(0xFF, 0x9E, 0xE6)),
        _ => new SolidColorBrush(Color.FromRgb(0xBB, 0xA3, 0xFF)),
    };

    // ---- the story picture ------------------------------------------------------------------------------------------

    private static void MakeCard(MedalDef m, DateTime when) => StoryPicker.Open(m, when);

    private bool Ask(string title, string message, string yes, string? detail = null) => ConfirmWindow.Ask(title, message, yes, detail: detail);
}
