using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Shabpa.Core;

namespace Shabpa;

/// <summary>Independent, read-only safe-mode window. No normal UI theme modules or animation.</summary>
internal sealed class RecoveryWindow : Window
{
    private readonly string _folder;
    private readonly TextBox _report;
    private readonly TextBlock _status;
    private readonly Button _refresh, _copy;
    private readonly UniformGrid _metrics = new() { Columns = 3 };
    private string? _preview;
    private bool _reading, _closed;

    internal static void OpenProcess(bool english)
    {
        using var process = Process.Start(new ProcessStartInfo(
            Environment.ProcessPath ?? throw new InvalidOperationException("Shabpa executable path unavailable."),
            english ? "--safe-mode --lang en" : "--safe-mode --lang fa") { UseShellExecute = true })
            ?? throw new InvalidOperationException("Recovery did not start.");
    }

    public RecoveryWindow(string folder, Palette palette)
    {
        _folder = folder;
        // The supplied palette is selected from compiled, trusted definitions only. Its colour data
        // is used statically; premium scenes, wallpaper files and user preferences are not invoked.
        AddPalette(palette);
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/Shabpa;component/RecoveryTheme.xaml", UriKind.Relative)
        });
        Title = L.T("شب‌پا | حالت امن و بازیابی", "Shabpa | Safe recovery");
        FlowDirection = L.En ? FlowDirection.LeftToRight : FlowDirection.RightToLeft;
        Width = 820;
        Height = 690;
        MinWidth = 540;
        MinHeight = 570;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = BrushOf("RecoveryCanvas");
        Foreground = BrushOf("RecoveryTextBrush");
        FontFamily = (FontFamily)FindResource("RecoveryFont");
        FontSize = 13;
        FontWeight = FontWeights.Medium;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        // Keep normal OS window chrome: users can always move/close a recovery window.

        var root = new Grid { Margin = new Thickness(22) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new StackPanel();
        var heading = new Grid();
        heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        heading.ColumnDefinitions.Add(new ColumnDefinition());
        var badge = ShieldBadge();
        badge.Margin = new Thickness(0, 0, 14, 0);
        heading.Children.Add(badge);
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(Text(L.T("حالت امن و بازیابی", "Safe recovery"), "RecoveryTitle"));
        words.Children.Add(Text(L.T("شب‌پا · ابزار بازیابی مستقل", "Shabpa · Independent recovery tool"), "RecoveryLabel"));
        Grid.SetColumn(words, 1);
        heading.Children.Add(words);
        header.Children.Add(heading);

        var desc = Text(L.T("فقط شواهد هنگ را محلی می‌خواند؛ ماژول‌ها، انیمیشن و تغییر تنظیمات اجرا نمی‌شوند. نسخه اصلی خودبه‌خود متوقف نمی‌شود؛ در صورت نیاز خودت آن را ببند.",
            "Reads freeze evidence locally only. Modules, animations and system-setting changes are not started here. The original instance is not stopped automatically; close it yourself if needed."), "RecoveryBody");
        desc.Margin = new Thickness(0, 10, 0, 0);
        header.Children.Add(desc);
        _metrics.Margin = new Thickness(-3, 10, -3, 0);
        header.Children.Add(_metrics);
        ShowMetrics(null);
        var headerCard = Surface(header);
        headerCard.Background = BrushOf("RecoveryHero");
        headerCard.Margin = new Thickness(0, 0, 0, 12);
        root.Children.Add(headerCard);

        var content = new Grid();
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition());
        var reportHeader = new StackPanel();
        reportHeader.Children.Add(Text(L.T("گزارش محلی", "Local report"), "RecoveryHeading"));
        var review = Text(L.T("قبل از کپی، گزارش را مرور کن. هیچ داده‌ای خودکار ارسال نمی‌شود.",
            "Review the report before copying. Nothing is sent automatically."), "RecoveryLabel");
        review.Margin = new Thickness(0, 3, 0, 5);
        reportHeader.Children.Add(review);
        _status = Text("", "RecoveryLabel", "RecoveryAccent");
        _status.Margin = new Thickness(0, 0, 0, 8);
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        reportHeader.Children.Add(_status);
        content.Children.Add(reportHeader);

        _report = new TextBox
        {
            Style = StyleOf("RecoveryReport"),
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            AcceptsReturn = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MinHeight = 90,
            FlowDirection = FlowDirection.LeftToRight
        };
        // Keep technical log lines/paths LTR while the surrounding Persian interface is RTL.
        AutomationProperties.SetName(_report, L.T("متن گزارش محلی، فقط خواندنی", "Local evidence preview, read-only"));
        Grid.SetRow(_report, 1);
        content.Children.Add(_report);
        var reportCard = Surface(content);
        Grid.SetRow(reportCard, 1);
        root.Children.Add(reportCard);

        var actions = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        _refresh = ActionButton(L.T("تازه‌سازی گزارش", "Refresh evidence"), primary: true);
        _refresh.Click += async (_, _) => await RefreshAsync();
        _copy = ActionButton(L.T("کپی گزارش بازبینی‌شده", "Copy reviewed report"));
        _copy.IsEnabled = false;
        _copy.Click += (_, _) => CopyReviewed();
        var close = ActionButton(L.T("بستن", "Close"));
        close.Click += (_, _) => Close();
        foreach (var button in new[] { _refresh, _copy, close })
        {
            button.Margin = new Thickness(0, 0, 8, 4);
            actions.Children.Add(button);
        }
        Grid.SetRow(actions, 2);
        root.Children.Add(actions);
        Content = root;

        Loaded += async (_, _) => await RefreshAsync();
        Closed += (_, _) => { _closed = true; _preview = null; };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; Close(); }
        };
    }

    private Brush BrushOf(string key) => (Brush)FindResource(key);
    private Style StyleOf(string key) => (Style)FindResource(key);

    private void AddPalette(Palette palette)
    {
        Color C(string key)
        {
            uint rgb = GlassTokens.Rgb(palette.Colors[key]);
            return Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        }
        void Solid(string resource, string color) => Resources[resource] = new SolidColorBrush(C(color));
        Solid("RecoveryPanel", "Panel");
        Solid("RecoveryPanel2", "Panel2");
        Solid("RecoveryField", "Bg2");
        Solid("RecoveryLine", "Line");
        Solid("RecoveryTextBrush", "Text");
        Solid("RecoveryMuted", "Muted");
        Solid("RecoveryAccent", "Accent");
        Solid("RecoveryAccentSoft", "AccentSoft");
        Solid("RecoveryOnAccent", "OnAccent");
        Solid("RecoverySuccess", "Green");
        Solid("RecoveryWarning", "Red");
        Solid("RecoveryScrollBrush", "Faint");
        Resources["RecoveryHover"] = new SolidColorBrush(palette.Light
            ? Color.FromArgb(22, 0, 0, 0) : Color.FromArgb(27, 255, 255, 255));
        Resources["RecoveryCanvas"] = new LinearGradientBrush(C("Bg"), C("Bg2"), 125);
        Resources["RecoveryHero"] = new LinearGradientBrush(C("Panel2"), C("Panel"), 125);
        Resources["RecoveryAccentGradient"] = new LinearGradientBrush(C("Accent1"), C("Accent2"), 30);
    }

    private TextBlock Text(string text, string style, string? tint = null)
    {
        var block = new TextBlock { Text = text, Style = StyleOf(style) };
        if (tint is not null) block.Foreground = BrushOf(tint);
        return block;
    }

    private Border Surface(UIElement child, string style = "RecoveryCard") =>
        new() { Child = child, Style = StyleOf(style) };

    private Button ActionButton(string title, bool primary = false)
    {
        var button = new Button { Content = title, Style = StyleOf(primary ? "RecoveryPrimaryButton" : "RecoveryButton") };
        AutomationProperties.SetName(button, title);
        return button;
    }

    private Border ShieldBadge()
    {
        var glyph = new Grid { Width = 25, Height = 25 };
        glyph.Children.Add(new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 12,2 L 21,6 V 12 C 21,17 17,21 12,23 C 7,21 3,17 3,12 V 6 Z"),
            Stroke = BrushOf("RecoveryAccent"), StrokeThickness = 1.8, StrokeLineJoin = PenLineJoin.Round,
            Stretch = Stretch.Uniform
        });
        glyph.Children.Add(new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 7,12 L 10.5,15.5 L 17,9"),
            Stroke = BrushOf("RecoveryAccent"), StrokeThickness = 2, StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round
        });
        return new Border
        {
            Width = 49, Height = 49, CornerRadius = new CornerRadius(14),
            Background = BrushOf("RecoveryAccentSoft"), Child = glyph, VerticalAlignment = VerticalAlignment.Center
        };
    }

    private void ShowMetrics(RecoveryReport.Summary? result)
    {
        _metrics.Children.Clear();
        Metric(L.T("یافته‌های اخیر", "Recent entries"), result is null ? "—" : Fa.Digits(result.Lines.Count.ToString()),
            result?.Incomplete == true ? L.T("شواهد ناقص", "Incomplete evidence") : L.T("شواهد محلی", "Local evidence"),
            result?.Incomplete == true ? "RecoveryWarning" : "RecoveryAccent");
        Metric(L.T("آخرین نشانگر", "Last heartbeat"), result?.LastHeartbeat is { } time ? Fa.Digits(time.ToString("HH:mm:ss")) : "—",
            result?.LastHeartbeat is { } date ? Fa.Digits(date.ToString("yyyy-MM-dd")) : L.T("در دسترس نیست", "Unavailable"),
            "RecoveryAccent");
        Metric(L.T("حالت امن", "Safe recovery"), L.T("فقط خواندن", "Read-only"), L.T("بدون ارسال", "No sharing"), "RecoverySuccess");

        void Metric(string label, string value, string detail, string tint)
        {
            var body = new StackPanel();
            body.Children.Add(Text(label, "RecoveryLabel"));
            var main = Text(value, "RecoveryMetric", tint);
            main.Margin = new Thickness(0, 3, 0, 2);
            // The timestamp should stay left-to-right in both languages.
            if (value.Contains(':'))
            {
                main.FlowDirection = FlowDirection.LeftToRight;
                main.TextAlignment = L.En ? TextAlignment.Left : TextAlignment.Right;
            }
            body.Children.Add(main);
            body.Children.Add(Text(detail, "RecoveryLabel"));
            var card = Surface(body, "RecoveryMetricCard");
            card.Margin = new Thickness(3, 0, 3, 0);
            _metrics.Children.Add(card);
        }
    }

    private void SetStatus(string value, string tint = "RecoveryMuted")
    {
        _status.Text = value;
        _status.Foreground = BrushOf(tint);
    }

    private void CopyReviewed()
    {
        if (_preview is null || _reading || _closed) return;
        try
        {
            Clipboard.SetText(_preview);
            SetStatus(L.T("گزارش کپی شد؛ چیزی ارسال نشده.", "Report copied; nothing was sent."), "RecoverySuccess");
        }
        catch
        {
            SetStatus(L.T("کپی ممکن نبود. متن را انتخاب و کپی کن.", "Clipboard unavailable. Select and copy the text."), "RecoveryWarning");
        }
    }

    private async Task RefreshAsync()
    {
        if (_reading || _closed) return;
        _reading = true;
        _refresh.IsEnabled = false;
        _copy.IsEnabled = false;
        _preview = null;
        _report.Clear();
        ShowMetrics(null);
        SetStatus(L.T("در حال خواندن گزارش محلی…", "Reading local evidence…"), "RecoveryAccent");
        try
        {
            var result = await Task.Run(() => RecoveryReport.Read(_folder));
            if (_closed) return;
            _preview = RecoveryReport.Text(result);
            _report.Text = _preview;
            ShowMetrics(result);
            SetStatus(L.T("یافته‌های اخیر: " + Fa.Digits(result.Lines.Count.ToString()) + " · پیش از اشتراک مرور کن.",
                $"Recent entries: {result.Lines.Count} · review before sharing.") +
                (result.Incomplete ? L.T(" بخشی از شواهد خوانده نشد.", " Some evidence was unavailable.") : ""),
                result.Incomplete ? "RecoveryWarning" : "RecoverySuccess");
            _copy.IsEnabled = true;
        }
        catch
        {
            if (!_closed) SetStatus(L.T("گزارشی خوانده نشد. دوباره امتحان کن.", "Evidence could not be read. Try again."), "RecoveryWarning");
        }
        finally
        {
            _reading = false;
            if (!_closed) _refresh.IsEnabled = true;
        }
    }
}
