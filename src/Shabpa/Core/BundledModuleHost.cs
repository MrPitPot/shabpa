namespace Shabpa.Core;

/// <summary>UI-thread-owned lifecycle for a bundled feature. Enable changes availability, not demand.
/// Every activation owns a distinct cancellation token; disabling invalidates pending work and
/// releases the instance. Persisted user data belongs to the host application, never this lease.</summary>
internal sealed class BundledModuleHost<T>(string featureKey, bool enabled, Func<CancellationToken,T> factory) : IDisposable where T : class
{
    private CancellationTokenSource? _lifetime;
    private T? _instance;
    private bool _disposed;
    public string FeatureKey { get; } = featureKey;
    public bool Enabled { get; private set; } = enabled;
    public int Generation { get; private set; }
    public bool IsCreated => _instance is not null;
    public T? Acquire()
    {
        if (!Enabled || _disposed) return null;
        if (_instance is not null) return _instance;
        var lifetime = new CancellationTokenSource();
        try { _instance = factory(lifetime.Token); _lifetime = lifetime; return _instance; }
        catch { lifetime.Dispose(); throw; }
    }

    public void SetEnabled(bool enabled)
    {
        if (_disposed || Enabled == enabled) return;
        Generation++;
        Enabled = enabled;
        if (!enabled) Release();
    }

    private void Release()
    {
        var lifetime = _lifetime;
        _instance = null;
        _lifetime = null;
        if (lifetime is not null)
        {
            // Do not dispose while async consumers can still register cancellation.
            // CTS is reclaimed with the old generation when its requests drain; no wait handle is used.
            lifetime.Cancel();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Enabled = false;
        Release();
    }
}
