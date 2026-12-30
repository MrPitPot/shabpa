namespace Shabpa.Core;

/// <summary>Why the lights do not follow Shabpa, in plain terms (shown on the page and used by the owl).</summary>
public enum RgbLink
{
    /// <summary>Lighting is switched off in Shabpa.</summary>
    Off,
    /// <summary>Trying to reach the lighting server.</summary>
    Connecting,
    /// <summary>Connected and sending.</summary>
    Sending,
    /// <summary>Nothing answers on the lighting server's port (OpenRGB is not running or its server is off).</summary>
    NoServer,
    /// <summary>The server answers but knows no light.</summary>
    NoDevices,
    /// <summary>The server cannot start on this PC: the Visual C++ runtime is missing or Windows 10 is too old (see <see cref="OpenRgbHost.Blocked"/>).</summary>
    NeedsRuntime,
}

/// <summary>Runs the lighting: works out the frame of every zone about 30 times a second from the page's settings and sends it to the lighting server.
/// Unconfigured PCs remain untouched; a configured OFF state runs only a low-frequency connection/blackout watchdog.</summary>
public sealed class RgbService : IDisposable
{
    private readonly Func<Settings> _settings;
    private readonly Func<double?> _cpuTemp;
    private readonly Func<double> _cpuLoad;
    private readonly object _gate = new();
    private readonly OpenRgbClient _client = new();
    private CancellationTokenSource? _cts;
    private int _previewUsers;
    private double _smoothedMusic;
    private long _nextConnect;
    private long _linkSince = Environment.TickCount64;
    private readonly Dictionary<string, Rgb[]> _frames = [];
    private RgbLink _link = RgbLink.Off;
    private string _lastError = "";

    private readonly Func<bool>? _gameRunning;
    private volatile bool _suspended;
    private volatile int _blackLeft;
    private long _nextOffReassert;
    private long _transStart;
    private bool _wasEnabled, _startupPlayed;
    private long _nextRivalCheck;
    private readonly Func<bool> _hardwareAllowed;

    public RgbService(Func<Settings> settings, Func<double?> cpuTemp, Func<double> cpuLoad, Func<bool>? gameRunning = null, Func<bool>? hardwareAllowed = null)
    {
        _settings = settings;
        _cpuTemp = cpuTemp;
        _cpuLoad = cpuLoad;
        _gameRunning = gameRunning;
        _hardwareAllowed = hardwareAllowed ?? (() => true);
        try
        {
            Microsoft.Win32.SystemEvents.PowerModeChanged += OnPowerMode;
            Microsoft.Win32.SystemEvents.SessionEnding += OnSessionEnding;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or PlatformNotSupportedException) { /* no Windows events here (tests) */ }
    }

    private void OnPowerMode(object? sender, Microsoft.Win32.PowerModeChangedEventArgs e)
    {
        if (e.Mode == Microsoft.Win32.PowerModes.Suspend && _settings().Rgb.OffOnSleep && WantsHardware)
        {
            _suspended = true;
            if (_client.Connected)
            {
                var done = new TaskCompletionSource();
                _jobs.Enqueue(c => { c.Update(Dark, force: true, blackout: true); done.TrySetResult(); });
                done.Task.Wait(600);                                 // the lights go out before the PC does
            }
        }
        else if (e.Mode == Microsoft.Win32.PowerModes.Resume)
        {
            _jobs.Enqueue(c => c.Close());                      // the devices may have reset: connect again and send everything anew
            _nextConnect = 0;
            _suspended = false;
            if (WantsHardware) EnsureRunning();
        }
    }

    private void OnSessionEnding(object? sender, Microsoft.Win32.SessionEndingEventArgs e)
    {
        var rgb = _settings().Rgb;
        if (!rgb.Enabled || !rgb.StartupEffect || !_driving || rgb.Transition == "none") return;
        PlayTransition(false);                                  // the shutdown effect: about a second, then dark
        Thread.Sleep(RgbTransitions.DurationMs + 150);
        _jobs.Enqueue(c => c.Update(Dark, force: true, blackout: true));
        Thread.Sleep(150);
    }

    /// <summary>The frame of «off»: black for every device Shabpa drives, nothing for one the person left out (Shabpa never touches that one).</summary>
    private Rgb[]? Dark(RgbDevice device) => _settings().Rgb.FindDevice(device.Key) is { Enabled: false } ? null : [Rgb.Black];

    private void PlayTransition(bool on)
    {
        _transOn = on;
        _transStart = Environment.TickCount64;
    }

    private bool _transOn;
    private long _connectedAt, _nextReload;

    /// <summary>Check topology often during boot discovery and periodically thereafter. Newly found or replugged devices get the saved settings without toggling.</summary>
    private void MaybeReload(RgbSettings rgb, bool managed)
    {
        var now = Environment.TickCount64;
        if (!_client.Connected || now < _nextReload) return;
        _nextReload = now - _connectedAt < 180_000 ? now + 6000 : now + 30_000;
        if (_client.Reload(inspectSameCount: true))
        {
            if (managed) QueueHeaderSizes(rgb);
            _driving = false;
            if (managed && !rgb.Enabled) _blackLeft = 3;
            Log.Write($"lighting: the server now has {_client.Devices.Count} devices");
        }
    }

    /// <summary>0 to 1: how much of the lights shows while a fade in or out is running; 1 when none is.</summary>
    private double TransitionVisible()
    {
        if (_transStart == 0) return 1;
        var p = (Environment.TickCount64 - _transStart) / (double)RgbTransitions.DurationMs;
        if (p >= 1) { if (_transOn) _transStart = 0; return _transOn ? 1 : 0; }
        return _transOn ? p : 1 - p;
    }

    private bool TransitionRunning => _transStart != 0 && Environment.TickCount64 - _transStart < RgbTransitions.DurationMs;

    /// <summary>Raised on a worker thread after each frame (the page copies what it needs and marshals itself).</summary>
    public event Action? FrameReady;

    /// <summary>Raised when <see cref="Link"/> changes.</summary>
    public event Action? LinkChanged;

    public RgbLink Link => _link;
    public string LastError => _lastError;
    public IReadOnlyList<RgbDevice> Devices => _client.Devices;

    /// <summary>How long (ms) the link has been in its current state.</summary>
    public long LinkAgeMs => Environment.TickCount64 - _linkSince;

    /// <summary>The newest frame of a zone (a copy), or an empty array.</summary>
    public Rgb[] FrameOf(string zone)
    {
        lock (_gate) return _frames.TryGetValue(zone, out var f) ? [.. f] : [];
    }

    /// <summary>The page is open and wants the preview moving. Pair every call with <see cref="PreviewStop"/>.</summary>
    public void PreviewStart()
    {
        Interlocked.Increment(ref _previewUsers);
        EnsureRunning();
    }

    public void PreviewStop() => Interlocked.Decrement(ref _previewUsers);

    /// <summary>Settings changed (switch, effect, address): start or stop the loop as needed.</summary>
    public void Refresh() => EnsureRunning();

    private bool WantsHardware => _hardwareAllowed() && (_settings().Rgb.Enabled || _settings().Rgb.RestoreSavedState);

    private void EnsureRunning()
    {
        lock (_gate)
        {
            if (_disposed || _cts is not null || (!WantsHardware && _previewUsers <= 0 && _blackLeft <= 0 && !_driving)) return;
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _ = Task.Run(() => Loop(token), token);
        }
    }

    private void SetLink(RgbLink link, string error = "")
    {
        _lastError = error;
        if (link == _link) return;
        _link = link;
        _linkSince = Environment.TickCount64;
        LinkChanged?.Invoke();
    }

    /// <summary>True when nothing on any light moves (every zone and every device with its own look shows a fixed colour).</summary>
    internal static bool IsStill(RgbSettings rgb)
    {
        bool Fixed(RgbZoneSetting s) { var look = LookOf(rgb, s); return (look.CustomPattern ?? look.Effect.Pattern) == RgbPattern.Solid || look.Brightness <= 0; }
        var zones = rgb.Sync ? [rgb.All] : RgbZones.All.Select(z => rgb.ZoneSetting(z.Key)).ToList();
        return zones.All(Fixed) && rgb.Devices.Where(d => d.Own && d.Enabled).All(d => Fixed(d.Look));
    }

    private readonly System.Collections.Concurrent.ConcurrentQueue<Action<OpenRgbClient>> _jobs = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, long> _identify = new();
    private bool _driving;

    /// <summary>Blinks one device white for two seconds so the person can see which one it is (works with the lights off in Shabpa too).</summary>
    public void Identify(int deviceIndex)
    {
        _identify[deviceIndex] = Environment.TickCount64 + 2000;
        EnsureRunning();
    }

    /// <summary>Gives a header zone of a device a size (how many LEDs are plugged in) and re-reads the device. <paramref name="done"/> gets the result on the loop's thread.</summary>
    public void ResizeZone(int deviceIndex, int zoneIndex, int count, Action<bool>? done = null)
    {
        if (!_client.Connected) { done?.Invoke(false); return; }
        _jobs.Enqueue(client =>
        {
            var changed = client.ResizeZone(deviceIndex, zoneIndex, count);
            if (changed) { _driving = false; if (WantsHardware && !_settings().Rgb.Enabled) _blackLeft = 3; }
            done?.Invoke(changed);
        });
        EnsureRunning();
    }

    private Rgb[]? IdentifyOnly(RgbDevice device)
    {
        if (!_identify.TryGetValue(device.Index, out var until)) return null;
        if (Environment.TickCount64 >= until) { _identify.TryRemove(device.Index, out _); if (WantsHardware && !_settings().Rgb.Enabled) _blackLeft = 3; return [Rgb.Black]; }
        return Blink(device);
    }

    private static Rgb[] Blink(RgbDevice device) => [.. Enumerable.Repeat(Environment.TickCount64 / 250 % 2 == 0 ? new Rgb(255, 255, 255) : Rgb.Black, Math.Max(1, device.Leds))];

    /// <summary>Capture the chosen look and timing on the lighting loop. The lane receives an immutable
    /// renderer, not the live mutable settings or device dictionary. Draw directly at the real LED count
    /// (including unsynchronised zones) so a sparse preview gradient never gets averaged into a pale mix.</summary>
    // Independent fan/cooler/motherboard controllers must not all pick the middle hue of
    // the same rainbow. Assign a stable three-colour phase layout from advertised controllers,
    // never from a guessed count of physical fans on an electrically mirrored header.
    internal static IReadOnlyDictionary<int, double> RainbowControllerOffsets(IReadOnlyList<RgbDevice> devices, RgbSettings rgb)
    {
        var eligible = devices.Where(d =>
        {
            var setting = rgb.FindDevice(d.Key);
            if (setting is { Enabled: false } or { Own: true }) return false;
            var zone = setting is { Zone.Length: > 0 } ? setting.Zone : d.Zone;
            if (zone is not ("fans" or "cooler" or "board")) return false;
            var look = LookOf(rgb, zone);
            return (look.CustomPattern ?? look.Effect.Pattern) == RgbPattern.Rainbow && look.Brightness > 0;
        }).OrderBy(d => d.Key, StringComparer.Ordinal).ThenBy(d => d.Index).ToArray();
        var offsets = new Dictionary<int, double>();
        if (eligible.Length < 2) return offsets;
        int bands = Math.Min(3, eligible.Length);
        for (int i = 0; i < eligible.Length; i++)
            offsets[eligible[i].Index] = (i % bands - (bands - 1) / 2.0) * 0.16;
        return offsets;
    }

    private Func<double, Rgb[]?>? PrepareFrame(RgbDevice device, RgbSettings rgb, double t, double music, double temp, double rainbowHueOffset)
    {
        if (_identify.ContainsKey(device.Index)) return _ => IdentifyOnly(device);
        var setting = rgb.FindDevice(device.Key);
        if (setting is { Enabled: false }) return null;
        var look = setting is { Own: true } ? LookOf(rgb, setting.Look)
            : LookOf(rgb, setting is { Zone.Length: > 0 } ? setting.Zone : device.Zone);
        var pattern = look.CustomPattern ?? look.Effect.Pattern;
        var oneColour = setting is { OneColour: true };
        var level = pattern == RgbPattern.Music ? music : temp;
        var ahead = Math.Clamp(_client.CostMs(device.Index), 0, 800) / 1000.0;
        var transition = rgb.Transition;
        var transitionActive = _transStart != 0;
        var visibility = TransitionVisible();
        return late =>
        {
            var advance = ahead + late;
            // Large latency estimates must not put a slow DIMM on an unrelated hue of the
            // rainbow while the nearby fan is showing its opposite. Still compensate short delays.
            if (pattern == RgbPattern.Rainbow)
                advance = Math.Min(advance, 0.035 / (0.12 * Math.Clamp(look.Speed, 0.1, 5) * look.Effect.Speed));
            var frame = RgbEngine.DeviceFrame(look, device, oneColour, t + advance, level, rainbowHueOffset);
            return transitionActive ? RgbTransitions.Apply(frame, transition, visibility) : frame;
        };
    }

    private void CloseRivals()
    {
        try
        {
            foreach (var (rival, processes, services) in RgbRivals.Scan())
                if (RgbRivals.CanClose(rival)) RgbRivals.Close(rival, processes, services);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or System.IO.IOException) { Log.Write($"rgb rivals: {ex.GetType().Name}"); }
    }

    /// <summary>After connecting: every header whose size can be set is set to the size the person typed, or to its maximum, so the whole fan chain or strip lights.</summary>
    private void QueueHeaderSizes(RgbSettings rgb)
    {
        _jobs.Enqueue(client =>
        {
            if (client.ApplySizes((device, zone) => rgb.FindDevice(device.Key) is { Enabled: false } ? null : rgb.ZoneSizes.TryGetValue(SizeKey(device, zone), out var typed) ? typed : zone.Max) == 0) return;
            _driving = false;
            if (!rgb.Enabled) _blackLeft = 3;
        });
    }

    /// <summary>The key a header size is remembered under.</summary>
    public static string SizeKey(RgbDevice device, RgbZoneInfo zone) => device.Key + "|" + zone.Name;

    /// <summary>Starts the hidden lighting server when it has been fetched, then connects. <paramref name="silent"/> leaves the link state alone (the lights are off in Shabpa).</summary>
    private void Connect(RgbSettings rgb, bool silent, bool managed)
    {
        if (Environment.TickCount64 < _nextConnect) return;
        if (!silent) SetLink(RgbLink.Connecting);
        var local = rgb.Host.Length == 0 || rgb.Host is "127.0.0.1" or "localhost";
        var port = Math.Clamp(rgb.Port, 1, 65535);
        if (local && OpenRgbHost.Installed && !OpenRgbHost.IsListening(port) && OpenRgbHost.Blocked() != "")
        {
            _nextConnect = Environment.TickCount64 + 15000;      // nothing to try until the person fixes it; looks again every while
            if (!silent) SetLink(RgbLink.NeedsRuntime);
            return;
        }
        if (local && OpenRgbHost.Installed && OpenRgbHost.Start(port)) { _nextConnect = Environment.TickCount64 + 6000; return; }
        var ok = _client.Connect(rgb.Host.Length > 0 ? rgb.Host : "127.0.0.1", port);
        _nextConnect = Environment.TickCount64 + (ok ? 0 : 4000);
        if (ok)
        {
            if (managed) QueueHeaderSizes(rgb);
            _connectedAt = Environment.TickCount64;
            _nextReload = _connectedAt + 5000;
            _connectedHost = rgb.Host; _connectedPort = port;
            _driving = false;
            if (silent && managed) { _blackLeft = 3; _nextOffReassert = _connectedAt + 30_000; }
        }
        if (silent) return;
        if (!ok) SetLink(RgbLink.NoServer, _client.LastError);
        else SetLink(_client.Devices.Count == 0 ? RgbLink.NoDevices : RgbLink.Sending);
    }

    /// <summary>How the page's settings become the look of one zone.</summary>
    public static RgbLook LookOf(RgbSettings rgb, string zone) => LookOf(rgb, rgb.For(zone));

    /// <summary>How one setting (a zone's, or a device's own) becomes a look.</summary>
    public static RgbLook LookOf(RgbSettings rgb, RgbZoneSetting s)
    {
        var speed = Math.Pow(2, (Math.Clamp(s.Speed, 1, 10) - 5) / 2.5);
        var colour = Rgb.Parse(s.Color, new Rgb(255, 45, 85));
        var brightness = Math.Clamp(s.Brightness, 0, 100) / 100.0;
        if (s.Effect.StartsWith("custom:", StringComparison.Ordinal) && rgb.Custom.FirstOrDefault(c => c.Id == s.Effect[7..]) is { } custom)
        {
            var palette = custom.Colors.Select(h => Rgb.Parse(h, colour)).ToArray();
            var pattern = Enum.TryParse<RgbPattern>(custom.Pattern, out var p) ? p : RgbPattern.Wave;
            return new RgbLook(RgbEffects.Basic[0], colour, brightness, speed, palette.Length > 0 ? palette : [colour], pattern, s.Reverse, s.Starry);
        }
        return new RgbLook(RgbEffects.Find(s.Effect), colour, brightness, speed, null, null, s.Reverse, s.Starry);
    }

    private static bool Needs(RgbSettings rgb, RgbPattern pattern) =>
        RgbZones.All.Any(z => LookOf(rgb, z.Key) is { } look && (look.CustomPattern ?? look.Effect.Pattern) == pattern)
        || rgb.Devices.Any(d => d.Own && d.Enabled && LookOf(rgb, d.Look) is { } own && (own.CustomPattern ?? own.Effect.Pattern) == pattern);

    private volatile bool _disposed;
    private string _connectedHost = "";
    private int _connectedPort;

    private async Task Loop(CancellationToken token)
    {
        var started = Environment.TickCount64;
        var failed = false;
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(33));
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            {
                var rgb = _settings().Rgb;
                var managed = WantsHardware;
                var enabled = rgb.Enabled && _hardwareAllowed();
                var preview = Volatile.Read(ref _previewUsers) > 0;
                if (!managed && !preview && !_driving && _blackLeft <= 0 && !TransitionRunning) break;
                var t = (Environment.TickCount64 - started) / 1000.0;
                if (_client.Connected && (_connectedHost != rgb.Host || _connectedPort != Math.Clamp(rgb.Port, 1, 65535)))
                {
                    _client.Close(); _nextConnect = 0;
                }

                // A saved OFF state does not render effects, poll audio or rewrite every LED
                // 30–50 times per second. Only discovery, a finite blackout and sparse keepalive.
                var rendering = enabled || preview || _driving || TransitionRunning;
                double music = 0, temp = 0;
                if (rendering && Needs(rgb, RgbPattern.Music))
                {
                    var peak = AudioPeak.Read() ?? 0;
                    _smoothedMusic = Math.Max(peak, _smoothedMusic * 0.88);
                    music = _smoothedMusic;
                }
                if (rendering && Needs(rgb, RgbPattern.Temperature))
                    temp = _cpuTemp() is { } c ? Math.Clamp((c - 35) / 55.0, 0, 1) : Math.Clamp(_cpuLoad() / 100.0, 0, 1);

                _client.Smooth = rgb.Smooth;
                _client.RichColours = rgb.RichColours;
                timer.Period = !rendering ? TimeSpan.FromMilliseconds(_blackLeft > 0 ? 100 : 500)
                    : IsStill(rgb) && _identify.IsEmpty && !TransitionRunning ? TimeSpan.FromMilliseconds(250)
                    : TimeSpan.FromMilliseconds(rgb.Smooth ? 20 : 40);
                if (preview)
                {
                    var frames = new Dictionary<string, Rgb[]>();
                    foreach (var zone in RgbZones.All)
                    {
                        var look = LookOf(rgb, zone.Key);
                        var pattern = look.CustomPattern ?? look.Effect.Pattern;
                        var level = pattern == RgbPattern.Music ? music : temp;
                        // Preview schematic: three fan rings and two independent memory sticks.
                        var groups = pattern == RgbPattern.Rainbow ? zone.Key switch { "fans" => 3, "ram" => 2, _ => 1 } : 1;
                        frames[zone.Key] = groups == 1 || zone.Leds % groups != 0
                            ? RgbEngine.Frame(look, zone.Leds, t, level)
                            : Enumerable.Range(0, groups).SelectMany(_ => RgbEngine.Frame(look, zone.Leds / groups, t, level)).ToArray();
                    }
                    lock (_gate)
                    {
                        _frames.Clear();
                        foreach (var (k, v) in frames) _frames[k] = v;
                    }
                    FrameReady?.Invoke();
                }

                if (enabled != _wasEnabled)
                {
                    if (rgb.Transition != "none" && (enabled ? _client.Connected : _driving)) PlayTransition(enabled);
                    _wasEnabled = enabled;
                }
                if (enabled && rgb.KeepRivalsClosed && Environment.TickCount64 >= _nextRivalCheck)
                {
                    _nextRivalCheck = Environment.TickCount64 + 30000;
                    _ = Task.Run(CloseRivals);
                }

                for (var j = 0; j < 4 && _jobs.TryDequeue(out var job); j++)
                    if (_client.Connected) { try { job(_client); } catch (Exception ex) when (ex is System.IO.IOException or InvalidOperationException) { Log.Write($"rgb job: {ex.GetType().Name}"); } }
                if (_suspended) continue;

                if (!enabled)
                {
                    SetLink(RgbLink.Off);
                    if (_client.Connected && _driving && TransitionRunning)
                    {
                        var hueOffsets = RainbowControllerOffsets(_client.Devices, rgb);
                        _client.UpdatePrepared(d => PrepareFrame(d, rgb, t, music, temp, hueOffsets.GetValueOrDefault(d.Index)), force: true, wait: false);
                        continue;
                    }
                    if (_driving) { _driving = false; _transStart = 0; _blackLeft = 3; }
                    if (!_client.Connected)
                    {
                        // Managed OFF must start/reconnect the same helper as ON, including at boot.
                        // Merely previewing an unconfigured installation must not set its LEDs black.
                        if (managed || (preview && _hardwareAllowed())) Connect(rgb, silent: true, managed);
                        else _blackLeft = 0;
                        continue;
                    }
                    MaybeReload(rgb, managed);
                    if (!_client.Connected) continue;
                    // A replug can replace a device at the same index. Reassert OFF at a very
                    // sparse interval even when its advertised identity/count didn't change.
                    if (managed && _blackLeft <= 0 && _identify.IsEmpty && Environment.TickCount64 >= _nextOffReassert)
                    {
                        _blackLeft = 1;
                        _nextOffReassert = Environment.TickCount64 + 30_000;
                    }
                    if (_client.Devices.Count > 0 && _blackLeft > 0 && _identify.IsEmpty)
                    {
                        if (_client.Update(Dark, force: true, blackout: true)) _blackLeft--;
                        else _nextConnect = Environment.TickCount64 + 2000;
                    }
                    else if (preview && !_identify.IsEmpty) _client.Update(IdentifyOnly);
                    if (!managed && !preview) _blackLeft = 0;
                    continue;
                }
                if (!_client.Connected)
                {
                    Connect(rgb, silent: false, managed: true);
                    continue;
                }
                MaybeReload(rgb, managed: true);
                if (!_client.Connected) continue;
                if (_client.Devices.Count == 0) { SetLink(RgbLink.NoDevices); continue; }
                // Apply the saved look once after startup/reconnect even when a game is already open.
                if (rgb.PauseInGame && _driving && _blackLeft == 0 && _gameRunning?.Invoke() == true) { SetLink(RgbLink.Sending); continue; }
                _blackLeft = 0;
                if (!_startupPlayed)
                {
                    _startupPlayed = true;
                    if (rgb.StartupEffect && rgb.Transition != "none") PlayTransition(true);   // the lights come on with the chosen effect
                }
                _driving = true;
                var offsets = RainbowControllerOffsets(_client.Devices, rgb);
                if (!_client.UpdatePrepared(device => PrepareFrame(device, rgb, t, music, temp, offsets.GetValueOrDefault(device.Index)), wait: false))
                {
                    SetLink(RgbLink.NoServer, _client.LastError);
                    _nextConnect = Environment.TickCount64 + 2000;
                }
                else SetLink(RgbLink.Sending);
            }
        }
        catch (OperationCanceledException) { /* stopped */ }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            failed = true;
            Log.Write($"rgb loop: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            lock (_gate)
            {
                _cts?.Dispose();
                _cts = null;
            }
            if (!WantsHardware) { SetLink(RgbLink.Off); if (_previewUsers <= 0) { _client.Close(); OpenRgbHost.Stop(); } }   // unconfigured or hidden tab: stop its helper, if one was started
            // The lights were switched on again (or the page opened) in the instant the loop was deciding to stop: that request found the loop still "running" and did nothing, and the
            // lights stayed dark until the next click. A loop that died of an error starts again after a moment.
            if (!_disposed && (WantsHardware || _previewUsers > 0)) _ = Task.Delay(failed ? 2000 : 0).ContinueWith(_ => EnsureRunning(), TaskScheduler.Default);
        }
    }

    /// <summary>Puts every light out (used when the person turns lighting off, and when Shabpa quits with lighting on... it leaves them as they were).</summary>
    public void BlackOut()
    {
        _blackLeft = 3;                                         // explicit OFF also works after a failed or delayed connection
        EnsureRunning();
    }

    public void Dispose()
    {
        try
        {
            Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPowerMode;
            Microsoft.Win32.SystemEvents.SessionEnding -= OnSessionEnding;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or PlatformNotSupportedException) { }
        _disposed = true;
        lock (_gate) { _cts?.Cancel(); }
        _client.Dispose();
        OpenRgbHost.Stop();
    }
}
