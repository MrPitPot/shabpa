namespace Shabpa.Core;

/// <summary>Recognizes sustained recreation of a window-sized D3D9 swap chain without a Present.</summary>
internal sealed class RenderSwapChainWatch
{
    private readonly object _gate = new();
    private (int Width, int Height) _size;
    private double _firstMs, _lastMs;
    private long _observedAt;
    private int _creations;

    public void ObserveCreation(int width, int height, double eventMs, long observedAt)
    {
        if (width < 480 || height < 300) return;
        lock (_gate)
        {
            if (_creations == 0 || _size != (width, height) || eventMs < _lastMs || eventMs - _lastMs > 350)
            {
                _size = (width, height);
                _firstMs = eventMs;
                _creations = 0;
            }
            _lastMs = eventMs;
            _observedAt = observedAt;
            _creations++;
        }
    }

    public void ObservePresent()
    {
        lock (_gate) _creations = 0;
    }

    public (int Width, int Height)? StalledSize(long now, long since)
    {
        lock (_gate)
        {
            return _creations >= 8 && _lastMs - _firstMs >= 500 && _observedAt >= since && now - _observedAt <= 400
                ? _size : null;
        }
    }
}
