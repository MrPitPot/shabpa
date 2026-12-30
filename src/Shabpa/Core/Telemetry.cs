using System.Diagnostics;

namespace Shabpa.Core;

/// <summary>Everything the overlay and the graphics page show, sampled about once a second.</summary>
public sealed record TelemetrySample
{
    public DateTime Time { get; init; } = DateTime.Now;
    public double CpuLoad { get; init; }
    internal bool CpuLoadAvailable { get; init; }
    internal bool NetworkRatesAvailable { get; init; }
    internal long? SampledAt { get; init; }
    internal bool IsFresh(long now) => SampledAt is null || TelemetryValidity.Fresh(SampledAt, now);
    public double? CpuTempC { get; init; }
    public double? CpuWatts { get; init; }
    public double? CpuMHz { get; init; }
    /// <summary>Only available with an extra hardware sensor library; null when Windows does not expose it.</summary>
    public double? CpuFanPercent { get; init; }
    /// <summary>Motherboard readings by key (system / VRM / chipset / socket temperature, pump and system fan, voltages).</summary>
    public IReadOnlyDictionary<string, double>? Board { get; init; }
    public double? CpuFanRpm { get; init; }
    public double? RamTempC { get; init; }
    public double RamPercent { get; init; }
    public double RamUsedGb { get; init; }
    public double RamTotalGb { get; init; }
    public GpuReading Gpu { get; init; } = new();
    public double Fps { get; init; }
    public double Low1Fps { get; init; }
    public double FrameMs { get; init; }
    public string FpsProcess { get; init; } = "";
    /// <summary>Refresh rate of the monitor the program in front is on (Hz), 0 if unknown.</summary>
    public int RefreshHz { get; init; }
    public double? PingMs { get; init; }
    public double DownMbps { get; init; }
    public double UpMbps { get; init; }
    public bool InGame { get; init; }
    public string Game { get; init; } = "";
    /// <summary>The recognised game's program while it lives, also when another window is in front; "" when none.</summary>
    public string GameKey { get; init; } = "";
    public string GameName { get; init; } = "";
    public GameIdentity? GameIdentity { get; init; }
    // A report must never use the numbers of a different foreground application.
    internal bool GameMetricsAttributable { get; init; }
    public TimeSpan GameTime { get; init; }

    public double? GpuLoad => Gpu.LoadPercent;
    public double? VramPercent => TelemetryValidity.Range(Gpu.VramTotalMb, 1, 1048576) is { } total && TelemetryValidity.Range(Gpu.VramUsedMb, 0, total) is { } used ? 100 * used / total : null;
}

/// <summary>Samples CPU, memory, graphics card, frame rate, ping and network on its own thread. It only
/// does real work while something is looking at it (the overlay, the graphics page) or a game is running.</summary>
public sealed class Telemetry : IDisposable
{
    private const int HistoryLength = 150;

    private readonly Func<SensorSnapshot> _sensors;
    private readonly Func<double?> _ping;
    private readonly ManualResetEventSlim _stop = new(false);
    private readonly ManualResetEventSlim _wake = new(false);
    private readonly object _gate = new();
    private readonly Queue<TelemetrySample> _history = new();
    private Thread? _thread;
    private readonly TelemetryDemand _demand = new();

    private IGpuProvider? _gpu;
    private BoardSensors? _board;

    /// <summary>Switches the optional motherboard sensor module (CPU temperature and fan) on or off.</summary>
    public volatile bool UseBoardSensors;

    /// <summary>"" when fine or off; "admin", "nodata" or "error" when the module is on but cannot read.</summary>
    public string BoardProblem => _board?.Problem ?? "";
    private FpsMeter? _fps;
    private DateTime _fpsRetry = DateTime.MinValue;
    private (long idle, long kernel, long user) _cpu;
    private bool _cpuPrimed;
    private PerformanceCounter? _cpuFreq, _cpuPerf;
    private bool _cpuFreqTried;
    private long? _vramAt;
    private string? _vramKey;
    private double? _vramUsed;
    private DateTime? _gameStarted;
    private string _fpsError = "";
    private bool _wasActive;
    private volatile bool _background;

    /// <summary>Keep sampling (slowly) while a game runs behind another window, for the game log.</summary>
    public volatile bool LogWhileGameAlive;

    public TelemetrySample Latest { get; private set; } = new() { SampledAt = -1, CpuLoadAvailable = false, NetworkRatesAvailable = false };
    internal volatile EnergyPower? EnergyReading;
    internal volatile PowerChannels? Channels;
    private string PowerStatus(GpuReading gpu, string module)
    {
        string driver = _gpu switch
        {
            AmdGpu { LastPowerProbe: { } p } => $"ADL status={p.Result} Board[73]={p.Board is >= 0 and <= 1500} ASIC[23]={p.Chip is >= 0 and <= 1500} · ADLX binding unavailable",
            NvidiaGpu => $"NVML power={gpu.PowerW.HasValue}",
            _ => "No native power provider"
        };
        return $"{driver}\nLHM {module}";
    }
    public event Action<TelemetrySample>? Updated;

    public Telemetry(Func<SensorSnapshot> sensors, Func<double?> ping)
    {
        _sensors = sensors;
        _ping = ping;
    }

    private static readonly Cached<string> CpuNameCache = new(ReadCpuName, TimeSpan.FromMinutes(10), "");

    /// <summary>"12th Gen Intel Core i7-12700K", from the registry (no (R) / (TM) marks).</summary>
    public static string CpuName() => CpuNameCache.Get();

    private static string ReadCpuName()
    {
        string name;
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            var raw = key?.GetValue("ProcessorNameString") as string ?? "";
            name = System.Text.RegularExpressions.Regex.Replace(raw.Replace("(R)", "").Replace("(TM)", ""), @"\s+", " ").Trim();
            // "Intel Core i7-12700K CPU @ 3.60GHz" -> drop the clock, it is shown separately.
            var at = name.IndexOf(" @ ", StringComparison.Ordinal);
            if (at > 0) name = name[..at].Replace(" CPU", "");
        }
        catch
        {
            name = "";
        }
        return name;
    }

    /// <summary>The graphics card provider, once it has been opened (AMD cards can also be tuned through it).</summary>
    public IGpuProvider? Gpu => _gpu;
    public bool FpsAvailable => _fps is not null;
    internal (int Width, int Height)? StalledRenderSize(long now, long since) =>
        Volatile.Read(ref _fps)?.OwnRendering.StalledSize(now, since);
    /// <summary>Why frame rates are unavailable ("needs-admin" or an error), or "".</summary>
    public string FpsError => _fpsError;

    public void Start()
    {
        if (_thread is not null) return;
        _thread = new Thread(Loop) { IsBackground = true, Name = "telemetry", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    /// <summary>Asks for live sampling (overlay on screen, graphics page open). Pair with <see cref="Release"/>.</summary>
    public void Acquire()
    {
        _demand.Acquire(page: false);
        _wake.Set(); // sample straight away instead of waiting out the idle pause
    }

    /// <summary>The start of the current play session: the recognised game's own start while it lives (so Alt+Tab, which makes
    /// GameRunning false for a moment, never resets it), else the first moment a game was in front, else none.</summary>
    public static DateTime? NextGameStart(DateTime? current, bool running, DateTime? since, DateTime now)
        => since ?? (running ? current ?? now : null);

    public void Release() => _demand.Release(page: false);

    internal void AcquirePage()
    {
        _demand.Acquire(page: true);
        if (_demand.Active) _wake.Set();
    }
    internal void ReleasePage() => _demand.Release(page: true);
    internal void SetWindowShown(bool shown)
    {
        if (_demand.SetWindowShown(shown)) _wake.Set();
    }

    /// <summary>Someone (independent overlay or a visible main-window page) is looking at live numbers.</summary>
    public bool HasDemand => _demand.Active;

    public IReadOnlyList<TelemetrySample> History()
    {
        lock (_gate) return [.. _history];
    }

    internal Func<bool>? SidebarPowerDemand;
    private EnergyPower? NativePower(GpuReading gpu, long at)
    {
        if (_gpu is AmdGpu amd)
        {
            var sample = EnergyPower.Amd(gpu.BoardWatts, gpu.PowerW, at);
            return sample == null ? null : sample with { Card = amd.Name, Pci = amd.Address, Origin = sample.Source == EnergySource.Board ? "ADL[73]" : "ADL[23]" };
        }
        return gpu.PowerW is { } power ? new EnergyPower(power, EnergySource.Driver, at) { Origin = "Driver", Card = gpu.Name } : null;
    }

    private volatile LhmPower? _moduleProbe;
    internal string DescribePower()
    {
        var gpu = _gpu;
        var info = $"Provider {gpu?.GetType().Name ?? "none"} · {gpu?.Name ?? "—"} · LHM enabled={UseBoardSensors}";
        if (gpu is AmdGpu { LastPowerProbe: { } p })
            info += $"\nADL status={p.Result} · Board[73]={p.Board?.ToString() ?? "—"} W · ASIC[23]={p.Chip?.ToString() ?? "—"} W · age={Environment.TickCount64 - p.At} ms";
        if (UseBoardSensors && _moduleProbe is { } m)
            info += $"\nLHM {m.Card} · {m.Device} · {m.Sensor} · {m.Label}={m.Watts} W · cards={m.Cards} · explicit board={m.Board} · match={m.Matches(gpu?.Name ?? "")}";
        return info;
    }

    private void Loop()
    {
        try { _gpu = GpuProbe.Open(); }
        catch (Exception ex) { Log.Write($"gpu open failed: {ex.Message}"); }

        var waitHandles = new[] { _stop.WaitHandle, _wake.WaitHandle };
        while (true)
        {
            var sensors = _sensors();
            var foreground = HasDemand || sensors.GameRunning;
            // a game that is running behind another window is still logged, but only every 5 s and without frame counting
            _background = !foreground && LogWhileGameAlive && sensors.GameKey.Length > 0;
            var active = foreground || _background;
            var sidebar = SidebarPowerDemand?.Invoke() == true;
            var signalled = WaitHandle.WaitAny(waitHandles, foreground || (sidebar && !_background) ? 1000 : _background ? 5000 : 3000);
            if (signalled == 0) break;
            if (signalled == 1)
            {
                _wake.Reset();
                active = true;
                _background = false;
            }
            try
            {
                if (_background) StopFps();
                if (!active)
                {
                    StopFps();
                    // One last sample says "the game is over" to whoever is keeping a session report.
                    if (_wasActive)
                    {
                        _wasActive = false;
                        var last = Sample(_sensors());
                        lock (_gate) Latest = last;
                        Updated?.Invoke(last);
                    }
                    else if (sidebar)
                    {
                        // The sidebar needs component power even without an overlay/game. No FPS trace here.
                        var at = Environment.TickCount64;
                        var raw = TelemetryValidity.Clean(_gpu?.Read() ?? new GpuReading());
                        var native = NativePower(raw, at);
                        var boardAt = Environment.TickCount64;
                        var board = ReadBoard();
                        PublishPower(raw, native, board, boardAt);
                    }
                    continue;
                }
                _wasActive = true;
                var sample = Sample(_sensors());
                lock (_gate)
                {
                    _history.Enqueue(sample);
                    while (_history.Count > HistoryLength) _history.Dequeue();
                    Latest = sample;
                }
                Updated?.Invoke(sample);
            }
            catch (Exception ex)
            {
                Channels = new(null, null, "Telemetry read failed");
                EnergyReading = null;
                Log.Write($"telemetry tick failed: {ex.Message}");
            }
        }
        StopFps();
        _gpu?.Dispose();
        _board?.Dispose();
    }

    private BoardSensors.Reading ReadBoard()
    {
        if (UseBoardSensors)
            return (_board ??= new BoardSensors()).Read();
        if (_board is not null)
        {
            _board.Dispose();
            _board = null;
        }
        return default;
    }

    private EnergyPower? PublishPower(GpuReading raw, EnergyPower? native, BoardSensors.Reading board, long boardAt)
    {
        var module = board.Gpu?.ModulePower;
        _moduleProbe = module;
        // Only a specifically labelled board sensor from the matching card can replace ASIC power.
        var full = module?.AsBoard(raw.Name, boardAt);
        var moduleState = !UseBoardSensors ? "disabled" : module == null
            ? (_board?.Problem is { Length: > 0 } reason ? reason : "no supported channel")
            : $"{module.Device} {module.Sensor} {module.Label} · count={module.Cards} · explicit board={module.Board} · match={module.Matches(raw.Name)}";
        var cpuProbe = UseBoardSensors && _board?.CpuPackage is { } package
            ? new CpuProbe(package.Watts, package.Sensor, boardAt) : null;
        Channels = new(native, full, PowerStatus(raw, moduleState), cpuProbe);
        // Keep identity-bound AMD readings ahead of name-only module readings for the model.
        EnergyReading = native?.Pci != null ? EnergyPower.Fresh(null, native, Environment.TickCount64)
            : EnergyPower.Fresh(full, native, Environment.TickCount64);
        // The overlay represents this provider's card, not the busiest process or all adapters combined.
        return EnergyPower.Fresh(full, native, Environment.TickCount64);
    }

    private TelemetrySample Sample(SensorSnapshot sensors)
    {
        var now = DateTime.Now;
        var sampledAt = Environment.TickCount64;
        var gameForegroundAtStart = sensors.GameIdentity is { } observed && sensors.GameRunning && !sensors.GameAwaitingExit
            && TelemetryValidity.Fresh(sensors.ReadAt, sampledAt, 4500) && GameWatcher.IsForeground(observed);
        var memory = MemoryCleaner.Read();

        var gpu = TelemetryValidity.Clean(_gpu?.Read() ?? new GpuReading());
        var native = NativePower(gpu, sampledAt);
        var boardAt = Environment.TickCount64;
        var board = ReadBoard();
        var overlayPower = PublishPower(gpu, native, board, boardAt);
        var clock = Environment.TickCount64;
        if (!TelemetryValidity.Fresh(boardAt, clock, 3000)) board = default;
        if (board.Gpu is { } rawExtra && TelemetryValidity.SameModuleCard(gpu.Name, rawExtra.Name, rawExtra.ModuleCardCount))
        {
            var extra = TelemetryValidity.Clean(rawExtra);
            // Current-cycle, verified same-card readings only. Never carry the previous card's data forward.
            gpu = gpu with
            {
                Name = gpu.Name.Length == 0 ? extra.Name : gpu.Name,
                TempC = gpu.TempC ?? extra.TempC, HotspotC = gpu.HotspotC ?? extra.HotspotC, MemTempC = gpu.MemTempC ?? extra.MemTempC,
                CoreMHz = gpu.CoreMHz ?? extra.CoreMHz, MemMHz = gpu.MemMHz ?? extra.MemMHz, FanRpm = gpu.FanRpm ?? extra.FanRpm,
                FanPercent = gpu.FanPercent ?? extra.FanPercent,
                VoltageMv = gpu.VoltageMv ?? extra.VoltageMv, LoadPercent = gpu.LoadPercent ?? extra.LoadPercent,
            };
        }
        gpu = gpu with { PowerW = overlayPower?.Watts, PowerSource = overlayPower?.Source ?? EnergySource.None };
        var decision = sensors.PowerDecision;
        // Windows counters are not a vendor-card reading on multi-GPU systems unless the PCI addresses match.
        var sameWindowsCard = gpu.Name.Length > 0 && decision is not null && decision.Instances > 0 &&
            TelemetryValidity.Fresh(sensors.GpuAt, clock, 4500) &&
            (_gpu is AmdGpu amd && amd.Address.Valid && decision.Main.HasValue
                ? amd.Address == decision.Main
                : decision.Instances == 1);
        if (gpu.LoadPercent is null && sameWindowsCard && sensors.MainGpuLoadAvailable)
            gpu = gpu with { LoadPercent = sensors.MainGpuLoad };
        if (gpu.VramUsedMb is null && sameWindowsCard && sensors.MainGpuKey is { } key)
        {
            // Read only the known adapter, never the maximum memory used by an unrelated card.
            if (_vramKey != key || !TelemetryValidity.Fresh(_vramAt, clock, 2000))
            {
                _vramAt = clock;
                _vramKey = key;
                _vramUsed = ReadVramUsedMb(key);
            }
            gpu = gpu with { VramUsedMb = _vramUsed };
        }
        else { _vramKey = null; _vramUsed = null; _vramAt = null; }
        if (gpu.VramTotalMb is null && gpu.Name.Length > 0)
            gpu = gpu with { VramTotalMb = GpuProbe.VramTotalMb(gpu.Name) };
        gpu = TelemetryValidity.Clean(gpu);

        var lastPing = _ping();
        // The play time follows the game's own start: Alt+Tab must not reset it.
        _gameStarted = NextGameStart(_gameStarted, sensors.GameRunning, sensors.GameSince, now);
        var cpu = ReadCpu();
        var cpuWatts = EnergyPower.CpuValid(sensors, clock) ? sensors.CpuWatts :
            Channels?.Cpu is { } probe && probe.Valid(clock) ? (double?)probe.Watts : null;
        var (fps, low, frameMs, fpsProcess) = _background ? (0, 0, 0, "") : ReadFrames(sensors.GameProcess, sensors.GameIdentity);
        return new TelemetrySample
        {
            Time = now,
            SampledAt = sampledAt,
            CpuLoad = cpu ?? 0,
            CpuLoadAvailable = cpu.HasValue,
            CpuTempC = board.CpuTempC,
            CpuFanRpm = board.FanRpm,
            CpuFanPercent = board.FanPercent,
            Board = board.Board,
            CpuMHz = ReadCpuFrequency(),
            CpuWatts = cpuWatts,
            RamPercent = memory.UsedPercent,
            RamUsedGb = memory.Used / 1073741824.0,
            RamTotalGb = memory.Total / 1073741824.0,
            Gpu = gpu,
            Fps = fps,
            Low1Fps = low,
            FrameMs = frameMs,
            FpsProcess = fpsProcess,
            RefreshHz = _background ? 0 : _refreshHz,
            PingMs = lastPing,
            DownMbps = sensors.DownMbps,
            UpMbps = sensors.UpMbps,
            NetworkRatesAvailable = sensors.NetworkRatesAvailable && TelemetryValidity.Fresh(sensors.ReadAt, clock, 4500),
            InGame = sensors.GameRunning,
            Game = sensors.GameProcess,
            GameKey = sensors.GameKey,
            GameName = sensors.GameName,
            GameIdentity = sensors.GameIdentity,
            GameMetricsAttributable = gameForegroundAtStart && sensors.GameIdentity is { } confirmed && GameWatcher.IsForeground(confirmed),
            GameTime = _gameStarted is { } started ? now - started : TimeSpan.Zero,
        };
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

    /// <summary>Current CPU clock: the base frequency counter times "% Processor Performance" (which goes above 100 when boosting).</summary>
    private double? ReadCpuFrequency()
    {
        try
        {
            if (!_cpuFreqTried)
            {
                _cpuFreqTried = true;
                _cpuFreq = new PerformanceCounter("Processor Information", "Processor Frequency", "_Total", true);
                _cpuPerf = new PerformanceCounter("Processor Information", "% Processor Performance", "_Total", true);
                _cpuFreq.NextValue();
                _cpuPerf.NextValue();
                return null;
            }
            if (_cpuFreq is null || _cpuPerf is null) return null;
            var mhz = _cpuFreq.NextValue() * _cpuPerf.NextValue() / 100.0;
            return mhz is > 100 and < 8000 ? mhz : null;
        }
        catch
        {
            _cpuFreq = _cpuPerf = null;
            return null;
        }
    }

    private static double? ReadVramUsedMb(string key)
    {
        try
        {
            var data = new PerformanceCounterCategory("GPU Adapter Memory").ReadCategory();
            if (!data.Contains("Dedicated Usage")) return null;
            return TelemetryValidity.DedicatedUsage(data["Dedicated Usage"].Values.Cast<System.Diagnostics.InstanceData>()
                .Select(i => (i.InstanceName, i.RawValue)), key);
        }
        catch
        {
            return null;
        }
    }

    // ---- frame rate ---------------------------------------------------------------------------

    private readonly DisplayRate _display = new();
    private int _refreshHz;

    /// <summary>The frame rate to show. A game (or any program drawing in front): its own presents, from the graphics trace.
    /// With only the desktop in front: how many frames Windows' compositor (DWM) really produced per second.
    /// The monitor's refresh rate is kept apart in <see cref="_refreshHz"/>.</summary>
    private (double fps, double low, double frameMs, string process) ReadFrames(string gameProcess, GameIdentity? identity)
    {
        var window = Native.GetForegroundWindow();
        _refreshHz = DisplayRate.MonitorHz(window);
        var compose = _display.ComposeFps();
        if (_fps is null && DateTime.Now >= _fpsRetry)
        {
            _fps = FpsMeter.TryStart(out var error);
            _fpsError = _fps is null ? error ?? "" : "";
            if (_fps is null) _fpsRetry = DateTime.Now.AddSeconds(30);
        }
        if (_fps is null) return (0, 0, 0, "");

        try
        {
            Native.GetWindowThreadProcessId(window, out var foreground);
            var pid = (int)foreground;
            if (gameProcess.Length > 0)
            {
                // The detected window process (not an unrelated same-name process) owns these presents.
                if (identity is { } gameIdentity)
                {
                    if (!GameWatcher.IsForeground(gameIdentity) || pid != gameIdentity.Pid) return (0, 0, 0, "");
                    var exact = _fps.Stats(gameIdentity.Pid);
                    return exact.Frames >= 5 ? (exact.Fps, exact.OnePercentLowFps, exact.AverageFrameMs, gameProcess) : (0, 0, 0, "");
                }
                bool MatchesGame(int candidate) => string.Equals(NameOf(candidate), gameProcess, StringComparison.OrdinalIgnoreCase);
                var gameStats = pid > 0 && MatchesGame(pid) ? _fps.Stats(pid) : FrameStats.None;
                if (gameStats.Frames < 5)
                {
                    if (_fps.Busiest(MatchesGame) is not { } game) return (0, 0, 0, "");
                    (pid, gameStats) = game;
                }
                return (gameStats.Fps, gameStats.OnePercentLowFps, gameStats.AverageFrameMs, NameOf(pid));
            }

            // the desktop, taskbar or Shabpa itself in front: their few presents are not "the frame rate" of anything
            if (pid == 0 || IsShell(pid))
                return compose > 0 ? (compose, 0, 1000 / compose, "dwm") : (0, 0, 0, "");
            var stats = _fps.Stats(pid);
            // An unrelated busy browser/video cannot stand in for the foreground application.
            if (stats.Frames < 5) return (0, 0, 0, "");
            return (stats.Fps, stats.OnePercentLowFps, stats.AverageFrameMs, NameOf(pid));
        }
        catch
        {
            return (0, 0, 0, "");
        }
    }

    private int _namePid;
    private string _name = "";

    /// <summary>The program's name, looked up once per process instead of once a second.</summary>
    private string NameOf(int pid)
    {
        if (pid == _namePid && _name.Length > 0) return _name;
        try
        {
            using var process = Process.GetProcessById(pid);
            _name = process.ProcessName;
            _namePid = pid;
        }
        catch
        {
            _name = "";
        }
        return _name;
    }

    private static readonly HashSet<string> ShellNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "dwm", "explorer", "csrss", "winlogon", "ShellExperienceHost", "SearchHost", "StartMenuExperienceHost", "TextInputHost",
        "ApplicationFrameHost", "LockApp", "SystemSettings", "Shabpa", "WidgetService", "Widgets",
    };

    private static bool IsShell(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return ShellNames.Contains(process.ProcessName);
        }
        catch
        {
            return true;
        }
    }

    private void StopFps()
    {
        if (_fps is null) return;
        _fps.Dispose();
        _fps = null;
    }

    public void Dispose()
    {
        _stop.Set();
        _thread?.Join(1500);
    }
}
