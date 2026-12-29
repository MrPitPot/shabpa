namespace Shabpa.Core;

// Missing or implausible readings remain absent. A supported zero is not a failure (e.g. stopped fans).
internal static class TelemetryValidity
{
    internal static double? Range(double? v, double min, double max) =>
        v is double x && double.IsFinite(x) && x >= min && x <= max ? x : null;
    internal static bool Fresh(long? at, long now, long limit = 3500) =>
        at is long t && t >= 0 && now >= t && now - t <= limit;

    internal static double? CpuDelta((long idle, long kernel, long user) a, (long idle, long kernel, long user) b)
    {
        if (b.idle < a.idle || b.kernel < a.kernel || b.user < a.user) return null;
        var total = (double)(b.kernel - a.kernel) + (b.user - a.user);
        var idle = (double)(b.idle - a.idle);
        return total > 0 && idle <= total ? 100 * (total - idle) / total : null;
    }

    internal static string? MainAdapter(IEnumerable<(string Key, long Bytes)> values)
    {
        var rows = values.Where(x => x.Bytes >= 0).OrderByDescending(x => x.Bytes).ToArray();
        return rows.Length == 0 || (rows.Length > 1 && rows[0].Bytes == rows[1].Bytes) ? null : rows[0].Key;
    }

    internal static double? DedicatedUsage(IEnumerable<(string Key, long Bytes)> values, string? key)
    {
        if (string.IsNullOrEmpty(key)) return null;
        var matches = values.Where(x => x.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        return matches.Length == 1 && matches[0].Bytes >= 0 ? matches[0].Bytes / 1048576d : null;
    }

    internal static GpuReading Clean(GpuReading g)
    {
        var total = Range(g.VramTotalMb, 1, 1048576);
        var used = Range(g.VramUsedMb, 0, total ?? 1048576);
        return g with {
            TempC = Range(g.TempC, 1, 150), HotspotC = Range(g.HotspotC, 1, 150), MemTempC = Range(g.MemTempC, 1, 150),
            CoreMHz = Range(g.CoreMHz, 0, 10000), MemMHz = Range(g.MemMHz, 0, 30000),
            FanPercent = Range(g.FanPercent, 0, 100), FanRpm = Range(g.FanRpm, 0, 20000),
            PowerW = Range(g.PowerW, 0, 1999.999), BoardWatts = Range(g.BoardWatts, 0, 1999.999),
            VoltageMv = Range(g.VoltageMv, 0, 3000), LoadPercent = Range(g.LoadPercent, 0, 100),
            VramUsedMb = used, VramTotalMb = total
        };
    }

    // Do not blend two cards with different identities; a duplicate model name on a multi-GPU machine is ambiguous.
    internal static bool SameModuleCard(string provider, string module, int cards) =>
        cards == 1 && !string.IsNullOrWhiteSpace(module) &&
        (string.IsNullOrWhiteSpace(provider) || provider.Trim().Equals(module.Trim(), StringComparison.OrdinalIgnoreCase));
}
