namespace Shabpa.Tests;

public class LivePingTests
{
    [Fact]
    public void LoopbackBlankDestinationAndRecovery()
    {
        var host = "127.0.0.1";
        using var meter = new PingMeter(() => Volatile.Read(ref host));
        meter.Start();
        Assert.True(SpinWait.SpinUntil(() => meter.Latest != null, 5000));
        Volatile.Write(ref host, "");
        Assert.Null(meter.Latest);
        Assert.Empty(meter.Samples);
        // DNS and IPv6 loopback may be disabled. Require the same known-reachable host to recover.
        Volatile.Write(ref host, "127.0.0.1");
        Assert.True(SpinWait.SpinUntil(() => meter.Latest != null, 5000));
    }

    [Fact]
    public void LatestOnlyIncludingZeroLossExpiryAndHostChange()
    {
        long now = 0;
        var host = "a";
        using var meter = new PingMeter(() => host) { Clock = () => now };
        string Hud() => OverlayMetrics.Build(new TelemetrySample { PingMs = meter.Latest }, ["ping"]).Single().Value;
        var a = meter.BeginProbe();
        Assert.Equal("–", Hud());
        meter.Record(a.Generation, 0);
        Assert.Equal("0", Hud());
        meter.Record(a.Generation, null);
        Assert.Equal("–", Hud());
        meter.Record(a.Generation, 18);
        Assert.Equal("18", Hud());
        now += 4000;
        Assert.Equal("–", Hud());
        meter.Record(a.Generation, 53);
        host = "b";
        Assert.Equal("–", Hud());
        meter.Record(a.Generation, 42);
        Assert.Empty(meter.Samples);
        var b = meter.BeginProbe();
        meter.Record(b.Generation, 15);
        Assert.Equal("15", Hud());
        foreach (var bad in new[] { -1d, double.NaN, double.PositiveInfinity, 1501d })
        {
            meter.Record(b.Generation, bad);
            Assert.Equal("–", Hud());
        }
    }
}
