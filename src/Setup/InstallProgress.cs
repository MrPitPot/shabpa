using System;
using System.Collections.Generic;
using System.Linq;

namespace Shabpa.Setup;

// A weighted estimate of completed byte work and real milestones, not an ETA.
// Unknown-duration operations hold their current value.
public enum InstallStage
{
    ReadPackage, Extract, Verify, Index, CloseApp, RuntimeDownload, RuntimeVerify, RuntimeInstall,
    Checkpoint, Prepare, WriteFiles, Manifest, Uninstaller, Registry, Shortcuts, Autostart, Complete
}
public sealed record InstallUpdate(InstallStage Stage, double Fraction);
public sealed class InstallProgressPlan
{
    private static readonly (InstallStage Stage, int Weight)[] Weights =
    {
        (InstallStage.ReadPackage, 3), (InstallStage.Extract, 25), (InstallStage.Verify, 5),
        (InstallStage.Index, 6), (InstallStage.CloseApp, 2),
        (InstallStage.RuntimeDownload, 25), (InstallStage.RuntimeVerify, 2), (InstallStage.RuntimeInstall, 8),
        (InstallStage.Checkpoint, 3), (InstallStage.Prepare, 2), (InstallStage.WriteFiles, 32),
        (InstallStage.Manifest, 2), (InstallStage.Uninstaller, 6), (InstallStage.Registry, 2),
        (InstallStage.Shortcuts, 2), (InstallStage.Autostart, 1)
    };
    private readonly Dictionary<InstallStage, (double Start, double Weight)> _ranges = new();
    private readonly Action<InstallUpdate> _report;
    private InstallStage? _last;
    private double _value;
    private bool _autostartDone;
    public InstallProgressPlan(bool needsRuntime, Action<InstallUpdate> report)
    {
        _report = report;
        var active = Weights.Where(w => needsRuntime ||
            w.Stage is not (InstallStage.RuntimeDownload or InstallStage.RuntimeVerify or InstallStage.RuntimeInstall)).ToArray();
        var total = active.Sum(w => w.Weight);
        double start = 0;
        foreach (var w in active)
        {
            _ranges.Add(w.Stage, (start / total, (double)w.Weight / total));
            start += w.Weight;
        }
    }
    public void Report(InstallStage stage, double fraction = 0)
    {
        if (stage == InstallStage.Complete || !_ranges.TryGetValue(stage, out var range) ||
            double.IsNaN(fraction) || double.IsInfinity(fraction)) return;
        if (_last is { } previous && (int)stage < (int)previous) return;
        fraction = Math.Max(0, Math.Min(1, fraction));
        if (stage == InstallStage.Autostart && fraction == 1) _autostartDone = true;
        var value = Math.Max(_value, Math.Min(.999, range.Start + range.Weight * fraction));
        // Bound queued UI work; stage changes and stage completion are always reported.
        if (_last == stage && value - _value < .005 && fraction < 1) return;
        _last = stage;
        _value = value;
        _report(new InstallUpdate(stage, value));
    }
    public void Complete()
    {
        if (_last == InstallStage.Complete || !_autostartDone) return;
        _last = InstallStage.Complete;
        _value = 1;
        _report(new InstallUpdate(InstallStage.Complete, 1));
    }
}
