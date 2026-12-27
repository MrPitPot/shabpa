namespace Shabpa.Core;

[Flags]
public enum EnergySource { None = 0, Model = 1, Asic = 2, Board = 4, Driver = 8, Legacy = 16, Meter = 32 }

internal sealed record LhmPower(string Card, string Device, string Sensor, string Label, double Watts, int Cards)
{
    internal bool Board => Label.Equals("Total Board Power", StringComparison.OrdinalIgnoreCase) ||
        Label.Equals("GPU Board Power", StringComparison.OrdinalIgnoreCase);
    internal bool Matches(string provider) => Cards == 1 && !string.IsNullOrWhiteSpace(Card) &&
        Device.Length > 0 && Sensor.Length > 0 && (provider.Length == 0 ||
        Card.Trim().Equals(provider.Trim(), StringComparison.OrdinalIgnoreCase)) && Watts is >= 0 and < 2000;
    internal EnergyPower? AsBoard(string provider, long at) => Board && Matches(provider)
        ? new EnergyPower(Watts, EnergySource.Board, at) { Card = this.Card, Origin = $"LHM {Device} {Sensor} {Label}" } : null;
}

internal sealed record PowerDecision(int Instances, long At, EnergyPower? Candidate, Pci? Main, string Channels = "", long? CpuAt = null);
internal sealed record CpuProbe(double Watts, string Sensor, long At)
{
    internal bool Valid(long now) => Watts is >= 0 and < 1000 && now-At is >= 0 and <= 3000;
}
internal sealed record PowerChannels(EnergyPower? Native, EnergyPower? Module, string Status, CpuProbe? Cpu = null)
{
    internal PowerDecision Decide(int count, Pci? main, long now)
    {
        var native = PowerIdentity.Select(Native, count, main, now);
        var module = PowerIdentity.Select(Module, count, main, now);
        var selected = native?.Source == EnergySource.Board ? native : module?.Source == EnergySource.Board ? module : native ?? module;
        return new(count, now, selected ?? Native ?? Module, main, Status);
    }
}

internal sealed record EnergyPower(double Watts, EnergySource Source, long At)
{
    internal Pci? Pci { get; init; }
    internal string Card { get; init; } = "";
    internal string Origin { get; init; } = "";
    // The vendor API does not expose a matching Windows LUID here. Never guess on hybrid systems.
    internal static EnergyPower Select(double model, int adapters, long now, params EnergyPower?[] readings)
    {
        if (adapters == 1)
            foreach (var kind in new[] { EnergySource.Board, EnergySource.Driver, EnergySource.Asic })
                foreach (var r in readings)
                    if (r != null && r.Source == kind && r.Watts is >= 0 and < 2000 &&
                        now - r.At is >= 0 and <= 3000) return r;
        return new(model, EnergySource.Model, now);
    }

    internal static EnergyPower? Fresh(EnergyPower? board, EnergyPower? native, long now)
    {
        var sample = Select(0, 1, now, board, native);
        return sample.Source == EnergySource.Model ? null : sample;
    }

    internal static EnergyPower? Amd(double? board, double? chip, long at) =>
        board is >= 0 and <= 1500 ? new(board.Value, EnergySource.Board, at) :
        chip is >= 0 and <= 1500 ? new(chip.Value, EnergySource.Asic, at) : null;

    internal static string Reason(int adapters, EnergyPower? sample, long now)
    {
        if (adapters == 0) return "adapter count unknown or changed";
        if (adapters != 1) return "multiple adapter instances";
        if (sample == null) return "no valid fresh sensor";
        if (now - sample.At is < 0 or > 3000) return "stale or invalid time";
        return Select(0, adapters, now, sample).Source == EnergySource.Model ? "invalid reading" : "accepted";
    }

    internal static string Caption(EnergySource kind, bool english) => kind switch
    {
        EnergySource.Board => english ? "board" : "برد",
        EnergySource.Asic => english ? "chip" : "تراشه",
        EnergySource.Driver => english ? "driver" : "درایور",
        EnergySource.Model => english ? "estimated" : "تخمینی",
        _ => english ? "unknown" : "نامشخص"
    };

    internal static bool CpuValid(SensorSnapshot s, long now) =>
        s.CpuMeasured && s.CpuWatts is >= 0 and < 1000 && s.PowerDecision is { } d && now-(d.CpuAt ?? d.At) is >= 0 and <= 3000;

    internal static EnergyPower? Live(SensorSnapshot s, long now) =>
        s.PowerDecision is { } d && s.GpuSource is not (EnergySource.None or EnergySource.Model)
        ? PowerIdentity.Select(d.Candidate, d.Instances, d.Main, now) : null;

    internal static string Technical(SensorSnapshot s, long now)
    {
        if (s.PowerDecision is not { } d) return "No sample";
        var r = d.Candidate;
        var age = r == null ? "—" : (now-r.At).ToString();
        var reason = r == null ? "unavailable" : now-r.At is < 0 or > 3000 ? "stale" :
            Live(s,now) == null ? "unverified adapter or reading" : "verified";
        var cpu = CpuValid(s,now) ? s.CpuWatts.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) : "—";
        var gpu = Live(s,now)?.Watts.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) ?? "—";
        return $"{s.Time:yyyy-MM-dd HH:mm:ss.fff} · CPU W={cpu} · GPU W={gpu}\n" +
            $"instances={d.Instances} · selected PCI={d.Main} · candidate PCI={r?.Pci} · {r?.Card}\n" +
            $"{r?.Origin} · {r?.Source} · age={age} ms · {reason}\n{d.Channels}";
    }

    // Compatibility for archived estimates. Not used by live sampling.
    internal static bool HasTotal(SensorSnapshot s) => s.PowerDecision == null && double.IsFinite(s.TotalWatts) &&
        (s.TotalWatts > 0 || (s.TotalWatts == 0 && s.RestWatts.HasValue));
    internal static double Total(double cpu, EnergyPower gpu, double rest) => cpu + gpu.Watts + rest;

    internal static bool Warn(double rest, bool manual, double detected) =>
        manual && rest > Math.Max(150, 2 * detected);
}
