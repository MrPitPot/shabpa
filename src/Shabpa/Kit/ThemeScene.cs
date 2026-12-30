using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Shabpa.Core;

namespace Shabpa.Kit;

/// <summary>The slow animated backdrop of a premium theme: a painted plate with a few dozen small sprites over it (see ThemeScene.Art.cs
/// and tools/theme-art), or a local, muted video for Rain. It lies behind the pages, never takes the mouse, moves its sprites only by transforms and opacity (no effects,
/// no per-frame code) and stands still when animations are off or the window is hidden. Layout is rebuilt (after a short pause) when the window is resized.</summary>
public sealed partial class ThemeScene : Canvas
{
    private readonly Scene _scene;
    private readonly DispatcherTimer _rebuild = new(DispatcherPriority.Background);
    private readonly DispatcherTimer _motionWatch = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(5) };
    private readonly List<(IAnimatable Target, DependencyProperty Property, ClockController Controller)> _animations = [];
    private readonly List<UIElement> _spriteVisuals = [];
    private readonly SceneSpriteRestore _spriteRestore = new();
    private bool _animateArt;
    private bool _playing;
    private bool _motionAllowed = true;
    private bool _needsLayout = true;

    private void CheckMotionPreferences()
    {
        if (!CanDraw) return;
        if (WantsAnimatedArt != _animateArt) QueueBuild();
        else SetPlaying(ShouldAnimate);
    }
    private Random _rng = new(7);

    public Scene Kind => _scene;

    internal bool MotionAllowed
    {
        get => _motionAllowed;
        set
        {
            if (_motionAllowed == value) return;
            _motionAllowed = value;
            Refresh();
        }
    }

    /// <summary>True for the backdrop of the real window, where the sidebar, the page title and the footer put text straight on the painting: a veil keeps it readable.
    /// The small store preview shows the bare painting.</summary>
    public bool Veiled { get; init; }
    /// <summary>Only an explicitly opened, modal preview may decode cinematic media.</summary>
    public bool PreviewVideo { get; init; }

    public ThemeScene(Scene scene)
    {
        _scene = scene;
        // a painting is never mirrored: in the Persian layout (right to left) WPF would flip the picture and every sprite, so the koi swam tail first and the scenes no longer matched their art
        FlowDirection = FlowDirection.LeftToRight;
        IsHitTestVisible = false;
        ClipToBounds = true;
        SnapsToDevicePixels = false;
        _rebuild.Tick += (_, _) => { _rebuild.Stop(); Build(); };
        SizeChanged += (_, _) =>
        {
            _needsLayout = true;
            QueueBuild(260);
        };
        _rainCheck.Tick += CheckRain;
        _motionWatch.Tick += (_, _) => CheckMotionPreferences();
        IsVisibleChanged += (_, _) => Refresh();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void Clear()
    {
        BeginAnimation(OpacityProperty, null);
        Opacity = 1;
        foreach (var (target, property, controller) in _animations)
        {
            target.ApplyAnimationClock(property, null);
            controller.Remove();
        }
        _animations.Clear();
        _spriteVisuals.Clear();
        ReleaseRain();
        ReleaseCinematic();
        _playing = false;
        Children.Clear();
    }

    private void Animate(IAnimatable target, DependencyProperty property, AnimationTimeline timeline)
    {
        var clock = (AnimationClock)timeline.CreateClock(true);
        target.ApplyAnimationClock(property, clock);
        _animations.Add((target, property, clock.Controller!));
    }

    private void SetPlaying(bool playing)
    {
        if (_playing == playing) return;
        _playing = playing;
        Shabpa.Core.TrayTrace.Signal(playing ? "scene-resume" : "scene-pause");
        if (_scene == Scene.Rain) RainTransport(playing);
        foreach (var (_, _, controller) in _animations)
        {
            if (playing) controller.Resume();
            else controller.Pause();
        }
    }

    /// <summary>A slow drifting backdrop needs only 10 to 18 frames a second (a 144 Hz screen would otherwise redraw it 144 times, and every frame also redraws what is on top of it).</summary>
    private int SceneFps => FpsFor(_scene);

    /// <summary>Fast things (rain, meteors, sparks) need a few more frames than slow ones (lanterns, snow, mist, ink) to look smooth.</summary>
    internal static int FpsFor(Scene scene) => scene switch { Scene.Rain or Scene.Lanterns => 18, Scene.Storm => 15, Scene.Matrix or Scene.Embers or Scene.Pixels or Scene.Invaders or Scene.Shards or Scene.Synth or Scene.Tactical => 12, _ => 10 };

    private Window? _host;

    /// <summary>The backdrop only moves while its window is visible and active.</summary>
    private bool CanDraw => IsLoaded && IsVisible && (_host is null || (_host.IsActive && _host.WindowState != WindowState.Minimized));

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _host = Window.GetWindow(this);
        if (IsCinematicPlayback) SystemParameters.StaticPropertyChanged += CinematicSystemMotionChanged;
        if ((_scene == Scene.Rain || IsCinematicPlayback) && Hub.I is { } hub)
        {
            _rainHub = hub;
            _inGame = hub.Snapshot.GameRunning || (IsCinematicPlayback && hub.Snapshot.GameIdentity is not null);
            hub.Tick += RainGameChanged;
        }
        if (_host is { } window)
        {
            window.Activated += OnHostChanged;
            window.Deactivated += OnHostChanged;
            window.StateChanged += OnHostChanged;
        }
        Refresh();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (IsCinematicPlayback) SystemParameters.StaticPropertyChanged -= CinematicSystemMotionChanged;
        if (_rainHub != null) { _rainHub.Tick -= RainGameChanged; _rainHub = null; }
        if (_host is { } window)
        {
            window.Activated -= OnHostChanged;
            window.Deactivated -= OnHostChanged;
            window.StateChanged -= OnHostChanged;
            _host = null;
        }
        Suspend();
        Clear();
        _spriteRestore.Reset();
        _needsLayout = true;
    }

    private void OnHostChanged(object? sender, EventArgs e) => Refresh();

    internal void ReleaseHiddenVideo()
    {
        // Losing focus is not hiding. Never touch a preview or a visible main window.
        if (!Veiled || _host is not MainWindow window || (window.IsVisible && window.WindowState != WindowState.Minimized)) return;
        if (_scene == Scene.Rain && _rain is not null)
        {
            SetPlaying(false);
            _rainResumeDeferred = true;
            ReleaseRainPlayer(); // existing same poster remains in the layer
        }
        else if (IsCinematicScene) ReleaseCinematicPlayer(); // normally already closed on deactivation
        else if (_spriteRestore.MarkReleased(_spriteVisuals.Count))
        {
            // Keep the original plate and scrim, with no duplicate rendering surface.
            // Dropping the ornamental sprites removes their decoded resources and clocks,
            // while the existing first-frame backdrop stays visible at the next Show.
            Suspend();
            foreach (var (target, property, controller) in _animations)
            {
                target.ApplyAnimationClock(property, null);
                controller.Remove();
            }
            _animations.Clear();
            foreach (var visual in _spriteVisuals) Children.Remove(visual);
            _spriteVisuals.Clear();
            _playing = false;
            _needsLayout = true;
            TrayTrace.Signal("scene-sprites-release");
        }
    }

    internal void RefreshRenderingMode()
    {
        Refresh();
        // A paused VideoDrawing still participates in composition. Leave just
        // the existing poster on the manual software path. RainTransport opens
        // a fresh player on resume, without rebuilding the backdrop.
        if (_scene == Scene.Rain && !_playing && Motion.SoftwareRendering &&
            _host is MainWindow { AutomaticRainRecovery: false })
            ReleaseRainPlayer();
    }

    private void Refresh()
    {
        if (!CanDraw)
        {
            Suspend();
            return;
        }
        if (IsCinematicScene)
        {
            // A visible poster already exists on restore; no rebuild or decoder in the hidden window.
            if (_needsLayout || _cinematicLayer is null) QueueBuild();
            RefreshCinematic();
        }
        else
        {
            SetPlaying(ShouldAnimate);
            if (_needsLayout || WantsAnimatedArt != _animateArt) QueueBuild();
        }
        if (!IsCinematicScene && !SceneArtworkPolicy.IsStatic(_scene) && MotionAllowed && Hub.I?.Settings.LowMemory != true) _motionWatch.Start();
        else _motionWatch.Stop();
    }

    private void Suspend()
    {
        _rebuild.Stop();
        _motionWatch.Stop();
        // Keep the existing visuals and their current positions across hide and minimize.
        // Rebuilding them while the WPF window is restoring competes with its first layout and draw.
        SetPlaying(false);
        ReleaseCinematicPlayer();
        BeginAnimation(OpacityProperty, null);
    }

    private void QueueBuild(int delayMs = 1)
    {
        if (!CanDraw) return;
        _rebuild.Stop();
        _rebuild.Interval = TimeSpan.FromMilliseconds(_spriteRestore.BuildDelay(delayMs));
        _rebuild.Start();
    }

    // Keep the existing clocks while the main window temporarily switches to software.
    private bool WantsAnimatedArt => !SceneArtworkPolicy.IsStatic(_scene) && MotionAllowed && Motion.Enabled && !Motion.ProcessSoftwareRendering;
    private bool ShouldAnimate => !SceneArtworkPolicy.IsStatic(_scene) && RestorePolicy.Animate(MotionAllowed, _inGame, _rainFallback,
        Motion.RichEnabled, _scene == Scene.Rain && Veiled, WantsAnimatedArt,
        _host is MainWindow { AutomaticRainRecovery: true });

    private void Build()
    {
        if (!CanDraw) return;
        double w = ActualWidth, h = ActualHeight;
        if (w < 80 || h < 80) return;
        if (IsCinematicScene)
        {
            _needsLayout = false;
            if (_cinematicLayer is not null) LayoutCinematic(w, h);
            else { Clear(); BuildCinematic(w, h); }
            RefreshCinematic();
            return;
        }
        if (_scene == Scene.Rain && _rainLayer != null && WantsAnimatedArt == _animateArt)
        {
            LayoutRain(w, h);
            _needsLayout = false;
            return;
        }
        var appearing = Children.Count == 0;
        var rebuildingIdleSprites = _spriteRestore.TakeBuild();
        Clear();
        _needsLayout = false;
        _animateArt = WantsAnimatedArt;
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var built = _scene == Scene.Rain ? BuildRain(w, h) : Art(w, h);
        _playing = _rain != null || _animations.Count > 0;
        SetPlaying(ShouldAnimate);
        var took = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        if (rebuildingIdleSprites) TrayTrace.Signal("scene-sprites-rebuilt");
        PageTiming.Record("scene:" + _scene, took);          // decoding the painting and laying out its sprites runs on the window thread: a slow one is written to the log
        if (Environment.GetEnvironmentVariable("SHABPA_SCENE_LOG") is { Length: > 0 } sceneLog) System.IO.File.AppendAllText(sceneLog, $"{_scene} {took:F0} ms, {Children.Count} elements{Environment.NewLine}");   // test aid
        if (!built) return;   // every scene is a painting now (Assets/themes); a missing one just leaves the plain window background
        if (_playing && appearing)
        {
            var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(900)) { EasingFunction = new QuadraticEase(), FillBehavior = FillBehavior.Stop };
            Timeline.SetDesiredFrameRate(fade, SceneFps);
            BeginAnimation(OpacityProperty, fade);
        }
    }

    // ---- helpers ---------------------------------------------------------------------------------------------

    private double R(double a, double b) => a + _rng.NextDouble() * (b - a);

    private static Brush Freeze(Brush b) { b.Freeze(); return b; }

    private static Duration D(double seconds) => new(TimeSpan.FromSeconds(seconds));

    /// <summary>From → to again and again, starting part-way through so the sprites never move in step.</summary>
    private void Loop(IAnimatable target, DependencyProperty dp, double from, double to, double seconds, double phase, bool reverse = false, bool smooth = false, int? fps = null)
    {
        var a = new DoubleAnimation(from, to, D(seconds))
        {
            RepeatBehavior = RepeatBehavior.Forever, AutoReverse = reverse, BeginTime = TimeSpan.FromSeconds(-phase * seconds * (reverse ? 2 : 1)),
            EasingFunction = smooth ? new SineEase { EasingMode = EasingMode.EaseInOut } : null,
        };
        Timeline.SetDesiredFrameRate(a, fps ?? SceneFps);
        Animate(target, dp, a);
    }
}
