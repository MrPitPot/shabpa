namespace Shabpa.Core;

/// <summary>Pure lifetime rules for UI-owned resources. No services or timers here.</summary>
internal static class VisualLifetime
{
    internal const long TabIdleMs = 30_000;
    internal const long HiddenIdleMs = 150_000;
    // Only UI-specific work uses this gate; app services must keep their own lifetimes.
    internal static bool CanRunPageVisualWork(bool loaded, bool visible, bool windowShown, bool windowActive, bool foregroundOnly) =>
        loaded && visible && windowShown && (!foregroundOnly || windowActive);
    // Only audited, stateless main-page galleries may be evicted by background memory trimming.
    internal static bool CanDiscardMainPage(string key) => key is "donate" or "kit";
    // Whole stateful roots require an explicit snapshot and can only sleep in a genuinely hidden window.
    internal static bool CanHibernateRoot(string key, bool hidden, bool busy, bool hasSnapshot, bool active, bool attached) =>
        key is "home" or "playtime" or "ping" or "rewards" && hidden && !busy && hasSnapshot && (active || !attached);
    internal static bool CanReleaseHidden(bool shown, bool busy, long hiddenMs) =>
        !shown && !busy && hiddenMs >= HiddenIdleMs;

    // A collapsed card in a visible window may release its decoration even though WPF still
    // marks it Loaded. A truly hidden window waits for the existing deep-idle policy.
    internal static bool CanReleaseArt(bool visible, bool loaded, bool hostShown, bool deepHidden, long idleMs) =>
        !visible && (!loaded || hostShown || deepHidden) && idleMs >= TabIdleMs;
}

/// <summary>A factory for a page; stateful pages keep the instance once first constructed.</summary>
internal sealed class LazyTab<T>(Func<T> create, bool discardable = false) where T : class
{
    internal T? Value { get; private set; }
    private long? _leftAt;
    internal T Get(long now)
    {
        if (Value is not { } value)
        {
            Value = value = create();
            _leftAt = now;
        }
        return value;
    }
    internal void Select() => _leftAt = null;
    internal void Leave(long now) => _leftAt = now;
    // Detachment allows dropping derived visuals, not the page/view-model itself.
    internal bool IsDetachedIdle(long now, bool attached) =>
        !attached && _leftAt is { } left && now - left >= VisualLifetime.TabIdleMs;
    internal T? TakeIdle(long now, bool attached)
    {
        if (!discardable || !IsDetachedIdle(now, attached)) return null;
        var value = Value;
        Value = null;
        _leftAt = null;
        return value;
    }
}

/// <summary>UI-thread lifetime guard across nested modal confirmation, theme download and preview operations.</summary>
internal sealed class VisualOperationGate
{
    private int _count;
    internal bool Busy => _count > 0;
    internal IDisposable Enter()
    {
        _count++;
        return new Scope(this);
    }
    private sealed class Scope(VisualOperationGate gate) : IDisposable
    {
        private VisualOperationGate? _gate = gate;
        public void Dispose()
        {
            if (_gate is not { } owner) return;
            _gate = null;
            owner._count--;
        }
    }
}
