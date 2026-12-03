using System.Windows;
using System.Windows.Controls;
using Shabpa.Core;
using Shabpa.Kit;

namespace Shabpa.Pages;

/// <summary>«حافظه» (a tab of «کنترل سیستم»): how full the RAM is, two buttons to free it, and the automatic threshold.
/// Glass Depth: usage ring card, automatic card, two action cards, result line, advice.</summary>
public sealed class MemoryPage : PageBase
{
    private readonly RingGauge _ring = new() { Width = 176, Height = 176, ViewSize = 200, RingRadius = 84, Thickness = 12, Ticks = false, Knob = false };
    private readonly TextBlock _used = new() { FontSize = 44, FontWeight = FontWeights.Bold, FlowDirection = FlowDirection.LeftToRight, LineHeight = 52, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, Text = "—", Foreground = Res("Text"), HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _total = new() { FontSize = 15, FontWeight = FontWeights.SemiBold, FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Left, Foreground = Res("Muted") };
    private readonly TextBlock _free = new() { FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Res("Muted") };
    private readonly TextBlock _cache = new() { FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Res("Muted") };
    private readonly TextBlock _cacheHint = new() { Style = St("Body"), Margin = new Thickness(0, 10, 0, 0) };
    private readonly Button _trim, _cacheButton;
    private readonly Border _result = new() { CornerRadius = new CornerRadius(14), Padding = new Thickness(16, 11, 16, 11), Margin = new Thickness(8, 0, 8, 0), Visibility = Visibility.Collapsed };
    private readonly TextBlock _resultText = new() { FontSize = 14, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap };
    private readonly WrapPanel _auto = new();
    private readonly Grid _root = ListUi.PageGrid(4);
    private readonly GlassCard _usageCard;
    private readonly FrameworkElement _autoCard, _trimCard, _cacheCard, _tip, _progCard;
    private readonly StackPanel _progRows = new();
    private readonly TextBlock _progStatus = new() { Style = St("Label"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
    private int _progTick = 99;
    private bool _progBusy;
    private bool? _wide;
    private bool _first = true;

    public override string PageTitle => L.T("حافظه", "Memory");
    public override string PageSubtitle => L.T("ببین رم چقدر پره و هر وقت خواستی خالی‌اش کن.", "See how full the RAM is and free it up when you want.");

    public MemoryPage()
    {
        _trim = ListUi.Btn("ram", L.T("خالی کردن رم", "Free up RAM"), "BtnPrimary", () => Start(false));
        _cacheButton = ListUi.Btn("ram", L.T("خالی کردن کش رم", "Clear RAM cache"), "BtnPrimary", () => Start(true));

        // usage: ring with the percentage, total, free / cache pills
        var ringBox = new Grid { Width = 176, Height = 176, Margin = new Thickness(0, 0, 28, 0), VerticalAlignment = VerticalAlignment.Center };
        ringBox.Children.Add(_ring);
        var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        mid.Children.Add(_used);
        mid.Children.Add(new TextBlock { Text = L.T("رم در حال استفاده", "RAM in use"), Style = St("Label"), FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center });
        ringBox.Children.Add(mid);

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(SystemArtwork.TitleRow(NetParts.Title(L.T("مصرف حافظه", "Memory usage")), "memory", "HueA"));
        _total.Margin = new Thickness(0, 6, 0, 12);
        info.Children.Add(_total);
        var pills = new WrapPanel();
        var freePill = new Border { Style = St("Pill"), Margin = new Thickness(0, 0, 8, 6), Child = _free };
        var cachePill = new Border
        {
            Style = St("Pill"), Margin = new Thickness(0, 0, 8, 6), Child = _cache,
            ToolTip = L.T("حافظه‌ای که ویندوز برای باز شدن سریع‌تر برنامه‌ها نگه داشته؛ هر وقت لازم بشه خودش آزادش می‌کنه.", "Memory Windows keeps so apps reopen faster; it releases it by itself when needed."),
        };
        pills.Children.Add(freePill);
        pills.Children.Add(cachePill);
        info.Children.Add(pills);
        var usage = new Grid();
        usage.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        usage.ColumnDefinitions.Add(new ColumnDefinition());
        usage.Children.Add(ringBox);
        Grid.SetColumn(info, 1);
        usage.Children.Add(info);
        _usageCard = new GlassCard { Padding = new Thickness(28, 24, 28, 24), Margin = new Thickness(8), Child = usage };
        SystemArtwork.Apply(_usageCard, "memory", .68);

        // automatic
        var (autoCard, auto) = K.Card(L.T("خودکار", "Automatic"));
        auto.Children.Add(new TextBlock { Text = L.T("وقتی رم از این حد پرتر شد، خودش خالی‌اش کنه (حداکثر هر ۱۰ دقیقه یک بار):", "Free up RAM by itself when usage passes this level (at most once every 10 minutes):"), Style = St("Body"), Margin = new Thickness(0, 6, 0, 12) });
        auto.Children.Add(_auto);
        autoCard.Margin = new Thickness(8);
        _autoCard = autoCard;
        Chips(_auto, [(0, L.T("خاموش", "Off")), (80, L.T("۸۰٪", "80%")), (90, L.T("۹۰٪", "90%")), (95, L.T("۹۵٪", "95%"))], Hub.Settings.AutoTrimPercent, v =>
        {
            Hub.Settings.AutoTrimPercent = v;
            Hub.Store.Save();
        });

        // the two actions
        _trimCard = ActionCard("ram", "HueA", L.T("خالی کردن رم", "Free up RAM"),
            new TextBlock { Text = L.T("حافظه‌ی بلااستفاده‌ی برنامه‌های باز رو از رم بیرون می‌کشه. برنامه‌ها بسته نمی‌شن؛ فقط دفعه‌ی اول که سراغشون بری یه لحظه کندترن.", "Pushes the idle memory of running apps out of RAM. Nothing is closed; apps are just a touch slower the first time you return to them."), Style = St("Body"), Margin = new Thickness(0, 10, 0, 0) },
            _trim);
        _cacheCard = ActionCard("cpu", "HueC", L.T("خالی کردن کش رم", "Clear RAM cache"), _cacheHint, _cacheButton);

        _result.Child = _resultText;
        _tip = new TextBlock
        {
            Style = St("Tip"), Margin = new Thickness(12, 4, 12, 0),
            Text = L.T("ویندوز خودش رم رو مدیریت می‌کنه و رمِ پر به‌خودی‌خود بد نیست. این دکمه‌ها وقتی به درد می‌خورن که قبل از یه بازی یا برنامه‌ی سنگین بخوای جا باز کنی، یا کش بعد از یه کار سنگین خالی نشده باشه.",
                "Windows manages RAM on its own, and full RAM is not bad in itself. These buttons help when you want room before a game or heavy app, or when the cache did not shrink after heavy work."),
        };

        var (progCard, prog) = K.Card(L.T("برنامه‌هایی که بیشترین رم رو می‌گیرن", "Programs using the most memory"),
            L.T("«سبک کن» حافظه‌ی بلااستفاده‌ی همون برنامه رو آزاد می‌کنه و چیزی بسته نمی‌شه. «ببند» مثل زدن ضربدر پنجره‌ست و اگه کار ذخیره‌نشده داشته باشه خودش می‌پرسه. بخش‌های ویندوز و برنامه‌های امنیتی اینجا بسته نمی‌شن.",
                "“Trim” frees the idle memory of that program and closes nothing. “Close” is like clicking the window's X and the program asks about unsaved work. Parts of Windows and security programs cannot be closed here."));
        prog.Children.Add(_progRows);
        prog.Children.Add(_progStatus);
        progCard.Margin = new Thickness(8);
        _progCard = progCard;

        foreach (var e in new[] { _usageCard, _autoCard, _trimCard, _cacheCard, _result, _progCard, _tip }) _root.Children.Add(e);
        Content = _root;
        SizeChanged += (_, e) => ApplyLayout(e.NewSize.Width > 900);
        ApplyLayout(true);
        While<Action<MemoryResult, bool>>(h => Hub.MemoryCleaned += h, h => Hub.MemoryCleaned -= h, OnCleaned);
    }

    private static GlassCard ActionCard(string icon, string hue, string title, UIElement body, Button button)
    {
        var head = new StackPanel { Orientation = Orientation.Horizontal };
        head.Children.Add(new IconBadge(icon, hue, 36, 18, 11));
        head.Children.Add(new TextBlock { Text = title, Style = St("H2"), FontSize = 15, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) });
        var stack = new StackPanel();
        stack.Children.Add(head);
        stack.Children.Add(body);
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.Margin = new Thickness(0, 16, 0, 0);
        button.Padding = new Thickness(20, 11, 20, 11);
        stack.Children.Add(button);
        return new GlassCard { Margin = new Thickness(8), Child = stack };
    }

    private void ApplyLayout(bool wide)
    {
        if (_wide == wide) return;
        _wide = wide;
        while (_root.RowDefinitions.Count < 7) _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        if (wide)
        {
            ListUi.Place(_usageCard, 0, 0, 7);
            ListUi.Place(_autoCard, 0, 7, 5);
            ListUi.Place(_trimCard, 1, 0, 6);
            ListUi.Place(_cacheCard, 1, 6, 6);
            ListUi.Place(_result, 2, 0, 12);
            ListUi.Place(_progCard, 3, 0, 12);
            ListUi.Place(_tip, 4, 0, 12);
        }
        else
        {
            ListUi.Place(_usageCard, 0, 0, 12);
            ListUi.Place(_autoCard, 1, 0, 12);
            ListUi.Place(_trimCard, 2, 0, 12);
            ListUi.Place(_cacheCard, 3, 0, 12);
            ListUi.Place(_result, 4, 0, 12);
            ListUi.Place(_progCard, 5, 0, 12);
            ListUi.Place(_tip, 6, 0, 12);
        }
    }

    public override void Refresh()
    {
        _cacheButton.IsEnabled = Hub.CanLimit && !Hub.Cleaning;
        _trim.IsEnabled = !Hub.Cleaning;
        _cacheHint.Text = L.T("حافظه‌ای که ویندوز «محض احتیاط» از فایل‌ها و برنامه‌های قبلی نگه داشته رو آزاد می‌کنه.", "Releases the memory Windows keeps “just in case” from earlier files and apps.")
                          + (Hub.CanLimit ? "" : " " + L.T("به دسترسی ادمین نیاز داره (دکمه‌اش توی «پایداری پینگ» هست).", "Needs admin rights (the button is on the “Ping stability” page)."));
        Show();
        _progTick = 99;
        LoadPrograms();
    }

    public override void OnTick(SensorSnapshot s)
    {
        Show();
        if (++_progTick >= 5) LoadPrograms();      // the list is re-read every few seconds, not every tick
    }

    private void Show()
    {
        var memory = Hub.Memory;
        if (memory.Total <= 0) return;
        var percent = memory.UsedPercent;
        var suffix = L.En ? "%" : "٪";
        Mo.Count(_used, percent, v => Fa.Digits($"{v:0}") + suffix, 700);
        _total.Text = $"{Fa.Bytes(memory.Used)} / {Fa.Bytes(memory.Total)}";
        _ring.ArcBrush = percent >= 90 ? Res("Red") : percent >= 75 ? Res("Gold") : null;
        if (_first)
        {
            _first = false;
            _ring.AnimateTo(percent / 100);
        }
        else _ring.AnimateTo(percent / 100, 700);
        _free.Text = ListUi.Ltr(L.T($"آزاد {Fa.Bytes(memory.Available)}", $"Free {Fa.Bytes(memory.Available)}"));
        _cache.Text = ListUi.Ltr(L.T($"کش {Fa.Bytes(memory.Standby)}", $"Cache {Fa.Bytes(memory.Standby)}"));
    }

    private void LoadPrograms()
    {
        if (_progBusy) return;
        _progBusy = true;
        _progTick = 0;
        _ = Task.Run(() =>
        {
            List<ProgramRow> rows;
            try { rows = ProcessList.Top(8); } catch (Exception ex) { Log.Write($"program list: {ex.GetType().Name}"); rows = []; }
            Dispatcher.BeginInvoke(() =>
            {
                _progBusy = false;
                DrawPrograms(rows);
            });
        });
    }

    private void DrawPrograms(List<ProgramRow> rows)
    {
        _progRows.Children.Clear();
        var first = true;
        foreach (var r in rows)
        {
            var title = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 7, 12, 7) };
            title.Children.Add(new TextBlock { Text = r.Name + (r.Count > 1 ? $"  ×{Fa.Digits(r.Count.ToString())}" : ""), FontWeight = FontWeights.SemiBold, FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Left });   // Left is the start edge in both directions
            if (r.Title.Length > 0) title.Children.Add(new TextBlock { Text = r.Title, Style = St("Label"), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 380, HorizontalAlignment = HorizontalAlignment.Left, FlowDirection = FlowDirection.LeftToRight });

            var size = new TextBlock { Text = ListUi.Ltr(Fa.Bytes(r.Bytes)), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0), Foreground = Res("Muted") };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (r.Protected)
                buttons.Children.Add(new TextBlock { Text = L.T("بخشی از ویندوز یا امنیت", "Windows or security"), Style = St("Label"), VerticalAlignment = VerticalAlignment.Center });
            else
            {
                var row = r;
                buttons.Children.Add(ListUi.Btn(null, L.T("سبک کن", "Trim"), "Btn", () => TrimProgram(row)));
                var close = ListUi.Btn(null, L.T("ببند", "Close"), "Btn", () => CloseProgram(row));
                close.Margin = new Thickness(8, 0, 0, 0);
                buttons.Children.Add(close);
            }

            var grid = new Grid { MinHeight = 48 };
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(title);
            Grid.SetColumn(size, 1);
            grid.Children.Add(size);
            Grid.SetColumn(buttons, 2);
            grid.Children.Add(buttons);
            if (!first) grid.Children.Add(new Border { Height = 1, Background = Res("Line"), VerticalAlignment = VerticalAlignment.Top });
            first = false;
            _progRows.Children.Add(grid);
        }
    }

    private void TrimProgram(ProgramRow row)
    {
        _ = Task.Run(() =>
        {
            var before = MemoryCleaner.Read().Available;
            var count = row.Pids.Sum(pid => MemoryCleaner.TrimEach(pid));
            var after = MemoryCleaner.Read().Available;
            Dispatcher.BeginInvoke(() =>
            {
                Mo.Say(_progStatus, count > 0
                    ? L.T($"«{row.Name}» سبک شد؛ حدود {Fa.Bytes(Math.Max(0, after - before))} رم آزاد شد.", $"“{row.Name}” was trimmed; about {Fa.Bytes(Math.Max(0, after - before))} of RAM was freed.")
                    : L.T($"به «{row.Name}» دسترسی نداشتم؛ چیزی عوض نشد.", $"I could not reach “{row.Name}”; nothing changed."));
                _progTick = 99;
            });
        });
    }

    private void CloseProgram(ProgramRow row)
    {
        if (!Ask(L.T($"«{row.Name}» بسته بشه؟", $"Close “{row.Name}”?"),
                L.T("مثل زدن ضربدر پنجره‌ش بهش گفته می‌شه ببنده. اگه کار ذخیره‌نشده داشته باشه خودش می‌پرسه.", "It is asked to close like clicking the X of its window. If it has unsaved work it asks you itself."),
                L.T("ببند", "Close"))) return;
        _ = Task.Run(() =>
        {
            var outcome = ProcessList.Close(row.Name);
            Dispatcher.BeginInvoke(() =>
            {
                switch (outcome)
                {
                    case CloseOutcome.Closed:
                        Mo.Say(_progStatus, L.T($"«{row.Name}» بسته شد.", $"“{row.Name}” was closed."));
                        break;
                    case CloseOutcome.StillRunning:
                        if (Ask(L.T($"«{row.Name}» هنوز بازه. با زور بسته بشه؟", $"“{row.Name}” is still open. End it by force?"),
                                L.T("بسته‌شدن اجباری یعنی کار ذخیره‌نشده‌ی اون برنامه از بین می‌ره.", "Ending it by force loses any unsaved work in that program."),
                                L.T("اجباری ببند", "End by force"), danger: true))
                            _ = Task.Run(() =>
                            {
                                var ended = ProcessList.ForceClose(row.Name);
                                Dispatcher.BeginInvoke(() =>
                                {
                                    Mo.Say(_progStatus, ended > 0 ? L.T($"«{row.Name}» بسته شد.", $"“{row.Name}” was ended.") : L.T($"«{row.Name}» بسته نشد (ویندوز اجازه نداد).", $"“{row.Name}” could not be ended (Windows did not allow it)."));
                                    _progTick = 99;
                                });
                            });
                        break;
                    case CloseOutcome.Protected:
                        Mo.Say(_progStatus, L.T("این برنامه از ویندوز یا امنیته و اینجا بسته نمی‌شه.", "That is part of Windows or security and cannot be closed here."));
                        break;
                    default:
                        Mo.Say(_progStatus, L.T("دیگه باز نیست.", "It is not running any more."));
                        break;
                }
                _progTick = 99;
            });
        });
    }

    private void Result(string text, string tint)
    {
        var wasHidden = _result.Visibility != Visibility.Visible;
        _result.Visibility = Visibility.Visible;
        _result.Background = Res(tint == "Muted" ? "Line" : tint + "Soft");
        _resultText.Foreground = Res(tint);
        text = ListUi.Ltr(text);
        var changed = _resultText.Text != text;
        _resultText.Text = text;
        if (wasHidden || changed) Mo.Flash(_result);
    }

    private void Start(bool cache)
    {
        _trim.IsEnabled = _cacheButton.IsEnabled = false;
        Result(L.T("در حال خالی کردن…", "Working…"), "Muted");
        Hub.CleanMemory(cache);
    }

    private void OnCleaned(MemoryResult result, bool cache)
    {
        if (result.Error is { } error)
        {
            Result(error == "needs-admin"
                ? L.T("خالی کردن کش به دسترسی ادمین نیاز داره.", "Clearing the cache needs admin rights.")
                : L.T($"انجام نشد: {error}", $"Failed: {error}"), "Red");
        }
        else
        {
            Result(cache
                ? L.T($"کش رم خالی شد؛ {Fa.Bytes(result.Freed)} آزاد شد.", $"RAM cache cleared; {Fa.Bytes(result.Freed)} freed.")
                : L.T($"{Fa.Bytes(result.Freed)} رم آزاد شد ({Fa.Digits(result.Processes.ToString())} برنامه سبک شدن).", $"{Fa.Bytes(result.Freed)} of RAM freed ({result.Processes} processes trimmed)."), "Green");
        }
        Refresh();
    }
}
