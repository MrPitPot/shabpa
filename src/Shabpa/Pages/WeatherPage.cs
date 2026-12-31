using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Shabpa.Core;
using Shabpa.Kit;

namespace Shabpa.Pages;

/// <summary>City search with suggestions, the weather now, the next hours and the next days, over an animated
/// backdrop that follows the sky (rain, snow, sun, clouds, stars, fog, lightning).</summary>
public sealed class WeatherPage : PageBase
{
    /// <summary>Percent sign: the Arabic one in Persian, the plain one in English.</summary>
    private static string Pct => L.En ? "%" : "٪";

    private bool _disabled, _searchDisplayed, _searchPending, _forecastDirty;
    internal void DisableModule()
    {
        _disabled = true;
        _searchPending = false;
        _debounce.Stop();
        CancelSearch();
    }

    private void CancelSearch()
    {
        var old = _searchCts;
        _searchCts = null;
        old?.Cancel();
        old?.Dispose();
    }
    private readonly TextBox _search = new() { Style = St("Input"), Padding = new Thickness(12, 6, 12, 6), FontSize = 14, MinHeight = 38 };
    private readonly StackPanel _suggestions = new();
    private readonly TextBlock _hint = new() { Style = St("Label"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly WeatherScene _scene = new() { VerticalAlignment = VerticalAlignment.Stretch, IsHitTestVisible = false };
    private readonly TextBlock _tempText = new() { FontSize = 69, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, FlowDirection = FlowDirection.LeftToRight };
    private string _drawSig = "";
    private readonly StackPanel _heroText = new() { Margin = new Thickness(26, 16, 26, 16), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly StackPanel _details = new();
    private readonly StackPanel _hours = new() { Orientation = Orientation.Horizontal };
    private readonly StackPanel _days = new();
    private readonly Border _body = new();
    private FrameworkElement _detailCard = null!, _hourCard = null!, _dayCard = null!, _cityCard = null!;
    private readonly StackPanel _tiles = new();
    private readonly TextBlock _footer = new() { Style = St("Label"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 12, 4, 0) };
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(450) };
    private CancellationTokenSource? _searchCts;
    private WeatherReport? _report;
    private string? _error;
    private DateTime _lastFetch = DateTime.MinValue;
    private DateTime _lastTick = DateTime.MinValue;

    public override string PageTitle => L.T("آب‌وهوا", "Weather");

    public WeatherPage()
    {
        var root = new NetBlocks(1030, 7);
        var searchTitle = L.T("جست‌وجوی شهر", "Find a city");
        AutomationProperties.SetName(_search, searchTitle);
        var field = new Grid { MaxWidth = 540 };
        field.Children.Add(_search);
        var watermark = new TextBlock
        {
            Text = L.T("نام شهر به فارسی یا انگلیسی", "City name in Persian or English"), Style = St("Label"),
            Margin = new Thickness(13, 0, 13, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
        };
        field.Children.Add(watermark);
        var searchTop = new DockPanel();
        var searchLabel = Header("Pin", "HueA", searchTitle);
        searchLabel.Margin = new Thickness(0, 0, 16, 0);
        searchTop.Children.Add(searchLabel);
        searchTop.Children.Add(field);
        var search = new StackPanel();
        search.Children.Add(searchTop);
        search.Children.Add(_suggestions);
        search.Children.Add(_hint);
        _hint.Visibility = Visibility.Collapsed;
        root.Add(new GlassCard { Child = search, Padding = new Thickness(16, 11, 16, 11) }, 0, 0, 12, 0);

        var (cityCard, cityBody) = Section("Pin", "HueA", L.T("شهرهای من", "Saved cities"), "cities");
        cityBody.Children.Add(new ScrollViewer
        {
            Content = _tiles, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, MaxHeight = 212,
        });
        _cityCard = cityCard;
        root.Add(cityCard, 1, 8, 4, 2);

        // the hero is art, not chrome: it keeps its own sky colours, clipped to the card's rounded corners
        var heroBorder = new GlassCard { Padding = new Thickness(0), Margin = new Thickness(0) };
        var heroGrid = new Grid { MinHeight = 264 };
        DashboardArt.ApplyBackground(heroGrid, Panel.BackgroundProperty, "weather", "current", 1);
        heroGrid.Children.Add(_scene);
        heroGrid.Children.Add(new Border { IsHitTestVisible = false,
            Background = WeatherArt.Fade(Color.FromArgb(237, 10, 17, 37), Color.FromArgb(16, 10, 17, 37)) });
        heroGrid.Children.Add(_heroText);
        heroGrid.SizeChanged += (_, e) => heroGrid.Clip = new RectangleGeometry(new Rect(0, 0, e.NewSize.Width, e.NewSize.Height), 17, 17);
        heroBorder.Child = heroGrid;
        _body.Child = heroBorder;
        root.Add(_body, 1, 0, 8, 1);

        var (detailCard, detail) = Section("Metrics", "HueB", L.T("جزئیات هوا", "Weather details"), "details");
        detail.Children.Add(_details);
        _detailCard = detailCard;
        root.Add(detailCard, 3, 7, 5, 5);

        var (hourCard, hour) = Section("Clock", "HueC", L.T("ساعت‌های آینده", "Hourly forecast"), "hourly");
        var hourScroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = _hours, FlowDirection = Flow,
        };
        // the wheel scrolls the strip sideways (a horizontal-only ScrollViewer otherwise swallows it); at either end the page takes over
        Kit.SmoothScroll.SetHorizontalWheel(hourScroll, true);
        hour.Children.Add(hourScroll);
        _hourCard = hourCard;
        root.Add(hourCard, 2, 0, 12, 3);

        var (dayCard, day) = Section("Calendar", "HueD", L.T("روزهای آینده", "Daily forecast"), "daily");
        day.Children.Add(_days);
        _dayCard = dayCard;
        root.Add(dayCard, 3, 0, 7, 4);
        _footer.Margin = new Thickness(0);
        root.Add(_footer, 4, 0, 12, 6);
        _detailCard.Visibility = _hourCard.Visibility = _dayCard.Visibility = Visibility.Collapsed;

        Content = root;

        _debounce.Tick += async (_, _) =>
        {
            _debounce.Stop();
            await Suggest();
        };
        // Enter only flushes a pending debounce. Once the normal search started, it
        // never issues a second request just because Enter was pressed.
        TextCommit.Bind(_search, async () =>
        {
            _debounce.Stop();
            await Suggest();
        }, () => !_disabled && _debounce.IsEnabled && _search.Text.Trim().Length >= 2);
        _search.TextChanged += (_, _) =>
        {
            _debounce.Stop();
            CancelSearch();
            _searchPending = !_disabled && _search.Text.Trim().Length >= 2;
            watermark.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            _suggestions.Children.Clear();
            if (_search.Text.Trim().Length < 2)
            {
                Hint = Selected is null ? L.T("برای دیدن پیش‌بینی، یک شهر اضافه کن.", "Add a city to see its forecast.") : "";
                return;
            }
            if (_searchPending && _searchDisplayed) _debounce.Start();
        };
        WhileDisplayed(visible =>
        {
            _searchDisplayed = visible;
            if (visible)
            {
                if (_forecastDirty) Refresh();
                if (_searchPending && !_disabled) _debounce.Start();
            }
            else
            {
                // Suggestions are transient UI work, not a background forecast. Preserve
                // the typed query and restart a pending search if the user comes back.
                _debounce.Stop();
                CancelSearch();
            }
        });
    }

    private static Grid Header(string glyph, string tint, string title)
    {
        var header = new Grid { MinHeight = 38 };
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(new Border
        {
            Child = WeatherArt.Glyph(glyph, 18, Res(tint)), Background = Res(tint + "Soft"),
            Width = 34, Height = 34, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 10, 0),
        });
        var label = Txt(title, "H2");
        label.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetHeadingLevel(label, AutomationHeadingLevel.Level2);
        row.Children.Add(label);
        header.Children.Add(row);
        return header;
    }

    private static (GlassCard Card, StackPanel Body) Section(string glyph, string tint, string title, string image)
    {
        var body = new StackPanel();
        var header = Header(glyph, tint, title);
        header.Margin = new Thickness(0, 0, 0, 10);
        body.Children.Add(header);
        var card = new GlassCard { Padding = new Thickness(16, 11, 16, 15), Child = body };
        DashboardArt.Apply(card, "weather", image, Ui.Theme.Light ? .10 : .24);
        return (card, body);
    }

    private string Footer { set => NetFx.Say(_footer, value, false); }
    private string Hint
    {
        set
        {
            NetFx.Say(_hint, value, false);
            _hint.Visibility = value.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    // ---- the saved cities: tiles, a per-city cache and a bounded, lazy fetch ----------------------

    private readonly Dictionary<string, (WeatherReport Report, DateTime At)> _cache = [];
    private readonly Dictionary<string, DateTime> _failed = [];
    private readonly HashSet<string> _inflight = [];
    private readonly Dictionary<string, CityTile> _tileOf = [];
    private readonly SemaphoreSlim _gate = new(2);
    private string? _viewKey;

    private static readonly TimeSpan FreshFor = WeatherClient.ForecastFreshFor;
    private static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(3);

    private static Settings Cfg => Hub.Settings;

    /// <summary>The city whose full details are open: the clicked tile, else the default.</summary>
    private WeatherCity? Selected =>
        (_viewKey is null ? null : Cfg.WeatherFavorites.FirstOrDefault(c => WeatherCities.Key(c) == _viewKey)) ?? Cfg.WeatherCity;

    private string SelectedKey => Selected is { } c ? WeatherCities.Key(c) : "";

    private bool Due(string key) =>
        !_inflight.Contains(key)
        && (!_cache.TryGetValue(key, out var hit) || DateTime.Now - hit.At > FreshFor)
        && (!_failed.TryGetValue(key, out var failed) || DateTime.Now - failed > RetryAfter);

    internal override object? ProjectionStateKey => SelectedKey;
    internal override int DerivedVisualSets => (_scene.HasVisuals ? 1 : 0) +
        (_heroText.Children.Count + _details.Children.Count + _hours.Children.Count + _days.Children.Count > 0 ? 1 : 0);
    internal override bool ReleaseHiddenVisuals() => ReleaseForecastProjection(hidden: true);

    internal override bool ReleaseDetachedVisuals() =>
        !IsLoaded && !IsVisible && ReleaseForecastProjection(hidden: false);

    private bool ReleaseForecastProjection(bool hidden)
    {
        var released = hidden ? _scene.ReleaseHiddenVisuals() : _scene.ReleaseDetachedVisuals();
        if (_heroText.Children.Count + _details.Children.Count + _hours.Children.Count + _days.Children.Count == 0) return released;
        // Keep actual cached reports, chosen city, search query and completed suggestions.
        // Only discard derived forecast visuals; restoring the page redraws the same data.
        _heroText.Children.Clear();
        _details.Children.Clear();
        _hours.Children.Clear();
        _days.Children.Clear();
        _drawSig = "";
        _forecastDirty = true;
        return true;
    }

    public override void Refresh()
    {
        if (_disabled || Hub.TabOff("weather")) return;
        _forecastDirty = false;
        WeatherCities.Sanitize(Cfg);
        ReconcileTiles();
        if (Selected is null)
        {
            Hint = L.T("هنوز شهری انتخاب نشده؛ اسمش رو بالا بنویس.", "No city picked yet; type its name above.");
            _body.Visibility = _cityCard.Visibility = Visibility.Collapsed;
            _detailCard.Visibility = _hourCard.Visibility = _dayCard.Visibility = Visibility.Collapsed;
            Footer = "";
            return;
        }
        _body.Visibility = _cityCard.Visibility = Visibility.Visible;
        ShowSelected();
        FetchDue();
    }

    public override void OnSecond()
    {
        // Quietly refresh every 15 minutes while the page is on screen; the other cities follow lazily.
        if (!IsVisible || Selected is null) return;
        if (DateTime.Now - _lastTick < TimeSpan.FromSeconds(30)) return;
        _lastTick = DateTime.Now;
        FetchDue();
    }

    /// <summary>Fetches whatever is stale or missing: the open city first, then the rest (two at a time).</summary>
    private void FetchDue()
    {
        if (_disabled || Hub.TabOff("weather")) return;
        if (Selected is { } open && Due(SelectedKey)) _ = Fetch(open);
        foreach (var c in Cfg.WeatherFavorites.ToList())
            if (Due(WeatherCities.Key(c))) _ = Fetch(c);
    }

    private async Task Fetch(WeatherCity city)
    {
        if (_disabled || Hub.WeatherModule.Acquire() is not { } client) return;
        var token = client.Lifetime;
        var key = WeatherCities.Key(city);
        if (!_inflight.Add(key)) return;
        if (key == SelectedKey && !_cache.ContainsKey(key)) Footer = L.T("در حال دریافت اطلاعات…", "Loading…");
        try
        {
            await _gate.WaitAsync(token);
            try
            {
                // the request itself is async I/O: the UI thread is never blocked while it waits
                var report = Hub.Demo ? DemoReport(city) : await client.SharedForecastAsync(city);
                if (token.IsCancellationRequested || _disabled) return;
                _cache[key] = (report, report.Fetched);
                _failed.Remove(key);
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (Exception ex)
        {
            if (_disabled || token.IsCancellationRequested) return;
            Log.Write($"weather: {ex.Message}");
            _failed[key] = DateTime.Now;
        }
        finally
        {
            _inflight.Remove(key);
        }
        if (_disabled || token.IsCancellationRequested) return;
        // Keep all forecast results, but never rebuild the detached forecast tree.
        if (!_searchDisplayed) { _forecastDirty = true; return; }
        if (_tileOf.TryGetValue(key, out var tile)) tile.Update(_cache.TryGetValue(key, out var hit) ? hit.Report : null, _failed.ContainsKey(key));
        if (key == SelectedKey) ShowSelected();
    }

    /// <summary>Draws the open city from the cache (or says why it cannot).</summary>
    private void ShowSelected()
    {
        var key = SelectedKey;
        _error = _failed.ContainsKey(key)
            ? L.T("دریافت آب و هوا انجام نشد. اینترنت یا پروکسی رو چک کن؛ کمی بعد دوباره امتحان می‌شه.", "Could not load the weather. Check the internet or proxy; it will retry shortly.")
            : null;
        if (_cache.TryGetValue(key, out var hit))
        {
            _report = hit.Report;
            Draw();
            return;
        }
        _report = null;
        _heroText.Children.Clear();
        _scene.Set(Sky.Cloudy, true);
        _heroText.Children.Add(new TextBlock
        {
            Text = Selected?.Title, FontSize = 26, FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap,
        });
        _heroText.Children.Add(new TextBlock
        {
            Text = _error ?? L.T("در حال دریافت اطلاعات…", "Loading weather…"),
            FontSize = 15, Foreground = Brushes.White, Margin = new Thickness(0, 9, 0, 0), TextWrapping = TextWrapping.Wrap,
        });
        _detailCard.Visibility = _hourCard.Visibility = _dayCard.Visibility = Visibility.Collapsed;
        _drawSig = "";
        Footer = _error ?? L.T("در حال دریافت اطلاعات…", "Loading…");
    }

    private void ReconcileTiles()
    {
        var wanted = Cfg.WeatherFavorites.ToList();
        var keys = wanted.Select(WeatherCities.Key).ToList();
        foreach (var gone in _tileOf.Keys.Where(k => !keys.Contains(k)).ToList())
        {
            _tiles.Children.Remove(_tileOf[gone].Root);
            _tileOf.Remove(gone);
        }
        for (var i = 0; i < wanted.Count; i++)
        {
            var key = keys[i];
            if (!_tileOf.TryGetValue(key, out var tile))
            {
                tile = new CityTile(this, wanted[i]);
                _tileOf[key] = tile;
                _tiles.Children.Add(tile.Root);
            }
            tile.Update(_cache.TryGetValue(key, out var hit) ? hit.Report : null, _failed.ContainsKey(key));
            var at = _tiles.Children.IndexOf(tile.Root);
            if (at != i)
            {
                _tiles.Children.RemoveAt(at);
                _tiles.Children.Insert(i, tile.Root);
            }
            tile.SetState(key == SelectedKey, WeatherCities.Same(wanted[i], Cfg.WeatherCity), animate: false);
        }
    }

    private void Choose(WeatherCity city)
    {
        _viewKey = WeatherCities.Key(city);
        foreach (var (key, tile) in _tileOf)
            tile.SetState(key == _viewKey, Cfg.WeatherCity is { } d && WeatherCities.Key(d) == key, animate: true);
        ShowSelected();
        if (Due(_viewKey)) _ = Fetch(city);
    }

    private void MakeDefault(WeatherCity city)
    {
        if (!WeatherCities.SetDefault(Cfg, city)) return;
        Hub.Store.Save();
        ReconcileTiles();
    }

    private void RemoveCity(WeatherCity city)
    {
        var key = WeatherCities.Key(city);
        if (!WeatherCities.Remove(Cfg, city)) return;
        Hub.Store.Save();
        _cache.Remove(key);
        _failed.Remove(key);
        if (_viewKey == key) _viewKey = null;
        Refresh();
    }

    private void AddCity(WeatherCity pick)
    {
        WeatherCities.Sanitize(Cfg);
        var known = Cfg.WeatherFavorites.Any(c => WeatherCities.Same(c, pick));
        if (!known && !WeatherCities.Add(Cfg, pick))
        {
            Hint = L.T($"حداکثر {Fa.Digits(WeatherCities.MaxCities.ToString())} شهر؛ اول یکی از شهرها رو حذف کن.", $"At most {WeatherCities.MaxCities} cities; remove one first.");
            return;
        }
        Hub.Store.Save();
        _suggestions.Children.Clear();
        _search.Text = "";
        Hint = "";
        _viewKey = WeatherCities.Key(pick);
        Refresh();
    }

    private async Task Suggest()
    {
        if (_disabled || !_searchDisplayed || Hub.WeatherModule.Acquire() is not { } client) return;
        var text = _search.Text.Trim();
        if (text.Length < 2) return;
        CancelSearch();
        var request = new CancellationTokenSource();
        _searchCts = request;
        _searchPending = true;
        var ct = request.Token;
        var persian = text.Any(c => c is >= '؀' and <= 'ۿ');
        Hint = L.T("در حال جستجو…", "Searching…");
        try
        {
            var found = Hub.Demo ? DemoCities(text) : await client.SearchAsync(text, persian || !L.En, ct);
            if (_disabled || ct.IsCancellationRequested || client.Lifetime.IsCancellationRequested) return;
            _suggestions.Children.Clear();
            Hint = found.Count == 0 ? L.T("شهری با این اسم پیدا نشد.", "No place found with that name.") : "";
            foreach (var city in found)
            {
                var pick = city;
                var button = new Button
                {
                    Style = St("Btn"), HorizontalContentAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 6, 0, 0),
                    Padding = new Thickness(14, 9, 14, 9),
                    Content = new StackPanel
                    {
                        Children =
                        {
                            new TextBlock { Text = pick.Name, FontWeight = FontWeights.SemiBold, Style = St("Body") },
                            new TextBlock { Text = pick.Subtitle, Style = St("Label") },
                        },
                    },
                };
                button.Click += (_, _) => AddCity(pick);
                _suggestions.Children.Add(button);
            }
            NetFx.RiseChildren(_suggestions, 6, 8, 0.4);
        }
        catch (OperationCanceledException)
        {
            // a newer search replaced this one
        }
        catch (Exception ex)
        {
            if (_disabled || ct.IsCancellationRequested || client.Lifetime.IsCancellationRequested) return;
            Log.Write($"weather search: {ex.Message}");
            Hint = L.T("به سرویس هواشناسی وصل نشد. اینترنت یا پروکسی رو چک کن.", "Could not reach the weather service. Check the internet or proxy.");
        }
        finally
        {
            if (ReferenceEquals(request, _searchCts))
            {
                _searchCts = null;
                _searchPending = false;
                request.Dispose();
            }
        }
    }

    /// <summary>A saved-city row. The selected city exposes its management actions.</summary>
    private sealed class CityTile
    {
        private readonly WeatherPage _page;
        private readonly WeatherCity _city;
        private readonly TextBlock _name = new() { FontWeight = FontWeights.SemiBold, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, Style = St("Body") };
        private readonly TextBlock _star = new() { Text = "★", Foreground = Res("Accent"), FontSize = 13, Margin = new Thickness(0, 0, 6, 0), Visibility = Visibility.Collapsed };
        private readonly TextBlock _temp = new() { FontSize = 24, FontWeight = FontWeights.Light, Foreground = Res("Text"), FlowDirection = FlowDirection.LeftToRight, VerticalAlignment = VerticalAlignment.Center };
        private readonly ContentControl _icon = new() { IsTabStop = false };
        private readonly TextBlock _range = new() { Style = St("Label"), FontSize = 11, FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Left };
        private readonly TextBlock _cond = new() { Style = St("Label"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) };
        private readonly StackPanel _actions = new() { Orientation = Orientation.Horizontal, ClipToBounds = true, MaxHeight = 0, Opacity = 0, Margin = new Thickness(0, 0, 0, 0) };
        private readonly Button _default;
        private readonly Border _frame;
        private bool _selected;

        public Border Root => _frame;

        public CityTile(WeatherPage page, WeatherCity city)
        {
            _page = page;
            _city = city;
            _name.Text = city.Name;
            _name.ToolTip = city.Title;
            _frame = new Border
            {
                VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 0, 6), Padding = new Thickness(10, 6, 10, 6), CornerRadius = new CornerRadius(10),
                Background = Res("Card2Fill"), BorderThickness = new Thickness(1), BorderBrush = Brushes.Transparent, Cursor = Cursors.Hand, Focusable = true,
                FlowDirection = Flow,
            };
            var head = new StackPanel { Orientation = Orientation.Horizontal };
            head.Children.Add(_star);
            head.Children.Add(_name);
            AutomationProperties.SetName(_frame, city.Title);
            var main = new DockPanel { LastChildFill = false, VerticalAlignment = VerticalAlignment.Center };
            _icon.VerticalAlignment = VerticalAlignment.Center;
            _icon.Margin = new Thickness(0, 0, 8, 0);
            main.Children.Add(_icon);
            main.Children.Add(_temp);
            _default = new Button { Style = St("Btn"), Padding = new Thickness(10, 4, 10, 4), FontSize = 12, Margin = new Thickness(0, 0, 6, 0), Content = L.T("پیش‌فرض", "Make default") };
            _default.Click += (_, _) => _page.MakeDefault(_city);
            var remove = new Button { Style = St("Btn"), Padding = new Thickness(10, 4, 10, 4), FontSize = 12, Content = L.T("حذف", "Remove") };
            remove.Click += (_, _) => _page.RemoveCity(_city);
            _actions.Children.Add(_default);
            _actions.Children.Add(remove);
            var stack = new StackPanel();
            var columns = new Grid();
            columns.ColumnDefinitions.Add(new ColumnDefinition());
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var cityText = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) };
            cityText.Children.Add(head);
            cityText.Children.Add(_range);
            cityText.Children.Add(_cond);
            columns.Children.Add(cityText);
            Grid.SetColumn(main, 1);
            columns.Children.Add(main);
            stack.Children.Add(columns);
            var actionsHost = new Border { Child = _actions, Margin = new Thickness(0, 8, 0, 0) };
            _cond.Visibility = Visibility.Collapsed;
            actionsHost.Visibility = Visibility.Collapsed;
            _host = actionsHost;
            stack.Children.Add(actionsHost);
            _frame.Child = stack;
            _frame.MouseLeftButtonUp += (_, e) =>
            {
                if (e.Handled) return;
                _page.Choose(_city);
            };
            _frame.KeyDown += (_, e) =>
            {
                if (!ReferenceEquals(e.OriginalSource, _frame) || e.Key is not (Key.Space or Key.Enter)) return;
                _page.Choose(_city);
                e.Handled = true;
            };
            Update(null, false);
        }

        private readonly Border _host;
        private bool _rendered, _lastFailed;
        private WeatherReport? _lastReport;
        private string? _lastTheme;

        public void Update(WeatherReport? r, bool failed)
        {
            if (_rendered && ReferenceEquals(r, _lastReport) && failed == _lastFailed && _lastTheme == Ui.Theme.Key) return;
            (_rendered, _lastReport, _lastFailed, _lastTheme) = (true, r, failed, Ui.Theme.Key);
            if (r is null)
            {
                _icon.Content = WeatherArt.Glyph(failed ? "Signal" : "Clock", 18, Res("Muted"));
                _temp.Text = "—";
                _range.Text = failed ? L.T("آفلاین", "Offline") : L.T("در حال دریافت…", "Loading…");
                _cond.Text = "";
                return;
            }
            var now = r.Now;
            _icon.Content = WeatherArt.Condition(now.Code, now.IsDay, 23);
            _temp.Text = Temp(now.Temp);
            var today = r.Days.FirstOrDefault();
            _range.Text = today is null ? "" : $"↑{Temp(today.Max)}  ↓{Temp(today.Min)}" + (failed ? "  ·  " + L.T("قدیمی", "stale") : "");
            _cond.Text = WeatherCodes.Text(now.Code);
        }

        public void SetState(bool selected, bool isDefault, bool animate)
        {
            _star.Visibility = isDefault ? Visibility.Visible : Visibility.Collapsed;
            _default.Visibility = isDefault ? Visibility.Collapsed : Visibility.Visible;
            _frame.BorderBrush = selected ? Res("Accent") : Brushes.Transparent;
            _frame.Background = selected ? Res("AccentSoft") : Res("Card2Fill");
            if (selected == _selected && animate) return;
            _selected = selected;
            var height = selected ? 34.0 : 0.0;
            var tween = animate && Motion.Enabled;
            if (selected)
            {
                _cond.Visibility = _host.Visibility = Visibility.Visible;
            }
            if (!tween)
            {
                _actions.BeginAnimation(MaxHeightProperty, null);
                _actions.BeginAnimation(OpacityProperty, null);
                _actions.MaxHeight = height;
                _actions.Opacity = selected ? 1 : 0;
                if (!selected) _cond.Visibility = _host.Visibility = Visibility.Collapsed;
                return;
            }
            var span = TimeSpan.FromMilliseconds(selected ? 320 : 240);
            _actions.BeginAnimation(MaxHeightProperty, new DoubleAnimation(height, span) { EasingFunction = Fx.Out });
            var fade = new DoubleAnimation(selected ? 1 : 0, span);
            if (!selected)
                fade.Completed += (_, _) =>
                {
                    if (!_selected) _cond.Visibility = _host.Visibility = Visibility.Collapsed;
                };
            _actions.BeginAnimation(OpacityProperty, fade);
        }
    }

    internal static string Temp(double t) => Fa.Digits(Math.Round(t).ToString("0", System.Globalization.CultureInfo.InvariantCulture)) + "°";

    private static string Num(double v, string format = "0") => Fa.Digits(v.ToString(format, System.Globalization.CultureInfo.InvariantCulture));

    private void Draw()
    {
        if (_report is null)
        {
            Footer = _error ?? "";
            return;
        }
        var r = _report;
        // Hub changes can call Refresh even when the forecast has not changed.
        // Rebuilding the whole hourly/daily tree (and reanimating the temperature)
        // is unnecessary; watch the error/footer separately and force a redraw on
        // actual data/theme/language/date changes or after the projection was released.
        var sig = WeatherCities.Key(r.City) + "|" + r.Fetched.Ticks + "|" + Ui.Theme.Key + "|" + L.En + "|" + DateTime.Today.Ticks;
        var fresh = sig != _drawSig;
        var cards = new[] { _detailCard, _hourCard, _dayCard };
        var wasHidden = cards.Select(c => c.Visibility != Visibility.Visible).ToArray();
        if (!fresh && !wasHidden.Any(hidden => hidden) && _heroText.Children.Count > 0)
        {
            UpdateFooter(r);
            return;
        }
        _drawSig = sig;
        foreach (var c in cards) c.Visibility = Visibility.Visible;
        var now = r.Now;
        _scene.Set(WeatherCodes.SkyOf(now.Code), now.IsDay);

        var white = Brushes.White;
        TextBlock T(string text, double size, FontWeight? weight = null, double opacity = 1) => new()
        {
            Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal, Foreground = white, Opacity = opacity,
            TextWrapping = TextWrapping.Wrap,
        };
        _heroText.Children.Clear();
        var current = T(L.T("وضعیت فعلی", "Current conditions"), 12, FontWeights.SemiBold, .85);
        current.Foreground = Brushes.LightCyan;
        current.Margin = new Thickness(0, 0, 0, 5);
        _heroText.Children.Add(current);
        _heroText.Children.Add(T(r.City.Title, 26, FontWeights.SemiBold));
        _tempText.HorizontalAlignment = HorizontalAlignment.Left;
        NetFx.Count(_tempText, Math.Round(now.Temp), Temp, 700);
        _heroText.Children.Add(_tempText);
        var condition = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        var conditionGlyph = WeatherArt.Condition(now.Code, now.IsDay, 23, onSky: true);
        conditionGlyph.Margin = new Thickness(0, 0, 8, 0);
        condition.Children.Add(conditionGlyph);
        condition.Children.Add(T(WeatherCodes.Text(now.Code), 17, FontWeights.SemiBold));
        _heroText.Children.Add(condition);
        var today = r.Days.FirstOrDefault();
        string Lt(double t) => "\u200E" + Temp(t) + "\u200E";
        var extra = L.T($"احساس واقعی {Lt(now.Feels)}", $"Feels like {Lt(now.Feels)}");
        if (today is not null) extra += L.T($"   ·   بیشینه {Lt(today.Max)}   کمینه {Lt(today.Min)}", $"   ·   High {Lt(today.Max)}   Low {Lt(today.Min)}");
        _heroText.Children.Add(T(extra, 14, opacity: 0.92));
        _heroText.FlowDirection = Flow;

        // details
        _details.Children.Clear();
        var grid = new UniformGrid { Columns = 2, Margin = new Thickness(-4, -4, -4, 0), FlowDirection = Flow };
        grid.SizeChanged += (_, e) => grid.Columns = e.NewSize.Width > 760 ? 4 : 2;
        void Tile(string icon, string label, string value)
        {
            var box = new Border { Style = St("Card"), Margin = new Thickness(4), Padding = new Thickness(12, 10, 12, 10),
                CornerRadius = new CornerRadius(11), Background = Res("Card2Fill") };
            var stack = new StackPanel();
            var caption = new DockPanel();
            var metricGlyph = WeatherArt.Glyph(icon, 14, Res("HueB"));
            metricGlyph.Margin = new Thickness(0, 0, 7, 0);
            caption.Children.Add(metricGlyph);
            caption.Children.Add(new TextBlock { Text = label, Style = St("Label"), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
            stack.Children.Add(caption);
            // Values mix digits with Latin units (km/h, hPa): lay them out left-to-right so the order stays readable.
            stack.Children.Add(new TextBlock
            {
                Text = value, FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = Res("Text"), Margin = new Thickness(0, 6, 0, 0),
                TextWrapping = TextWrapping.Wrap, FlowDirection = FlowDirection.LeftToRight,
                HorizontalAlignment = HorizontalAlignment.Left,
            });
            box.Child = stack;
            grid.Children.Add(box);
        }
        Tile("Temp", L.T("احساس واقعی", "Feels like"), Temp(now.Feels));
        Tile("Drop", L.T("رطوبت", "Humidity"), Num(now.Humidity) + Pct);
        Tile("Wind", L.T($"باد ({WeatherCodes.Compass(now.WindDir)})", $"Wind ({WeatherCodes.Compass(now.WindDir)})"), $"{Num(now.WindKmh)} km/h");
        Tile("Dial", L.T("فشار", "Pressure"), $"{Num(now.PressureHpa)} hPa");
        Tile("Sun", L.T("پرتو فرابنفش", "UV index"), $"{Num(now.Uv, "0.#")} · {UvLevel(now.Uv)}");
        Tile("Cloud", L.T("پوشش ابر", "Cloud cover"), Num(now.CloudPercent) + Pct);
        if (today?.Sunrise is { } sr) Tile("Rise", L.T("طلوع", "Sunrise"), Fa.Clock(sr));
        if (today?.Sunset is { } ss) Tile("Set", L.T("غروب", "Sunset"), Fa.Clock(ss));
        _details.Children.Add(grid);
        if (fresh) NetFx.RiseChildren(grid, 8, 12, 0.55);

        // hours
        _hours.Children.Clear();
        foreach (var h in r.Hours)
        {
            var item = new Border
            {
                Width = 79, Margin = new Thickness(0, 0, 8, 6), Padding = new Thickness(6, 8, 6, 8), CornerRadius = new CornerRadius(10),
                Background = Res("Card2Fill"), BorderBrush = Res("CardRim"), BorderThickness = new Thickness(1),
                ToolTip = WeatherCodes.Text(h.Code),
            };
            Fx.Attach(item, 3, 0, 1, 1);
            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            stack.Children.Add(new TextBlock { Text = Fa.Clock(h.Time), Style = St("Label"), HorizontalAlignment = HorizontalAlignment.Center });
            var hourIcon = WeatherArt.Condition(h.Code, h.IsDay, 21);
            hourIcon.Margin = new Thickness(0, 6, 0, 6);
            stack.Children.Add(hourIcon);
            stack.Children.Add(new TextBlock { Text = Temp(h.Temp), FontWeight = FontWeights.SemiBold, Foreground = Res("Text"), HorizontalAlignment = HorizontalAlignment.Center, FlowDirection = FlowDirection.LeftToRight });
            var chance = RainChance(h.RainChance);
            chance.Margin = new Thickness(0, 4, 0, 0);
            chance.HorizontalAlignment = HorizontalAlignment.Center;
            stack.Children.Add(chance);
            item.Child = stack;
            _hours.Children.Add(item);
        }
        if (fresh) NetFx.RiseChildren(_hours, 14, 10, 0.5);

        // days
        _days.Children.Clear();
        var scale = ForecastTemperatureScale.From(r.Days.Select(d => (d.Min, d.Max)));
        bool rtl = Flow == FlowDirection.RightToLeft;
        if (r.Days.Count > 0) _days.Children.Add(TemperatureLegend(scale, rtl));
        var index = 0;
        foreach (var d in r.Days)
        {
            var row = new Grid { Margin = new Thickness(0, 5, 0, 5), FlowDirection = Flow };
            // Condition and the temperature group share the remaining width. On a narrow card the
            // temperature group gets its own row instead of clipping or disappearing.
            foreach (var w in new[]
            {
                new GridLength(79), new GridLength(29), new GridLength(1, GridUnitType.Star),
                new GridLength(53), new GridLength(1.65, GridUnitType.Star)
            }) row.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
            row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            void Put(UIElement e, int col)
            {
                Grid.SetColumn(e, col);
                row.Children.Add(e);
            }
            var title = index == 0 ? L.T("امروز", "Today") : Fa.DayName(d.Date.DayOfWeek);
            var nameBox = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            nameBox.Children.Add(new TextBlock { Text = title, Style = St("Body"), FontWeight = FontWeights.SemiBold });
            nameBox.Children.Add(new TextBlock { Text = Fa.Date(d.Date), Style = St("Label"), FontSize = 11 });
            Put(nameBox, 0);
            var dayIcon = WeatherArt.Condition(d.Code, true, 19);
            Put(dayIcon, 1);
            Put(new TextBlock { Text = WeatherCodes.Text(d.Code), Style = St("Label"), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap }, 2);
            Put(RainChance(d.RainChance), 3);
            var temperatures = new Grid { FlowDirection = Flow, VerticalAlignment = VerticalAlignment.Center };
            temperatures.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(38) });
            temperatures.ColumnDefinitions.Add(new ColumnDefinition());
            temperatures.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(38) });
            var minimum = new TextBlock { Text = DailyTemp(d.Min), Style = St("Label"), VerticalAlignment = VerticalAlignment.Center,
                FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Center };
            temperatures.Children.Add(minimum);
            var track = TemperatureTrack(scale?.Describe(d.Min, d.Max, rtl), TemperatureTip(d.Min, d.Max, scale), fresh && Motion.Enabled);
            Grid.SetColumn(track, 1); temperatures.Children.Add(track);
            var maximum = new TextBlock { Text = DailyTemp(d.Max), Style = St("Body"), FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center, FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Center };
            Grid.SetColumn(maximum, 2); temperatures.Children.Add(maximum);
            Put(temperatures, 4);
            bool compact = false;
            row.SizeChanged += (_, _) =>
            {
                bool next = row.ActualWidth < 390;
                if (next == compact) return;
                compact = next;
                row.ColumnDefinitions[4].Width = compact ? new GridLength(0) : new GridLength(1.65, GridUnitType.Star);
                Grid.SetRow(temperatures, compact ? 1 : 0);
                Grid.SetColumn(temperatures, compact ? 0 : 4);
                Grid.SetColumnSpan(temperatures, compact ? 5 : 1);
                temperatures.Margin = new Thickness(0, compact ? 4 : 0, 0, 0);
            };
            _days.Children.Add(row);
            if (++index < r.Days.Count) _days.Children.Add(new Border { Height = 1, Background = Res("Line"), Opacity = 0.5 });
        }
        if (fresh) NetFx.RiseChildren(_days, 16, 10, 0.5);
        if (fresh) Motion.Rise(_heroText, 0, 14, 0.7);
        // cards that were hidden until the first report arrived come in like the page's own blocks
        for (var i = 0; i < cards.Length; i++)
            if (wasHidden[i]) Motion.Rise(cards[i], i + 1);

        UpdateFooter(r);
    }

    private void UpdateFooter(WeatherReport r) =>
        Footer = (_error is null ? "" : _error + "\n")
            + L.T($"منبع: {r.Source} (سرویس متن‌باز و رایگان با اتصال امن HTTPS؛ داده‌ی مدل‌های سازمان‌های هواشناسی ملی) · آخرین به‌روزرسانی {Fa.Clock(r.Fetched)}",
                $"Source: {r.Source} (free open-source service over HTTPS, using national weather agencies' models) · updated {Fa.Clock(r.Fetched)}");

    private static string DailyTemp(double value) => double.IsFinite(value) ? Temp(value) : "—";

    // Fixed semantic blue/orange pair (contrast-adjusted for dark/light surfaces), instead of arbitrary theme accent hues.
    private static Color TemperatureColor(double fraction)
    {
        var cool = Ui.Theme.Light ? Color.FromRgb(0x23, 0x67, 0xB8) : Color.FromRgb(0x73, 0xC8, 0xFF);
        var warm = Ui.Theme.Light ? Color.FromRgb(0xB2, 0x5E, 0x00) : Color.FromRgb(0xFF, 0xC7, 0x64);
        byte Mix(byte a, byte b) => (byte)Math.Round(a + (b - a) * fraction);
        return Color.FromRgb(Mix(cool.R, warm.R), Mix(cool.G, warm.G), Mix(cool.B, warm.B));
    }

    private static string TemperatureTip(double low, double high, ForecastTemperatureScale? scale)
    {
        if (scale is not { } range || !double.IsFinite(low) || !double.IsFinite(high) || low > high)
            return L.T("بازه دمای معتبر در دسترس نیست.", "Valid temperature range unavailable.");
        return L.T($"کمینه: {DailyTemp(low)}، بیشینه: {DailyTemp(high)}\nمقیاس کل روزهای نمایش‌داده‌شده: {DailyTemp(range.Minimum)} تا {DailyTemp(range.Maximum)}",
            $"Low: {DailyTemp(low)}, high: {DailyTemp(high)}\nScale across shown days: {DailyTemp(range.Minimum)} to {DailyTemp(range.Maximum)}");
    }

    private static StackPanel TemperatureLegend(ForecastTemperatureScale? scale, bool rtl)
    {
        var legend = new StackPanel { Margin = new Thickness(0, 0, 0, 7) };
        legend.Children.Add(new TextBlock
        {
            Text = L.T("بازه دما (کمینه تا بیشینه)", "Temperature range (low to high)"),
            Style = St("Body"), FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap
        });
        legend.Children.Add(new TextBlock
        {
            Text = L.T("طول، جای نوار و رنگ آن روی مقیاس مشترک همهٔ روزهای نمایش‌داده‌شده است؛ ٪ کنار قطره احتمال بارش است.",
                "Bar length, position and colour share the scale across all shown days; the percentage beside the drop is precipitation chance."),
            Style = St("Label"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 5)
        });
        if (scale is { } range)
        {
            var legendRow = new Grid { FlowDirection = Flow, Margin = new Thickness(0, 2, 0, 2) };
            legendRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            legendRow.ColumnDefinitions.Add(new ColumnDefinition());
            legendRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            void Label(string text, string temp, int col)
            {
                var stack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                stack.Children.Add(new TextBlock { Text = text, Style = St("Label") });
                stack.Children.Add(new TextBlock { Text = temp, Style = St("Body"), FlowDirection = FlowDirection.LeftToRight,
                    Margin = new Thickness(5, 0, 5, 0), FontWeight = FontWeights.SemiBold });
                Grid.SetColumn(stack, col); legendRow.Children.Add(stack);
            }
            Label(L.T("سردتر", "Cooler"), DailyTemp(range.Minimum), 0);
            Label(L.T("گرم‌تر", "Warmer"), DailyTemp(range.Maximum), 2);
            var bar = new Border
            {
                Background = new LinearGradientBrush(TemperatureColor(rtl ? 1 : 0), TemperatureColor(rtl ? 0 : 1), 0),
                FlowDirection = FlowDirection.LeftToRight, Height = 7, CornerRadius = new CornerRadius(4),
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 5, 0)
            };
            if (range.Minimum == range.Maximum) bar.Background = new SolidColorBrush(TemperatureColor(.5));
            Grid.SetColumn(bar, 1); legendRow.Children.Add(bar);
            legend.Children.Add(legendRow);
        }
        return legend;
    }

    internal static Grid TemperatureTrack(TemperatureBar? bar, string tooltip, bool animate, Brush? trackBackground = null)
    {
        // Explicit physical coordinates avoid double-mirroring a gradient in a parent RTL Grid.
        var track = new Grid
        {
            Height = 8, Margin = new Thickness(5, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center,
            FlowDirection = FlowDirection.LeftToRight, ClipToBounds = true, ToolTip = tooltip
        };
        AutomationProperties.SetName(track, tooltip);
        track.Children.Add(new Border { Background = trackBackground ?? Res("Line"), CornerRadius = new CornerRadius(4) });
        if (bar is not { } layout) return track;
        var canvas = new Canvas { ClipToBounds = true, IsHitTestVisible = false };
        var fill = new Border
        {
            Width = 0, Height = 8, CornerRadius = new CornerRadius(4),
            Background = new LinearGradientBrush(TemperatureColor(layout.LeftColorFraction), TemperatureColor(layout.RightColorFraction), 0)
        };
        canvas.Children.Add(fill);
        track.Children.Add(canvas);
        track.SizeChanged += (_, _) =>
        {
            var pixels = layout.Pixels(track.ActualWidth);
            Canvas.SetLeft(fill, pixels.Left); fill.Width = pixels.Width;
        };
        if (animate)
        {
            var grow = new ScaleTransform(1, 1);
            fill.RenderTransformOrigin = new Point(layout.AnimationOrigin, .5);
            fill.RenderTransform = grow;
            grow.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(900))
                { EasingFunction = Fx.Out, FillBehavior = FillBehavior.Stop });
        }
        return track;
    }

    private static StackPanel RainChance(int percent)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
            ToolTip = L.T("احتمال بارش", "Chance of precipitation") };
        var drop = WeatherArt.Glyph("Drop", 10, Res("HueB"));
        drop.Margin = new Thickness(0, 0, 4, 0);
        row.Children.Add(drop);
        row.Children.Add(new TextBlock { Text = Num(percent) + Pct, FontSize = 11, Foreground = Res("Muted"), FlowDirection = FlowDirection.LeftToRight });
        return row;
    }

    private static string UvLevel(double uv) => uv switch
    {
        < 3 => L.T("کم", "Low"),
        < 6 => L.T("متوسط", "Moderate"),
        < 8 => L.T("زیاد", "High"),
        < 11 => L.T("خیلی زیاد", "Very high"),
        _ => L.T("شدید", "Extreme"),
    };

    // ---- demo data (screenshots / --demo): no network --------------------------------------------

    private static List<WeatherCity> DemoCities(string text) =>
    [
        new() { Name = text, Region = "تهران", Country = "ایران", Latitude = 35.69, Longitude = 51.42 },
    ];

    /// <summary>Test aid (--weather-code N [--weather-night]): which sky the demo report shows.</summary>
    public static int? DemoCode { get; set; }
    public static bool DemoNight { get; set; }

    internal static WeatherReport DemoReport(WeatherCity city)
    {
        var now = DateTime.Now;
        var shift = Math.Abs((int)(city.Latitude * 10)) % 9 - 4; // demo: each city a little different
        var hours = Enumerable.Range(0, 24).Select(i => new WeatherHour(now.Date.AddHours(now.Hour + i), 22 - Math.Abs(12 - (now.Hour + i) % 24) * 0.8, i % 7 == 3 ? 61 : 2, i % 7 == 3 ? 60 : 5, (now.Hour + i) % 24 is >= 6 and < 19)).ToList();
        int[] codes = [0, 2, 3, 61, 63, 71, 95, 45];
        var days = Enumerable.Range(0, 8).Select(i => new WeatherDay(now.Date.AddDays(i), 18 + (i * 3) % 9, 6 + (i * 2) % 7, codes[i % codes.Length], i % 3 == 0 ? 5 : 55, i % 3 == 0 ? 0 : 3.4, 18, 6,
            now.Date.AddDays(i).AddHours(6.5), now.Date.AddDays(i).AddHours(17.8))).ToList();
        return new WeatherReport(city, now, new WeatherNow(21 + shift, 19.5 + shift, 42, 14, 290, 1015, 35, 0, !DemoNight, DemoCode ?? 2, 6), hours, days, WeatherClient.SourceName) { ObservedAt = now };
    }
}
