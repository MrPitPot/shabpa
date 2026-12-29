using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace Shabpa.Core;

/// <summary>A local breadcrumb for runs that end without a goodbye (a crash, a stack overflow, the process killed from the Task
/// Manager). While the app runs there is a small <c>running.flag</c> in the data folder (version, process id, start time and,
/// refreshed every ten seconds, the page that was open and when). A normal exit deletes it. If the next start finds it, the log
/// gets one line saying the previous run ended unexpectedly and where it was last seen. Nothing leaves the PC and nothing is
/// collected beyond those few fields.</summary>
public static class RunMarker
{
    public const string FileName = "running.flag";
    public static readonly TimeSpan HeartbeatEvery = TimeSpan.FromSeconds(10);

    public sealed class Mark
    {
        public string Version { get; set; } = "";
        public int Pid { get; set; }
        public DateTime Started { get; set; }
        public DateTime Heartbeat { get; set; }
        public string Page { get; set; } = "";
        /// <summary>The last navigation step (a page opened from the side menu, a tab chosen) and when it happened.</summary>
        public string Action { get; set; } = "";
        public DateTime ActionAt { get; set; }
        /// <summary>Longest visual-tree chain and number of visuals after the last page switch (0 when not measured).</summary>
        public int TreeDepth { get; set; }
        public int Visuals { get; set; }
        /// <summary>How many page or tab switches this run has made.</summary>
        public int Switches { get; set; }
        /// <summary>Why the run ended when it was neither the normal exit nor a crash: <see cref="ExitSession"/> (Windows was shutting
        /// down or the person logged off) or <see cref="ExitInstaller"/> (the installer stopped a copy that did not quit in time). Empty while running.</summary>
        public string Exit { get; set; } = "";
    }

    public const string ExitSession = "windows-session";
    public const string ExitInstaller = "installer";

    private static DateTime _exitAt;
    internal static TimeSpan VetoGrace { get; set; } = TimeSpan.FromSeconds(30);

    private static string? _path;
    private static Mark _mark = new();
    private static Func<string> _page = () => "";
    private static Timer? _timer;
    // This gate protects only in-memory breadcrumbs. DiskGate is never acquired by
    // ordinary navigation/heartbeat requests or by the watchdog's LastStep reader.
    private static readonly object Gate = new();
    private static readonly object DiskGate = new();
    private static long _generation, _revision;
    private static bool _writing;
    internal static Action? BeforeDiskWrite; // deterministic blocked-storage regression test

    /// <summary>The log line for a flag left behind by an earlier run, or null when that run is still alive (a second copy was
    /// started) or the flag cannot be read.</summary>
    public static string? Describe(Mark previous, Func<int, bool> processAlive)
    {
        if (previous.Pid != 0 && previous.Pid != Environment.ProcessId && processAlive(previous.Pid)) return null;
        var last = previous.Heartbeat == default ? previous.Started : previous.Heartbeat;
        var page = previous.Page.Length > 0 ? previous.Page : "?";
        if (previous.Exit.Length > 0)
        {
            var why = previous.Exit switch
            {
                ExitSession => "Windows shutting down or the person logging off",
                ExitInstaller => "the installer, because it did not quit in time",
                _ => previous.Exit,
            };
            return $"previous run was ended by {why}: version {previous.Version}, started {previous.Started:yyyy-MM-dd HH:mm:ss}, last seen {last:yyyy-MM-dd HH:mm:ss} on page {page} (not a crash)";
        }
        return $"previous run ended unexpectedly: version {previous.Version}, started {previous.Started:yyyy-MM-dd HH:mm:ss}, "
               + $"last seen {last:yyyy-MM-dd HH:mm:ss} on page {page}{Navigation(previous)} (no clean exit; a crash, a freeze that was closed by force, or a power cut)";
    }

    private static string Navigation(Mark m) =>
        m.Action.Length == 0 ? "" : $", last step \"{m.Action}\" at {m.ActionAt:HH:mm:ss}, switch #{m.Switches}" + (m.TreeDepth > 0 ? $", visual tree {m.TreeDepth} deep with {m.Visuals} visuals" : "");

    /// <summary>Call once at the start of the primary instance. Reports a leftover flag, then writes a fresh one.</summary>
    public static string? Begin(string folder, string version, Func<string> page, bool startTimer = true)
    {
        string? report = null;
        var path = Path.Combine(folder, FileName);
        lock (DiskGate)
        {
            try
            {
                if (File.Exists(path) && JsonSerializer.Deserialize<Mark>(File.ReadAllText(path)) is { } old)
                    report = Describe(old, Alive);
            }
            catch { /* a flag that cannot be read says nothing */ }
            if (report is not null) Log.Critical(report);
            lock (Gate)
            {
                _timer?.Dispose(); _timer = null;
                _pending?.Dispose(); _pending = null;
                _generation++; _revision = 0; _writing = false;
                _path = path; _page = page;
                _mark = new Mark { Version = version, Pid = Environment.ProcessId, Started = DateTime.Now, Heartbeat = DateTime.Now };
                _lastWrite = Environment.TickCount64;
                if (startTimer)
                {
                    var generation = _generation;
                    _timer = new Timer(_ => BeatCore(generation, synchronous: false), null, HeartbeatEvery, HeartbeatEvery);
                }
            }
            WriteLatest();
        }
        return report;
    }

    /// <summary>Refreshes the flag explicitly. Production timer only enqueues a write.</summary>
    public static void Beat() => BeatCore(null, synchronous: true);

    private static void BeatCore(long? generation, bool synchronous)
    {
        lock (Gate)
        {
            if (_path is null || generation.HasValue && generation != _generation) return;
            try { _mark.Page = _page() ?? ""; } catch { }
            _mark.Heartbeat = DateTime.Now;
            if (_mark.Exit.Length > 0 && DateTime.Now - _exitAt > VetoGrace) _mark.Exit = "";
            _revision++;
            if (!synchronous) QueueWriteLocked();
        }
        if (synchronous) WriteLatest();
    }

    public static readonly TimeSpan NoteEvery = TimeSpan.FromMilliseconds(250);
    private static long _lastWrite;
    private static Timer? _pending;

    /// <summary>Navigation updates memory immediately. One coalesced worker writes the latest breadcrumb;
    /// a blocked disk cannot hold Gate or pile up worker tasks.</summary>
    public static void Note(string action)
    {
        lock (Gate)
        {
            if (_path is null) return;
            _mark.Action = action;
            _mark.ActionAt = DateTime.Now;
            _mark.Switches++;
            _revision++;
            QueueWriteLocked();
        }
    }

    private static void QueueWriteLocked()
    {
        if (_writing || _path is null) return;
        _writing = true;
        var generation = _generation;
        var delay = Math.Max(0, (long)NoteEvery.TotalMilliseconds - (Environment.TickCount64 - _lastWrite));
        _pending?.Dispose();
        _pending = new Timer(_ => Drain(generation), null, TimeSpan.FromMilliseconds(delay), Timeout.InfiniteTimeSpan);
    }

    private static void Drain(long generation)
    {
        long revision = -1;
        lock (DiskGate)
        {
            lock (Gate)
            {
                if (generation != _generation || _path is null) return;
                revision = _revision;
            }
            WriteLatest();
        }
        lock (Gate)
        {
            if (generation != _generation || _path is null) return;
            _lastWrite = Environment.TickCount64;
            _writing = false;
            if (_revision != revision) QueueWriteLocked();
        }
    }

    /// <summary>The last navigation step and how long ago it happened, for the stall evidence line ("" when nothing was noted).</summary>
    public static string LastStep()
    {
        lock (Gate)
        {
            if (_mark.Action.Length == 0) return "";
            return $"{_mark.Action} {(int)(DateTime.Now - _mark.ActionAt).TotalSeconds} s ago";
        }
    }

    /// <summary>The size of the visual tree after the last switch (measured once the switch has settled).</summary>
    public static void NoteTree(int depth, int visuals)
    {
        lock (Gate)
        {
            if (_path is null) return;
            _mark.TreeDepth = depth;
            _mark.Visuals = visuals;
            _revision++;
            QueueWriteLocked();
        }
    }

    /// <summary>The run is being ended from outside in an orderly way (Windows shutting down, a logoff): the flag stays, with the reason, so
    /// the next start does not report a crash. Written at once; the process may be gone a moment later.</summary>
    public static void NoteExit(string reason)
    {
        lock (Gate)
        {
            if (_path is null) return;
            _mark.Exit = reason;
            _exitAt = DateTime.Now;
            _revision++;
        }
        // Terminal marker is intentionally synchronous; no normal UI refresh calls this.
        WriteLatest();
    }

    /// <summary>Remove this run's own marker only, after all in-flight writes. Delayed timers
    /// from this generation cannot recreate the marker after End.</summary>
    public static void End()
    {
        lock (DiskGate)
        {
            string? path;
            lock (Gate)
            {
                _timer?.Dispose(); _timer = null;
                _pending?.Dispose(); _pending = null;
                path = _path; _path = null; _generation++; _writing = false;
            }
            if (path is null) return;
            try
            {
                var mine = true;
                try
                {
                    if (File.Exists(path) && JsonSerializer.Deserialize<Mark>(File.ReadAllText(path)) is { } onDisk && onDisk.Pid != 0)
                        mine = onDisk.Pid == Environment.ProcessId;
                }
                catch { }
                if (mine) File.Delete(path);
            }
            catch { }
        }
    }

    private static void WriteLatest()
    {
        lock (DiskGate)
        {
            string? path, text;
            lock (Gate)
            {
                path = _path;
                if (path is null) return;
                text = JsonSerializer.Serialize(_mark);
            }
            try
            {
                BeforeDiskWrite?.Invoke();
                var temp = path + "." + Environment.ProcessId + ".tmp";
                File.WriteAllText(temp, text);
                File.Move(temp, path, overwrite: true);
            }
            catch { /* the breadcrumb must never disturb the app */ }
        }
    }

    private static bool Alive(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return !p.HasExited && p.ProcessName.StartsWith("Shabpa", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }
}

/// <summary>Writes what no handler would otherwise see: exceptions that end the process, and exceptions of tasks nobody awaited.
/// Type, message and stack only.</summary>
public static class CrashLog
{
    private static bool _hooked;
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> UnobservedSeen = new();

    public static void Install()
    {
        if (_hooked) return;
        _hooked = true;
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Log.Critical($"unhandled (process {(e.IsTerminating ? "is ending" : "continues")}): {Describe(e.ExceptionObject)}");
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            var text = Describe(e.Exception);
            var key = text.Length > 160 ? text[..160] : text;
            // the same failure over and over (a closed socket, say) filled the whole log: the first few are written, the rest only counted
            var seen = UnobservedSeen.AddOrUpdate(key, 1, (_, n) => n + 1);
            if (seen <= 3) Log.Write($"unobserved task exception: {text}");
            else if (seen is 10 or 100 or 1000) Log.Write($"unobserved task exception repeated {seen} times: {key}");
            e.SetObserved();
        };
    }

    public static string Describe(object? error) => error is Exception ex ? $"{ex.GetType().FullName}: {ex.Message}{Environment.NewLine}{ex.StackTrace}{(ex.InnerException is { } inner ? Environment.NewLine + "caused by " + Describe(inner) : "")}" : $"{error}";
}
