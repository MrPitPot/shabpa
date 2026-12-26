using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Shabpa.Core;

internal static partial class TrayTrace
{
    private delegate void RouteCallback(IntPtr context, IntPtr row, int change);
    private static readonly RouteCallback OnRoute = (_, _, change) =>
    {
        Interlocked.Increment(ref _routes);
        // Route updates often arrive in bursts. Never dereference or log the row.
        var now = Environment.TickCount64;
        if (now - Interlocked.Exchange(ref _routeTime, now) > 250)
            Signal($"route-change kind={change}");
    };
    [DllImport("iphlpapi.dll")]
    private static extern uint NotifyRouteChange2(ushort family, RouteCallback callback,
        IntPtr context, byte initial, out IntPtr handle);
    [DllImport("iphlpapi.dll")]
    private static extern uint CancelMibChangeNotify2(IntPtr handle);

    // Process-wide ETW requests, including secondary windows. Not displayed frames.
    private static int _sessions, _presents, _creations;
    internal static void GraphicsSession(bool started) => Interlocked.Add(ref _sessions, started ? 1 : -1);
    internal static void CountPresent() => Interlocked.Increment(ref _presents);
    internal static void CountCreation() => Interlocked.Increment(ref _creations);

    private static IntPtr _routeHandle;
    private static long _routeTime;
    private static int _routes;
    private static volatile bool _stop;
    private static EventHandler? _sample;

    internal static void Signal(string message)
    {
        if (_last is { } stage) Write(stage.Id, message);
    }

    private static void StartDiagnostics(Window window)
    {
        _last = new(Guid.NewGuid(), "startup");
        Signal($"v3.20.20 os={Environment.OSVersion.Version.Build} tier={RenderCapability.Tier >> 16} software={Motion.SoftwareRendering}");
        // Only sample a frame following a real interaction. Keeping a rendering
        // subscription alive in idle/tray would change the behavior under test.
        void Clear()
        {
            if (_sample != null) CompositionTarget.Rendering -= _sample;
            _sample = null;
        }
        void Observe(string reason)
        {
            Mark(reason);
            if (_sample != null || !window.IsVisible || window.WindowState == WindowState.Minimized) return;
            var start = Environment.TickCount64;
            _sample = (_, _) =>
            {
                Clear();
                Signal($"wpf-render after={reason} ms={Environment.TickCount64 - start}");
            };
            CompositionTarget.Rendering += _sample;
        }
        window.PreviewMouseDown += (_, _) => Observe("mouse-down");
        window.Activated += (_, _) => Observe("activation");
        window.Deactivated += (_, _) => Observe("deactivation");
        window.IsVisibleChanged += (_, _) => { if (!window.IsVisible) Clear(); };
        window.StateChanged += (_, _) => { if (window.WindowState == WindowState.Minimized) Clear(); };

        var dispatcher = window.Dispatcher;
        var worker = new Thread(() =>
        {
            try
            {
                var status = NotifyRouteChange2(0, OnRoute, IntPtr.Zero, 0, out _routeHandle);
                Signal($"route-watch status={status}");
            }
            catch { Signal("route-watch-unavailable"); }
            int pending = 0;
            long sent = 0;
            while (!_stop && !dispatcher.HasShutdownStarted)
            {
                int presents = Interlocked.Exchange(ref _presents, 0);
                int creations = Interlocked.Exchange(ref _creations, 0);
                Signal(Volatile.Read(ref _sessions) > 0
                    ? $"etw ownPresent={presents} ownCreate={creations}"
                    : "etw-unavailable");
                int changes = Interlocked.Exchange(ref _routes, 0);
                if (changes > 0) Signal($"route-events count={changes}");
                if (Interlocked.CompareExchange(ref pending, 1, 0) == 0)
                {
                    sent = Environment.TickCount64;
                    try
                    {
                        dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
                        {
                            try
                            {
                                Signal($"ui-ack ms={Environment.TickCount64 - sent} active={window.IsActive} visible={window.IsVisible} state={window.WindowState} focus={window.IsKeyboardFocusWithin} software={Motion.SoftwareRendering} renderPending={_sample != null}");
                            }
                            finally { Volatile.Write(ref pending, 0); }
                        });
                    }
                    catch (InvalidOperationException) { break; }
                }
                else Stall(Environment.TickCount64 - sent);
                Thread.Sleep(1000);
            }
            if (_routeHandle != IntPtr.Zero) CancelMibChangeNotify2(_routeHandle);
        }) { IsBackground = true, Name = "Shabpa local UI watchdog" };
        worker.Start();
    }

    private static void StopDiagnostics()
    {
        _stop = true;
        if (_sample != null) CompositionTarget.Rendering -= _sample;
        _sample = null;
        Signal("stop");
    }
}
