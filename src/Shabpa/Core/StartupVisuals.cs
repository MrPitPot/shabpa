namespace Shabpa.Core;

/// <summary>UI-thread-only gate for expensive first-window visuals. It never gates Hub, IPC,
/// scheduling, overlay, desktop Boofi, tray, or ordinary later restores.</summary>
internal sealed class StartupVisuals(bool defer)
{
    internal static bool ShouldDefer(bool minimized, bool updated, bool restarted, bool capture) =>
        minimized && !updated && !restarted && !capture;

    internal bool Pending { get; private set; } = defer;
    private string _route = "home";

    internal bool QueueIfPending(string route)
    {
        if (!Pending) return false;
        _route = route;
        return true;
    }

    // Clear before visual callbacks, so re-entrant navigation cannot reinitialize.
    internal string? TakeRoute()
    {
        if (!Pending) return null;
        Pending = false;
        return _route;
    }
}
