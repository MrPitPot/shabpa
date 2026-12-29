using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Shabpa.Core;

/// <summary>JSON persistence under %AppData%\Shabpa (override with SHABPA_DATA).</summary>
public sealed partial class Store
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly object _gate = new();
    private readonly string _file;
    private readonly string _recovery;

    public string Folder { get; }
    public AppState State { get; private set; } = new();
    /// <summary>True when <see cref="Load"/> found no data file: this is the first run on this PC (used by the guided tour).</summary>
    public bool FreshInstall { get; private set; }
    /// <summary>When true nothing is written to disk (demo / screenshot runs).</summary>
    public bool ReadOnly { get; set; }

    public Store(string? folder = null)
    {
        Folder = folder
                 ?? PrivateQa.DataFolder
                 ?? Environment.GetEnvironmentVariable("SHABPA_DATA")
                 ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Shabpa");
        _file = Path.Combine(Folder, "state.json");
        var custom = folder is not null || PrivateQa.DataFolder is not null || Environment.GetEnvironmentVariable("SHABPA_DATA") is not null;
        _recovery = Shabpa.Persistence.ProfileCheckpoint.RecoveryRoot(Folder, custom);
    }

    public void Load()
    {
        FreshInstall = !File.Exists(_file);
        var current = TryReadState(_file);
        if (current is not null) State = current;
        else if (!FreshInstall)
        {
            Log.Write("state load failed: invalid profile");
            PreserveBroken(_file);
        }
        // Never overwrite a good daily copy with a blank/corrupt profile.
        if (current is not null && Meaningful(current)) Backup();
        else
        {
            var choices = RecoveryCandidates();
            var identities = choices.Select(c => c.Identity).Distinct(StringComparer.Ordinal).ToList();
            // The one coherent legacy/current-user identity can be recovered when the
            // main profile is genuinely absent, invalid or blank. Never replace a
            // valid non-empty profile automatically.
            if (!ReadOnly && identities.Count == 1 && choices.Count > 0 &&
                (current is null || Identity(current) == choices[0].Identity || Identity(current) == "local"))
            {
                if (!RestoreProfile(choices[0])) RecoveryNeeded = true;
            }
            else if (choices.Count > 0) RecoveryNeeded = true;
        }
        (State.Settings ??= new Settings()).NormalizeRetiredUiSettings();
    }

    private void Backup()
    {
        if (ReadOnly || !File.Exists(_file)) return;
        try
        {
            var folder = Path.Combine(Folder, "backups");
            Directory.CreateDirectory(folder);
            var today = Path.Combine(folder, "state-" + DateTime.Now.ToString("yyyyMMdd",System.Globalization.CultureInfo.InvariantCulture) + ".json");
            if (!File.Exists(today)) File.Copy(_file, today);
            // Do not rotate away the only pre-downgrade data.
        }
        catch (Exception ex) { Log.Write($"state backup failed: {ex.Message}"); }
    }

    private void PreserveBroken(string file)
    {
        if (ReadOnly) return;
        try
        {
            if (!File.Exists(file + ".broken")) File.Copy(file, file + ".broken");
            else File.Copy(file, file + ".broken-" + Guid.NewGuid().ToString("N"));
        }
        catch { }
    }

    private void WriteAtomic(string text)
    {
        Directory.CreateDirectory(Folder);
        var tmp = _file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var bytes = System.Text.Encoding.UTF8.GetBytes(text);
                stream.Write(bytes); stream.Flush(true);
            }
            if (TryReadState(_file) is { } previous && Meaningful(previous)) File.Replace(tmp, _file, _file + ".bak");
            else File.Move(tmp, _file, true);
        }
        finally { if (File.Exists(tmp)) try { File.Delete(tmp); } catch { } }
    }

    private bool TryWrite()
    {
        try { WriteAtomic(JsonSerializer.Serialize(State, Json)); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        catch (Exception ex) { Log.Write($"state save failed: {ex.Message}"); return true; }
    }

    private int _retrying;

    // Saves made on the window's thread: the text is made there, the disk is touched by a worker. The text waits under its own small lock (never under _gate, which the worker holds while it
    // writes: the window would then wait for the disk after all). Every save gets a number, and an older text never overwrites a newer file.
    private readonly object _pendingGate = new();
    private string? _pendingJson;
    private long _seq, _writtenSeq;
    private int _writing;

    /// <summary>Waits for a write that was handed to the background (called when the app exits so the last change is on disk).</summary>
    public void Flush()
    {
        for (var i = 0; i < 100 && Volatile.Read(ref _writing) == 1; i++) Thread.Sleep(50);
        string? text;
        long seq;
        lock (_pendingGate) { text = _pendingJson; _pendingJson = null; seq = Interlocked.Read(ref _seq); }
        if (text is null) return;
        try
        {
            Directory.CreateDirectory(Folder);
            lock (_gate)
            {
                if (seq < _writtenSeq) return;
                WriteAtomic(text);
                _writtenSeq = seq;
            }
        }
        catch (Exception ex) { Log.Write($"state save failed: {ex.Message}"); }
    }

    private void StartWriter()
    {
        if (Interlocked.Exchange(ref _writing, 1) == 1) return;      // the running writer picks the newest text up
        _ = Task.Run(() =>
        {
            try
            {
                while (true)
                {
                    string? text;
                    long seq;
                    lock (_pendingGate) { text = _pendingJson; _pendingJson = null; seq = Interlocked.Read(ref _seq); }
                    if (text is null) break;
                    for (var attempt = 1; attempt <= 7; attempt++)
                    {
                        try
                        {
                            Directory.CreateDirectory(Folder);
                            lock (_gate)
                            {
                                if (seq < _writtenSeq) break;                       // a newer save has been written meanwhile
                                WriteAtomic(text);
                                _writtenSeq = seq;
                            }
                            break;
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            if (attempt == 7) Log.Write($"state save failed: {ex.Message}");
                            else Thread.Sleep(150 * attempt);
                        }
                        catch (Exception ex) { Log.Write($"state save failed: {ex.Message}"); break; }
                    }
                }
            }
            finally { Interlocked.Exchange(ref _writing, 0); }
            // a save that arrived after the last look and before the flag was cleared would wait for the next save: look once more
            bool more;
            lock (_pendingGate) more = _pendingJson is not null;
            if (more) StartWriter();
        });
    }

    // Isolate the WPF dispatcher from the persistence path for headless storage tests.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static bool IsOnUiThread() => System.Windows.Application.Current?.Dispatcher is { } ui && ui.CheckAccess();

    public void Save()
    {
        if (ReadOnly) return;
        // On the window's own thread the text is made here (a consistent copy of the state, a few milliseconds) but the disk is
        // touched in the background: a slow disk or a scanning antivirus used to freeze the window for seconds on every click.
        if (OperatingSystem.IsWindows() && IsOnUiThread())
        {
            string json;
            try { json = JsonSerializer.Serialize(State, Json); }
            catch (Exception ex) { Log.Write($"state save failed: {ex.Message}"); return; }      // the state changed under the serializer (another thread): the next save will do it
            lock (_pendingGate) { _pendingJson = json; Interlocked.Increment(ref _seq); }
            StartWriter();
            return;
        }
        lock (_gate)
        {
            var mine = Interlocked.Increment(ref _seq);
            if (TryWrite()) { _writtenSeq = mine; return; }
        }
        // Something else (an antivirus scan, a backup program, a second Shabpa) holds the file for a moment. The window must
        // not wait for it, so the writing is tried again in the background, a few times, then straight over the file.
        if (Interlocked.Exchange(ref _retrying, 1) == 1) return;
        _ = Task.Run(() =>
        {
            try
            {
                for (var attempt = 1; attempt <= 6; attempt++)
                {
                    Thread.Sleep(150 * attempt);
                    lock (_gate)
                    {
                        var mine = Interlocked.Increment(ref _seq);
                        if (TryWrite()) { _writtenSeq = mine; return; }
                    }
                }
                lock (_gate)
                {
                    if (TryWrite()) _writtenSeq = Interlocked.Increment(ref _seq);
                    else Log.Write("state save failed; preserving existing profile");
                }
            }
            finally
            {
                Interlocked.Exchange(ref _retrying, 0);
            }
        });
    }
}

public static class Log
{
    private static readonly object Gate = new();
    public static string? File { get; set; }

    // Non-critical UI diagnostics only. Crash/exit callers retain the synchronous path.
    private static readonly System.Threading.Channels.Channel<(string Path, string Line)> Pending =
        System.Threading.Channels.Channel.CreateBounded<(string, string)>(
            new System.Threading.Channels.BoundedChannelOptions(256)
            {
                SingleReader = true,
                FullMode = System.Threading.Channels.BoundedChannelFullMode.DropOldest
            });

    static Log()
    {
        _ = Task.Run(async () =>
        {
            await foreach (var item in Pending.Reader.ReadAllAsync()) Append(item.Path, item.Line);
        });
    }

    private static string Line(string message) =>
        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture) + $" {message}{Environment.NewLine}";

    internal static void Diagnostic(string message)
    {
        if (File is { } path) Pending.Writer.TryWrite((path, Line(message)));
    }

    public static void Write(string message)
    {
        if (OperatingSystem.IsWindows() && OnUiThread()) { Diagnostic(message); return; }
        Critical(message);
    }

    // Fatal errors and terminal paths deliberately bypass the best-effort UI queue.
    internal static void Critical(string message)
    {
        if (File is { } path) Append(path, Line(message));
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static bool OnUiThread() => System.Windows.Application.Current?.Dispatcher is { } ui && ui.CheckAccess();

    private static void Append(string path, string line)
    {
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var info = new FileInfo(path);
                if (info.Exists && info.Length > 512 * 1024) System.IO.File.Move(path, path + ".old", overwrite: true);
                System.IO.File.AppendAllText(path, line);
            }
            catch { /* logging must never throw */ }
        }
    }
}
