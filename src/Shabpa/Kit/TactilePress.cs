using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Shabpa.Kit;

/// <summary>Signature press for a button's visual surface, not its layout/hit target. A short
/// compression (keeps the rounded face) and settle. No animation clock while idle or hidden.</summary>
public static class TactilePress
{
    internal const double PressScale = TactileProfile.PressScale;
    internal const double PressDepth = TactileProfile.PressDepth;
    internal const int PressMs = TactileProfile.PressMs;
    internal const int ReleaseMs = TactileProfile.ReleaseMs;

    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(TactilePress), new PropertyMetadata(false, EnabledChanged));
    public static bool GetEnabled(DependencyObject d) => (bool)d.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject d, bool value) => d.SetValue(EnabledProperty, value);

    public static readonly DependencyProperty PressedProperty = DependencyProperty.RegisterAttached(
        "Pressed", typeof(bool), typeof(TactilePress), new PropertyMetadata(false, PressedChanged));
    public static bool GetPressed(DependencyObject d) => (bool)d.GetValue(PressedProperty);
    public static void SetPressed(DependencyObject d, bool value) => d.SetValue(PressedProperty, value);

    private sealed class State
    {
        public ButtonBase? Button;
        public RoutedEventHandler? Click;
        public Transform? Original;
        public Point Origin;
        public TransformGroup? Group;
        public ScaleTransform Scale = new(1, 1);
        public TranslateTransform Move = new();
        public long LastPhysicalPress;
        public int Generation;
    }
    private static readonly ConditionalWeakTable<FrameworkElement, State> States = new();

    private static void EnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement surface) return;
        if ((bool)e.NewValue)
        {
            // Low-memory is a restart-bound preference; no tactile decoration state or handlers.
            if (Hub.I?.Settings.LowMemory == true) return;
            States.GetOrCreateValue(surface);
            surface.Loaded += Loaded;
            surface.Unloaded += Unloaded;
            surface.IsVisibleChanged += VisibilityChanged;
            surface.IsEnabledChanged += VisibilityChanged;
            if (surface.IsLoaded) Connect(surface);
        }
        else
        {
            surface.Loaded -= Loaded;
            surface.Unloaded -= Unloaded;
            surface.IsVisibleChanged -= VisibilityChanged;
            surface.IsEnabledChanged -= VisibilityChanged;
            Disconnect(surface);
        }
    }

    private static void Loaded(object sender, RoutedEventArgs e) => Connect((FrameworkElement)sender);
    private static void Unloaded(object sender, RoutedEventArgs e) => Disconnect((FrameworkElement)sender);
    private static void VisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        var surface = (FrameworkElement)sender;
        if ((!surface.IsVisible || !surface.IsEnabled) && States.TryGetValue(surface, out var state)) Reset(surface, state);
    }

    private static void Connect(FrameworkElement surface)
    {
        if (!States.TryGetValue(surface, out var state) || state.Button is not null) return;
        if (surface.TemplatedParent is not ButtonBase button) return;
        state.Button = button;
        // Space already drives IsPressed; Enter, access keys, and automation can raise Click
        // without it. Give these the same feedback, without firing the command ourselves.
        state.Click = (_, _) =>
        {
            if (!CanAnimate(surface) || GetPressed(surface)) return;
            if (state.LastPhysicalPress != 0 && TactileProfile.IsDuplicateClick(Stopwatch.GetElapsedTime(state.LastPhysicalPress).TotalMilliseconds)) return;
            Animate(surface, state, false, pulse: true);
        };
        button.Click += state.Click;
    }

    private static void Disconnect(FrameworkElement surface)
    {
        if (!States.TryGetValue(surface, out var state)) return;
        if (state.Button is { } button && state.Click is { } click) button.Click -= click;
        state.Button = null;
        state.Click = null;
        state.LastPhysicalPress = 0;
        Reset(surface, state);
    }

    private static bool CanAnimate(FrameworkElement surface) =>
        TactileProfile.CanAnimate(GetEnabled(surface), surface.IsLoaded, surface.IsVisible, surface.IsEnabled, Motion.RichEnabled);

    private static void PressedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement surface || !GetEnabled(surface) || !States.TryGetValue(surface, out var state)) return;
        if (!CanAnimate(surface)) { Reset(surface, state); return; }
        state.LastPhysicalPress = Stopwatch.GetTimestamp();
        Animate(surface, state, (bool)e.NewValue);
    }

    private static void Ensure(FrameworkElement surface, State state)
    {
        if (state.Group is not null && ReferenceEquals(surface.RenderTransform, state.Group)) return;
        state.Original = surface.RenderTransform;
        state.Origin = surface.RenderTransformOrigin;
        state.Scale = new ScaleTransform(1, 1);
        state.Move = new TranslateTransform();
        state.Group = new TransformGroup();
        if (state.Original is { } original && original != Transform.Identity)
            state.Group.Children.Add(original);
        state.Group.Children.Add(state.Scale);
        state.Group.Children.Add(state.Move);
        surface.SetCurrentValue(UIElement.RenderTransformOriginProperty, new Point(.5, .5));
        surface.SetCurrentValue(UIElement.RenderTransformProperty, state.Group);
    }

    private static void Animate(FrameworkElement surface, State state, bool down, bool pulse = false)
    {
        Ensure(surface, state);
        var generation = ++state.Generation;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        AnimationTimeline Make(double from, double to, double pulseTarget)
        {
            if (!pulse)
                return new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(down ? PressMs : ReleaseMs))
                    { EasingFunction = ease, FillBehavior = FillBehavior.Stop };
            var keyframes = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(PressMs + ReleaseMs), FillBehavior = FillBehavior.Stop };
            keyframes.KeyFrames.Add(new EasingDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            keyframes.KeyFrames.Add(new EasingDoubleKeyFrame(pulseTarget, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(PressMs)), ease));
            keyframes.KeyFrames.Add(new EasingDoubleKeyFrame(to, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(PressMs + ReleaseMs)), ease));
            return keyframes;
        }
        var oldScale = state.Scale.ScaleX;
        var oldY = state.Move.Y;
        var targetScale = down ? PressScale : 1;
        var targetY = down ? PressDepth : 0;
        // A very quick pointer tap still has visible tactile release.
        if (!down && !pulse) (oldScale, oldY) = TactileProfile.ReleaseStart(oldScale, oldY);
        var a = Make(oldScale, targetScale, PressScale);
        var b = Make(oldScale, targetScale, PressScale);
        var c = Make(oldY, targetY, PressDepth);
        state.Scale.ScaleX = state.Scale.ScaleY = targetScale;
        state.Move.Y = targetY;
        if (!down)
            c.Completed += (_, _) => { if (generation == state.Generation) Reset(surface, state); };
        state.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, a, HandoffBehavior.SnapshotAndReplace);
        state.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, b, HandoffBehavior.SnapshotAndReplace);
        state.Move.BeginAnimation(TranslateTransform.YProperty, c, HandoffBehavior.SnapshotAndReplace);
    }

    private static void Reset(FrameworkElement surface, State state)
    {
        ++state.Generation;
        state.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        state.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        state.Move.BeginAnimation(TranslateTransform.YProperty, null);
        if (state.Group is not null && ReferenceEquals(surface.RenderTransform, state.Group))
        {
            surface.SetCurrentValue(UIElement.RenderTransformProperty, state.Original ?? Transform.Identity);
            surface.SetCurrentValue(UIElement.RenderTransformOriginProperty, state.Origin);
        }
        state.Group = null;
        state.Original = null;
    }
}
