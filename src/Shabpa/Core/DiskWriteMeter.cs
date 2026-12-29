using System;
using System.Collections.Generic;
using System.Linq;

namespace Shabpa.Core;

/// <summary>Bounded, in-memory counters for an explicitly started ETW capture.</summary>
public sealed class DiskWriteMeter
{
    private sealed class Counter
    {
        internal long Total;
        internal long Interval;
        internal string? LastPath;
    }

    private readonly Dictionary<(int Disk, int Pid), Counter> _data = new();
    private readonly object _gate = new();
    private const int MaxKeys = 1024;
    private long _total;
    private long _interval;

    public void Record(int disk, int pid, int bytes, string? filePath = null)
    {
        if (disk < 0 || bytes <= 0) return;
        pid = Math.Max(-1, pid);
        lock (_gate)
        {
            _total += bytes;
            _interval += bytes;
            if (!_data.TryGetValue((disk, pid), out var counter))
            {
                if (_data.Count >= MaxKeys) return; // Still included in total/unlisted.
                _data[(disk, pid)] = counter = new Counter();
            }
            counter.Total += bytes;
            counter.Interval += bytes;
            // Only the latest write's correlated ETW path, never an assumed process path.
            counter.LastPath = ValidPath(filePath) ? filePath : null;
        }
    }

    private static bool ValidPath(string? path) =>
        !string.IsNullOrWhiteSpace(path) && path.Length <= 2048 &&
        (path[0] == '\\' || (path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] == '\\')) &&
        !path.Any(char.IsControl);

    public DiskWriteResult Snapshot(Func<int, string?> name, long eventsLost, string? problem) =>
        Read(name, eventsLost, problem, null, false);

    /// <summary>Consume one non-overlapping sampling window; elapsedSeconds is monotonic wall time.</summary>
    public DiskWriteResult TakeInterval(Func<int, string?> name, long eventsLost, string? problem, double elapsedSeconds) =>
        Read(name, eventsLost, problem,
            double.IsFinite(elapsedSeconds) && elapsedSeconds >= .25 ? elapsedSeconds : null, true);

    private DiskWriteResult Read(Func<int, string?> name, long eventsLost, string? problem,
        double? seconds, bool consume)
    {
        (int Disk, int Pid, long Total, long Interval, string? LastPath)[] selected;
        long total;
        long interval;
        lock (_gate)
        {
            total = _total;
            interval = _interval;
            selected = _data.OrderByDescending(pair => consume ? pair.Value.Interval : pair.Value.Total)
                .ThenByDescending(pair => pair.Value.Total).ThenBy(pair => pair.Key.Disk).ThenBy(pair => pair.Key.Pid)
                .Take(20).Select(pair => (pair.Key.Disk, pair.Key.Pid, pair.Value.Total, pair.Value.Interval,
                    consume && pair.Value.Interval > 0 ? pair.Value.LastPath : null)).ToArray();
            if (consume)
            {
                _interval = 0;
                foreach (var value in _data.Values) { value.Interval = 0; value.LastPath = null; }
            }
        }
        // Name lookup can perform system calls: never hold the ETW ingestion lock during that work.
        double? Rate(long bytes) => seconds.HasValue ? bytes / seconds.Value : null;
        var rows = selected.Select(row => new DiskWriteRow(row.Disk, row.Pid, name(row.Pid), row.Total,
            Rate(row.Interval), row.LastPath)).ToArray();
        return new DiskWriteResult(rows, total, total - rows.Sum(r => r.Bytes), eventsLost, problem,
            Rate(interval), Rate(interval - selected.Sum(r => r.Interval)));
    }
}
