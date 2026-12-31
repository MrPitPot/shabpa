using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Shabpa.Kit;
using System.Windows.Threading;
using Shabpa.Core;

namespace Shabpa;

public partial class MainWindow
{
    private readonly FeatureNavigationState _featureNavState = new();
    private readonly Dictionary<string, ToggleButton> _featureHeaders = new();
    private readonly Dictionary<string, Border> _featureDrawers = new();
    private readonly List<Action> _drawerMotionReleases = new();
    private readonly Dictionary<string, (Image Image, RectangleGeometry Clip)> _drawerGhosts = new();
    private bool _featureLayoutPending, _drawerApplyingMotion;

    private void BuildFeatureNavigation()
    {
        // Keep the existing named radio buttons and their tour and UIA targets.
        // The registry remains the single source of category order and feature membership.
        NavPanel.Children.Clear();
        foreach (var context in FeatureCatalog.All)
        {
            Panel children = NavPanel;
            if (context.Key != "start")
            {
                var title = L.T(context.Fa, context.En);
                var header = new ToggleButton
                {
                    Style = (Style)FindResource("NavGroupTile"),
                    Tag = context.Key switch
                    {
                        "planning" => "tasks", "gaming" => "game", "internet" => "globe",
                        "personal" => "moon", "maintenance" => "folder", _ => "set",
                    },
                    Content = new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap },
                    ToolTip = L.T(context.GoalFa, context.GoalEn),
                };
                AutomationProperties.SetAutomationId(header, "nav.group." + context.Key);
                AutomationProperties.SetName(header, title);
                header.Click += (_, _) =>
                {
                    _featureNavState.Toggle(context.Key, Hub.I.TabOff);
                    RefreshFeatureNavigation(animate: true);
                };
                header.Loaded += (_, _) => SetDisclosureAngle(header, animate: false);
                header.Unloaded += (_, _) => SetDisclosureAngle(header, animate: false);
                header.IsVisibleChanged += (_, e) => { if (e.NewValue is false) SetDisclosureAngle(header, animate: false); };
                _featureHeaders.Add(context.Key, header);
                NavPanel.Children.Add(header);
                var items = new StackPanel();
                var drawer = new Border
                {
                    CornerRadius = new CornerRadius(12),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(5),
                    Margin = new Thickness(4, 2, 4, 5),
                    Child = items,
                    ClipToBounds = true,
                    Visibility = Visibility.Collapsed
                };
                drawer.SetResourceReference(Border.BackgroundProperty, "CardFill");
                drawer.SetResourceReference(Border.BorderBrushProperty, "CardRim");
                _featureDrawers.Add(context.Key, drawer);
                NavPanel.Children.Add(drawer);
                children = items;
            }
            foreach (var feature in context.Modules)
            {
                var nav = _pages[feature.Key].nav;
                nav.Content = L.T(feature.Fa, feature.En);
                if (context.Key != "start")
                {
                    nav.Style = (Style)FindResource("NavChild");
                    nav.ContentTemplate = null;
                    nav.Content = new TextBlock { Text = L.T(feature.Fa, feature.En), TextWrapping = TextWrapping.Wrap };
                    AutomationProperties.SetName(nav, L.T(feature.Fa, feature.En));
                }
                children.Children.Add(nav);
            }
        }
        NavPanel.Children.Add(NavKit);
        var more = new Button
        {
            Style = (Style)FindResource("Btn"), Content = L.T("امکانات بیشتر", "More features"),
            Margin = new Thickness(6,8,6,4), HorizontalContentAlignment = HorizontalAlignment.Center
        };
        AutomationProperties.SetAutomationId(more, "features.more");
        more.Click += (_, _) => OpenFeatureGuide(modules: true);
        NavPanel.Children.Add(more);
    }

    internal RadioButton NavigationButton(string key) => _pages[key].nav;

    internal void RevealFeatureNavigation(string key)
    {
        if (_featureNavState.Reveal(key, Hub.I.TabOff)) RefreshFeatureNavigation();
    }

    private void RefreshFeatureNavigation(bool animate = false)
    {
        Func<string, bool> disabled = Hub.I.TabOff;
        _featureNavState.Reconcile(disabled);
        var active = ActiveKey;
        // The layout is updated exactly once on a user click. Animated transforms and clips
        // do not repeatedly remeasure the sidebar (the old Height animation did).
        var motion = animate && Shown && IsLoaded && Motion.RichEnabled && NavPanel.ActualWidth > 0;
        var oldRects = new Dictionary<FrameworkElement, Point>();
        var oldHeights = new Dictionary<string, double>();
        var closingGhosts = new List<(string Key, Image Image, RectangleGeometry Clip)>();
        if (motion)
        {
            foreach (var child in NavPanel.Children.OfType<FrameworkElement>())
            {
                Motion.FinishRise(child); // the initial sidebar entrance cannot fight the disclosure move
                if (child.IsVisible && child.ActualHeight > 0)
                    oldRects[child] = child.TranslatePoint(new Point(), NavHost);
            }
            foreach (var (key, drawer) in _featureDrawers)
            {
                if (drawer.IsVisible)
                {
                    oldHeights[key] = drawer.Clip is RectangleGeometry g ? g.Rect.Height : drawer.ActualHeight;
                    if (!_featureNavState.IsExpanded(key) && CaptureDrawerGhost(key, drawer, oldHeights[key]) is { } ghost)
                        closingGhosts.Add(ghost);
                }
                else if (_featureNavState.IsExpanded(key) && _drawerGhosts.TryGetValue(key, out var oldGhost))
                    oldHeights[key] = oldGhost.Clip.Rect.Height;
            }
        }
        FinishDrawerTransitions();
        _drawerApplyingMotion = motion;
        try
        {
            foreach (var context in FeatureCatalog.All)
            {
                if (_featureHeaders.TryGetValue(context.Key, out var header))
                {
                    var available = context.Modules.Count(m => FeatureCatalog.Available(m.Key, disabled));
                    header.Visibility = available > 0 ? Visibility.Visible : Visibility.Collapsed;
                    header.IsChecked = _featureNavState.IsExpanded(context.Key);
                    SetDisclosureAngle(header, motion);
                    var containsActive = context.Modules.Any(m => m.Key == active);
                    header.SetResourceReference(BorderBrushProperty, containsActive ? "Accent" : "Line");
                    AutomationProperties.SetItemStatus(header, containsActive ? L.T("صفحه فعال در این بخش", "Contains active page") : "");
                    var drawer = _featureDrawers[context.Key];
                    drawer.Visibility = available > 0 && header.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
                    drawer.IsHitTestVisible = drawer.Visibility == Visibility.Visible;
                }
                foreach (var module in context.Modules)
                {
                    var nav = _pages[module.Key].nav;
                    nav.Visibility = _featureNavState.IsVisible(context, module, disabled) ? Visibility.Visible : Visibility.Collapsed;
                    nav.IsTabStop = nav.Visibility == Visibility.Visible;
                }
            }

            if (motion)
            {
                NavPanel.UpdateLayout();
                var duration = TimeSpan.FromMilliseconds(MotionProfile.DrawerMs);
                foreach (var child in NavPanel.Children.OfType<FrameworkElement>())
                {
                    if (!child.IsVisible || !oldRects.TryGetValue(child, out var old)) continue;
                    var now = child.TranslatePoint(new Point(), NavHost);
                    var dy = old.Y - now.Y;
                    if (Math.Abs(dy) > .5) AnimateDrawerPosition(child, dy, duration);
                }
                foreach (var (key, drawer) in _featureDrawers)
                    if (drawer.IsVisible) AnimateDrawerReveal(drawer, oldHeights.GetValueOrDefault(key), duration);
                foreach (var ghost in closingGhosts) AnimateDrawerGhost(ghost, duration);
            }
        }
        finally { _drawerApplyingMotion = false; }

        if (active != "home" || _pages.TryGetValue(active, out var entry) && entry.nav.Visibility != Visibility.Visible) Pill.Opacity = 0;
        if (_featureLayoutPending) return;
        _featureLayoutPending = true;
        Dispatcher.BeginInvoke(() =>
        {
            _featureLayoutPending = false;
            PlacePill(false);
        }, DispatcherPriority.Loaded);
    }

    private static void SetDisclosureAngle(ToggleButton header, bool animate, bool force = false)
    {
        // The template creates a separate transform for every small arrow. Keep
        // one shape rather than swapping path data, and use the displayed angle
        // as the start of a rapid reverse instead of jumping to an endpoint.
        if (!header.IsLoaded) return; // the initial Loaded callback settles the applied template
        if (header.Template?.FindName("disclosure", header) is not System.Windows.Shapes.Path path ||
            path.RenderTransform is not RotateTransform rotation) return;
        if (rotation.IsFrozen) { rotation = rotation.Clone(); path.RenderTransform = rotation; }
        var target = MotionProfile.DisclosureAngle(header.IsChecked == true, header.FlowDirection == FlowDirection.RightToLeft);
        var from = rotation.Angle;
        if (!force && Motion.RichEnabled && header.IsVisible && rotation.HasAnimatedProperties &&
            Math.Abs((double)rotation.GetAnimationBaseValue(RotateTransform.AngleProperty) - target) < .01) return;
        if (animate && Motion.RichEnabled && header.IsLoaded && header.IsVisible)
        {
            if (Math.Abs(from - target) < .01) return;
            rotation.BeginAnimation(RotateTransform.AngleProperty, null);
            rotation.Angle = target;
            var turn = new DoubleAnimation(from, target, TimeSpan.FromMilliseconds(MotionProfile.DisclosureDuration(from, target)))
                { EasingFunction = MotionEase.I, FillBehavior = FillBehavior.Stop };
            turn.Completed += (_, _) =>
            {
                if (Math.Abs((double)rotation.GetAnimationBaseValue(RotateTransform.AngleProperty) - target) < .01 &&
                    Math.Abs(rotation.Angle - target) < .01)
                    rotation.BeginAnimation(RotateTransform.AngleProperty, null);
            };
            rotation.BeginAnimation(RotateTransform.AngleProperty, turn, HandoffBehavior.SnapshotAndReplace);
        }
        else
        {
            rotation.BeginAnimation(RotateTransform.AngleProperty, null);
            rotation.Angle = target;
        }
    }

    private void SettleDisclosureArrows()
    {
        foreach (var header in _featureHeaders.Values) SetDisclosureAngle(header, animate: false, force: true);
    }

    private void TrackDrawerMotion(Timeline clock, Action reset)
    {
        bool finished = false;
        Action? finish = null;
        finish = () =>
        {
            if (finished) return;
            finished = true;
            reset();
            _drawerMotionReleases.Remove(finish!);
            if (!_drawerApplyingMotion && _drawerMotionReleases.Count == 0) PlacePill(false);
        };
        _drawerMotionReleases.Add(finish);
        clock.Completed += (_, _) => finish();
    }

    private void AnimateDrawerPosition(FrameworkElement child, double dy, TimeSpan duration)
    {
        var original = child.RenderTransform;
        var translate = new TranslateTransform();
        var group = new TransformGroup();
        if (original is not null && original != Transform.Identity) group.Children.Add(original);
        group.Children.Add(translate);
        child.RenderTransform = group;
        var animation = new DoubleAnimation(dy, 0, duration) { EasingFunction = MotionEase.I, FillBehavior = FillBehavior.Stop };
        TrackDrawerMotion(animation, () =>
        {
            translate.BeginAnimation(TranslateTransform.YProperty, null);
            if (ReferenceEquals(child.RenderTransform, group)) child.RenderTransform = original ?? Transform.Identity;
        });
        translate.BeginAnimation(TranslateTransform.YProperty, animation, HandoffBehavior.SnapshotAndReplace);
    }

    private void AnimateDrawerReveal(Border drawer, double previousHeight, TimeSpan duration)
    {
        var width = drawer.ActualWidth;
        var height = drawer.ActualHeight;
        if (width <= 0 || height <= 0) return;
        var start = Math.Clamp(previousHeight, 0, height);
        if (height - start < .5) return;
        var original = drawer.Clip;
        var full = new Rect(0, 0, width, height);
        var clip = new RectangleGeometry(full);
        drawer.Clip = clip;
        var animation = new RectAnimation(new Rect(0, 0, width, start), full, duration)
            { EasingFunction = MotionEase.I, FillBehavior = FillBehavior.Stop };
        TrackDrawerMotion(animation, () =>
        {
            clip.BeginAnimation(RectangleGeometry.RectProperty, null);
            if (ReferenceEquals(drawer.Clip, clip)) drawer.Clip = original;
        });
        clip.BeginAnimation(RectangleGeometry.RectProperty, animation, HandoffBehavior.SnapshotAndReplace);
    }

    private (string Key, Image Image, RectangleGeometry Clip)? CaptureDrawerGhost(string key, Border drawer, double visibleHeight)
    {
        // Only a tiny, one-shot snapshot of the outgoing menu (not the whole window).
        // It is discarded as soon as the closing transition completes, or on another click.
        var w = drawer.ActualWidth; var h = drawer.ActualHeight;
        if (w <= 1 || h <= 1 || visibleHeight <= 1) return null;
        var scale = Math.Min(1.5, VisualTreeHelper.GetDpi(drawer).DpiScaleX);
        var pixelW = (int)Math.Ceiling(w * scale); var pixelH = (int)Math.Ceiling(h * scale);
        if (!MotionProfile.CanSnapshot(pixelW, pixelH)) return null;
        try
        {
            var bitmap = new RenderTargetBitmap(pixelW, pixelH, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(drawer);
            bitmap.Freeze();
            var clip = new RectangleGeometry(new Rect(0, 0, w, Math.Min(h, visibleHeight)));
            var picture = new Image { Source = bitmap, Width = w, Height = h, Stretch = Stretch.Fill, Clip = clip, IsHitTestVisible = false };
            var pos = drawer.TranslatePoint(new Point(), NavHost);
            Canvas.SetLeft(picture, pos.X); Canvas.SetTop(picture, pos.Y);
            return (key, picture, clip);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException)
        { return null; } // no snapshot is safer than an unusable menu
    }

    private void AnimateDrawerGhost((string Key, Image Image, RectangleGeometry Clip) ghost, TimeSpan duration)
    {
        NavMotionLayer.Children.Add(ghost.Image);
        _drawerGhosts[ghost.Key] = (ghost.Image, ghost.Clip);
        var from = ghost.Clip.Rect;
        var to = new Rect(0, 0, from.Width, 0);
        ghost.Clip.Rect = to;
        var animation = new RectAnimation(from, to, duration) { EasingFunction = MotionEase.I, FillBehavior = FillBehavior.Stop };
        TrackDrawerMotion(animation, () =>
        {
            ghost.Clip.BeginAnimation(RectangleGeometry.RectProperty, null);
            ghost.Image.BeginAnimation(OpacityProperty, null);
            ghost.Image.Source = null;
            NavMotionLayer.Children.Remove(ghost.Image);
            _drawerGhosts.Remove(ghost.Key);
        });
        ghost.Image.BeginAnimation(OpacityProperty, new DoubleAnimation(1, .10, duration)
            { EasingFunction = MotionEase.I, FillBehavior = FillBehavior.Stop });
        ghost.Clip.BeginAnimation(RectangleGeometry.RectProperty, animation, HandoffBehavior.SnapshotAndReplace);
    }

    private void FinishDrawerTransitions()
    {
        if (_drawerMotionReleases.Count == 0) return;
        var applying = _drawerApplyingMotion;
        _drawerApplyingMotion = true;
        try { foreach (var release in _drawerMotionReleases.ToArray()) release(); }
        finally { _drawerApplyingMotion = applying; }
        _drawerMotionReleases.Clear();
        _drawerGhosts.Clear();
        NavMotionLayer.Children.Clear();
    }
}
