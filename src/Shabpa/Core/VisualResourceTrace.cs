using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace Shabpa.Core;

internal static class VisualResourceTrace
{
    private static readonly object Gate = new();
    private static string? _path;
    private static long _seq;
    private static long _lastTick;
    private static double _lastCpu;
    internal static bool Enabled => _path is not null;

    internal static void Enable(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            _path = Path.Combine(folder, "resource-routes.tsv");
            File.WriteAllText(_path, "seq\tutc\tphase\troute\trootPages\tnestedViews\tworkingSetMiB\tprivateCommitMiB\tmanagedHeapMiB\tgcCommitMiB\tcpuPct\tderivedVisualSets\n");
        }
        catch (Exception ex) { _path = null; Log.Diagnostic("resource trace: " + ex.GetType().Name); }
    }

    internal static void Sample(string phase, string route, int roots, int nested, int derivedVisualSets)
    {
        if (_path is not { } path) return;
        try
        {
            using var p = Process.GetCurrentProcess();
            var tick = Environment.TickCount64;
            var total = p.TotalProcessorTime.TotalMilliseconds;
            var cpu = _seq == 0 || tick <= _lastTick ? 0 : (total - _lastCpu) * 100 / (tick - _lastTick) / Environment.ProcessorCount;
            _lastTick = tick; _lastCpu = total;
            const double MiB = 1048576d;
            var info = GC.GetGCMemoryInfo(); // no collection requested
            var line = string.Join('\t', (++_seq).ToString(CultureInfo.InvariantCulture), DateTime.UtcNow.ToString("O"), phase, route,
                roots.ToString(CultureInfo.InvariantCulture), nested.ToString(CultureInfo.InvariantCulture),
                (p.WorkingSet64 / MiB).ToString("F2", CultureInfo.InvariantCulture),
                (p.PrivateMemorySize64 / MiB).ToString("F2", CultureInfo.InvariantCulture),
                (GC.GetTotalMemory(false) / MiB).ToString("F2", CultureInfo.InvariantCulture),
                (info.TotalCommittedBytes / MiB).ToString("F2", CultureInfo.InvariantCulture),
                Math.Max(0, cpu).ToString("F3", CultureInfo.InvariantCulture),
                derivedVisualSets.ToString(CultureInfo.InvariantCulture)) + Environment.NewLine;
            _ = Task.Run(() => { try { lock (Gate) File.AppendAllText(path, line); } catch (Exception) { } });
        }
        catch (Exception ex) { Log.Diagnostic("resource sample: " + ex.GetType().Name); }
    }
}
