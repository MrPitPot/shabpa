using LibreHardwareMonitor.Hardware;

namespace Shabpa.Core;

/// <summary>CPU temperature and CPU fan readings from the motherboard's sensor chip. This is the optional
/// "advanced sensors" module: it needs administrator rights and a hardware access driver (PawnIO) that
/// the user installed themselves; without both it simply reports nothing.</summary>
public sealed class BoardSensors : IDisposable
{
    public readonly record struct Reading(double? CpuTempC, double? FanRpm, double? FanPercent, GpuReading? Gpu = null,
        IReadOnlyDictionary<string, double>? Board = null);

    private Computer? _computer;
    private bool _failed;

    /// <summary>The graphics card figures from the last read.</summary>
    public GpuReading? LastGpu { get; set; }

    /// <summary>Why nothing is available: empty while it works or has not been tried.</summary>
    public string Problem { get; private set; } = "";

    internal (double Watts, string Sensor)? CpuPackage { get; private set; }
    public Reading Read()
    {
        CpuPackage = null;
        if (_failed) return default;
        try
        {
            if (!Elevation.IsElevated)
            {
                _failed = true;
                Problem = "admin";
                return default;
            }
            if (_computer is null)
            {
                _computer = new Computer { IsCpuEnabled = true, IsMotherboardEnabled = true, IsGpuEnabled = true };
                _computer.Open();
            }

            double? temp = null, rpm = null, percent = null;
            double? coreMax = null, package = null;
            var extra = new Dictionary<string, double>();
            foreach (var hardware in _computer.Hardware)
                Visit(hardware, extra, ref coreMax, ref package, ref rpm, ref percent);
            temp = package ?? coreMax;
            var gpu = ReadGpu(_computer);
            // Reuse the CPU update above. Never add package, socket and cores.
            var packages = _computer.Hardware.Where(h => h.HardwareType == HardwareType.Cpu)
                .SelectMany(h => h.Sensors).Where(s => s.SensorType == SensorType.Power &&
                    s.Name.Equals("CPU Package", StringComparison.OrdinalIgnoreCase) && s.Value is >= 0 and < 1000).Take(2).ToArray();
            if (packages.Length == 1 && packages[0].Value is { } watts)
                CpuPackage = (watts, packages[0].Identifier.ToString());
            if (temp is null && rpm is null && percent is null && gpu is null)
            {
                Problem = "nodata";
                return default;
            }
            Problem = "";
            return new Reading(temp, rpm, percent, gpu, extra);
        }
        catch (Exception ex)
        {
            _failed = true;
            Problem = "error";
            Log.Write($"board sensors: {ex.Message}");
            return default;
        }
    }

    /// <summary>Whatever the main graphics card (any vendor) reports; the discrete card wins over integrated graphics.</summary>
    private static GpuReading? ReadGpu(Computer computer)
    {
        var cards = computer.Hardware
            .Where(h => h.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel)
            .OrderBy(h => h.HardwareType == HardwareType.GpuIntel ? 1 : 0).ToArray();
        var card = cards.FirstOrDefault();
        if (card is null) return null;
        card.Update();

        double? Pick(SensorType type, params string[] names)
        {
            foreach (var name in names)
                foreach (var s in card.Sensors)
                    if (s.SensorType == type && s.Value is { } v && s.Name.Contains(name, StringComparison.OrdinalIgnoreCase)) return v;
            return null;
        }

        var memory = Pick(SensorType.Temperature, "Memory Junction", "Memory");
        // A generic "Total", "Core" or "Package" is not evidence of total board power.
        LhmPower? power = null;
        // AMD's GPU Package can represent several different PMLog channels in LHM 0.9.6.
        foreach (var label in new[] { "Total Board Power", "GPU Board Power", "GPU Package", "GPU Core", "Package", "GPU Total", "Total", "GPU Power" })
        {
            var sensor = card.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Power &&
                s.Name.Equals(label, StringComparison.OrdinalIgnoreCase) && s.Value is >= 0 and < 2000);
            if (sensor?.Value is not { } watts) continue;
            power = new(card.Name, card.Identifier.ToString(), sensor.Identifier.ToString(), sensor.Name, watts, cards.Length);
            break;
        }
        return new GpuReading
        {
            TempC = Pick(SensorType.Temperature, "GPU Core", "GPU"),
            HotspotC = Pick(SensorType.Temperature, "Hot Spot", "Hotspot"),
            MemTempC = memory,
            CoreMHz = Pick(SensorType.Clock, "GPU Core", "Core"),
            MemMHz = Pick(SensorType.Clock, "GPU Memory", "Memory"),
            FanRpm = Pick(SensorType.Fan, "GPU Fan", "Fan"),
            FanPercent = Pick(SensorType.Control, "GPU Fan", "Fan"),
            Name = card.Name,
            ModulePower = power,
            BoardWatts = power is { Board: true } ? power.Watts : null,
            PowerW = power?.Watts,
            VoltageMv = Pick(SensorType.Voltage, "GPU Core", "Core") is { } volt ? volt * 1000 : null,
            LoadPercent = Pick(SensorType.Load, "GPU Core", "D3D 3D"),
        };
    }

    /// <summary>Motherboard readings the overlay can show, by key.</summary>
    private static void CollectBoard(Dictionary<string, double> extra, SensorType type, string name, double value)
    {
        bool Has(string part) => name.Contains(part, StringComparison.OrdinalIgnoreCase);
        switch (type)
        {
            case SensorType.Temperature:
                if (name.Equals("System", StringComparison.OrdinalIgnoreCase)) extra.TryAdd("systemp", value);
                else if (Has("VRM")) extra.TryAdd("vrmtemp", value);
                else if (Has("PCH") || Has("Chipset")) extra.TryAdd("pchtemp", value);
                else if (Has("Socket")) extra.TryAdd("sockettemp", value);
                break;
            case SensorType.Fan:
                if (Has("Pump")) extra.TryAdd("pumprpm", value);
                else if (Has("System Fan") && value > 0) extra.TryAdd("sysfanrpm", value);
                break;
            case SensorType.Voltage:
                if (name.Equals("Vcore", StringComparison.OrdinalIgnoreCase)) extra.TryAdd("vcore", value);
                else if (name.Equals("+12V", StringComparison.OrdinalIgnoreCase)) extra.TryAdd("v12", value);
                else if (name.Equals("+5V", StringComparison.OrdinalIgnoreCase)) extra.TryAdd("v5", value);
                break;
        }
    }

    private static void Visit(IHardware hardware, Dictionary<string, double> extra, ref double? coreMax, ref double? package, ref double? rpm, ref double? percent)
    {
        hardware.Update();
        foreach (var sensor in hardware.Sensors)
        {
            if (sensor.Value is not { } value) continue;
            var name = sensor.Name;
            if (hardware.HardwareType == HardwareType.SuperIO) CollectBoard(extra, sensor.SensorType, name, value);
            switch (sensor.SensorType)
            {
                case SensorType.Temperature when hardware.HardwareType == HardwareType.Cpu:
                    if (name.Contains("Package", StringComparison.OrdinalIgnoreCase) || name == "CPU Total") package = value;
                    else if (name.Contains("Core Max", StringComparison.OrdinalIgnoreCase) || name == "Core (Tctl/Tdie)" || name.StartsWith("CPU Core", StringComparison.Ordinal))
                        coreMax ??= value;
                    break;
                case SensorType.Fan when name.Contains("CPU", StringComparison.OrdinalIgnoreCase):
                    rpm ??= value;
                    break;
                case SensorType.Control when name.Contains("CPU", StringComparison.OrdinalIgnoreCase):
                    percent ??= value;
                    break;
            }
        }
        foreach (var sub in hardware.SubHardware) Visit(sub, extra, ref coreMax, ref package, ref rpm, ref percent);
    }

    public void Dispose()
    {
        try { _computer?.Close(); } catch { /* driver already gone */ }
        _computer = null;
    }
}
