using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Shabpa.Core;
using Shabpa.Kit;

namespace Shabpa.Pages;

internal sealed class OwnedThemeGallery : StackPanel
{
    private const int InitialCount = 6;
    private readonly Hub _hub;
    private readonly UniformGrid _cards = new();
    private readonly Button _more = ActionButton("");
    private readonly List<(PremiumTheme Theme, Border Frame, TextBlock Status, Button Apply)> _tiles = [];
    private PremiumTheme[] _owned = [];
    private bool _expanded, _visualsReleased;
    private readonly VisualOperationGate _operation = new();
    internal int MaterializedTiles => _tiles.Count;

    internal bool ReleaseInactiveVisuals(bool hiddenWindow = false)
    {
        if ((!hiddenWindow && IsVisible) || _operation.Busy || _tiles.Count == 0) return false;
        _cards.Children.Clear();
        _tiles.Clear();
        _visualsReleased = true;
        ThemeScene.TrimArtworkCache();
        return true;
    }

    public OwnedThemeGallery(Hub hub)
    {
        _hub = hub;
        AutomationProperties.SetAutomationId(this, "OwnedThemeGallery");
        Children.Add(_cards);
        _more.Margin = new Thickness(4, 4, 4, 0);
        _more.HorizontalAlignment = HorizontalAlignment.Left;
        _more.Click += (_, _) =>
        {
            _expanded = !_expanded;
            Rebuild();
            if (!_expanded) BringIntoView(new Rect(0, 0, ActualWidth, Math.Min(ActualHeight, 100)));
        };
        AutomationProperties.SetAutomationId(_more, "ExpandOwnedThemes");
        Children.Add(_more);
        SizeChanged += (_, _) => _cards.Columns = Math.Clamp((int)(ActualWidth / 166), 1, 3);
    }

    internal bool Refresh()
    {
        var owned = PremiumTheme.All.Where(t => _hub.Rewards.OwnsTheme(t.Key)).ToArray();
        if (_visualsReleased || !_owned.SequenceEqual(owned))
        {
            _owned = owned;
            Rebuild();
        }
        RefreshSelection();
        return _owned.Length > 0;
    }

    internal void RefreshSelection()
    {
        foreach (var tile in _tiles)
        {
            var active = _hub.Settings.Theme == tile.Theme.Key;
            tile.Frame.BorderBrush = active ? Ui.Live("Accent") : Ui.Live("Line");
            tile.Status.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            tile.Apply.Visibility = active ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private void Rebuild()
    {
        _visualsReleased = false;
        _cards.Children.Clear();
        _tiles.Clear();
        // Keep the applied theme in reach when opening the collapsed gallery.
        var order = _owned.OrderByDescending(t => t.Key == _hub.Settings.Theme);
        foreach (var theme in order.Take(_expanded ? _owned.Length : InitialCount))
            _cards.Children.Add(CreateTile(theme));
        _more.Visibility = _owned.Length > InitialCount ? Visibility.Visible : Visibility.Collapsed;
        _more.Content = _expanded
            ? L.T("نمایش کمتر", "Show fewer themes")
            : L.T($"نمایش همهٔ {Fa.N(_owned.Length)} تم", $"Show all {_owned.Length} themes");
        RefreshSelection();
    }

    private Border CreateTile(PremiumTheme theme)
    {
        var panel = new StackPanel();
        var thumbnail = new Grid { Height = 82, Background = Paint(theme.Palette, "Bg"), ClipToBounds = true };
        thumbnail.Children.Add(new Image
        {
            Source = ThemeScene.Thumb(theme.Key), Stretch = Stretch.UniformToFill,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            FlowDirection = FlowDirection.LeftToRight,
        });
        panel.Children.Add(thumbnail);
        panel.Children.Add(new Border
        {
            Height = 2,
            Background = new LinearGradientBrush(ColorFor(theme.Palette, "Accent1"), ColorFor(theme.Palette, "Accent2"), 0),
        });
        var body = new StackPanel { Margin = new Thickness(8, 6, 8, 7) };
        panel.Children.Add(body);
        body.Children.Add(new TextBlock
        {
            Text = theme.Name, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Ui.Live("Text"),
            TextWrapping = TextWrapping.Wrap, MinHeight = 24,
        });
        var actions = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        var preview = ActionButton(L.T("پیش‌نمایش", "Preview"));
        var apply = ActionButton(L.T("اعمال", "Apply"), primary: true);
        AutomationProperties.SetName(preview, L.T($"پیش‌نمایش {theme.Name}", $"Preview {theme.Name}"));
        AutomationProperties.SetName(apply, L.T($"اعمال {theme.Name}", $"Apply {theme.Name}"));
        AutomationProperties.SetAutomationId(preview, $"Preview-{theme.Key}");
        AutomationProperties.SetAutomationId(apply, $"Apply-{theme.Key}");
        preview.Margin = new Thickness(0, 0, 4, 4);
        apply.Margin = new Thickness(0, 0, 0, 4);
        preview.Click += (_, _) => Preview(theme, preview);
        apply.Click += (_, _) => Apply(theme, apply);
        var status = new TextBlock
        {
            Text = L.T("فعال", "Active"), Foreground = Ui.Live("Green"), FontSize = 11.5,
            FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(3, 0, 0, 4),
        };
        AutomationProperties.SetAutomationId(status, $"Active-{theme.Key}");
        actions.Children.Add(preview);
        actions.Children.Add(apply);
        actions.Children.Add(status);
        body.Children.Add(actions);
        if (ThemeMediaAssets.Find(theme.Key) is { } asset)
            body.Children.Add(new TextBlock { Text = L.T("ویدیوی تم: " + ThemeMediaDownloadWindow.Size(asset), "Theme video: " + ThemeMediaDownloadWindow.Size(asset)), FontSize = 11, Foreground = Ui.Live("Muted"), TextWrapping = TextWrapping.Wrap });
        var frame = new Border
        {
            Child = panel, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1),
            Background = Ui.Live("Panel"), Margin = new Thickness(4), Padding = new Thickness(4),
        };
        _tiles.Add((theme, frame, status, apply));
        return frame;
    }

    private void Apply(PremiumTheme theme, Button origin)
    {
        using var action = _operation.Enter();
        if (_hub.Rewards.OwnsTheme(theme.Key) && Window.GetWindow(this) is MainWindow main && ThemeMediaDownloadWindow.Ensure(_hub, theme, main))
            main.SwitchTheme(theme.Key, origin);
    }

    private void Preview(PremiumTheme theme, Button origin)
    {
        using var action = _operation.Enter();
        ShowPreview(_hub, theme, origin);
    }

    internal static void ShowPreview(Hub hub, PremiumTheme theme, FrameworkElement origin)
    {
        if (Window.GetWindow(origin) is not MainWindow main) return;
        var owned = hub.Rewards.OwnsTheme(theme.Key);
        var asset = ThemeMediaAssets.Find(theme.Key);
        bool cached = asset is null || ThemeMediaAssets.Local(hub.Store.Folder, asset, AppContext.BaseDirectory) is not null;

        var palette = theme.Palette;
        var window = new Window
        {
            Title = L.T($"پیش‌نمایش {theme.Name}", $"Preview {theme.Name}"),
            Owner = main, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = Math.Clamp(main.ActualWidth - 36, 380, 670),
            SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            FlowDirection = Ui.Flow, FontFamily = main.FontFamily, FontSize = 13,
            Background = Paint(palette, "Bg"), Foreground = Paint(palette, "Text"),
        };
        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock { Text = theme.Name, FontSize = 23, FontWeight = FontWeights.Bold });
        panel.Children.Add(new TextBlock
        {
            Text = theme.Note, TextWrapping = TextWrapping.Wrap, Foreground = Paint(palette, "Muted"),
            Margin = new Thickness(0, 4, 0, 12),
        });
        var art = new Grid { Height = 280, ClipToBounds = true, Background = Paint(palette, "Bg2") };
        if (theme.Scene == Scene.Rain) art.MaxWidth = 280d * 16 / 9;
        // The thumbnail is present while the scene decodes its full painting.
        art.Children.Add(new Image
        {
            Source = ThemeScene.Thumb(theme.Key), Stretch = Stretch.UniformToFill,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            FlowDirection = FlowDirection.LeftToRight,
        });
        var scene = new ThemeScene(theme.Scene) { PreviewVideo = true };
        art.Children.Add(scene);
        panel.Children.Add(art);
        if (!cached && asset is not null)
        {
            var downloadLine = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            var downloadLabel = new TextBlock { Text = L.T($"برای پیش‌نمایش متحرک به اینترنت نیاز داری · {ThemeMediaDownloadWindow.Size(asset)}",
                $"Internet needed for animated preview · {ThemeMediaDownloadWindow.Size(asset)}"), TextWrapping = TextWrapping.Wrap, Foreground = Paint(palette, "Muted") };
            downloadLine.Children.Add(downloadLabel);
            var download = ActionButton(L.T("دانلود و پخش تم", "Download and play"), primary: true);
            download.Margin = new Thickness(0, 6, 0, 0);
            download.Click += (_, _) =>
            {
                if (!ThemeMediaDownloadWindow.Ensure(hub, theme, window)) return;
                cached = true;
                downloadLine.Visibility = Visibility.Collapsed;
                scene.RefreshRenderingMode();
            };
            downloadLine.Children.Add(download);
            panel.Children.Add(downloadLine);
        }

        var paletteRow = new WrapPanel { Margin = new Thickness(0, 10, 0, 10) };
        foreach (var color in new[] { "Side", "Panel3", "Accent1", "Accent2", "Text" })
            paletteRow.Children.Add(new Border
            {
                Width = 24, Height = 14, Margin = new Thickness(0, 0, 5, 0),
                CornerRadius = new CornerRadius(3), Background = Paint(palette, color),
                BorderBrush = Paint(palette, "Faint"), BorderThickness = new Thickness(1),
            });
        panel.Children.Add(paletteRow);

        var actions = new WrapPanel();
        var close = ActionButton(L.T("بستن", "Close"));
        close.IsCancel = true;
        close.Margin = new Thickness(0, 0, 6, 0);
        close.Click += (_, _) => window.DialogResult = false;
        actions.Children.Add(close);
        if (owned && hub.Settings.Theme != theme.Key)
        {
            var apply = ActionButton(L.T("اعمال تم", "Apply theme"), primary: true);
            AutomationProperties.SetAutomationId(apply, "ApplyPreviewTheme");
            apply.Margin = new Thickness(0, 0, 6, 0);
            apply.Click += (_, _) => { if (cached || ThemeMediaDownloadWindow.Ensure(hub, theme, window)) window.DialogResult = true; };
            actions.Children.Add(apply);
        }
        else if (owned)
        {
            actions.Children.Add(new TextBlock
            {
                Text = L.T("تم فعال", "Active theme"), Foreground = Paint(palette, "Green"),
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4),
            });
        }
        if (!SceneArtworkPolicy.IsStatic(theme.Scene) && Motion.RichEnabled && !Motion.SoftwareRendering && !hub.Settings.LowMemory &&
            !hub.Snapshot.GameRunning && hub.Snapshot.GameIdentity is null)
        {
            var still = new CheckBox
            {
                Content = L.T("تصویر ثابت", "Still image"), IsChecked = !scene.MotionAllowed, Foreground = Paint(palette, "Text"),
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4),
            };
            AutomationProperties.SetAutomationId(still, "StillThemePreview");
            void SyncStill() => scene.MotionAllowed = CinematicVideoPolicy.PreviewMotionAllowed(still.IsChecked);
            still.Checked += (_, _) => SyncStill();
            still.Unchecked += (_, _) => SyncStill();
            SyncStill();
            actions.Children.Add(still);
        }
        else if (!SceneArtworkPolicy.IsStatic(theme.Scene))
            panel.Children.Add(new TextBlock { Text = L.T("حرکت به دلیل تنظیمات کارایی، سازگاری یا بازی فعال غیرفعال است.", "Motion is unavailable due to performance settings, compatibility mode, or a running game."), Foreground = Paint(palette, "Muted"), TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(actions);
        window.Content = panel;
        window.SourceInitialized += (_, _) =>
        {
            var dark = palette.Light ? 0 : 1;
            var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
            Native.DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int));
        };
        window.ContentRendered += (_, _) => close.Focus();
        if (window.ShowDialog() == true && owned) main.SwitchTheme(theme.Key, origin);
        else main.RefreshThemeMotion();
    }

    private static Color ColorFor(Palette palette, string key)
    {
        var (r, g, b) = palette.Rgb(key);
        return Color.FromRgb(r, g, b);
    }

    private static Brush Paint(Palette palette, string key) => new SolidColorBrush(ColorFor(palette, key));

    private static Button ActionButton(string label, bool primary = false) => new()
    {
        Content = label, Style = (Style)Application.Current.Resources[primary ? "BtnPrimary" : "Btn"],
        MinHeight = 28, Padding = new Thickness(8, 3, 8, 3), FontSize = 11.5,
    };
}
