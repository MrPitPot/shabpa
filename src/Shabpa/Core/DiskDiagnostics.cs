using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Parsers.Kernel;
using Microsoft.Diagnostics.Tracing.Session;

namespace Shabpa.Core;

public static class DiskDiagnostics
{
    private static readonly object ActiveGate = new();
    private static CancellationTokenSource? _active;
    private static Task<DiskWriteResult>? _activeTask;

    /// <summary>Bound a foreground kernel trace even if the operator forgets to stop it.</summary>
    public const int LiveLimitMinutes = 15;

    internal static void RequestStop()
    {
        lock (ActiveGate) { _active?.Cancel(); }
    }

    internal static void WaitForStop()
    {
        Task? task;
        lock (ActiveGate) { task = _activeTask; }
        if (task is not null) try { task.Wait(1200); } catch { }
    }

    public static async Task<DiskWriteResult> WatchAsync(CancellationToken ct, Action<DiskWriteResult>? onSample = null)
    {
        CancellationTokenSource linked;
        Task<DiskWriteResult> task;
        lock (ActiveGate)
        {
            var denied = DiskWriteResult.CheckStart(Elevation.IsElevated, _active is not null);
            if (denied is not null) return denied;
            ct.ThrowIfCancellationRequested();
            linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            _active = linked;
            task = _activeTask = Task.Run(() => Capture(linked.Token, onSample), CancellationToken.None);
        }
        try { return await task.ConfigureAwait(false); }
        finally
        {
            lock (ActiveGate)
            {
                _active = null;
                _activeTask = null;
                linked.Dispose();
            }
        }
    }

    private const int MaxIdentities = 2048;

    private static (string Name, long Start)? ProcessIdentity(Process process)
    {
        try { return (process.ProcessName, process.StartTime.ToUniversalTime().Ticks); }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException) { return null; }
    }

    private static Dictionary<int, long> InitialProcesses()
    {
        var result = new Dictionary<int, long>();
        Process[] processes;
        try { processes = Process.GetProcesses(); } catch { return result; }
        foreach (Process p in processes)
        {
            using (p)
            {
                if (result.Count < MaxIdentities && ProcessIdentity(p) is { } identity)
                    result[p.Id] = identity.Start;
            }
        }
        return result;
    }

    private static (string Name, long Start)? ProcessIdentity(int pid)
    {
        try { using var process = Process.GetProcessById(pid); return ProcessIdentity(process); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception or NotSupportedException) { return null; }
    }

    private static async Task<DiskWriteResult> Capture(CancellationToken ct, Action<DiskWriteResult>? onSample)
    {
        var meter = new DiskWriteMeter();
        // One baseline enumeration at start, then resolve only the displayed rows (at most 20 per sample).
        var identities = InitialProcesses();
        string? problem = null;
        long lost = 0;
        TraceEventSession? session = null;
        Task? stream = null;
        int stopping = 0;
        var clock = new Stopwatch();
        TimeSpan previousSample = TimeSpan.Zero;
        void Fail(string reason) => Interlocked.CompareExchange(ref problem, reason, null);

        string? Name(int pid)
        {
            if (pid == 4) return "System";
            if (pid <= 0) return null;
            var actual = ProcessIdentity(pid);
            if (!actual.HasValue)
            {
                if (identities.ContainsKey(pid)) identities[pid] = -1;
                return null;
            }
            var identity = actual.Value;
            if (identities.TryGetValue(pid, out long start))
            {
                if (start == identity.Start) return identity.Name;
                // A PID has been reused; cumulative bytes may represent multiple processes.
                identities[pid] = -1;
                return null;
            }
            // A new process is named only after its identity is observed again.
            if (identities.Count < MaxIdentities) identities[pid] = identity.Start;
            return null;
        }

        try
        {
            ct.ThrowIfCancellationRequested();
            session = new TraceEventSession("Shabpa-DiskDiagnostics") { StopOnDispose = true };
            // DiskFileIO supplies the kernel file-key-to-name mapping used by DiskIOTraceData.FileName.
            session.EnableKernelProvider(KernelTraceEventParser.Keywords.DiskIO |
                KernelTraceEventParser.Keywords.DiskIOInit | KernelTraceEventParser.Keywords.DiskFileIO);
            ct.ThrowIfCancellationRequested();
            ETWTraceEventSource source = session.Source;
            source.Kernel.DiskIOWrite += (DiskIOTraceData d) =>
            {
                string? path = null;
                // An unmapped file key is common (cache/system/raw writes). Keep byte accounting even if path lookup fails.
                try { path = d.FileName; } catch { }
                meter.Record(d.DiskNumber, d.ProcessID, d.TransferSize, path);
            };
            clock.Start();
            stream = Task.Run(() =>
            {
                try { source.Process(); }
                catch { if (Volatile.Read(ref stopping) == 0) Fail("trace-failed"); }
            });

            while (!ct.IsCancellationRequested && clock.Elapsed < TimeSpan.FromMinutes(LiveLimitMinutes))
            {
                Task tick = Task.Delay(TimeSpan.FromSeconds(1), ct);
                if (await Task.WhenAny(tick, stream).ConfigureAwait(false) == stream)
                {
                    if (!ct.IsCancellationRequested) Fail("trace-stopped");
                    break;
                }
                await tick.ConfigureAwait(false);
                if (ct.IsCancellationRequested) break;
                lost = session.EventsLost;
                var sampleTime = clock.Elapsed;
                var result = meter.TakeInterval(Name, lost, Volatile.Read(ref problem), (sampleTime - previousSample).TotalSeconds);
                previousSample = sampleTime;
                onSample?.Invoke(result);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch { Fail("trace-unavailable"); }
        finally
        {
            Interlocked.Exchange(ref stopping, 1);
            if (session is not null)
            {
                try { lost = session.EventsLost; } catch { Fail("trace-quality-unavailable"); }
                await Task.Run(() =>
                {
                    try { session.Dispose(); }
                    catch { Fail("trace-stop-failed"); }
                }).ConfigureAwait(false);
            }
            if (stream is not null)
            {
                try { await stream.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false); }
                catch { Fail("trace-stop-failed"); }
            }
        }
        // Keep cumulative results after a user stop; rate and file names apply only to an active window.
        return meter.Snapshot(Name, lost, problem);
    }
}
