namespace Shabpa.Core;

public sealed record PingStats(int Samples, double? Last, double Average, double Jitter, double LossPercent, double Baseline)
{
    public static readonly PingStats Empty = new(0, null, 0, 0, 0, 0);

    /// <summary>null entries are lost packets.</summary>
    public static PingStats From(IReadOnlyList<double?> samples)
    {
        if (samples.Count == 0) return Empty;
        var ok = samples.Where(s => s is not null).Select(s => s!.Value).ToList();
        if (ok.Count == 0) return new PingStats(samples.Count, null, 0, 0, 100, 0);

        double jitter = 0;
        for (var i = 1; i < ok.Count; i++) jitter += Math.Abs(ok[i] - ok[i - 1]);
        if (ok.Count > 1) jitter /= ok.Count - 1;

        var sorted = ok.Order().ToList();
        return new PingStats(samples.Count, samples[^1], ok.Average(), jitter,
            100.0 * (samples.Count - ok.Count) / samples.Count, sorted[sorted.Count / 2]);
    }
}

