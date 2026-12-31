using System.Windows;
using Shabpa.Core;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Shabpa.Kit;

namespace Shabpa;

/// <summary>The motion of the app ("Glass Depth"): one page entrance for every tab (each top-level block rises 12 px and
/// scales .99 to 1 over 320 ms with a damped ease, 18 ms apart), a 170 ms exit, and small touches. Springy hover/press lives in
/// <see cref="Fx"/>. Nothing stays attached afterwards: when an animation ends the clock and the transform are removed, so a
/// settled page costs nothing. Everything honours <see cref="Enabled"/>.</summary>
public static class Motion
{
    /// <summary>Tests only: a headless runner reports animations as off; this pins the answer.</summary>
    public static bool? TestOverride;

    /// <summary>The user's choice in Settings, low-memory mode, and Windows' own "animation effects" switch.</summary>
    internal static bool SafeRecovery { get; set; }
    public static bool Enabled => !SafeRecovery && (TestOverride ?? (Hub.I?.Settings is not ({ Animations: false } or { LowMemory: true }) && SystemParameters.ClientAreaAnimation));
    internal static bool ProcessSoftwareRendering => RenderOptions.ProcessRenderMode == System.Windows.Interop.RenderMode.SoftwareOnly;
    internal static bool SoftwareRendering => ProcessSoftwareRendering || Hub.I?.MainWindowSoftwareRendering == true;
    internal static bool RichEnabled => Enabled && !SoftwareRendering;

    /// <summary>Kept for callers that still ask which entrance a tab uses: every tab uses the same one now.</summary>
    public enum Style { Rise }

    public static Style StyleOf(string page) => Style.Rise;

    /// <summary>Plays the entrance of <paramref name="page"/>: its top-level blocks rise one after another.
    /// <paramref name="firstIndex"/> lets the shell's own header take index 0.</summary>
    public static void Enter(string pageKey, FrameworkElement page, int firstIndex = 0)
    {
        if (!Enabled || page is null) return;
        var blocks = page is ContentControl { Content: Panel panel } ? panel.Children.OfType<FrameworkElement>().Where(c => c.Visibility == Visibility.Visible).ToList() : [];
        if (blocks.Count == 0) blocks = [page];
        for (var i = 0; i < blocks.Count; i++) Rise(blocks[i], i + firstIndex);
    }

    /// <summary>A short entrance for the content of a tab inside a tab page.</summary>
    public static void Switch(FrameworkElement content)
    {
        if (!Enabled || content is null) return;
        Rise(content, 0, 9, .28);
    }

    /// <summary>A subtle entrance with short, bounded stagger and a shared damped ease.</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Transform, object> RiseGroups = new();
    private sealed record RiseLease(Action Finish);
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FrameworkElement, RiseLease> RiseLeases = new();

    // A hidden main window needs no entrance textures or clocks, even when WPF never delivers
    // the render-clock completion. Not used on visible windows or other independent overlays.
    internal static void ReleaseHiddenRises(Window owner)
    {
        if (owner.IsVisible && owner.WindowState != WindowState.Minimized) return;
        foreach (var pair in RiseLeases.Where(p => p.Key.Dispatcher.CheckAccess() &&
                     ReferenceEquals(Window.GetWindow(p.Key), owner)).ToArray())
            pair.Value.Finish();
    }

    internal static void FinishRise(FrameworkElement element)
    {
        if (RiseLeases.TryGetValue(element, out var current)) current.Finish();
    }

    public static void Rise(FrameworkElement element, int index, double dy = MotionProfile.PageLift, double seconds = MotionProfile.PageMs / 1000.0)
    {
        if (!RichEnabled) return;
        // Finish an interrupted entrance before installing a new one. Its old clock may
        // report Completed much later and must not clear the new entrance's cache.
        if (RiseLeases.TryGetValue(element, out var interrupted)) interrupted.Finish();
        // A transform left behind by an earlier (interrupted or repeated) Rise is ours: never nest it, or its half-way values stick.
        var original = element.RenderTransform;
        if (original is { } prev && RiseGroups.TryGetValue(prev, out _)) original = Transform.Identity;
        var scale = new ScaleTransform(MotionProfile.PageScale, MotionProfile.PageScale);
        var move = new TranslateTransform(0, dy);
        var group = new TransformGroup();
        RiseGroups.Add(group, new object());
        if (original is { } o && o != Transform.Identity && !o.IsFrozen) group.Children.Add(o);
        group.Children.Add(scale);
        group.Children.Add(move);
        var savedOrigin = element.RenderTransformOrigin;
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        element.RenderTransform = group;
        element.Opacity = .82;
        // While it moves and fades the block is drawn from one cached bitmap: the graphics card then only moves a picture instead of
        // re-tessellating every rounded shape of the block on every frame (that is what made a page's entrance cost ~20 MB of RAM).
        var cached = CacheWhileMoving(element) ? element.CacheMode : null;

        var delay = TimeSpan.FromMilliseconds(MotionProfile.StaggerDelay(index));
        var duration = TimeSpan.FromSeconds(seconds);
        DoubleAnimation Make(double from, double to) =>
            new(from, to, duration) { BeginTime = delay, EasingFunction = Fx.Out, FillBehavior = FillBehavior.HoldEnd };

        var fade = new DoubleAnimation(.82, 1, TimeSpan.FromSeconds(Math.Min(.24, seconds))) { BeginTime = delay, EasingFunction = MotionEase.I, FillBehavior = FillBehavior.HoldEnd };
        element.BeginAnimation(UIElement.OpacityProperty, fade);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, Make(MotionProfile.PageScale, 1));
        var lift = Make(dy, 0);
        bool settled = false;
        RiseLease? lease = null;
        void Finish()
        {
            if (settled) return;
            settled = true;
            element.Loaded -= OnLoaded;
            element.Unloaded -= OnUnloaded;
            element.IsVisibleChanged -= OnVisibilityChanged;
            if (!RiseLeases.TryGetValue(element, out var current) || !ReferenceEquals(current, lease)) return;
            RiseLeases.Remove(element);
            // Settled: drop only this entrance's animations and bitmap cache. The next
            // entrance sees a normal, fully opaque element, even when the old one never rendered.
            element.BeginAnimation(UIElement.OpacityProperty, null);
            element.Opacity = 1;
            if (cached is not null && ReferenceEquals(element.CacheMode, cached)) element.CacheMode = null;
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            move.BeginAnimation(TranslateTransform.YProperty, null);
            scale.ScaleX = 1; scale.ScaleY = 1; move.Y = 0;
            if (ReferenceEquals(element.RenderTransform, group))
            {
                element.RenderTransform = original is { } o2 && !o2.IsFrozen ? o2 : Transform.Identity;
                element.RenderTransformOrigin = savedOrigin;
            }
        }
        void OnLoaded(object sender, RoutedEventArgs args) { if (!element.IsVisible) Finish(); }
        void OnUnloaded(object sender, RoutedEventArgs args) => Finish();
        void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs args)
        {
            if (args.NewValue is false) Finish();
        }
        lease = new RiseLease(Finish);
        RiseLeases.Add(element, lease);
        element.Loaded += OnLoaded;
        element.Unloaded += OnUnloaded;
        element.IsVisibleChanged += OnVisibilityChanged;
        lift.Completed += (_, _) => Finish();
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, Make(MotionProfile.PageScale, 1));
        move.BeginAnimation(TranslateTransform.YProperty, lift);
    }

    /// <summary>Gives <paramref name="element"/> a bitmap cache for the length of an animation (the caller removes it when it ends).
    /// (The block has not been measured yet when its entrance starts, so its size cannot be checked here; WPF itself skips the cache for anything bigger than the graphics card can hold.)</summary>
    internal static bool CacheWhileMoving(FrameworkElement element)
    {
        if (element.CacheMode is not null) return false;
        // RenderAtScale is relative to device-independent units: use the screen's scale so the text stays sharp on 125% / 150% screens
        element.CacheMode = new BitmapCache(Math.Max(1, VisualTreeHelper.GetDpi(element).DpiScaleX)) { SnapsToDevicePixels = true };
        return true;
    }

    /// <summary>The 170 ms exit of the old page: fades and lifts 8 px, then <paramref name="done"/> runs exactly once. If the clock
    /// never reports back (a render thread that is stuck, a window that is not drawn) a one-shot timer runs it anyway: without that
    /// the page switch would wait for the exit forever and the old page would stay faded out on screen.</summary>
    public static void Leave(FrameworkElement host, Action done)
    {
        if (!RichEnabled) { done(); return; }
        var ran = false;
        var mine = ++_leaveId;
        void Finish()
        {
            if (ran) return;
            ran = true;
            // a newer exit on the same host owns the fade now: this one only reports back
            if (mine == _leaveId)
            {
                host.BeginAnimation(UIElement.OpacityProperty, null);
                host.Opacity = 1;
                host.RenderTransform = Transform.Identity;
            }
            done();
        }
        // Preserve the visible state if a rapid second navigation replaces an exit.
        var fromOpacity = host.Opacity;
        var fromY = host.RenderTransform is TransformGroup oldGroup
            ? oldGroup.Children.OfType<TranslateTransform>().LastOrDefault()?.Y ?? 0 : 0;
        var fromScale = host.RenderTransform is TransformGroup oldScaleGroup
            ? oldScaleGroup.Children.OfType<ScaleTransform>().LastOrDefault()?.ScaleX ?? 1 : 1;
        var move = new TranslateTransform();
        var scale = new ScaleTransform(1, 1);
        host.RenderTransformOrigin = new Point(0.5, 0.3);
        host.RenderTransform = new TransformGroup { Children = { scale, move } };
        var d = TimeSpan.FromMilliseconds(170);
        var fade = new DoubleAnimation(fromOpacity, 0, d) { EasingFunction = MotionEase.I, FillBehavior = FillBehavior.HoldEnd };
        fade.Completed += (_, _) => Finish();
        host.BeginAnimation(UIElement.OpacityProperty, fade);
        move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(fromY, -5, d) { EasingFunction = MotionEase.I });
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(fromScale, .995, d) { EasingFunction = MotionEase.I });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(fromScale, .995, d) { EasingFunction = MotionEase.I });
        var net = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Normal, host.Dispatcher) { Interval = d + LeaveSafety };
        net.Tick += (_, _) => { net.Stop(); Finish(); };
        net.Start();
    }

    [ThreadStatic] private static int _leaveId;

    /// <summary>How long past the exit's own length the safety timer of <see cref="Leave"/> waits.</summary>
    internal static TimeSpan LeaveSafety = TimeSpan.FromMilliseconds(300);

    /// <summary>The page title and subtitle rise in when the tab changes (the shell header is block 0 of the page).</summary>
    public static void Header(params FrameworkElement[] parts)
    {
        if (!Enabled) return;
        foreach (var part in parts) Rise(part, 0, 8, MotionProfile.HeaderMs / 1000.0);
    }

    // ---- small touches ---------------------------------------------------------------------------

    /// <summary>Kept for compatibility: cards no longer change their edge on hover (the design lifts them instead,
    /// see <see cref="GlassCard.Lift"/>).</summary>
    public static void Install() { }

    /// <summary>A short spring pop for something that was just chosen.</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FrameworkElement, RiseLease> PopLeases = new();
    public static void Pop(FrameworkElement element)
    {
        if (!RichEnabled) return;
        if (PopLeases.TryGetValue(element, out var previous)) previous.Finish();
        var saved = element.RenderTransform;
        var origin = element.RenderTransformOrigin;
        var scale = new ScaleTransform(1, 1);
        var group = new TransformGroup();
        if (saved != Transform.Identity) group.Children.Add(saved);
        group.Children.Add(scale);
        element.RenderTransformOrigin = new Point(.5, .5);
        element.RenderTransform = group;
        RiseLease? lease = null;
        void Finish()
        {
            if (!PopLeases.TryGetValue(element, out var current) || !ReferenceEquals(current, lease)) return;
            PopLeases.Remove(element);
            element.IsVisibleChanged -= VisibilityChanged;
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            if (ReferenceEquals(element.RenderTransform, group))
            {
                element.RenderTransform = saved;
                element.RenderTransformOrigin = origin;
            }
        }
        void VisibilityChanged(object sender, DependencyPropertyChangedEventArgs args) { if (args.NewValue is false) Finish(); }
        lease = new RiseLease(Finish);
        PopLeases.Add(element, lease);
        element.IsVisibleChanged += VisibilityChanged;
        var x = new DoubleAnimation(.96, 1, TimeSpan.FromMilliseconds(240)) { EasingFunction = MotionEase.I, FillBehavior = FillBehavior.Stop };
        var y = new DoubleAnimation(.96, 1, TimeSpan.FromMilliseconds(240)) { EasingFunction = MotionEase.I, FillBehavior = FillBehavior.Stop };
        y.Completed += (_, _) => Finish();
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, x);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, y);
    }

    private static readonly IEasingFunction In = Freeze(new CubicEase { EasingMode = EasingMode.EaseIn });
    private static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }

    /// <summary>The exit of a dialog / flyout: the sheet fades, sinks 14 px and shrinks to 96% in 150 ms, then
    /// <paramref name="done"/> runs exactly once (also when motion is off, when the sheet is not shown, or if the clock never
    /// reports back: a one-shot timer is the safety net). Nothing is left running afterwards.</summary>
    public static void Dismiss(FrameworkElement sheet, Action done, double seconds = 0.15, double dy = 14)
    {
        if (!Enabled || !sheet.IsLoaded || !sheet.IsVisible) { done(); return; }
        var ran = false;
        void Finish() { if (ran) return; ran = true; done(); }
        var scale = new ScaleTransform(1, 1);
        var move = new TranslateTransform();
        sheet.RenderTransformOrigin = new Point(0.5, 0.5);
        sheet.RenderTransform = new TransformGroup { Children = { scale, move } };
        var d = TimeSpan.FromSeconds(seconds);
        var fade = new DoubleAnimation(1, 0, d) { EasingFunction = In, FillBehavior = FillBehavior.HoldEnd };
        fade.Completed += (_, _) => Finish();
        sheet.BeginAnimation(UIElement.OpacityProperty, fade);
        move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, dy, d) { EasingFunction = In });
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, 0.96, d) { EasingFunction = In });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, 0.96, d) { EasingFunction = In });
        var net = new System.Windows.Threading.DispatcherTimer { Interval = d + TimeSpan.FromMilliseconds(300) };
        net.Tick += (_, _) => { net.Stop(); Finish(); };
        net.Start();
    }

    /// <summary>The side menu's entries slide in one after another when the window opens.</summary>
    public static void Stagger(IEnumerable<UIElement> items)
    {
        if (!RichEnabled) return;
        var index = 0;
        foreach (var item in items.OfType<FrameworkElement>().Where(item => item.Visibility == Visibility.Visible))
            Rise(item, index++, 7, .26);
    }

}
