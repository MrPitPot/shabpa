namespace Shabpa.Core;

/// <summary>Samples unique compositor frames, targeting 60 updates/s without
/// queuing catch-up frames. State belongs to one active animation subscription.</summary>
internal struct BoofiRenderCadence
{
    internal const int UpdatesPerSecond = 60;
    private const double PeriodTicks = (double)TimeSpan.TicksPerSecond / UpdatesPerSecond;
    private const double JitterTicks = TimeSpan.TicksPerMillisecond * 0.25;
    private long _lastObservedTicks;
    private double _deadlineTicks;
    private bool _seen;

    internal bool Take(TimeSpan time)
    {
        var ticks = time.Ticks;
        if (!_seen || ticks < _lastObservedTicks)
        {
            _seen = true;
            _lastObservedTicks = ticks;
            _deadlineTicks = ticks + PeriodTicks;
            return true;
        }
        if (ticks == _lastObservedTicks) return false;
        _lastObservedTicks = ticks;
        if (ticks + JitterTicks < _deadlineTicks) return false;
        _deadlineTicks += PeriodTicks;
        if (_deadlineTicks <= ticks)
            _deadlineTicks = ticks + PeriodTicks; // rebase after a missed interval
        return true;
    }
}
