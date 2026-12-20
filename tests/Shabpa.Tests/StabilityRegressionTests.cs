using System.IO;
using Shabpa.Core;
using Shabpa.Pages;
using Xunit;

namespace Shabpa.Tests;

public class StabilityRegressionTests
{
    [Fact]
    public void Only_automatic_main_rain_may_move_without_rich_effects()
    {
        for (int mask = 0; mask < 128; mask++)
        {
            bool Has(int bit) => (mask & bit) != 0;
            var move = RestorePolicy.Animate(Has(1), Has(2), Has(4), Has(8), Has(16), Has(32), Has(64));
            Assert.Equal((mask & 7) == 1 && ((mask & 8) != 0 || (mask & 112) == 112), move);
        }
        Assert.True(RestorePolicy.RetryStalledPlayer(0));
        Assert.False(RestorePolicy.RetryStalledPlayer(1));
        Assert.False(RestorePolicy.Advanced(0, 300));
        Assert.False(RestorePolicy.Advanced(500, 0));
        Assert.True(RestorePolicy.Advanced(500, -8700));
    }

    [Fact]
    public void Large_days_are_batched_without_losing_the_tail()
    {
        Assert.Equal(40, HistoryBatch.End(0, 200));
        Assert.Equal(81, HistoryBatch.End(80, 81));
        Assert.Equal(int.MaxValue, HistoryBatch.End(int.MaxValue - 5, int.MaxValue));
    }

    [Theory]
    [InlineData("GPU Package")]
    [InlineData("GPU Core")]
    [InlineData("Total")]
    [InlineData("GPU Total")]
    [InlineData("GPU Board Power Limit")]
    public void AmbiguousModuleLabelsNeverBecomeBoard(string label)
    {
        var m = new LhmPower("Test", "/gpu/0", "/gpu/0/power/3", label, 60, 1);
        Assert.True(m.Matches("Test"));
        Assert.Null(m.AsBoard("Test", 1));
        var board = m with { Label = "GPU Board Power", Watts = 0 };
        Assert.Equal(0d, board.AsBoard("Test", 1)!.Watts);
        Assert.Contains(m.Sensor, board.AsBoard("Test", 1)!.Origin);
        Assert.Null(board.AsBoard("Different", 1));
        Assert.Null((board with { Cards = 2 }).AsBoard("Test", 1));
        Assert.Null((board with { Sensor = "" }).AsBoard("Test", 1));
        Assert.Null((board with { Watts = double.NaN }).AsBoard("Test", 1));
    }

    [Fact]
    public void AmdBoardAndChipHaveIndependentSupport()
    {
        Assert.Equal(EnergySource.Board, EnergyPower.Amd(84, 63, 10)!.Source);
        Assert.Equal(0d, EnergyPower.Amd(0, 63, 10)!.Watts);
        Assert.Equal(EnergySource.Asic, EnergyPower.Amd(null, 63, 10)!.Source);
        Assert.Equal(63d, EnergyPower.Amd(1501, 63, 10)!.Watts);
        Assert.Null(EnergyPower.Amd(-1, double.NaN, 10));
        Assert.Null(EnergyPower.Amd(null, null, 10));
        var only = EnergyPower.Amd(84, null, 10);
        Assert.Equal(84d, EnergyPower.Select(201, 1, 3010, only).Watts);
        Assert.Equal(201d, EnergyPower.Select(201, 1, 3011, only).Watts);
        Assert.Equal(201d, EnergyPower.Select(201, 2, 10, only).Watts);
        Assert.Equal("accepted", EnergyPower.Reason(1, only, 3010));
        Assert.Equal("multiple adapter instances", EnergyPower.Reason(2, only, 10));
        Assert.Equal("stale or invalid time", EnergyPower.Reason(1, only, 3011));
    }

    [Fact]
    public void Energy_is_conservative_and_preserves_valid_zero()
    {
        var chip = new EnergyPower(55, EnergySource.Asic, 9900);
        var board = new EnergyPower(75, EnergySource.Board, 9800);
        EnergyPower Pick(params EnergyPower?[] samples) => EnergyPower.Select(231, 1, 10000, samples);
        Assert.Equal(550, 69 + Pick().Watts + 250);
        Assert.Equal(374, 69 + Pick(chip).Watts + 250);
        Assert.Equal(EnergySource.Asic, Pick(chip).Source);
        Assert.Equal(board, Pick(chip, board));
        Assert.Null(EnergyPower.Fresh(null, null, 10000));
        Assert.Equal(chip, EnergyPower.Fresh(board with { At = 6999 }, chip, 10000));
        Assert.Equal(0, Pick(board with { Watts = 0 }).Watts);
        Assert.Equal(chip, Pick(chip, board with { At = 6999 }));
        Assert.Equal(231, Pick(board with { At = 10001 }).Watts);
        foreach (double bad in new[] { double.NaN, double.PositiveInfinity, -1, 2000 })
            Assert.Equal(231, Pick(chip with { Watts = bad }).Watts);
        foreach (int count in new[] { 0, 2 })
            Assert.Equal(231, EnergyPower.Select(231, count, 10000, board).Watts);
        Assert.True(EnergyPower.Warn(250, true, 45));
        Assert.False(EnergyPower.Warn(250, false, 45));
    }

    [Fact]
    public void Old_energy_is_preserved_and_mixed_sources_marked()
    {
        var now = DateTime.Today.AddHours(12);
        var day = new EnergyDay { Date = DateOnly.FromDateTime(now), ActiveWh = 10, MeasuredSeconds = 600 };
        var tracker = new EnergyTracker([day]);
        tracker.Add(new SensorSnapshot { Time = now });
        tracker.Add(new SensorSnapshot { Time = now.AddSeconds(3), TotalWatts = 120, GpuSource = EnergySource.Asic });
        Assert.Equal(10.1, day.TotalWh, 6);
        Assert.Equal(EnergySource.Legacy | EnergySource.Asic, day.GpuSources);
    }

    [Fact]
    public void Dns_uses_ordered_server_values_not_array_identity()
    {
        DnsAdapter Item(string first) => new("a", 1, "id", [first, "b"], false, true);
        Assert.True(DnsPage.SameAdapters([Item("a")], [Item("a")]));
        Assert.False(DnsPage.SameAdapters([Item("a")], [Item("c")]));
        Assert.False(DnsPage.SameAdapters([Item("a")], []));
    }

    [Fact]
    public void Ping_zero_is_valid_but_stale_and_superseded_samples_are_not()
    {
        long now = 0;
        string host = "a";
        using var meter = new PingMeter(() => host) { Clock = () => now };
        var probe = meter.BeginProbe();
        meter.Record(probe.Generation, 0);
        Assert.Equal(0d, meter.Latest);
        now = 4000;
        Assert.Null(meter.Latest);
        host = "b";
        meter.BeginProbe();
        meter.Record(probe.Generation, 55);
        Assert.Null(meter.Latest);
    }

    [Fact]
    public async Task Exit_save_cannot_be_replaced_by_an_older_snapshot()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var file = Path.Combine(folder.FullName, "history.json");
            var history = new UsageHistory();
            var now = DateTime.Now;
            for (int i = 1; i <= 20; i++)
            {
                history.Update(now, [new AppTraffic("app", "app", "", 0, 0, i, 0, default)]);
                history.Save(file, background: i < 20);
            }
            await Task.Delay(150);
            var loaded = new UsageHistory();
            loaded.Load(file);
            var d = DateOnly.FromDateTime(now);
            Assert.Equal(20, Assert.Single(loaded.Range(d, d)).Down);
        }
        finally { folder.Delete(true); }
    }
}
