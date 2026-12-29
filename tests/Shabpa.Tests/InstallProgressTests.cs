using System.IO;
using Shabpa.Setup;

namespace Shabpa.Tests;

public class InstallProgressTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Weighted_pipeline_is_monotonic_bounded_and_completes_only_after_autostart(bool needsRuntime)
    {
        var updates = new List<InstallUpdate>();
        var plan = new InstallProgressPlan(needsRuntime, updates.Add);
        plan.Complete();
        Assert.Empty(updates);
        foreach (var stage in Enum.GetValues<InstallStage>())
        {
            if (stage == InstallStage.Autostart) break;
            if (!needsRuntime && stage is InstallStage.RuntimeDownload or InstallStage.RuntimeVerify or InstallStage.RuntimeInstall) continue;
            plan.Report(stage, 0);
            for (var i = 1; i <= 100; i++) plan.Report(stage, i / 100.0);
        }
        plan.Report(InstallStage.Autostart);
        plan.Complete();
        Assert.All(updates, u => Assert.InRange(u.Fraction, 0, .999));
        Assert.True(updates.Zip(updates.Skip(1)).All(p => p.First.Fraction <= p.Second.Fraction));
        Assert.Contains(updates, u => u.Stage == InstallStage.Extract && u.Fraction > .05 && u.Fraction < .20);
        Assert.Contains(updates, u => u.Stage == InstallStage.WriteFiles && u.Fraction > .65 && u.Fraction < .9);
        Assert.InRange(updates.Count, 20, 250);
        Assert.Equal(needsRuntime, updates.Any(u => u.Stage == InstallStage.RuntimeDownload));
        plan.Report(InstallStage.Autostart, 1);
        plan.Complete();
        plan.Complete();
        Assert.Single(updates, u => u.Fraction == 1);
        Assert.Equal(new InstallUpdate(InstallStage.Complete, 1), updates.Last());
    }

    [Fact]
    public void Retried_or_delayed_reports_never_move_backwards_or_finish_a_failed_run()
    {
        var updates = new List<InstallUpdate>();
        var plan = new InstallProgressPlan(false, updates.Add);
        plan.Report(InstallStage.WriteFiles, .75);
        var high = updates.Last();
        plan.Report(InstallStage.WriteFiles, .2);
        plan.Report(InstallStage.Extract, .4);
        plan.Report(InstallStage.WriteFiles, double.NaN);
        plan.Complete();
        Assert.Equal(high, updates.Last());
        Assert.Single(updates);
        Assert.True(updates.Last().Fraction < 1);
    }

    [Fact]
    public void Actual_package_reports_incremental_extraction_hash_and_index_for_one_large_file()
    {
        var data = new byte[4 * 1024 * 1024];
        new Random(3).NextBytes(data);
        var packed = Payload.Pack("3.20.33", new[] { new PayloadFile("large.dll", data) });
        var reports = new List<(InstallStage Stage, double Fraction)>();
        var decoded = Payload.Unpack(packed, (s, f) => reports.Add((s, f)));
        Assert.Equal(data, Assert.Single(decoded.files).Data);
        foreach (var stage in new[] { InstallStage.Extract, InstallStage.Verify, InstallStage.Index })
        {
            var points = reports.Where(r => r.Stage == stage).Select(r => r.Fraction).ToArray();
            Assert.Equal(0d, points.First());
            Assert.Equal(1d, points.Last());
            Assert.True(points.Count(p => p > 0 && p < 1) >= 8, stage.ToString());
            Assert.True(points.Zip(points.Skip(1)).All(p => p.First <= p.Second));
        }
        packed[10] ^= 0x80; // SHA-256 header, after magic + length.
        reports.Clear();
        Assert.Throws<InvalidDataException>(() => Payload.Unpack(packed, (s, f) => reports.Add((s, f))));
        Assert.DoesNotContain(reports, r => r.Stage == InstallStage.Index || r.Stage == InstallStage.Verify && r.Fraction == 1);
    }
}
