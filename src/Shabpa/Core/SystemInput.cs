namespace Shabpa.Core;

// This type deliberately has no dependency on CPU/GPU values, estimates or archived totals.
internal readonly record struct MeterRow(bool WholeComputer, uint Type, uint Capabilities, ushort Units,
    int Modifier, long Raw, uint PeriodMs, uint? AverageMs, ushort? RateUnits = null);

internal sealed record SystemInput(long At, double? Watts, string Reason, uint PeriodMs = 0, uint? AverageMs = null)
{
    internal static readonly SystemInput Empty = new(0, null, "not sampled");
    internal double? Fresh(long now) => At >= 0 && now >= At && now - At <= 3000 &&
        Watts is >= 0 and <= 100000 ? Watts : null;

    // Shared by the sidebar, the power card and its expanded row.
    internal string? Display(long now) => Fresh(now) is double watts ? Fa.N(watts, 1) + " W" : null;

    internal string Technical(long now) =>
        $"Win32_PowerMeter · system input · {(Watts.HasValue && Fresh(now) == null ? "expired" : Reason)} · W={Fresh(now)?.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) ?? "—"}" +
        (Watts.HasValue ? $" · read age={now-At} ms · period={PeriodMs} ms · average={AverageMs?.ToString() ?? "unknown"} ms" : "");

    internal static SystemInput Select(IEnumerable<MeterRow> meters, long at)
    {
        // Never sum meters. A second system input makes ownership ambiguous even if one failed.
        MeterRow? single = null;
        bool found = false;
        foreach (var row in meters)
        {
            found = true;
            if (!row.WholeComputer || row.Type != 0) continue;
            if (single != null) return new(at, null, "ambiguous system inputs");
            single = row;
        }
        if (single is not { } m) return new(at, null, found ? "system input scope unverified" : "no power meter");
        if ((m.Capabilities & 1) == 0 || (m.Capabilities & 256) != 0)
            return new(at, null, "unsupported or discharge-only");
        if (m.Units != 7 || m.RateUnits is > 0 || m.Modifier is not (0 or -3) || m.Raw is < 0 or >= int.MaxValue)
            return new(at, null, "invalid units or reading");
        if (m.PeriodMs is 0 or > 3000 || m.AverageMs > 3000)
            return new(at, null, "unsupported measurement interval");
        double watts = m.Modifier == -3 ? m.Raw / 1000d : m.Raw;
        return watts <= 100000 ? new(at, watts, "measured", m.PeriodMs, m.AverageMs)
            : new(at, null, "out of range");
    }
}

// Called from the existing clock. WMI may block despite its enumeration timeout.
// Only one operation may remain outstanding, even across hide/show or a wedged provider.
internal sealed class InputSampler(Func<long, SystemInput> read)
{
    private Task<SystemInput>? _work;
    private SystemInput _last = SystemInput.Empty;
    private long _retry;
    private bool _discard;

    internal SystemInput Tick(bool wanted, long now)
    {
        if (!wanted)
        {
            _discard = _work != null;
            _last = SystemInput.Empty;
            return _last;
        }
        if (_work is { IsCompleted: true } done)
        {
            _work = null;
            if (!_discard)
            {
                _last = done.IsCompletedSuccessfully ? done.Result : new(now, null, "meter read failed");
                if (_last.Watts == null) _retry = now + 60000;
            }
            _discard = false;
        }
        if (_work == null && now >= _retry)
        {
            _work = Task.Run(() =>
            {
                try { return read(now); }
                catch (UnauthorizedAccessException) { return new SystemInput(now, null, "access denied"); }
                catch (Exception ex) { return new SystemInput(now, null, ex.GetType().Name); }
            });
        }
        return _last;
    }
}
