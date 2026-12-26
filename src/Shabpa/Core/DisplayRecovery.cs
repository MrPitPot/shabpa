namespace Shabpa.Core;

// Network notifications can overlap and arrive out of order. Neither callback
// touches WPF or schedules a dispatcher operation. The sensor and the window
// consume changes independently, on their existing ticks.
internal sealed class AdapterChanges
{
    private long _last = -1;
    private int _dirty = 1;
    internal long Last => Volatile.Read(ref _last);

    internal void Notify(long at)
    {
        long last;
        while ((last = Last) < at && Interlocked.CompareExchange(ref _last, at, last) != last) { }
        RequestScan();
    }

    internal void RequestScan() => Interlocked.Exchange(ref _dirty, 1);
    internal bool TakeScan() => Interlocked.Exchange(ref _dirty, 0) != 0;
}

// Owned exclusively by the window dispatcher. Explicit choices last for this
// window's lifetime, including hide/restore. They do not change app settings.
internal enum DisplayPath { Default, Temporary, Retried, Fallback, ManualSoftware, ManualDefault }

internal sealed class DisplayRecovery
{
    private const int QuietMs = 600;
    private const int MaxWaitMs = 3000;
    private long _retryStarted;
    private long _painted = -1, _pendingSince = -1;
    internal DisplayPath Path { get; private set; }
    internal bool CanRecover => Path is DisplayPath.Default or DisplayPath.Retried;
    internal bool Pending => Path == DisplayPath.Temporary;
    internal DisplayPath Toggle => Software(Path) ? DisplayPath.ManualDefault : DisplayPath.ManualSoftware;
    internal DisplayPath Recovery => Path == DisplayPath.Default ? DisplayPath.Temporary : DisplayPath.Fallback;
    internal static bool Software(DisplayPath path) =>
        path is DisplayPath.Temporary or DisplayPath.Fallback or DisplayPath.ManualSoftware;

    internal void Applied(DisplayPath path, long now)
    {
        Path = path;
        if (Pending) _retryStarted = now;
    }

    internal int RetryDelay(long now, long changed)
    {
        var elapsed = now - _retryStarted;
        var settle = changed < 0 ? 0 : QuietMs - (now - changed);
        return (int)Math.Clamp(Math.Max(QuietMs - elapsed, settle), 0, Math.Max(0, MaxWaitMs - elapsed));
    }

    // One trailing repaint, with a bound even if the network never settles.
    internal bool TakeRepaint(long now, long changed)
    {
        if (changed <= _painted) return false;
        if (_pendingSince < 0) _pendingSince = now;
        if (now - changed < QuietMs && now - _pendingSince < MaxWaitMs) return false;
        _painted = changed;
        _pendingSince = -1;
        return true;
    }
}
