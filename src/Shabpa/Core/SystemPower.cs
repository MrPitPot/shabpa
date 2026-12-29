namespace Shabpa.Core;

// A model is never a meter reading. Keep the two separate even when archiving a sample.
internal sealed record SystemPower(double Watts, EnergySource Source, double Rest = 0, bool CpuModeled = false)
{
    internal bool Estimated => Source != EnergySource.Meter;
    internal string Compact => (Estimated ? "≈ " : "") + Fa.N(Watts, 1) + " W";
    internal string Display => Compact + (Estimated ? L.T(" · تخمینی", " · estimated") : "");
    internal string Description => !Estimated
        ? L.T("توان ورودی از کنتور سیستم خوانده شد.", "Measured by the system input meter.")
        : L.T($"برآورد مصرف و هزینه بر پایهٔ توان پردازنده، گرافیک و {Fa.N(Rest,1)} وات برای سایر قطعات است. این عدد خوانش پریز نیست.",
              $"Usage and cost estimates include CPU, GPU and {Fa.N(Rest,1)} W for other components. This is not a wall reading.")
          + (CpuModeled || Source == EnergySource.Model
              ? L.T(" توان قطعهٔ بدون حسگر از درصد بار برآورد شده است.", "Missing component readings are estimated from load.") : "")
          + (Source == EnergySource.Asic
              ? L.T(" حسگر فقط تراشهٔ گرافیک را می‌سنجد و مصرف واقعی کارت ممکن است بیشتر باشد.", "The GPU sensor covers only the chip. Board consumption may be higher.") : "");

    internal static SystemPower? Resolve(SystemInput meter, SensorSnapshot s, Settings settings, long now)
    {
        if (meter.Fresh(now) is double input) return new(input, EnergySource.Meter);
        if (s.PowerDecision is not { } d || now - d.At is < 0 or > 3000) return null;
        var measuredCpu = EnergyPower.CpuValid(s, now);
        var gpu = EnergyPower.Live(s, now);
        var rest = settings.BaseWatts;
        // A missing meter may use a labelled estimate, but unknown load must not be interpreted as idle.
        if (!measuredCpu && (!s.CpuLoadAvailable || TelemetryValidity.Range(s.CpuLoad, 0, 100) is null ||
            (s.ReadAt.HasValue && !TelemetryValidity.Fresh(s.ReadAt, now, 4500)))) return null;
        if (gpu is null && (!s.MainGpuLoadAvailable || TelemetryValidity.Range(s.MainGpuLoad, 0, 100) is null ||
            (s.GpuAt.HasValue && !TelemetryValidity.Fresh(s.GpuAt, now, 4500)))) return null;
        var cpuW = measuredCpu ? s.CpuWatts : 8 + s.CpuLoad / 100 * Math.Max(0, settings.CpuMaxWatts - 8);
        var gpuW = gpu?.Watts ?? settings.GpuIdleWatts +
            s.MainGpuLoad / 100 * Math.Max(0, settings.GpuMaxWatts - settings.GpuIdleWatts);
        if (rest is not (>= 0 and <= 2000) || cpuW is not (>= 0 and <= 2000) ||
            gpuW is not (>= 0 and <= 2000)) return null;
        return new(cpuW + gpuW + rest, gpu?.Source ?? EnergySource.Model, rest, !measuredCpu);
    }
}
