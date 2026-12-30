using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Shabpa.Core;

/// <summary>A game Shabpa recognised: the program, a readable name, and when the program started.</summary>
public readonly record struct GameIdentity(int Pid, DateTime Started);

public sealed record GameInfo(int Pid, string Process, string Name, DateTime Start)
{
    public GameIdentity Identity => new(Pid, Start);
    public DateTime DetectedAt { get; init; } = Start;
    // Include launch/loading time while the watcher was available, not unobserved hours before Shabpa started.
    public DateTime SessionStart { get; init; } = Start;
}

public enum GamePresence { Alive, Unknown, Missing, Exited }

/// <summary>One primary game at a time, pinned by process creation time as well as PID. Another foreground
/// game cannot replace a live primary; it becomes eligible after the primary really exits.</summary>
public sealed class GameLifetime
{
    private int _missing;
    private DateTime? _availableSince;
    public GameLifetime(DateTime? availableSince = null) => _availableSince = availableSince;
    public GameInfo? Current { get; private set; }
    public bool AwaitingExit { get; private set; }

    public bool Update(GameInfo? foreground, GameIdentity? foregroundIdentity, GamePresence presence, DateTime now)
    {
        if (Current is { })
        {
            // A failed inspection or a single process-list miss is not evidence of game exit.
            _missing = presence == GamePresence.Missing ? _missing + 1 : 0;
            AwaitingExit = presence is GamePresence.Missing or GamePresence.Unknown;
            if (presence == GamePresence.Exited || _missing >= 2)
            {
                Current = null;
                _availableSince = now;
                _missing = 0;
                AwaitingExit = false;
            }
        }
        if (Current is null && foreground is { } candidate && candidate.Identity == foregroundIdentity)
        {
            var earliest = _availableSince ?? now;
            var localStart = candidate.Start.ToLocalTime();
            // A second game promoted after the first exits cannot overlap the previous session.
            var started = localStart < earliest ? earliest : localStart;
            Current = candidate with { DetectedAt = now, SessionStart = started > now ? now : started };
            AwaitingExit = false;
        }
        return !AwaitingExit && Current is { } current && current.Identity == foregroundIdentity;
    }
}

/// <summary>Version-resource identity hints from the actual executable, used only to exclude known non-games.</summary>
public sealed record GameExecutableMetadata(string? ProductName, string? FileDescription, string? CompanyName, string? OriginalFilename);

/// <summary>The decision rules for "is this a game", kept apart from Windows so they can be tested.</summary>
public static class GameRules
{
    /// <summary>Folders games live in. A program running from one of these is a game, in any window mode.</summary>
    private static readonly string[] GameFolders =
    [
        @"\steamapps\common\", @"\epic games\", @"\riot games\", @"\ubisoft game launcher\games\", @"\ubisoft\ubisoft game launcher\games\",
        @"\ea games\", @"\electronic arts\", @"\gog galaxy\games\", @"\gog games\", @"\battle.net\", @"\rockstar games\", @"\xboxgames\", @"\games\",
        @"\origin games\", @"\amazon games\library\", @"\my games\",
    ];

    /// <summary>Programs that go full screen or use the graphics card without being games.</summary>
    private static readonly HashSet<string> NotGames = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "shabpa", "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "iexplore", "vlc", "mpc-hc", "mpc-hc64", "mpc-be", "mpc-be64", "potplayer", "potplayermini64",
        "wmplayer", "spotify", "code", "devenv", "claude", "codex", "codex-app", "codex-app-server", "chatgpt", "openai.chatgpt", "notepad", "notepad++", "systemsettings", "telegram", "discord", "obs64", "obs32", "obs", "photoshop", "premiere pro", "afterfx", "blender", "resolve", "teams",
        "slack", "zoom", "searchhost", "shellexperiencehost", "applicationframehost", "taskmgr", "mstsc", "anydesk", "teamviewer", "dwm", "lockapp", "steamwebhelper", "epicwebhelper",
        // Download clients can use accelerated rendering without being games. Exact executable names only.
        "abdownloadmanager",
        "riotclientux", "riotclientservices", "steam", "epicgameslauncher", "battle.net", "origin", "eadesktop", "ubisoftconnect", "galaxyclient", "rockstar", "launcher",
        "fortnitelauncher", "fortniteclient-win64-shipping_eac", "fortniteclient-win64-shipping_be", "easyanticheat", "easyanticheat_eos",
        "vgc", "vgtray", "gamelaunchhelper", "gamingservices", "gamebar", "gamebarftserver", "xboxgamebar",
        // Fullscreen capture overlays and shell windows may be in front while the game keeps the GPU busy.
        "snippingtool", "screensketch", "screenclippinghost", "screenclip", "capturepicker", "snipandsketch",
        "startmenuexperiencehost", "textinputhost", "searchapp", "searchui", "sihost", "ctfmon", "runtimebroker",
        "backgroundtaskhost", "taskhost", "taskhostw", "taskhostex", "dllhost", "rundll32", "conhost", "openconsole",
        "windowsterminal", "widgets", "widgetservice", "securityhealthhost", "securityhealthsystray", "securityhealthservice",
        "systemsettingsbroker", "useroobebroker", "logonui", "winlogon", "csrss", "smss", "wininit", "services",
        "lsass", "svchost", "system", "registry", "idle", "system idle process", "fontdrvhost", "audiodg", "msmpeng",
        "werfault", "wermgr", "sppsvc", "cmd", "powershell", "pwsh", "msedgewebview2", "phoneexperiencehost",
        "calculatorapp", "calc", "mspaint", "paint", "microsoft.photos", "windowscamera", "camera",
        "winword", "excel", "powerpnt", "onenote", "outlook", "olk", "gamingapp", "xboxapp", "winstore.app",
    };

    // Only specific packages are blocked. Xbox/Store games also live in WindowsApps.
    private static readonly string[] WindowsUtilityPackages =
    [
        "Microsoft.ScreenSketch", "Microsoft.Windows.SnippingTool", "Microsoft.Windows.Photos", "Microsoft.WindowsCamera",
        "Microsoft.WindowsCalculator", "Microsoft.WindowsNotepad", "Microsoft.Paint", "Microsoft.MSPaint",
        "Microsoft.WindowsTerminal", "Microsoft.WindowsStore", "Microsoft.StorePurchaseApp", "Microsoft.YourPhone",
        "Microsoft.XboxGamingOverlay", "Microsoft.XboxGameOverlay", "Microsoft.GamingApp", "Microsoft.XboxApp",
        "Microsoft.Windows.StartMenuExperienceHost", "Microsoft.Windows.ShellExperienceHost",
        "MicrosoftWindows.Client.CBS", "MicrosoftWindows.Client.Core", "MicrosoftWindows.Client.WebExperience",
    ];

    private static readonly HashSet<string> MicrosoftUtilityLabels = new(StringComparer.Ordinal)
    {
        "snippingtool", "screensketch", "snipsketch", "screencapturepicker", "screenclippinghost",
        "windowsshellexperiencehost", "shellexperiencehost", "startmenuexperiencehost", "shellinfrastructurehost",
        "windowsinputexperience", "windowstextinputapplication", "microsoftwindowssearch", "microsoftwindowsnotepad",
        "windowscalculator", "microsoftcalculator", "windowsterminal", "windowssecurity", "xboxgamebar",
    };

    public static bool IsNotAGame(string process)
    {
        var name = RuleEngine.NormalizeProcess(process);
        return name.Length == 0 || NotGames.Contains(name);
    }

    private static string Label(string? value) =>
        new string((value ?? "").Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    private static string WindowsPath(string? value)
    {
        var path = (value ?? "").Trim().Trim('"').Replace('/', '\\');
        // QueryFullProcessImageName normally supplies an absolute Win32 path; also accept its long-path prefix.
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) path = path[4..];
        if (path.StartsWith(@"\??\", StringComparison.Ordinal)) path = path[4..];
        return path.TrimEnd('\\');
    }

    /// <summary>Exclude real system-directory executables and known OS utilities without blocking arbitrary
    /// Microsoft-published games or all WindowsApps packages. Version strings are exclusion hints, never trust grants.</summary>
    public static bool IsWindowsSystemProgram(string? path, string? windowsRoot, GameExecutableMetadata? metadata)
    {
        var executable = WindowsPath(path);
        var windows = WindowsPath(windowsRoot);
        if (windows.Length > 0 && executable.StartsWith(windows + @"\", StringComparison.OrdinalIgnoreCase))
            return true;

        var segments = executable.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i + 2 < segments.Length; i++)
            if (segments[i].Equals("WindowsApps", StringComparison.OrdinalIgnoreCase) &&
                WindowsUtilityPackages.Any(package => segments[i + 1].Equals(package, StringComparison.OrdinalIgnoreCase) ||
                    segments[i + 1].StartsWith(package + "_", StringComparison.OrdinalIgnoreCase)))
                return true;

        if (metadata is null) return false;
        var product = Label(metadata.ProductName);
        var description = Label(metadata.FileDescription);
        // This exact Windows product identity was being displayed as the game's title in reports.
        if (product is "microsoftwindowsoperatingsystem" or "windowsoperatingsystem" ||
            description is "microsoftwindowsoperatingsystem" or "windowsoperatingsystem")
            return true;
        // Microsoft is a game publisher too; require a particular OS utility label/original filename.
        var company = Label(metadata.CompanyName);
        if (company is not ("microsoftcorporation" or "microsoft")) return false;
        return MicrosoftUtilityLabels.Contains(product) || MicrosoftUtilityLabels.Contains(description) ||
            (!string.IsNullOrWhiteSpace(metadata.OriginalFilename) && IsNotAGame(metadata.OriginalFilename));
    }

    public static bool IsGamePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        var lower = path.Replace('/', '\\').ToLowerInvariant();
        return GameFolders.Any(lower.Contains);
    }

    /// <param name="notificationState">Windows' "is a full-screen app up" answer: 2 = full screen, 3 = exclusive Direct3D.</param>
    /// <param name="coversScreen">The foreground window fills its whole monitor (borderless or full screen).</param>
    /// <param name="usesGraphics">The program has loaded a game graphics library (Direct3D 9/11/12, Vulkan, OpenGL).</param>
    public static bool Decide(int notificationState, double gpuLoad, bool coversScreen, bool usesGraphics, string? path, string process, IEnumerable<string> userGames,
        GameExecutableMetadata? metadata = null, string? windowsRoot = null)
    {
        process = RuleEngine.NormalizeProcess(process);
        if (process.Length == 0 || process.Equals("shabpa", StringComparison.OrdinalIgnoreCase)) return false;
        var listed = userGames.Any(g => string.Equals(RuleEngine.NormalizeProcess(g), process, StringComparison.OrdinalIgnoreCase));
        if (listed) return true;
        if (IsNotAGame(process) || IsWindowsSystemProgram(path, windowsRoot, metadata)) return false;
        if (notificationState == 3) return true;
        if (notificationState == 2 && gpuLoad >= 35) return true;
        // a program from a game folder with a window on top and the graphics card working
        if (IsGamePath(path) && usesGraphics && gpuLoad >= 5) return true;
        // a borderless game: fills the screen, uses a game graphics library and keeps the card busy
        return coversScreen && usesGraphics && gpuLoad >= 15;
    }

    /// <summary>"3:07:12" or "12:05".</summary>
    public static string Elapsed(TimeSpan span)
    {
        if (span < TimeSpan.Zero) span = TimeSpan.Zero;
        return span.TotalHours >= 1 ? $"{(int)span.TotalHours}:{span.Minutes:00}:{span.Seconds:00}" : $"{span.Minutes:00}:{span.Seconds:00}";
    }
}

/// <summary>Watches the foreground program and tells whether it is a game. Slow facts (the program's file, its graphics
/// libraries, a readable name) are looked up once per program, not every second.</summary>
public sealed class GameWatcher
{
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public Rect Monitor, Work; public uint Flags; }

    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetProcessTimes(IntPtr process, out long creation, out long exit, out long kernel, out long user);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder name, ref uint length);

    private sealed record Facts(int Pid, string Process, string? Path, bool UsesGraphics, string Name, DateTime Start,
        GameExecutableMetadata? Metadata);

    private static readonly string WindowsRoot = Environment.GetFolderPath(Environment.SpecialFolder.Windows);


    private Facts? _facts;
    private readonly GameLifetime _lifetime = new(DateTime.Now);

    /// <summary>The primary recognised game, foreground or not. Ends only on process exit, not on focus changes.</summary>
    public GameInfo? Current => _lifetime.Current;
    public bool AwaitingExit => _lifetime.AwaitingExit;

    /// <returns>True only while the tracked game's own process is in front.</returns>
    public bool Update(int notificationState, double gpuLoad, IEnumerable<string> userGames)
    {
        var now = DateTime.Now;
        var presence = Current is { } known ? CheckPresence(known.Identity) : GamePresence.Unknown;
        try
        {
            var hwnd = Native.GetForegroundWindow();
            Native.GetWindowThreadProcessId(hwnd, out var pid);
            var front = IdentityOf((int)pid);
            // Existing game recognition survives fullscreen/windowed changes, idle screens and Alt+Tab.
            if (Current is { } current && front == current.Identity)
                return _lifetime.Update(null, front, GamePresence.Alive, now);

            // Only inspect a new candidate while there is no live primary (or it is exiting).
            // Do not repeatedly enumerate the browser/Codex modules when the player Alt+Tabs.
            GameInfo? candidate = null;
            if (front is { } identity && (Current is null || presence is GamePresence.Missing or GamePresence.Exited))
            {
                if (_facts is null || _facts.Pid != identity.Pid || _facts.Start != identity.Started)
                    _facts = Look(identity);
                if (_facts is { } facts && GameRules.Decide(notificationState, gpuLoad, Covers(hwnd), facts.UsesGraphics, facts.Path,
                    facts.Process, userGames, facts.Metadata, WindowsRoot))
                    candidate = new GameInfo(facts.Pid, facts.Process, facts.Name, facts.Start);
            }
            return _lifetime.Update(candidate, front, presence, now);
        }
        catch
        {
            // Inspection failure is not session termination.
            return _lifetime.Update(null, null, presence, now);
        }
    }

    private static GameIdentity? IdentityOf(int pid)
    {
        if (pid <= 0) return null;
        try
        {
            using var process = Process.GetProcessById(pid);
            if (process.HasExited) return null;
            return new(pid, process.StartTime.ToUniversalTime());
        }
        catch { return null; }
    }

    internal static bool IsForeground(GameIdentity identity)
    {
        try
        {
            Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out var pid);
            return identity.Pid == (int)pid && IdentityOf((int)pid) == identity;
        }
        catch { return false; }
    }

    private static GamePresence CheckPresence(GameIdentity identity)
    {
        try
        {
            using var process = Process.GetProcessById(identity.Pid);
            if (process.HasExited) return GamePresence.Exited;
            return process.StartTime.ToUniversalTime() == identity.Started
                ? GamePresence.Alive : GamePresence.Exited; // PID reuse is a different process.
        }
        catch (ArgumentException) { return GamePresence.Missing; }
        catch { return GamePresence.Unknown; } // access denied/transient failure: fail open only for the timer
    }

    private static bool Covers(IntPtr hwnd)
    {
        if (!GetWindowRect(hwnd, out var r)) return false;
        var monitor = MonitorFromWindow(hwnd, 2); // nearest
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info)) return false;
        return r.Left <= info.Monitor.Left + 2 && r.Top <= info.Monitor.Top + 2 && r.Right >= info.Monitor.Right - 2 && r.Bottom >= info.Monitor.Bottom - 2;
    }

    /// <summary>Read the executable path from a limited-access handle, tied to the same process creation time.
    /// Do not require module enumeration merely to recognise a Windows system executable.</summary>
    private static string? ExecutablePath(GameIdentity identity)
    {
        var handle = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, identity.Pid);
        if (handle == IntPtr.Zero) return null;
        try
        {
            if (!GetProcessTimes(handle, out var created, out _, out _, out _) ||
                DateTime.FromFileTimeUtc(created) != identity.Started) return null;
            var full = new StringBuilder(32768);
            uint length = (uint)full.Capacity;
            return QueryFullProcessImageName(handle, 0, full, ref length) ? full.ToString() : null;
        }
        catch { return null; }
        finally { Native.CloseHandle(handle); }
    }

    private static Facts? Look(GameIdentity identity)
    {
        try
        {
            using var p = Process.GetProcessById(identity.Pid);
            if (p.HasExited || p.StartTime.ToUniversalTime() != identity.Started) return null;
            var name = p.ProcessName.ToLowerInvariant();
            var path = ExecutablePath(identity);
            if (path is null)
                try { path = p.MainModule?.FileName; }
                catch { /* limited information can fail on a protected process */ }

            var graphics = false;
            var title = name;
            GameExecutableMetadata? metadata = null;
            if (path is not null)
            {
                try
                {
                    var info = FileVersionInfo.GetVersionInfo(path);
                    metadata = new(info.ProductName, info.FileDescription, info.CompanyName, info.OriginalFilename);
                    title = info.ProductName is { Length: > 1 } product && !product.Equals("Unreal Engine", StringComparison.OrdinalIgnoreCase) ? product
                        : info.FileDescription is { Length: > 1 } description ? description : name;
                }
                catch { /* version resources are optional */ }
            }
            // Known non-games and OS utilities need no expensive graphics-module inspection. Manual lists can still override them.
            if (!GameRules.IsNotAGame(name) && !GameRules.IsWindowsSystemProgram(path, WindowsRoot, metadata))
                try
                {
                    foreach (ProcessModule module in p.Modules)
                    {
                        var m = module.ModuleName.ToLowerInvariant();
                        if (m is "d3d9.dll" or "d3d11.dll" or "d3d12.dll" or "vulkan-1.dll" or "opengl32.dll") { graphics = true; break; }
                    }
                }
                catch { /* anti-cheat and elevated programs may refuse module access */ }
            if (p.HasExited || p.StartTime.ToUniversalTime() != identity.Started) return null;
            return new Facts(identity.Pid, name, path, graphics, title.Trim(), identity.Started, metadata);
        }
        catch
        {
            return null;
        }
    }
}
