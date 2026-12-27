namespace Shabpa.Tests;

public class SystemPowerTests
{
    private readonly Settings settings = new() { BaseWatts = 67, CpuMaxWatts = 108, GpuIdleWatts = 35, GpuMaxWatts = 335 };
    private static SensorSnapshot Sample()
    {
        var pci = new Pci(4,0,0);
        var chip = new EnergyPower(45, EnergySource.Asic, 100) { Pci = pci, Origin = "ADL[23]" };
        return new SensorSnapshot { Time = new DateTime(2026,12,26,12,0,0), CpuMeasured = true,
            CpuWatts = 52.6, GpuSource = chip.Source, GpuWatts = 45,
            PowerDecision = new PowerChannels(chip,null,"ADL").Decide(3,pci,100) };
    }

    [Fact]
    public void Radeon_chip_is_an_estimate_and_meter_replaces_entire_sum()
    {
        using var language = L.Scope(false);
        var s = Sample();
        var estimate = SystemPower.Resolve(SystemInput.Empty,s,settings,100)!;
        Assert.Equal(164.6,estimate.Watts,6);
        Assert.Contains("تخمینی",estimate.Display);
        var meter = new SystemInput(10,203,"measured");
        Assert.Equal(203,SystemPower.Resolve(meter,s,settings,100)!.Watts);
        Assert.Equal(0,SystemPower.Resolve(meter with { Watts = 0 },s,settings,100)!.Watts);
        Assert.True(SystemPower.Resolve(meter,s,settings,3011)!.Estimated);
        Assert.Null(SystemPower.Resolve(meter,s,settings,3101));
        settings.BaseWatts = double.NaN;
        Assert.Null(SystemPower.Resolve(SystemInput.Empty,s,settings,100));
    }

    [Fact]
    public void Missing_sensors_use_main_gpu_load_and_cpu_model()
    {
        var s = Sample() with { CpuMeasured = false, CpuLoad = 20, MainGpuLoad = 50, GpuLoad = 90, GpuSource = EnergySource.None };
        var result = SystemPower.Resolve(SystemInput.Empty,s,settings,100)!;
        Assert.Equal(28 + 185 + 67,result.Watts);
        Assert.Equal(EnergySource.Model,result.Source);
        Assert.True(result.CpuModeled);
    }

    [Fact]
    public void Live_energy_counts_once_and_skips_missing_intervals()
    {
        var s = Sample();
        var tracker = new EnergyTracker([]);
        var estimate = SystemPower.Resolve(SystemInput.Empty,s,settings,100);
        tracker.AddLive(s,estimate);
        tracker.AddLive(s with { Time=s.Time.AddSeconds(3) },estimate);
        tracker.AddLive(s with { Time=s.Time.AddSeconds(6) },null);
        var meter = SystemPower.Resolve(new SystemInput(100,200,"measured"),s,settings,100);
        tracker.AddLive(s with { Time=s.Time.AddSeconds(9) },meter);
        tracker.AddLive(s with { Time=s.Time.AddSeconds(12) },meter);
        var day = tracker.Summarize(s.Time).Days.Last();
        Assert.Equal(6,day.MeasuredSeconds);
        Assert.Equal((164.6+200)*3/3600,day.TotalWh,8);
        Assert.Equal(EnergySource.Meter | EnergySource.Asic,day.GpuSources);
    }
}
