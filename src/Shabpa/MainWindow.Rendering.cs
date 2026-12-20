using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Shabpa.Core;

namespace Shabpa;

public partial class MainWindow
{
    private DispatcherTimer? _renderRetry;
    private long _renderCheckSince;
    private bool _hardwareRetried;

    private void CheckRenderHealth()
    {
        if (!IsActive || Motion.SoftwareRendering) return;

        var now = Environment.TickCount64;
        if (now - _renderCheckSince < 500 ||
            Hub.I.Telemetry.StalledRenderSize(now, _renderCheckSince) is not { } size) return;

        var dpi = VisualTreeHelper.GetDpi(this);
        // The hardware back buffer can include the resize borders.
        if (Math.Abs(size.Width - ActualWidth * dpi.DpiScaleX) > 24 * dpi.DpiScaleX ||
            Math.Abs(size.Height - ActualHeight * dpi.DpiScaleY) > 24 * dpi.DpiScaleY) return;

        RecoverSwapChain(size);
    }

    internal bool AutomaticRainRecovery { get; private set; }

    internal void RecoverSwapChain((int Width, int Height) size)
    {
        if (Motion.SoftwareRendering || !SetRenderCompatibility(true, automatic: true)) return;
        Log.Diagnostic($"main window rendering: repeated D3D9 swap-chain creation at {size.Width}x{size.Height}; software recovery");
        if (_hardwareRetried) return;

        _hardwareRetried = true;
        _renderRetry ??= new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(600) };
        _renderRetry.Tick -= RetryHardwareRendering;
        _renderRetry.Tick += RetryHardwareRendering;
        _renderRetry.Start();
    }

    private void RetryHardwareRendering(object? sender, EventArgs e)
    {
        _renderRetry?.Stop();
        if (SetRenderCompatibility(false))
            Log.Diagnostic("main window rendering: retried hardware after software recovery");
    }

    internal void ToggleRenderCompatibility()
    {
        _renderRetry?.Stop();
        var software = !Hub.I.MainWindowSoftwareRendering;
        if (!SetRenderCompatibility(software)) return;
        if (!software) _hardwareRetried = false;
        Log.Diagnostic($"main window rendering: manually set to {(software ? "software" : "hardware")}");
        ShowToast(L.T("حالت سازگاری تصویر", "Display compatibility"),
            software ? L.T("رسم پنجره با پردازنده فعال شد.", "The window is using software rendering.")
                     : L.T("رسم پنجره با کارت گرافیک دوباره فعال شد.", "Hardware rendering was re-enabled for the window."));
    }

    private bool SetRenderCompatibility(bool software, bool automatic = false)
    {
        if (Motion.ProcessSoftwareRendering ||
            PresentationSource.FromVisual(this) is not HwndSource { CompositionTarget: { } target }) return false;

        target.RenderMode = software ? RenderMode.SoftwareOnly : RenderMode.Default;
        TrayTrace.Signal(software ? "window-software" : "window-default");
        AutomaticRainRecovery = software && automatic && _hardwareRetried;
        Hub.I.MainWindowSoftwareRendering = software;
        _renderCheckSince = Environment.TickCount64;
        _scene?.RefreshRenderingMode();
        return true;
    }
}
