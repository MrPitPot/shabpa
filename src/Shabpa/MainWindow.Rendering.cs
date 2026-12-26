using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Shabpa.Core;

namespace Shabpa;

public partial class MainWindow
{
    private readonly DisplayRecovery _display = new();
    private DispatcherTimer? _renderRetry;
    private long _renderCheckSince;
    private bool _changingRenderer;
    private static bool Windows10 => OperatingSystem.IsWindowsVersionAtLeast(10) &&
        !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000);

    private void OnRenderActivated()
    {
        _renderCheckSince = Environment.TickCount64;
        if (_display.Pending) ScheduleHardwareRetry();
    }

    private void CheckRenderHealth()
    {
        if (!IsActive || _changingRenderer) return;

        var now = Environment.TickCount64;
        if (Motion.SoftwareRendering)
        {
            if (Windows10 && _display.TakeRepaint(now, SensorHub.Changes.Last))
            {
                RequestWindowPaint();
                TrayTrace.Signal("window-network-repaint");
            }
            return;
        }

        if (!_display.CanRecover || now - _renderCheckSince < 500 ||
            Hub.I.Telemetry.StalledRenderSize(now, _renderCheckSince) is not { } size) return;

        var dpi = VisualTreeHelper.GetDpi(this);
        // The hardware back buffer can include the resize borders.
        if (Math.Abs(size.Width - ActualWidth * dpi.DpiScaleX) > 24 * dpi.DpiScaleX ||
            Math.Abs(size.Height - ActualHeight * dpi.DpiScaleY) > 24 * dpi.DpiScaleY) return;

        RecoverSwapChain(size);
    }

    internal bool AutomaticRainRecovery => _display.Path == DisplayPath.Fallback;

    internal void RecoverSwapChain((int Width, int Height) size)
    {
        if (!_display.CanRecover || Motion.SoftwareRendering || !SetRenderCompatibility(_display.Recovery)) return;
        Log.Diagnostic($"main window rendering: repeated D3D9 swap-chain creation at {size.Width}x{size.Height}; software recovery");
        if (_display.Pending) ScheduleHardwareRetry();
    }

    private void ScheduleHardwareRetry()
    {
        if (_renderRetry is null)
        {
            _renderRetry = new DispatcherTimer(DispatcherPriority.Background, Dispatcher);
            _renderRetry.Tick += RetryHardwareRendering;
        }
        _renderRetry.Stop();
        var delay = _display.RetryDelay(Environment.TickCount64, Windows10 ? SensorHub.Changes.Last : -1);
        _renderRetry.Interval = TimeSpan.FromMilliseconds(Math.Max(1, delay));
        _renderRetry.Start();
    }

    private void RetryHardwareRendering(object? sender, EventArgs e)
    {
        _renderRetry?.Stop();
        // Activation will re-arm a deferred retry. A manual selection cancels it.
        if (!_display.Pending || !Shown || !IsActive) return;
        if (_display.RetryDelay(Environment.TickCount64, Windows10 ? SensorHub.Changes.Last : -1) > 0)
        {
            ScheduleHardwareRetry();
            return;
        }
        if (SetRenderCompatibility(DisplayPath.Retried))
            Log.Diagnostic("main window rendering: retried hardware after software recovery");
    }

    internal void ToggleRenderCompatibility()
    {
        if (!SetRenderCompatibility(_display.Toggle)) return;
        _renderRetry?.Stop();
        var software = Hub.I.MainWindowSoftwareRendering;
        Log.Diagnostic($"main window rendering: manually set to {(software ? "software" : "hardware")}");
        ShowToast(L.T("حالت سازگاری تصویر", "Display compatibility"),
            software ? L.T("رسم پنجره با پردازنده فعال شد.", "The window is using software rendering.")
                     : L.T("رسم پنجره با کارت گرافیک دوباره فعال شد.", "Hardware rendering was re-enabled for the window."));
    }

    private bool SetRenderCompatibility(DisplayPath path)
    {
        if (_changingRenderer || Motion.ProcessSoftwareRendering ||
            PresentationSource.FromVisual(this) is not HwndSource { CompositionTarget: { } target }) return false;

        _changingRenderer = true;
        try
        {
            var software = DisplayRecovery.Software(path);
            target.RenderMode = software ? RenderMode.SoftwareOnly : RenderMode.Default;
            _renderCheckSince = Environment.TickCount64;
            _display.Applied(path, _renderCheckSince);
            Hub.I.MainWindowSoftwareRendering = software;
            TrayTrace.Signal(software ? "window-software" : "window-default");
            _scene?.RefreshRenderingMode();
            RequestWindowPaint();
            return true;
        }
        finally { _changingRenderer = false; }
    }

    [DllImport("user32.dll")]
    private static extern bool InvalidateRect(IntPtr window, IntPtr rect, bool erase);

    private void RequestWindowPaint()
    {
        // Queue a paint without forcing synchronous layout or changing focus.
        Root.InvalidateVisual();
        if (Windows10 && PresentationSource.FromVisual(this) is HwndSource source && source.Handle != IntPtr.Zero)
            InvalidateRect(source.Handle, IntPtr.Zero, false);
    }
}
