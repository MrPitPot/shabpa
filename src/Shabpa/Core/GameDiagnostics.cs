using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Shabpa.Core;

public static partial class GameDiagnostics
{
    private sealed record CpuCounter(string Name, long Start, double Ms);

    internal static GameObservation Observe(TelemetrySample sample, long now)
    {
        bool fresh = TelemetryValidity.Fresh(sample.SampledAt, now);
        return new GameObservation(sample.Time, fresh && sample.InGame, sample.Game, sample.FpsProcess, sample.FrameMs, sample.Low1Fps, (fresh && sample.CpuLoadAvailable) ? TelemetryValidity.Range(sample.CpuLoad, 0.0, 100.0) : ((double?)null), fresh ? TelemetryValidity.Range(sample.GpuLoad, 0.0, 100.0) : ((double?)null), (fresh && double.IsFinite(sample.RamTotalGb) && sample.RamTotalGb > 0.0) ? TelemetryValidity.Range(sample.RamPercent, 0.0, 100.0) : ((double?)null), fresh ? TelemetryValidity.Range(sample.VramPercent, 0.0, 100.0) : ((double?)null));
    }

    public static async Task<GameDiagnosticResult> Capture(Telemetry telemetry, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        List<GameObservation> samples = new List<GameObservation>();
        object gate = new object();
        List<NearbyResources> resources = new List<NearbyResources>();
        CancellationTokenSource done = CancellationTokenSource.CreateLinkedTokenSource(token);
        try
        {
            telemetry.Updated += Add;
            telemetry.Acquire();
            Task worker = Task.Run(() => SampleResources(resources, done.Token), CancellationToken.None);
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(60L), token).ConfigureAwait(continueOnCapturedContext: false);
            }
            finally
            {
                telemetry.Updated -= Add;
                telemetry.Release();
                done.Cancel();
                try
                {
                    await worker.ConfigureAwait(continueOnCapturedContext: false);
                }
                catch (OperationCanceledException)
                {
                }
            }
            lock (gate)
            {
                return Analyze(samples.ToArray(), resources);
            }
        }
        finally
        {
            if (done != null)
            {
                ((IDisposable)done).Dispose();
            }
        }
        void Add(TelemetrySample sample)
        {
            GameObservation observation = Observe(sample, Environment.TickCount64);
            lock (gate)
            {
                if (samples.Count < 120)
                {
                    samples.Add(observation);
                }
            }
        }
    }

    private static Dictionary<int, CpuCounter> Cpu(CancellationToken token)
    {
        Dictionary<int, CpuCounter> data = new Dictionary<int, CpuCounter>();
        Process[] all = Process.GetProcesses();
        try
        {
            foreach (Process p in all.Take(512))
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    data[p.Id] = new CpuCounter(p.ProcessName, p.StartTime.ToUniversalTime().Ticks, p.TotalProcessorTime.TotalMilliseconds);
                }
                catch (Exception ex) when (ex is InvalidOperationException || ex is Win32Exception || ex is NotSupportedException)
                {
                }
            }
            return data;
        }
        finally
        {
            Process[] array = all;
            for (int i = 0; i < array.Length; i++)
            {
                array[i].Dispose();
            }
        }
    }

    private static async Task SampleResources(List<NearbyResources> result, CancellationToken ct)
    {
        PerformanceCounter? disk = null;
        try
        {
            try
            {
                disk = new PerformanceCounter("PhysicalDisk", "Disk Bytes/sec", "_Total");
                disk.NextValue();
            }
            catch
            {
                disk?.Dispose();
                disk = null;
            }
            Dictionary<int, CpuCounter> prev = Cpu(ct);
            long since = Stopwatch.GetTimestamp();
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(5L), ct).ConfigureAwait(continueOnCapturedContext: false);
                DateTime time = DateTime.Now;
                double? mb = null;
                try
                {
                    if (disk != null)
                    {
                        float v = disk.NextValue();
                        if (float.IsFinite(v) && v >= 0f)
                        {
                            mb = (double)v / 1048576.0;
                        }
                    }
                }
                catch
                {
                    disk?.Dispose();
                    disk = null;
                }
                Dictionary<int, CpuCounter> current = Cpu(ct);
                long next = Stopwatch.GetTimestamp();
                double wall = Stopwatch.GetElapsedTime(since, next).TotalMilliseconds;
                var top = (from p in current
                    where prev.TryGetValue(p.Key, out var previous) && previous.Start == p.Value.Start && p.Value.Ms >= previous.Ms
                    select (Name: p.Value.Name, Load: (p.Value.Ms - prev[p.Key].Ms) * 100.0 / Math.Max(1.0, wall) / (double)Math.Max(1, Environment.ProcessorCount)) into p
                    orderby p.Load descending
                    select p).FirstOrDefault();
                result.Add(new NearbyResources(time, mb, top.Item1, (top.Item1 == null) ? ((double?)null) : new double?(Math.Clamp(top.Item2, 0.0, 100.0))));
                since = next;
                prev = current;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch
        {
        }
        finally
        {
            disk?.Dispose();
        }
    }
}
