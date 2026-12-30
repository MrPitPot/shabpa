using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Shabpa.Core;

public sealed class UsageApp
{
    public string Title { get; set; } = "";
    public long Down { get; set; }
    public long Up { get; set; }
    public long Total => Down + Up;
}

public sealed class UsageDay
{
    public DateOnly Date { get; set; }
    // Kept in the existing array schema so older readers can still read the history.
    public string ResetId { get; set; } = "";
    public Dictionary<string, UsageApp> Apps { get; set; } = [];
    /// <summary>Bytes received per hour of the day (all apps).</summary>
    public long[] HourDown { get; set; } = new long[24];
    public long[] HourUp { get; set; } = new long[24];

    public long Down => Apps.Values.Sum(a => a.Down);
    public long Up => Apps.Values.Sum(a => a.Up);
}

public sealed record UsageRow(string Key, string Title, long Down, long Up)
{
    public long Total => Down + Up;
}

/// <summary>Per-application internet use, kept day by day (and hour by hour for totals) so it can be
/// looked at over any range. Fed with the running totals the traffic meter already keeps.</summary>
public sealed class UsageHistory
{
    /// <summary>Days kept on disk.</summary>
    public const int KeepDays = 400;
    /// <summary>Apps that moved less than this in a finished day are folded into "other" when saving.</summary>
    private const long TinyBytes = 64 * 1024;

    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly object _gate = new();
    private readonly Dictionary<DateOnly, UsageDay> _days = [];
    private readonly Dictionary<string, (long down, long up)> _seen = [];
    private DateOnly _seenDate;
    private string _resetId = "";

    public int Days
    {
        get { lock (_gate) return _days.Count; }
    }

    /// <summary>Adds what each app transferred since the previous call. <paramref name="apps"/> carries
    /// the running per-day totals of the traffic meter, which restart at midnight.</summary>
    public void Update(DateTime now, IEnumerable<AppTraffic> apps)
    {
        var today = DateOnly.FromDateTime(now);
        lock (_gate)
        {
            if (today != _seenDate)
            {
                if (_days.TryGetValue(today, out var reopened)) _days[today] = CopyDay(reopened);
                _seen.Clear();
                _seenDate = today;
            }
            if (!_days.TryGetValue(today, out var day))
                _days[today] = day = new UsageDay { Date = today, ResetId = _resetId };

            foreach (var app in apps)
            {
                _seen.TryGetValue(app.Key, out var last);
                // A smaller total than last time means the meter restarted: everything it has now is new.
                var down = app.DownBytes >= last.down ? app.DownBytes - last.down : app.DownBytes;
                var up = app.UpBytes >= last.up ? app.UpBytes - last.up : app.UpBytes;
                _seen[app.Key] = (app.DownBytes, app.UpBytes);
                if (down == 0 && up == 0) continue;

                if (!day.Apps.TryGetValue(app.Key, out var entry)) day.Apps[app.Key] = entry = new UsageApp();
                if (app.Title.Length > 0) entry.Title = app.Title;
                entry.Down += down;
                entry.Up += up;
                day.HourDown[now.Hour] += down;
                day.HourUp[now.Hour] += up;
            }
        }
    }

    /// <summary>Apps ranked by use over [from, to], inclusive.</summary>
    public List<UsageRow> Range(DateOnly from, DateOnly to)
    {
        lock (_gate)
        {
            var rows = new Dictionary<string, (string title, long down, long up)>();
            foreach (var (date, day) in _days)
            {
                if (date < from || date > to) continue;
                foreach (var (key, app) in day.Apps)
                {
                    rows.TryGetValue(key, out var r);
                    rows[key] = (app.Title.Length > 0 ? app.Title : r.title, r.down + app.Down, r.up + app.Up);
                }
            }
            return rows.Select(r => new UsageRow(r.Key, r.Value.title.Length > 0 ? r.Value.title : r.Key, r.Value.down, r.Value.up))
                .OrderByDescending(r => r.Total).ToList();
        }
    }

    /// <summary>One value per calendar day in [from, to] (zero for days with no data).</summary>
    public List<(DateOnly date, long down, long up)> Daily(DateOnly from, DateOnly to, string? appKey = null)
    {
        lock (_gate)
        {
            var result = new List<(DateOnly, long, long)>();
            for (var d = from; d <= to; d = d.AddDays(1))
            {
                if (!_days.TryGetValue(d, out var day)) { result.Add((d, 0, 0)); continue; }
                if (appKey is null) result.Add((d, day.Down, day.Up));
                else if (day.Apps.TryGetValue(appKey, out var app)) result.Add((d, app.Down, app.Up));
                else result.Add((d, 0, 0));
            }
            return result;
        }
    }

    /// <summary>Per-hour totals for one day.</summary>
    public (long[] down, long[] up) Hourly(DateOnly date)
    {
        lock (_gate)
        {
            return _days.TryGetValue(date, out var day) ? ([.. day.HourDown], [.. day.HourUp]) : (new long[24], new long[24]);
        }
    }

    public (long down, long up) Total(DateOnly from, DateOnly to)
    {
        lock (_gate)
        {
            long down = 0, up = 0;
            foreach (var (date, day) in _days)
            {
                if (date < from || date > to) continue;
                down += day.Down;
                up += day.Up;
            }
            return (down, up);
        }
    }

    public DateOnly? FirstDay
    {
        get { lock (_gate) return _days.Count == 0 ? null : _days.Keys.Min(); }
    }

    /// <summary>Restores day totals and their exact history baseline from one committed source.
    /// State.NetUsage may be from a different save, including before a clear: borrow paths only,
    /// never import its byte counters. This also avoids attributing a previous session to the current hour.</summary>
    public NetUsage ResumeMeter(DateTime now, NetUsage? previous)
    {
        var date = DateOnly.FromDateTime(now);
        var result = new NetUsage { Date = date };
        lock (_gate)
        {
            _seen.Clear();
            _seenDate = date;
            if (!_days.TryGetValue(date, out var day)) return result;
            foreach (var (key, app) in day.Apps)
            {
                var path = previous?.Date == date && previous.Apps.TryGetValue(key, out var old) ? old.Path : "";
                result.Apps[key] = new NetUsageEntry { Title = app.Title, Path = path, Down = app.Down, Up = app.Up };
                _seen[key] = (app.Down, app.Up);
            }
        }
        return result;
    }

    private void ClearCore()
    {
        lock (_gate)
        {
            _days.Clear();
            _seen.Clear();
            _seenDate = default;
        }
    }

    public void Clear()
    {
        lock (_writeGate)
        {
            Interlocked.Increment(ref _requested);
            ClearCore();
        }
    }

    /// <summary>Commit a new reset generation before clearing data. An older main/backup/checkpoint
    /// cannot be loaded after this marker commits, even after a crash between the subsequent writes.</summary>
    public bool ClearPersisted(string file)
    {
        lock (_writeGate)
        {
            var id = Guid.NewGuid().ToString("N");
            try { Store.AtomicFile(file + ".reset", System.Text.Encoding.UTF8.GetBytes(id)); }
            catch (Exception ex) { Log.Write($"usage clear failed: {ex.GetType().Name}"); return false; }
            Interlocked.Increment(ref _requested);
            _resetId = id;
            ClearCore();
            // Do not copy the pre-clear history to .bak. A failed cleanup does not undo the
            // committed marker: Load rejects every old-generation nonempty history.
            foreach (var candidate in new[] { file + ".bak", file })
                try { Store.AtomicFile(candidate, System.Text.Encoding.UTF8.GetBytes("[]")); }
                catch (Exception ex) { Log.Write($"usage clear cleanup: {ex.GetType().Name}"); }
            return true;
        }
    }

    // ---- persistence ------------------------------------------------------------------------------

    // Only the active day mutates. A writer owns its copy and can share the
    // other days because Update detaches any day it reopens (including clock rollback).
    private static UsageDay CopyDay(UsageDay d) => new UsageDay
    {
        Date = d.Date, ResetId = d.ResetId, HourDown = [.. d.HourDown], HourUp = [.. d.HourUp],
        Apps = d.Apps.ToDictionary(p => p.Key, p => new UsageApp
            { Title = p.Value.Title, Down = p.Value.Down, Up = p.Value.Up })
    };

    private long _requested;
    // Serialize detached values outside the live-data lock. A delayed periodic writer
    // must never replace the final exit snapshot.
    public void Save(string file, bool background = false)
    {
        var request = Interlocked.Increment(ref _requested);
        void Write()
        {
            try
            {
                if (request != Volatile.Read(ref _requested)) return;
                List<UsageDay> snapshot;
                lock (_gate)
                {
                    var cutoff = DateOnly.FromDateTime(DateTime.Now).AddDays(-KeepDays);
                    foreach (var old in _days.Keys.Where(d => d < cutoff).ToList()) _days.Remove(old);
                    snapshot = _days.Values.Select(d => d.Date == _seenDate ? CopyDay(d) : d).ToList();
                }
                if (request != Volatile.Read(ref _requested)) return;
                var json = JsonSerializer.Serialize(snapshot.OrderBy(d => d.Date).Select(Compact).ToList(), Json);
                lock (_writeGate)
                {
                    if (request != Volatile.Read(ref _requested)) return;
                    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                    if (File.Exists(file))
                    {
                        try
                        {
                            var old = File.ReadAllBytes(file);
                            if (JsonSerializer.Deserialize<List<UsageDay>>(old,Json) is { } valid && ValidGeneration(valid))
                                Store.AtomicFile(file + ".bak",old);
                        }
                        catch { /* retain older good backup */ }
                    }
                    Store.AtomicFile(file, System.Text.Encoding.UTF8.GetBytes(json));
                }
            }
            catch (Exception ex)
            {
                Log.Write($"usage save failed: {ex.Message}");
            }
        }
        if (background) _ = Task.Run(Write);
        else Write();
    }

    private readonly object _writeGate = new();

    /// <summary>Small apps of a finished day are merged into "other"; today's data is kept as is.</summary>
    private static UsageDay Compact(UsageDay day)
    {
        if (day.Date >= DateOnly.FromDateTime(DateTime.Now)) return day;
        var copy = new UsageDay { Date = day.Date, ResetId = day.ResetId, HourDown = day.HourDown, HourUp = day.HourUp };
        var other = new UsageApp { Title = L.T("سایر", "Other") };
        foreach (var (key, app) in day.Apps)
        {
            if (key != TrafficMeter.Other && app.Total >= TinyBytes)
            {
                copy.Apps[key] = app;
            }
            else
            {
                other.Down += app.Down;
                other.Up += app.Up;
            }
        }
        if (other.Total > 0) copy.Apps[TrafficMeter.Other] = other;
        return copy;
    }

    private bool ValidGeneration(List<UsageDay> days) => days.All(d => d?.Apps is not null
        && string.Equals(d.ResetId ?? "", _resetId, StringComparison.Ordinal));

    public void Load(string file)
    {
        // Kept outside profile recovery snapshots deliberately: restoring a checkpoint must
        // not undo an explicit local deletion. Absent marker = legacy JSON array.
        if (File.Exists(file + ".reset"))
        {
            try
            {
                var marker = File.ReadAllText(file + ".reset");
                _resetId = Guid.TryParseExact(marker, "N", out _) ? marker : "!invalid";
            }
            catch { _resetId = "!invalid"; }
            if (_resetId == "!invalid") Log.Write("usage reset marker invalid; refusing older generations");
        }
        foreach (var candidate in new[] { file,file+".bak" })
        {
            try
            {
                if (!File.Exists(candidate)) continue;
                var days = JsonSerializer.Deserialize<List<UsageDay>>(File.ReadAllText(candidate),Json);
                if (days is null || !ValidGeneration(days)) continue;
                lock (_gate)
                {
                    foreach (var day in days)
                    {
                        if (day.HourDown?.Length != 24) day.HourDown = new long[24];
                        if (day.HourUp?.Length != 24) day.HourUp = new long[24];
                        _days[day.Date] = day;
                    }
                }
                return;
            }
            catch (Exception ex) { Log.Write($"usage load failed: {ex.GetType().Name}"); }
        }
    }

    /// <summary>Plausible month and a half of data for --demo runs and screenshots.</summary>
    public void FillDemo(DateTime now)
    {
        var random = new Random(11);
        (string key, string title, double gb)[] apps =
        [
            ("steam", "Steam Client", 6.5), ("chrome", "Google Chrome", 2.1), ("discord", "Discord", 0.7), ("onedrive", "Microsoft OneDrive", 0.9),
            ("spotify", "Spotify", 0.45), ("telegram", "Telegram Desktop", 0.3), ("svchost", "Host Process for Windows Services", 0.25),
            ("cs2", "Counter-Strike 2", 0.15),
        ];
        lock (_gate)
        {
            _days.Clear();
            for (var i = 0; i < 45; i++)
            {
                var date = DateOnly.FromDateTime(now).AddDays(-i);
                var day = new UsageDay { Date = date };
                foreach (var (key, title, gb) in apps)
                {
                    var wobble = 0.15 + 1.5 * random.NextDouble();
                    var total = (long)(gb * wobble * (1 << 30) / 3);
                    day.Apps[key] = new UsageApp { Title = title, Down = (long)(total * 0.9), Up = (long)(total * 0.1) };
                }
                double down = day.Down, up = day.Up;
                var weights = new double[24];
                for (var h = 0; h < 24; h++) weights[h] = h >= 18 ? 3.0 : h >= 8 ? 1.5 : 0.2;
                var sum = weights.Sum();
                for (var h = 0; h < 24; h++)
                {
                    day.HourDown[h] = (long)(down * weights[h] / sum);
                    day.HourUp[h] = (long)(up * weights[h] / sum);
                }
                _days[date] = day;
            }
        }
    }
}
