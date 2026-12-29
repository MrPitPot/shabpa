using System.Diagnostics;
using System.Net.NetworkInformation;

namespace Shabpa.Core;

public sealed record SensorSnapshot
{
    private static readonly IReadOnlySet<string> NoProcesses = new HashSet<string>();

    public DateTime Time { get; init; }
    public double DownMbps { get; init; }
    public double UpMbps { get; init; }
    public double CpuLoad { get; init; }
    // A counter failure is not an idle machine. Preserve numeric compatibility for old fixtures.
    internal bool CpuLoadAvailable { get; init; } = true;
    internal bool GpuLoadAvailable { get; init; } = true;
    internal bool MainGpuLoadAvailable { get; init; } = true;
    internal bool NetworkRatesAvailable { get; init; } = true;
    internal long? ReadAt { get; init; }
    internal long? GpuAt { get; init; }
    internal string? MainGpuKey { get; init; }
    internal double MainGpuLoad { get; init; }
    public double GpuLoad { get; init; }
    public double IdleSeconds { get; init; }
    public bool GameRunning { get; init; }
    /// <summary>Lower-case process name of the full-screen game, or "" when none is running.</summary>
    public string GameProcess { get; init; } = "";
    /// <summary>A readable name of the game that is running (also while another window is in front), or "".</summary>
    public string GameName { get; init; } = "";
    /// <summary>When that game's program started, so a timer can show how long it has been running.</summary>
    public DateTime? GameSince { get; init; }
    /// <summary>The program of the recognised game while it lives (also when another window is in front), or "".</summary>
    public string GameKey { get; init; } = "";
    public GameIdentity? GameIdentity { get; init; }
    /// <summary>Whether process identity is temporarily uncertain; never count its metrics as game readings.</summary>
    public bool GameAwaitingExit { get; init; }
    public bool Recording { get; init; }
    public double CpuWatts { get; init; }
    public double GpuWatts { get; init; }
    internal PowerDecision? PowerDecision { get; init; }
    public EnergySource GpuSource { get; init; } = EnergySource.Model;
    public double? RestWatts { get; init; }
    public double TotalWatts { get; init; }
    /// <summary>True when CPU power comes from the hardware energy meter rather than an estimate.</summary>
    public bool CpuMeasured { get; init; }
    /// <summary>Lower-case process names without ".exe".</summary>
    public IReadOnlySet<string> Processes { get; init; } = NoProcesses;
}

/// <summary>Polls the machine every few seconds on a background thread.</summary>
public sealed class SensorHub : IDisposable
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(3);

    private readonly Func<Settings> _settings;
    private readonly ManualResetEventSlim _stop = new(false);
    private Thread? _thread;

    private Dictionary<string, (long rx, long tx)> _net = new();
    private long _netTicks;
    private (long idle, long kernel, long user) _cpu;
    private bool _cpuPrimed;
    private PerformanceCounter? _cpuPower;
    private bool _cpuPowerTried;
    private Dictionary<string, CounterSample> _gpu = new();
    private string? _mainGpuLuid;
    private Pci? _mainAddress;
    private volatile int _adapterCount;
    internal bool SingleAdapter => _adapterCount == 1;
    internal Func<PowerChannels?>? ReadEnergyPower;
    private string[] _knownKeys = [];
    private int _tick;
    private (double? any, double? main) _lastGpu;
    private long? _lastGpuAt;

    /// <summary>True while something on screen shows live numbers (the window, the overlay, a telemetry page). When nothing does and no game
    /// is running, the (heavy) graphics counters are read every third tick instead of every tick; the last value is kept in between.</summary>
    public volatile bool Interactive;
    /// <summary>Asked each tick as well (the overlay or a graphics page wants live numbers).</summary>
    public Func<bool>? InteractiveCheck;
    private NetworkInterface[] _nics = [];
    private long _nicsAt;
    internal static readonly AdapterChanges Changes = new();
    private string _nicError = "";

    static SensorHub()
    {
        NetworkChange.NetworkAddressChanged += (_, _) => { Changes.Notify(Environment.TickCount64); TrayTrace.Signal("address-change"); };
        NetworkChange.NetworkAvailabilityChanged += (_, e) => { Changes.Notify(Environment.TickCount64); TrayTrace.Signal(e.IsAvailable ? "network-up" : "network-down"); };
    }

    public SensorSnapshot Latest { get; private set; } = new() { Time = DateTime.Now, ReadAt = -1, GpuAt = -1, CpuLoadAvailable = false, GpuLoadAvailable = false, MainGpuLoadAvailable = false, NetworkRatesAvailable = false };
    public event Action<SensorSnapshot>? Updated;

    public SensorHub(Func<Settings> settings) => _settings = settings;

    public void Start()
    {
        if (_thread is not null) return;
        _thread = new Thread(Loop) { IsBackground = true, Name = "sensors", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    private void Loop()
    {
        Sample(); // primes the deltas
        while (!_stop.Wait(Interval))
        {
            try
            {
                Latest = Sample();
                Updated?.Invoke(Latest);
            }
            catch (Exception ex)
            {
                Log.Write($"sensor tick failed: {ex.Message}");
            }
        }
    }

    public SensorSnapshot Sample()
    {
        var settings = _settings();
        var readAt = Environment.TickCount64;
        var (down, up, networkValid) = ReadNetwork();
        var cpu = ReadCpu();
        var state = Native.SHQueryUserNotificationState(out var notification) == 0 ? notification : 0;
        // normal desktop use (state 5, no game alive, nothing live on screen): the GPU counters are read every third tick
        var relaxed = !Interactive && InteractiveCheck?.Invoke() != true && state is 0 or 5 or 6 or 7 && _watcher.Current is null && _tick % 3 != 0;
        if (!relaxed)
        {
            _lastGpuAt = Environment.TickCount64;
            _lastGpu = ReadGpu();
        }
        var (gpuAny, gpuMain) = _lastGpu;
        var processes = ReadProcesses();
        var game = _watcher.Update(state, gpuAny ?? 0, UserGames(settings));
        var recording = RecorderNames(settings.RecorderProcesses).Any(processes.Contains);

        long cpuAt = Environment.TickCount64;
        var cpuWatts = ReadCpuWatts();
        var measured = cpuWatts is not null;
        var livePower = ReadEnergyPower?.Invoke();
        var adapters = _adapterCount;
        var nowMs = Environment.TickCount64;
        var decision = livePower?.Decide(adapters, _mainAddress, nowMs) ?? new PowerDecision(adapters, nowMs, null, _mainAddress, "No provider sample");
        var cpuStatus = measured ? "Energy Meter" : "Energy Meter unavailable";
        if (!measured && livePower?.Cpu is { } probe && probe.Valid(nowMs))
        {
            cpuWatts = probe.Watts;
            cpuAt = probe.At;
            measured = true;
            cpuStatus += $" · LHM CPU Package {probe.Sensor}";
        }
        else if (!measured) cpuStatus += livePower?.Cpu == null ? " · no verified CPU package" : " · stale CPU package";
        decision = decision with { CpuAt = cpuAt, Channels = decision.Channels + "\nCPU " + cpuStatus };
        var reading = PowerIdentity.Select(decision.Candidate, adapters, _mainAddress, nowMs);
        _tick++;
        return new SensorSnapshot
        {
            Time = DateTime.Now,
            DownMbps = down,
            UpMbps = up,
            CpuLoad = cpu ?? 0,
            CpuLoadAvailable = cpu.HasValue,
            GpuLoad = gpuAny ?? 0,
            GpuLoadAvailable = gpuAny.HasValue,
            MainGpuLoad = gpuMain ?? 0,
            MainGpuLoadAvailable = gpuMain.HasValue,
            NetworkRatesAvailable = networkValid,
            ReadAt = readAt,
            GpuAt = _lastGpuAt,
            MainGpuKey = _mainGpuLuid,
            IdleSeconds = Native.IdleTime().TotalSeconds,
            GameRunning = game,
            GameProcess = game ? (_watcher.Current?.Process ?? ForegroundProcess()) : "",
            GameName = _watcher.Current?.Name ?? "",
            GameSince = _watcher.Current?.SessionStart,
            GameKey = _watcher.Current?.Process ?? "",
            GameIdentity = _watcher.Current?.Identity,
            GameAwaitingExit = _watcher.AwaitingExit,
            Recording = recording,
            CpuWatts = cpuWatts ?? 0,
            GpuWatts = reading?.Watts ?? 0,
            GpuSource = reading?.Source ?? EnergySource.None,
            PowerDecision = decision,
            CpuMeasured = measured,
            Processes = processes,
        };
    }

    public static IEnumerable<string> RecorderNames(string list) =>
        list.Split([',', '،', ';', '؛', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(RuleEngine.NormalizeProcess)
            .Where(n => n.Length > 0);

    private (double down, double up, bool valid) ReadNetwork()
    {
        var now = Stopwatch.GetTimestamp();
        var seconds = _netTicks == 0 ? 0 : Stopwatch.GetElapsedTime(_netTicks, now).TotalSeconds;
        _netTicks = now;

        var current = new Dictionary<string, (long rx, long tx)>();
        double down = 0, up = 0;
        bool valid = false, incomplete = false;
        // the adapter list changes rarely: it is looked up again after a network change event or every minute, not every tick
        if (Changes.TakeScan() || _nics.Length == 0 || Stopwatch.GetElapsedTime(_nicsAt, now) > TimeSpan.FromMinutes(1))
        {
            _nicsAt = now;
            // Windows can refuse the list for a moment (error 10043 and friends: an adapter appearing or going away);
            // the old list stays in use and the next tick asks again, so the sensors never stop for it.
            var started = Stopwatch.GetTimestamp();
            TrayTrace.Signal("adapter-refresh-start");
            try
            {
                _nics = NetworkInterface.GetAllNetworkInterfaces();
                _nicError = "";
                TrayTrace.Signal($"adapter-refresh-end count={_nics.Length} ms={Stopwatch.GetElapsedTime(started).TotalMilliseconds:F1}");
            }
            catch (Exception ex) when (ex is NetworkInformationException or System.Net.Sockets.SocketException or InvalidOperationException)
            {
                incomplete = true;
                Changes.RequestScan();
                TrayTrace.Signal("adapter-refresh-error");
                var text = $"network adapters: {ex.GetType().Name} {ex.Message}";
                if (text != _nicError) { _nicError = text; Log.Diagnostic(text); } // once, not every second
            }
        }
        foreach (var nic in _nics)
        {
            try
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback) continue;
                var stats = nic.GetIPStatistics();
                current[nic.Id] = (stats.BytesReceived, stats.BytesSent);
                if (seconds > 0 && _net.TryGetValue(nic.Id, out var prev) && stats.BytesReceived >= prev.rx && stats.BytesSent >= prev.tx)
                {
                    valid = true;
                    // A VPN shows the same bytes on the tunnel and on the physical adapter, so the busiest
                    // adapter is a better figure for "the" transfer speed than the sum of all adapters.
                    down = Math.Max(down, Math.Max(0, stats.BytesReceived - prev.rx) * 8 / 1e6 / seconds);
                    up = Math.Max(up, Math.Max(0, stats.BytesSent - prev.tx) * 8 / 1e6 / seconds);
                }
                else incomplete = true; // newly seen/reset counter; never infer idle traffic from a partial sample
            }
            catch (Exception ex) when (ex is NetworkInformationException or System.Net.Sockets.SocketException or InvalidOperationException)
            { incomplete = true; /* adapter went away mid-read */ }
        }
        _net = current;
        return (down, up, valid && !incomplete);
    }

    private double? ReadCpu()
    {
        if (!Native.GetSystemTimes(out var idle, out var kernel, out var user)) { _cpuPrimed = false; return null; }
        var prev = _cpu;
        _cpu = (idle, kernel, user);
        if (!_cpuPrimed) { _cpuPrimed = true; return null; }
        // Kernel time includes idle time.
        return TelemetryValidity.CpuDelta(prev, (idle, kernel, user));
    }

    /// <summary>CPU package power in watts from the Windows energy meter (Intel/AMD RAPL), if exposed.</summary>
    private double? ReadCpuWatts()
    {
        try
        {
            if (!_cpuPowerTried)
            {
                _cpuPowerTried = true;
                if (PerformanceCounterCategory.Exists("Energy Meter"))
                {
                    var instances = new PerformanceCounterCategory("Energy Meter").GetInstanceNames()
                        .Where(n => n.Contains("PKG", StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
                    if (instances.Length == 1)
                    {
                        _cpuPower = new PerformanceCounter("Energy Meter", "Power", instances[0], true);
                        _cpuPower.NextValue();
                        return null;
                    }
                }
            }
            if (_cpuPower is null) return null;
            var watts = _cpuPower.NextValue() / 1000.0; // counter is in milliwatts
            return TelemetryValidity.Range(watts, 0, 999.999);
        }
        catch (Exception ex)
        {
            Log.Write($"energy meter unavailable: {ex.Message}");
            _cpuPower?.Dispose();
            _cpuPower = null;
            return null;
        }
    }

    /// <summary>Returns the busiest engine of any adapter and of the main (discrete) adapter, in percent.</summary>
    private (double? any, double? main) ReadGpu()
    {
        try
        {
            if (_tick % 20 == 0 || (_adapterCount == 0 && _tick % 3 == 0)) _mainGpuLuid = FindMainGpu();

            var data = new PerformanceCounterCategory("GPU Engine").ReadCategory();
            if (!data.Contains("Utilization Percentage")) { _gpu.Clear(); return (null, null); }
            var current = new Dictionary<string, CounterSample>();
            var perEngine = new Dictionary<string, double>();
            foreach (InstanceData inst in data["Utilization Percentage"].Values)
            {
                current[inst.InstanceName] = inst.Sample;
                if (!_gpu.TryGetValue(inst.InstanceName, out var prev)) continue;
                var value = CounterSampleCalculator.ComputeCounterValue(prev, inst.Sample);
                if (!float.IsFinite(value) || value < 0) continue;
                // "pid_123_luid_0x.._0x.._phys_0_eng_0_engtype_3D": sum over processes per engine.
                var at = inst.InstanceName.IndexOf("luid_", StringComparison.OrdinalIgnoreCase);
                if (at < 0) continue;
                var engine = inst.InstanceName[at..].ToLowerInvariant();
                perEngine[engine] = perEngine.GetValueOrDefault(engine) + value;
            }
            // A hot-plug may precede the next adapter-memory census. Fail closed on
            // activity from another LUID rather than assigning it this provider's watts.
            if (perEngine.Keys.Any(k => !_knownKeys.Any(key => k.StartsWith(key + "_", StringComparison.OrdinalIgnoreCase))))
                _adapterCount = 0;
            _gpu = current;
            if (perEngine.Count == 0) return (null, null);

            var any = Math.Clamp(perEngine.Values.Max(), 0, 100);
            double[] mainMatches = _mainGpuLuid is null ? [] : perEngine.Where(e => e.Key.StartsWith(_mainGpuLuid + "_", StringComparison.Ordinal))
                .Select(e => e.Value).ToArray();
            double? main = _adapterCount == 0 ? null : mainMatches.Length > 0 ? Math.Clamp(mainMatches.Max(), 0, 100)
                : _adapterCount == 1 && _mainGpuLuid != null ? any : null;
            return (any, main);
        }
        catch (Exception ex)
        {
            if (_tick == 0) Log.Write($"gpu counters unavailable: {ex.Message}");
            _gpu.Clear();
            return (null, null);
        }
    }

    /// <summary>The adapter using the most dedicated video memory; integrated GPUs use shared memory.</summary>
    private string? FindMainGpu()
    {
        try
        {
            _adapterCount = 0;
            _mainAddress = null;
            _knownKeys = [];
            var data = new PerformanceCounterCategory("GPU Adapter Memory").ReadCategory();
            if (!data.Contains("Dedicated Usage")) return null;
            var rows = data["Dedicated Usage"].Values.Cast<InstanceData>()
                .Select(i => (Key: i.InstanceName, Bytes: i.RawValue)).ToArray();
            _adapterCount = rows.Length;
            var best = TelemetryValidity.MainAdapter(rows)?.ToLowerInvariant();
            _knownKeys = data["Dedicated Usage"].Values.Cast<InstanceData>().Select(i=>i.InstanceName).ToArray();
            _mainAddress = PowerIdentity.ResolveMain(data["Dedicated Usage"].Values.Cast<InstanceData>()
                .Select(i => (i.InstanceName, i.RawValue)), PowerIdentity.Resolve);
            return best;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Lower-case names of every running program, from one ToolHelp snapshot (no Process objects, no handles).</summary>
    private static HashSet<string> ReadProcesses()
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var snapshot = Native.CreateToolhelp32Snapshot(2 /* TH32CS_SNAPPROCESS */, 0);
        if (snapshot == (IntPtr)(-1)) return names;
        try
        {
            var entry = new Native.ProcessEntry { Size = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Native.ProcessEntry>() };
            for (var ok = Native.Process32First(snapshot, ref entry); ok; ok = Native.Process32Next(snapshot, ref entry))
            {
                var name = entry.ExeFile;
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
                names.Add(name.ToLowerInvariant());
            }
        }
        finally
        {
            Native.CloseHandle(snapshot);
        }
        return names;
    }

    private readonly GameWatcher _watcher = new();

    /// <summary>Programs the person told Shabpa are games, and every game they made an overlay profile for.</summary>
    private static IEnumerable<string> UserGames(Settings settings) =>
        RecorderNames(settings.GameList).Concat(settings.Overlay.Profiles.Select(p => p.Game).Where(g => g.Length > 0));

    private static string ForegroundProcess()
    {
        try
        {
            Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out var pid);
            if (pid == 0) return "";
            using var process = Process.GetProcessById((int)pid);
            return process.ProcessName.ToLowerInvariant();
        }
        catch
        {
            return "";
        }
    }


    public void Dispose()
    {
        _stop.Set();
        _thread?.Join(1000);
        _cpuPower?.Dispose();
    }
}
