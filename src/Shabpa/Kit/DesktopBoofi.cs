using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Shabpa.Core;

namespace Shabpa.Kit;

// Desktop-only adaptation of Pro's DesktopBoofi. All positions are physical pixels.
// Frame callbacks are subscribed only during motion. The lightweight foreground check also runs at rest.
internal sealed partial class DesktopBoofi : Window
{
    private readonly BidarOwl _owl = new() { Width = DeskFootprint.ArtWidth, Height = DeskFootprint.ArtHeight, Cursor = Cursors.Hand };
    private readonly DispatcherTimer _life = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(400) };
    private BoofiRenderCadence _frameCadence;
    private bool _framesActive;
#if SHABPA_TESTHOOKS
    private long _renderedMotionFrames;
#endif
    private readonly DispatcherTimer _hush = new() { Interval = TimeSpan.FromSeconds(4) };
    private readonly Stopwatch _clock = new();
    private readonly DeskBody _body = new();
    private readonly AngerMeter _anger = new();
    private int _turnSide = -1;
    private readonly List<(double t, double x, double y)> _samples = [];
    private readonly Random _rng = new();
    private readonly TextBlock _text = new() { Foreground = Brushes.White, FontSize = 14, TextWrapping = TextWrapping.Wrap, LineHeight = 22 };
    private Window? _bubble;
    private ContextMenu? _menu;
    private IntPtr _handle, _perch, _destination;
    private FlightPlan? _plan;
    private Pt _pos, _press, _grab;
    private bool _pressed, _moved, _paused, _closed, _hop;
    private double _elapsed;
    private long _next = Environment.TickCount64 + 23000;
    private MonitorInfo _monitor = OverlayWin.PrimaryMonitor();
    private DeskFootprint Footprint => DeskFootprint.At(_monitor.Scale);
    private int W => Footprint.Width;
    private int H => Footprint.Height;
    private PxBox Work => _monitor.Work;
    private DeskPose _pose;
    private readonly Action<string> _open;
    private readonly Action _disable;

    [StructLayout(LayoutKind.Sequential)] private struct Pixel { public int X, Y; }
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Pixel p);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int index, int flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT rc, int size);
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int L, T, R, B; }

    private static void Passive(Window w, bool transparent)
    {
        w.AllowsTransparency = true;
        w.WindowStyle = WindowStyle.None;
        w.Background = Brushes.Transparent;
        w.Topmost = true;
        w.ShowInTaskbar = w.ShowActivated = w.Focusable = false;
        w.ResizeMode = ResizeMode.NoResize;
        w.WindowStartupLocation = WindowStartupLocation.Manual;
        w.SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(w).Handle;
            SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x08000000 | 0x80 | (transparent ? 0x20 : 0));
            HwndSource.FromHwnd(h)?.AddHook(NoFocus);
        };
    }

    private static IntPtr NoFocus(IntPtr h, int message, IntPtr wp, IntPtr lp, ref bool handled)
    {
        if (message != 0x21) return IntPtr.Zero; // WM_MOUSEACTIVATE
        handled = true;
        return new IntPtr(3); // MA_NOACTIVATE, deliver the click
    }

    private IntPtr DesktopHitTest(IntPtr h, int message, IntPtr wp, IntPtr lp, ref bool handled)
    {
        if (message == 0x84 && !_pressed && GetCursorPos(out var p) && OverlayWin.Rect(h, out var r) &&
            !DeskFootprint.Hit(p.X - r.X, p.Y - r.Y, _monitor.Scale))
        {
            handled = true;
            return new IntPtr(-1); // HTTRANSPARENT: the new visual-only border never starts a drag.
        }
        return IntPtr.Zero;
    }

    internal DesktopBoofi(Action<string> open, Action disable)
    {
        _open = open;
        _disable = disable;
        Passive(this, false);
        Title = "Boofi";
        FlowDirection = FlowDirection.LeftToRight;
        Width = DeskFootprint.HostWidth; Height = DeskFootprint.HostHeight;
        _owl.EnableDesktopTurn();
        _owl.Still = true; // the desktop controller already owns idle motion
        _owl.UseOutfit = true;
        Content = _owl;
        // The extra transparent border gives visual effects room to draw, not more click area.
        _owl.Margin = new Thickness(0, 0, 0, DeskFootprint.VisualPad);
        SourceInitialized += (_, _) => HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(DesktopHitTest);
        _owl.HorizontalAlignment = HorizontalAlignment.Center;
        _owl.VerticalAlignment = VerticalAlignment.Bottom;
        _owl.PreviewMouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            if (!_paused && GetCursorPos(out var p)) Press(new Pt(p.X,p.Y));
        };
        _owl.PreviewMouseLeftButtonUp += (_, e) => { e.Handled = true; Release(); };
        _owl.LostMouseCapture += (_, _) => { if (_pressed) CancelPress(); };
        _owl.PreviewMouseRightButtonUp += (_, e) => { e.Handled = true; OpenMenu(); };
        _hush.Tick += (_, _) => Hush();
        _life.Tick += (_, _) => Live();
        IsVisibleChanged += (_, _) => { if (!IsVisible && _framesActive) StopMotion(); };
        Closed += (_, _) =>
        {
            _closed = true;
            _chat?.Close();
            _owl.UseOutfit = false;
            _life.Stop();
            StopMotion();
            if (_menu != null) _menu.IsOpen = false;
            Hush();
            _bubble?.Close();
        };
    }

    internal void Start()
    {
        _handle = new WindowInteropHelper(this).EnsureHandle();
        SetPos(new Pt(Work.X + (Work.W - W) * .74, Work.Bottom - H));
        Live();
        _life.Start();
    }

    private static bool Geometry(IntPtr h, out PxBox rect)
    {
        rect = default;
        if (h == IntPtr.Zero || IsIconic(h) || !IsWindowVisible(h)) return false;
        var name = new System.Text.StringBuilder(64);
        GetClassName(h, name, 64);
        if (name.ToString() is "WorkerW" or "Progman" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return false;
        if (DwmGetWindowAttribute(h, 9, out var r, Marshal.SizeOf<RECT>()) != 0) return OverlayWin.Rect(h, out rect);
        rect = new(r.L, r.T, r.R-r.L, r.B-r.T);
        return rect.W > 0 && rect.H > 0;
    }

    private void SetPos(Pt p)
    {
        _pos = p;
        var host = Footprint.Host(p);
        OverlayWin.MoveTo(_handle, host.x, host.y);
        if (_bubble?.IsVisible == true) PlaceBubble();
    }

    private static MonitorInfo At(int x, int y) => OverlayWin.MonitorAt(new PxBox(x,y,1,1));
    private Pt? Seat(IntPtr h) => h != _handle && Geometry(h, out var rect) &&
        (GetWindowLong(h,-20) & 0x80) == 0 ? DeskSpace.Perch(rect, Work, W, H, _monitor.Scale) : null;

    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Pixel point);

    // Select only the foreground window. Once airborne a transient focus change
    // need not interrupt the landing if that same ledge remains exposed.
    private Pt? ExposedSeat(IntPtr h)
    {
        if (Seat(h) is not { } edge) return null;
        if (Native.GetForegroundWindow() == h) return edge;
        var point = new Pixel { X = (int)edge.X + W/2, Y = (int)edge.Y + H + 8 };
        return WindowFromPoint(point) == h ? edge : null;
    }

    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr h, uint flags);

    private bool FullscreenOnMonitor(IntPtr front)
    {
        var screen = _monitor.Bounds;
        bool Covers(IntPtr h) => h != _handle && Geometry(h,out var box) && DeskSpace.Covers(box,screen);
        if (Covers(front)) return true;
        // A video can remain fullscreen here while another window has focus.
        // Query window handles only. No desktop pixels, captions or process data.
        // An edge alone may belong to a background window behind the active app.
        IntPtr Surface(int x, int y) => GetAncestor(WindowFromPoint(new Pixel { X = x, Y = y }), 2);
        var x = screen.X + screen.W / 2;
        var y = screen.Y + screen.H / 2;
        var middle = Surface(x,y);
        if (middle == _handle) middle = Surface(x + screen.W / 8,y);
        return middle != front && middle != IntPtr.Zero && Covers(middle) &&
            (Surface(screen.X + screen.W / 4,screen.Y + 8) == middle ||
             Surface(screen.Right - screen.W / 4,screen.Y + 8) == middle);
    }

    private void Live()
    {
        if (_closed) return;
        var front = Native.GetForegroundWindow();
        var monitor = At((int)_pos.X + W/2, (int)_pos.Y + H/2);
        if (monitor != _monitor)
        {
            _monitor = monitor;
            if (!_pressed && _pose != DeskPose.Thrown)
            {
                StopMotion();
                _perch = IntPtr.Zero;
                SetPos(DeskSpace.Fit(_pos, Work, W, H));
                Stand();
            }
        }
        if (FullscreenOnMonitor(front))
        {
            if (!IsVisible && !_framesActive && _bubble?.IsVisible != true) return;
            if (_menu != null) _menu.IsOpen = false;
            StopMotion();
            Hush();
            _chat?.Close();
            if (IsVisible) Hide();
            return;
        }
        if (!IsVisible)
        {
            _perch = IntPtr.Zero;
            SetPos(DeskSpace.Fit(new Pt(_pos.X, Work.Bottom - H), Work, W, H));
            Stand();
            Show();
            SetPos(_pos);
        }
        if (_chat?.IsVisible == true)
        {
            if (!_anger.Sulking(DateTime.Now)) return; // stay beside the conversation, do not fly away
            _chat.Close();
        }
        if (_paused || _pressed || _framesActive) return;
        if (_anger.Forgave(DateTime.Now)) { Stand(); Say(AngerMeter.Forgive(L.En, _rng)); return; }
        if (_perch != IntPtr.Zero)
        {
            if (ExposedSeat(_perch) is not { } target)
            {
                _perch = IntPtr.Zero;
                Fly(new Pt(_pos.X, Work.Bottom - H), IntPtr.Zero);
                return;
            }
            if (_pos != target) SetPos(target);
        }
        if (_pose == DeskPose.Sulking || _bubble?.IsVisible == true || Environment.TickCount64 < _next || !Motion.Enabled) return;
        _next = Environment.TickCount64 + _rng.Next(32000, 70000);
        if (_perch == IntPtr.Zero && Seat(front) is { } seat && _rng.Next(3) != 0)
            Fly(seat, front);
        else
        {
            var hop = _perch == IntPtr.Zero && _rng.Next(2) == 0;
            var x = hop ? _pos.X + (_pos.X > Work.X + Work.W / 2 ? -96 : 96) * _monitor.Scale
                : Work.X + (Work.W - W) * (.12 + .76 * _rng.NextDouble());
            Fly(new Pt(x, Work.Bottom - H), IntPtr.Zero, hop);
        }
    }

    private void StopMotion()
    {
        StopFrames();
        _clock.Stop();
        _plan = null;
        _pressed = false;
        if (_owl.IsMouseCaptured) _owl.ReleaseMouseCapture();
    }

    private void Stand()
    {
        StopFrames();
        _plan = null;
        var sulk = _anger.Sulking(DateTime.Now);
        _pose = sulk ? DeskPose.Sulking : _perch == IntPtr.Zero ? DeskPose.Standing : DeskPose.Perched;
        _body.Land(_pos);
        _owl.ApplyFlight(new FlightFrame(_pos,14,14,0,1,_perch != IntPtr.Zero,true));
        _owl.TurnAway(sulk, _turnSide);
        _owl.SetMood(sulk ? BidarMood.Angry : BidarMood.Idle);
    }

    private void Fly(Pt target, IntPtr perch, bool hop = false)
    {
        if (!IsVisible || _closed) return;
        StopMotion();
        Hush();
        _perch = IntPtr.Zero;
        _destination = perch;
        _hop = hop;
        target = DeskSpace.Fit(target,Work,W,H);
        var plan = FlightPlanner.Plan(_pos,target,W,H,new Box(Work.X,Work.Y,Work.W,Work.H),[],_rng);
        if (!Motion.Enabled || plan == null) { SetPos(target); _perch = perch; Stand(); return; }
        _plan = hop ? plan with { Seconds = .47 } : plan;
        _pose = hop ? DeskPose.Hop : DeskPose.Flying;
        _owl.SetMood(BidarMood.Fly);
        _elapsed = 0;
        _clock.Restart();
        StartFrames();
    }

    private void StartFrames()
    {
        if (_framesActive || _closed || _paused || !IsVisible) return;
        _frameCadence = default;
        _framesActive = true;
        CompositionTarget.Rendering += RenderFrame;
    }

    private void StopFrames()
    {
        if (!_framesActive) return;
        _framesActive = false;
        CompositionTarget.Rendering -= RenderFrame;
    }

    private void RenderFrame(object? sender, EventArgs e)
    {
        if (!_framesActive || _closed || _paused || !IsVisible || e is not RenderingEventArgs rendering ||
            !_frameCadence.Take(rendering.RenderingTime)) return;
#if SHABPA_TESTHOOKS
        _renderedMotionFrames++;
#endif
        Frame();
    }

    private void Frame()
    {
        if (_paused || !IsVisible || _closed) return;
        if (_pressed)
        {
#if SHABPA_TESTHOOKS
            if (_testHand is { } test) { Drag(test); return; }
#endif
            if (Mouse.LeftButton == MouseButtonState.Released) { Release(); return; }
            if (GetCursorPos(out var p)) Drag(new Pt(p.X,p.Y));
            return;
        }
        if (_plan is { } plan)
        {
            var elapsed = _clock.Elapsed.TotalSeconds;
            if (elapsed >= FlightMotion.Crouch + plan.Seconds) _pose = DeskPose.Landing;
            var f = FlightMotion.Frame(plan, elapsed);
            if (_hop && f.Airborne)
            {
                double u = (elapsed - FlightMotion.Crouch) / plan.Seconds;
                f = f with { Pos = new Pt(plan.From.X + u * (plan.To.X - plan.From.X),
                    plan.From.Y - 4 * u * (1-u) * Math.Min(54 * _monitor.Scale, plan.From.Y - Work.Y)),
                    WingL = 14 + 58 * Math.Sin(Math.PI * u), WingR = 14 + 58 * Math.Sin(Math.PI * u) };
            }
            if (_destination != IntPtr.Zero)
            {
                if (ExposedSeat(_destination) is not { } edge)
                {
                    Fly(new Pt(_pos.X,Work.Bottom-H),IntPtr.Zero);
                    return;
                }
                // Follow a moving surface, including during wing fold. Never collide on ascent.
                if (elapsed >= FlightMotion.Crouch + plan.Seconds || _perch != IntPtr.Zero ||
                    (elapsed > FlightMotion.Crouch + plan.Seconds / 2 && _pos.Y <= edge.Y &&
                     f.Pos.Y >= edge.Y && Math.Abs(f.Pos.X - edge.X) <= W / 2))
                {
                    _body.Land(edge);
                    _perch = _destination;
                    _pose = DeskPose.Perched;
                    f = f with { Pos = edge, Tilt = 0, Airborne = true }; // no shadow below the edge
                }
                else if (plan.To != edge)
                {
                    _plan = plan with { To = edge, C2 = new Pt(edge.X, Math.Max(Work.Y, edge.Y - H)) };
                }
            }
            SetPos(f.Pos);
            _owl.ApplyFlight(f);
            if (f.Done) { _perch = _destination; Stand(); }
            return;
        }
        if (_pose is not (DeskPose.Thrown or DeskPose.Impact)) return;
        var now = _clock.Elapsed.TotalSeconds;
        double vx = _body.VX, vy = _body.VY;
        _body.Advance(now - _elapsed, () =>
        {
            _monitor = At((int)_body.X + W/2, (int)_body.Y + H/2);
            DeskSpace.Bounds(_body,Work,W,H,(x,y) => At(x,y).Work);
        });
        _elapsed = now;
        _pose = _body.VX * vx < 0 || _body.VY * vy < 0 && vy > 0 ? DeskPose.Impact : DeskPose.Thrown;
        SetPos(new Pt(_body.X,_body.Y));
        var wing = 60 + Math.Sin(now * 22) * 35;
        _owl.ApplyFlight(new FlightFrame(_pos,wing,wing,Math.Clamp(_body.VX * .016,-24,24),_pose == DeskPose.Impact ? .88 : 1,true,false));
        if (!_body.Resting) return;
        var impact = _body.TakeImpact();
        int n = _anger.Threw(DateTime.Now);
        Stand();
        if (n >= 3) { _chat?.Close(); Say(AngerMeter.Line(5,L.En,_rng)); return; }
        var hard = impact > 1100 * _monitor.Scale;
        _owl.SetMood(hard ? BidarMood.Angry : BidarMood.Surprised);
        if (hard) _owl.Shiver();
        Say(hard ? AngerMeter.HardLine(L.En, _rng) : AngerMeter.Line(n,L.En,_rng));
    }

    private void Press(Pt cursor)
    {
        StopMotion();
        Hush();
        _press = cursor;
        _grab = new(cursor.X-_pos.X,cursor.Y-_pos.Y);
        _moved = false;
#if SHABPA_TESTHOOKS
        _pressed = _testHand != null || _owl.CaptureMouse();
#else
        _pressed = _owl.CaptureMouse();
#endif
        if (!_pressed) { Stand(); return; }
        _samples.Clear();
        _samples.Add((0,cursor.X,cursor.Y));
        _clock.Restart();
        StartFrames();
    }

    private void Drag(Pt cursor)
    {
        _monitor = At((int)cursor.X,(int)cursor.Y);
        if (!_moved && !DeskSpace.Dragged(_press,cursor,_monitor.Scale)) return;
        if (!_moved)
        {
            _moved = true;
            _chat?.Close();
            _perch = IntPtr.Zero;
            _pose = DeskPose.Held;
            _owl.TurnAway(false);
            _owl.SetMood(BidarMood.Worried);
        }
        var t = _clock.Elapsed.TotalSeconds;
        _samples.Add((t,cursor.X,cursor.Y));
        if (_samples.Count > 12) _samples.RemoveAt(0);
        SetPos(DeskSpace.Fit(new Pt(cursor.X-_grab.X,cursor.Y-_grab.Y),Work,W,H));
        // In low mode direct pointer dragging remains functional, without animated wings or tilt.
        if (Hub.I?.Settings.LowMemory != true)
            _owl.ApplyFlight(new FlightFrame(_pos,98,98,Math.Sin(t*9)*8,1,true,false));
    }

    private void CancelPress()
    {
        StopMotion();
        Stand();
    }

    private void Release()
    {
        if (!_pressed) return;
#if SHABPA_TESTHOOKS
        if (_testHand is { } test) Drag(test);
        else
#endif
        if (GetCursorPos(out var point)) Drag(new Pt(point.X,point.Y));
        StopMotion();
        _next = Environment.TickCount64 + 26000;
        if (!_moved)
        {
            Stand();
            if (!CanChat) { if (_anger.Sulking(DateTime.Now)) Say(AngerMeter.Grumble(L.En,_rng)); }
            else { _owl.SetMood(BidarMood.Happy); _owl.WaveWing(); OpenChat(); }
            return;
        }
        var (vx,vy) = DeskBody.Velocity(_samples);
        if (!DeskSpace.Thrown(vx,vy,_monitor.Scale))
        {
            Stand();
            Say(_anger.Sulking(DateTime.Now) ? AngerMeter.Grumble(L.En,_rng) : AngerMeter.PlayLine(L.En,_rng));
            return;
        }
        if (Math.Abs(vx) > 1) _turnSide = Math.Sign(vx);
        if (Hub.I?.Settings.LowMemory == true)
        {
            // Preserve throw/anger interaction, but settle immediately at the dragged position.
            var n = _anger.Threw(DateTime.Now);
            Stand();
            if (n >= 3) { _chat?.Close(); Say(AngerMeter.Line(5,L.En,_rng)); }
            else { _owl.SetMood(BidarMood.Surprised); Say(AngerMeter.Line(n,L.En,_rng)); }
            return;
        }
        _pose = DeskPose.Thrown;
        _body.X = _pos.X; _body.Y = _pos.Y;
        _body.Throw(vx,vy);
        _elapsed = 0;
        _clock.Restart();
        StartFrames();
    }

    private void Say(string line)
    {
        Hush();
        if (line == _text.Text) line = _anger.Sulking(DateTime.Now) ? L.T("هوف!", "Hmph!") : L.T("هوامو داری؟", "Got my back?");
        _text.Text = line;
        _text.FlowDirection = L.En ? FlowDirection.LeftToRight : FlowDirection.RightToLeft;
        if (_bubble == null)
        {
            _text.SetResourceReference(TextBlock.FontFamilyProperty, "Ui");
            _bubble = new Window { FlowDirection = FlowDirection.LeftToRight, SizeToContent = SizeToContent.WidthAndHeight, MaxWidth = 264,
                Content = new Border { Child = _text, CornerRadius = new CornerRadius(14), Padding = new Thickness(14,9,14,9),
                    Background = new SolidColorBrush(Color.FromArgb(248,30,28,74)) } };
            Passive(_bubble,true);
            new WindowInteropHelper(_bubble).EnsureHandle();
        }
        _bubble.Show();
        _bubble.UpdateLayout();
        PlaceBubble();
        _hush.Start();
    }

    private void PlaceBubble()
    {
        if (_bubble == null || !OverlayWin.Rect(new WindowInteropHelper(_bubble).Handle,out var b)) return;
        var top = _pos.Y - b.H < Work.Y ? _pos.Y + H : _pos.Y - b.H;
        var p = DeskSpace.Fit(new Pt(_pos.X + (W-b.W)/2,top), Work,b.W,b.H);
        OverlayWin.MoveTo(new WindowInteropHelper(_bubble).Handle,(int)p.X,(int)p.Y);
    }

    private void Hush()
    {
        _hush.Stop();
        if (_bubble?.IsVisible == true) _bubble.Hide();
        if (!_framesActive && !_closed && !_paused) Stand();
    }

    private void OpenMenu()
    {
        if (_paused || _closed) return;
        if (_pressed) CancelPress();
        _paused = true;
        _owl.PauseTurn(true);
        _clock.Stop();
        StopFrames();
        _menu = Menu();
        _menu.PlacementTarget = _owl;
        _menu.Closed += (_, _) =>
        {
            _paused = false;
            _owl.PauseTurn(false);
            _menu = null;
            if (!_closed && IsVisible && (_plan != null || _pose is DeskPose.Thrown or DeskPose.Impact))
            {
                _clock.Start();
                StartFrames();
            }
        };
        _menu.IsOpen = true;
    }

    private const string MenuStyles = """
        <ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
          <Style TargetType="ContextMenu">
            <Setter Property="FontFamily" Value="{DynamicResource Ui}"/>
            <Setter Property="FontSize" Value="13.5"/>
            <Setter Property="Template">
              <Setter.Value>
                <ControlTemplate TargetType="ContextMenu">
                  <Border Background="{DynamicResource Panel2}" BorderBrush="{DynamicResource Line}" BorderThickness="1" CornerRadius="12" Padding="5" SnapsToDevicePixels="True">
                    <StackPanel IsItemsHost="True"/>
                  </Border>
                </ControlTemplate>
              </Setter.Value>
            </Setter>
          </Style>
          <Style TargetType="MenuItem">
            <Setter Property="Foreground" Value="{DynamicResource Text}"/>
            <Setter Property="Template">
              <Setter.Value>
                <ControlTemplate TargetType="MenuItem">
                  <Border x:Name="Bd" CornerRadius="8" Padding="12,7,12,7" Background="Transparent">
                    <ContentPresenter ContentSource="Header" RecognizesAccessKey="False"/>
                  </Border>
                  <ControlTemplate.Triggers>
                    <Trigger Property="IsHighlighted" Value="True"><Setter TargetName="Bd" Property="Background" Value="{DynamicResource AccentSoft}"/></Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
              </Setter.Value>
            </Setter>
          </Style>
        </ResourceDictionary>
        """;

    private ContextMenu Menu()
    {
        var menu = new ContextMenu { FlowDirection = L.En ? FlowDirection.LeftToRight : FlowDirection.RightToLeft };
        try { menu.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(MenuStyles)); } catch { /* the plain menu still works */ }
        void Item(string text, Action act)
        {
            var mi = new MenuItem { Header = text };
            mi.Click += (_, _) => act();
            menu.Items.Add(mi);
        }
        Item(L.T("باز کردن شب‌پا", "Open Shabpa"), () => _open("home"));
        Item(L.T("دانلود زمان‌بندی‌شده", "Scheduled download"), () => _open("download"));
        Item(L.T("تنظیمات بوفی", "Boofi settings"), () => _open("settings"));
        Item(L.T("پنهان کردن بوفی", "Hide Boofi"), _disable);
        return menu;
    }
}
