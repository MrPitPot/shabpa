using Shabpa.Core;

namespace Shabpa.Tests;

public class TelemetryValidityTests
{
    private static MetricView Metric(TelemetrySample s, string key, long now = 100) =>
        OverlayMetrics.Build(s, [key], now).Single();

    [Fact]
    public void Unsupported_is_not_zero_and_valid_zero_is_retained()
    {
        var empty = new TelemetrySample
        {
            CpuLoadAvailable = false, NetworkRatesAvailable = false,
            Gpu = new GpuReading { LoadPercent = null },
        };
        foreach (var key in new[] { "cpu", "gpu", "ram", "ramused", "gpupower", "gpufan", "gpufanrpm", "cpuwatts", "down", "up", "vram" })
            Assert.False(Metric(empty, key).HasValue);
        var idle = empty with
        {
            CpuLoadAvailable = true, NetworkRatesAvailable = true, CpuWatts = 0, CpuFanRpm = 0, CpuFanPercent = 0,
            RamTotalGb = 16, RamUsedGb = 0, RamPercent = 0,
            Gpu = new GpuReading { LoadPercent = 0, PowerW = 0, PowerSource = EnergySource.Board, FanPercent = 0, FanRpm = 0, VramUsedMb = 0, VramTotalMb = 8192 },
        };
        foreach (var key in new[] { "cpu", "gpu", "ram", "gpupower", "gpufan", "gpufanrpm", "cpuwatts", "cpufan", "cpufanrpm" })
            Assert.Equal("0", Metric(idle, key).Value);
        Assert.Equal("0.0", Metric(idle, "down").Value);
        Assert.Equal("0.0", Metric(idle, "up").Value);
        Assert.Equal("0.0", Metric(idle, "ramused").Value);
        Assert.Equal("0.0", Metric(idle, "vram").Value);
    }

    [Fact]
    public void Nonfinite_and_impossible_samples_have_no_fraction_or_value()
    {
        var sample = new TelemetrySample {
            CpuLoadAvailable = true, NetworkRatesAvailable = true, CpuLoad = double.NaN, CpuWatts = double.PositiveInfinity, CpuTempC = -100, CpuFanPercent = 101,
            CpuFanRpm = -1, CpuMHz = double.NaN, RamTotalGb = 16, RamUsedGb = 17, RamPercent = 107,
            Fps = double.NaN, FrameMs = double.PositiveInfinity, Low1Fps = double.PositiveInfinity,
            PingMs = -1, DownMbps = double.NaN, UpMbps = -1,
            Board = new Dictionary<string, double> { ["systemp"] = -1, ["vcore"] = 12, ["v12"] = double.NaN, ["pumprpm"] = -2 },
            Gpu = new GpuReading { TempC = 999, HotspotC = -1, LoadPercent = 101, MemMHz = double.NaN, CoreMHz = -1,
                MemTempC = double.PositiveInfinity, VoltageMv = 99999, FanPercent = -1, FanRpm = -1, PowerW = -1,
                VramUsedMb = 17000, VramTotalMb = 16384 }
        };
        foreach (var key in new[] { "cpu", "cpuwatts", "cputemp", "cpufan", "cpufanrpm", "cpufreq", "ram", "ramused", "fps", "frame", "low1",
                                     "ping", "down", "up", "systemp", "vcore", "v12", "pumprpm", "gputemp", "hotspot", "gpu", "memclock",
                                     "gpuclock", "memtemp", "gpuvolt", "gpufan", "gpufanrpm", "gpupower", "vram" })
        {
            var m = Metric(sample, key);
            Assert.False(m.HasValue);
            Assert.Null(m.Fraction);
        }
    }

    [Fact]
    public void Stalled_provider_does_not_leave_last_numbers_looking_live()
    {
        var s = OverlayMetrics.Demo(DateTime.Now) with { SampledAt = 100, PingMs = 0 };
        Assert.True(Metric(s, "gpu", 3600).HasValue);
        Assert.False(Metric(s, "gpu", 3601).HasValue);
        Assert.False(Metric(s, "cpuwatts", 3601).HasValue);
        Assert.False(Metric(s, "fps", 99).HasValue);
        // Current ping is independent of the telemetry thread.
        Assert.Equal("0", Metric(s, "ping", 3601).Value);
        Assert.True(Metric(s, "clock", 3601).HasValue);
    }

    [Fact]
    public void Vram_uses_the_named_adapter_instead_of_the_busiest_and_can_be_zero()
    {
        (string Key, long Bytes)[] rows = [("card-A", 0), ("card-B", 12L * 1024 * 1048576)];
        Assert.Equal(0d, TelemetryValidity.DedicatedUsage(rows, "CARD-A"));
        Assert.Equal(12288d, TelemetryValidity.DedicatedUsage(rows, "card-B"));
        Assert.Null(TelemetryValidity.DedicatedUsage(rows, "card-C"));
        Assert.Null(TelemetryValidity.DedicatedUsage([("A", 0), ("A", 1)], "A"));
        Assert.Equal("single", TelemetryValidity.MainAdapter([("single", 0)]));
        Assert.Null(TelemetryValidity.MainAdapter([("a", 0), ("b", 0)]));
        Assert.False(TelemetryValidity.SameModuleCard("AMD RX 6900 XT", "Intel UHD", 1));
        Assert.False(TelemetryValidity.SameModuleCard("AMD RX 6900 XT", "AMD RX 6900 XT", 2));
        Assert.True(TelemetryValidity.SameModuleCard("AMD RX 6900 XT", "amd rx 6900 xt", 1));
    }

    [Fact]
    public void Cpu_delta_rejects_counter_reset_and_retains_idle_zero()
    {
        Assert.Equal(0d, TelemetryValidity.CpuDelta((10,20,10), (20,30,10)));
        Assert.Equal(50d, TelemetryValidity.CpuDelta((10,20,10), (15,25,15)));
        Assert.Null(TelemetryValidity.CpuDelta((10,20,10), (9,25,25)));
        Assert.Null(TelemetryValidity.CpuDelta((10,20,10), (30,25,15)));
        Assert.Null(TelemetryValidity.CpuDelta((10,20,10), (10,20,10)));
    }

    [Fact]
    public void Board_chip_and_driver_are_different_power_labels()
    {
        var chip = EnergyPower.Amd(null, 45, 100);
        var board = EnergyPower.Amd(67, 45, 100);
        Assert.Equal(EnergySource.Board, board!.Source);
        Assert.Equal(67, board.Watts);
        Assert.Equal(EnergySource.Asic, chip!.Source);
        Assert.Null(EnergyPower.Fresh(board, chip, 3101));
        var s = new TelemetrySample { Gpu = new GpuReading { PowerW = board.Watts, PowerSource = board.Source }};
        Assert.Equal("67", Metric(s, "gpupower").Value);
        Assert.Equal("W board", Metric(s, "gpupower").Unit);
        Assert.Equal("W chip", Metric(s with { Gpu = s.Gpu with { PowerW = chip.Watts, PowerSource = chip.Source }}, "gpupower").Unit);
        Assert.Equal("W driver", Metric(s with { Gpu = s.Gpu with { PowerW = 70, PowerSource = EnergySource.Driver }}, "gpupower").Unit);
    }

    [Fact]
    public void Missing_load_is_not_an_idle_wattage_but_a_verified_meter_always_wins()
    {
        var s = new SensorSnapshot { PowerDecision = new PowerDecision(1,100,null,null), CpuLoadAvailable = false, MainGpuLoadAvailable = false };
        var settings = new Settings();
        Assert.Null(SystemPower.Resolve(SystemInput.Empty, s, settings, 100));
        Assert.Equal(137d, SystemPower.Resolve(new SystemInput(100, 137, "measured"), s, settings, 100)!.Watts);
        Assert.Equal(0d, SystemPower.Resolve(new SystemInput(100, 0, "measured"), s, settings, 100)!.Watts);
        var good = s with { CpuLoadAvailable = true, MainGpuLoadAvailable = true, ReadAt = 100, GpuAt = 100 };
        Assert.True(SystemPower.Resolve(SystemInput.Empty, good, settings, 100)!.Estimated);
        Assert.Null(SystemPower.Resolve(SystemInput.Empty, good with { GpuAt = -1 }, settings, 100));
    }

    [Fact]
    public void Missing_counters_cannot_trigger_shutdown_conditions()
    {
        var engine = new RuleEngine();
        var now = new DateTime(2026, 12, 28);
        engine.Activate(new Rule { Kind = RuleKind.Load, HoldMinutes = 0, LoadPercent = 10, ExceptGame = false, ExceptRecording = false });
        var failed = new SensorSnapshot { CpuLoadAvailable = false, GpuLoadAvailable = false };
        Assert.Equal(RuleState.Waiting, engine.Evaluate(failed, now).State);
        Assert.Equal(RuleState.Fire, engine.Evaluate(failed with { CpuLoadAvailable = true, GpuLoadAvailable = true }, now.AddSeconds(3)).State);
        engine.Activate(new Rule { Kind = RuleKind.Network, HoldMinutes = 0, ThresholdMbps = 1, WaitForStart = false, ExceptGame = false, ExceptRecording = false });
        Assert.Equal(RuleState.Waiting, engine.Evaluate(new SensorSnapshot { NetworkRatesAvailable = false }, now).State);
        Assert.Equal(RuleState.Fire, engine.Evaluate(new SensorSnapshot { NetworkRatesAvailable = true }, now.AddSeconds(3)).State);
    }

    [Fact]
    public void Frame_stats_use_ordered_timestamps_and_mean_slowest_percent()
    {
        var shortSample = FrameStats.From([0, 10, 4, double.NaN, 20, 20, 30]);
        Assert.Equal(100d, shortSample.Fps, 5);
        Assert.Equal(4, shortSample.Frames);
        Assert.Equal(0d, shortSample.OnePercentLowFps);
        var t = new List<double>{ 0 };
        foreach (var gap in Enumerable.Repeat(10d, 198).Concat([50d, 100d])) t.Add(t[^1] + gap);
        var stats = FrameStats.From(t);
        Assert.Equal(13.33333333, stats.OnePercentLowFps, 5);
        Assert.Equal(100d, stats.WorstFrameMs);
        Assert.Equal(FrameStats.None, FrameStats.From([double.NaN, 0, double.PositiveInfinity]));
    }
}
