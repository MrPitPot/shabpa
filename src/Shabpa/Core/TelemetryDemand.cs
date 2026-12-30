namespace Shabpa.Core;

/// <summary>Separates visible main-window page demand from independent consumers, e.g. the game overlay.
/// A minimized WPF window can still report IsVisible, so the host explicitly supplies its actual state.
/// Reading the state must be safe from the sampling thread.</summary>
internal sealed class TelemetryDemand
{
    private int _independent, _pages;
    private volatile bool _windowShown;
    public bool Active => Volatile.Read(ref _independent) > 0 ||
        (_windowShown && Volatile.Read(ref _pages) > 0);
    public void Acquire(bool page) { if (page) Interlocked.Increment(ref _pages); else Interlocked.Increment(ref _independent); }
    public void Release(bool page) { if (page) Interlocked.Decrement(ref _pages); else Interlocked.Decrement(ref _independent); }
    public bool SetWindowShown(bool shown)
    {
        if (_windowShown == shown) return false;
        _windowShown = shown;
        return shown && Volatile.Read(ref _pages) > 0;
    }
}
