using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Shabpa.Kit;

public sealed partial class BidarOwl
{
    // One finite clock per turn, no idle rendering callback. Only the desktop
    // character has this rig. Yaw is signed, in half-turns, relative to front.
    private static readonly DependencyProperty YawProperty = DependencyProperty.Register(
        "Yaw", typeof(double), typeof(BidarOwl), new PropertyMetadata(0d, (d,e) =>
            ((BidarOwl)d)._turn?.Pose((double)e.NewValue)));
    private DesktopTurn? _turn;
    private AnimationClock? _turnClock;
    private double _goal;
#if SHABPA_TESTHOOKS
    internal bool DesktopOutfit(bool custom) => _useOutfit && _hasLantern == custom && _hasHat == custom &&
        (_lantern.Visibility == Visibility.Visible) != custom && (_gLantern.Children.Count>0) == custom &&
        (_gHat.Children.Count>0) == custom && _hasWatch == custom && _hasGlasses == custom &&
        (_gNeck.Children.Count>0) == custom && (_bodyEl?.Fill is ImageBrush) == custom;
#endif
    internal double Yaw => (double)GetValue(YawProperty);
    internal bool Turning => _turnClock != null;

    internal void EnableDesktopTurn()
    {
        _turn = new DesktopTurn(this);
        IsVisibleChanged += (_,_) => { if (!IsVisible) FinishTurn(); };
        Unloaded += (_,_) => FinishTurn();
    }

    private void FinishTurn()
    {
        if (_turnClock == null) return;
        SetValue(YawProperty, _goal);
        _turnClock.Completed -= TurnDone;
        _turnClock.Controller?.Remove();
        _turnClock = null;
        ApplyAnimationClock(YawProperty, null);
    }

    private void TurnDone(object? sender, EventArgs e) => FinishTurn();

    internal void PauseTurn(bool pause)
    {
        if (_turnClock?.Controller is not { } controller) return;
        if (pause) controller.Pause();
        else controller.Resume();
    }

    internal void TurnAway(bool turned, int side = -1)
    {
        var current = Yaw;
        // A grab or release during rotation reverses along the same arc.
        double end = turned ? Math.CopySign(1, Math.Abs(current) > .001 ? current : side) : 0;
        if (_goal == end && Motion.Enabled) return;
        _goal = end;
        if (_turnClock != null) _turnClock.Completed -= TurnDone;
        if (!IsVisible || !Motion.Enabled || Math.Abs(current-end)<.001)
        {
            SetValue(YawProperty, end);
            FinishTurn();
            return;
        }
        var ms = Math.Max(75, 320 * Math.Abs(current-end));
        var anim = new DoubleAnimation(current, end, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            FillBehavior = FillBehavior.HoldEnd
        };
        // The new clock has no sample until the first rendering tick.
        // Leave the actual current pose underneath it, never the destination.
        SetValue(YawProperty, current);
        _turnClock?.Controller?.Remove();
        Timeline.SetDesiredFrameRate(anim, ActFps);
        _turnClock = anim.CreateClock();
        _turnClock.Completed += TurnDone;
        ApplyAnimationClock(YawProperty, _turnClock);
    }

    private sealed class DesktopTurn
    {
        private readonly BidarOwl _owl;
        private readonly Canvas _glasses, _neck, _bill, _breast, _left, _right, _leftWing, _rightWing;
        private readonly EllipseGeometry _bodyMask = new(new Point(50,74),35,36);
        private readonly CombinedGeometry _behind;
        private readonly TranslateTransform _hand = new();
        internal double Cosine { get; private set; } = 1;

        // A common pivot for pieces whose own transforms drive blinks, the
        // lower beak, lantern swing, etc. Preserve the existing vector shapes.
        private static Canvas Group(Canvas parent, params UIElement[] parts)
        {
            var layer = new Canvas { RenderTransform = new MatrixTransform() };
            int index = parent.Children.IndexOf(parts[0]);
            foreach (var part in parts) { parent.Children.Remove(part); layer.Children.Add(part); }
            parent.Children.Insert(index, layer);
            return layer;
        }

        internal DesktopTurn(BidarOwl owl)
        {
            _owl = owl;
            var root = owl._rig!;
            var head = (Canvas)owl._mouth.Parent;
            _bill = Group(head, head.Children.Cast<UIElement>().SkipWhile(x=>x!=owl._mouth).Take(3).ToArray());
            _left = Group(head, owl._cheekL, owl._eyeL.Root);
            _right = Group(head, owl._cheekR, owl._eyeR.Root);
            _breast = Group(root, [owl._bellyEl!, .. owl._chestMarks]);
            _glasses = Group(head, owl._gGlasses);
            _neck = Group(root, owl._gNeck);
            var lamp = Group(root, owl._glow, owl._lantern, owl._gLantern);
            owl._gLantern.RenderTransform = owl._lanSwing;
            lamp.RenderTransform = _hand;
            _leftWing = Group(root, owl._wlPath!, owl._gWatch);
            _rightWing = Group(root, owl._wrPath!, lamp);
            _behind = new CombinedGeometry(GeometryCombineMode.Exclude,
                new RectangleGeometry(new Rect(-50,-50,200,220)), _bodyMask);
            // Back feathers are on the body, under the near wing.
            root.Children.Remove(owl._backFeathers);
            root.Children.Insert(root.Children.IndexOf(_leftWing), owl._backFeathers);
            owl._moon.RenderTransform = new MatrixTransform();
            owl._backFeathers.RenderTransform = new MatrixTransform();
        }

        // Orthographic projection on the curved head. Each eye turns out of
        // view at a different angle. Nothing is flipped or scaled through zero.
        private static void Surface(UIElement layer, double pivot, double x, double width, double opacity)
        {
            layer.Visibility = opacity <= 0 ? Visibility.Hidden : Visibility.Visible;
            layer.Opacity = Math.Clamp(opacity,0,1);
            var sx = Math.Max(.05,width);
            ((MatrixTransform)layer.RenderTransform).Matrix = new Matrix(sx,0,0,1,x-pivot*sx,0);
        }

        internal void Pose(double yaw)
        {
            var a = yaw * Math.PI;
            var c = Cosine = Math.Cos(a);
            var s = Math.Sin(a);
            var left = c + .49*s;
            var right = c - .49*s;
            Surface(_left,37,50-13*c+26*s,Math.Min(1,left),left*4);
            Surface(_right,63,50+13*c+26*s,Math.Min(1,right),right*4);
            Surface(_bill,50,50+34*s,.66+.34*Math.Max(0,c),(c+.30)*5);
            Surface(_breast,50,50+21*s,c,c*4);
            Surface(_glasses,50,50+25*s,c,c*4);
            Surface(_neck,50,50+20*s,c,c*4);
            Canvas.SetLeft(_owl._gWatch,30*(1-c));
            Surface(_owl._moon,44,50-6*c+20*s,Math.Min(1,c+.26*s),Math.Min(c,c+.26*s)*4);
            Surface(_owl._backFeathers,50,50-20*s,-c,-c*4);

            // As the far wing recedes, the body's silhouette progressively
            // occludes both its tip and the lamp. The front and rear endpoints
            // are identical whichever way the character got there.
            _bodyMask.RadiusX = 35 * Math.Min(1, Math.Abs(s)*2.6);
            void Shoulder(Canvas wing, int side)
            {
                var behind = side*s > .001;
                wing.Clip = behind ? _behind : null;
                wing.Opacity = behind ? Math.Clamp((Math.Abs(c)-.38)*3,0,1) : 1;
            }
            Canvas.SetLeft(_owl._wlPath!,50-30*c);
            Canvas.SetLeft(_owl._wrPath!,50+30*c);
            Shoulder(_leftWing,-1);
            Shoulder(_rightWing,1);
            _owl.ApplyRig();
        }

        // Resolve the original hand offset (6,32) in the wing's local axes
        // at its resting angle. Use the actual wing angle even during a grab.
        private static readonly double RestAngle = 14*Math.PI/180;
        private static readonly double Along = 32*Math.Cos(RestAngle) + 6*Math.Sin(RestAngle);
        private static readonly double Across = 6*Math.Cos(RestAngle) - 32*Math.Sin(RestAngle);

        internal void FollowHand()
        {
            var (sin,cos) = Math.SinCos(-_owl._wingR.Angle*Math.PI/180);
            // The replacement lantern artwork has a slightly different grip.
            var grip = _owl._hasLantern ? RestHandX - 86 : 0;
            _hand.X = 30*Cosine + Across*Cosine*cos + Along*sin - 36 + grip*(Cosine-1);
            _hand.Y = Along*cos - Across*Cosine*sin - 32;
        }
    }
}
