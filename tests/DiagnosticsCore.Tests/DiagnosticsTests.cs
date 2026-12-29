using Shabpa.Core;
using Xunit;

namespace Shabpa.Tests;

public sealed class DiagnosticsTests
{
    private static readonly DateTime Now = new(2026,1,1,10,0,0);
    private static GameObservation Sample(int i, double ms=10, string game="game", string fps="game", bool active=true, double low=0) =>
        new(Now.AddSeconds(i),active,game,fps,ms,low,0,null,40,50);
    [Fact] public void Empty_game_capture_does_not_invent_statistics() {
        var r=GameDiagnostics.Analyze([],[]);
        Assert.Null(r.Game); Assert.Null(r.MedianFrameMs); Assert.Empty(r.Windows); Assert.Empty(r.Slow);
    }
    [Theory] [InlineData(0)] [InlineData(-1)] [InlineData(double.NaN)] [InlineData(double.PositiveInfinity)]
    public void Invalid_frame_windows_are_not_data(double v) => Assert.False(GameDiagnostics.Valid(Sample(0,v)));
    [Fact] public void Background_or_other_process_is_not_game_data() {
        Assert.False(GameDiagnostics.Valid(Sample(0,active:false))); Assert.False(GameDiagnostics.Valid(Sample(0,fps:"another")));
    }
    [Fact] public void Insufficient_capture_does_not_report_pseudo_baseline() {
        var r=GameDiagnostics.Analyze([Sample(0),Sample(1)],[]);
        Assert.Null(r.MedianFrameMs); Assert.Empty(r.Slow); Assert.Equal(2,r.Windows.Count);
    }
    [Fact] public void Slow_windows_and_nearby_evidence_keep_valid_zero_and_missing() {
        var data=Enumerable.Range(0,9).Select(i=>Sample(i,i==8?60:10)).ToArray();
        var result=GameDiagnostics.Analyze(data,[new(Now.AddSeconds(8),0,"process",null)]);
        Assert.Equal(10,result.MedianFrameMs); var slow=Assert.Single(result.Slow);
        Assert.Equal(60,slow.Frame.FrameMs); Assert.Equal(0,slow.Frame.Cpu); Assert.Null(slow.Frame.Gpu);
        Assert.Equal(0,slow.Resources!.DiskMbPerSecond); Assert.Null(slow.Resources.TopProcessCpu);
    }
    [Fact] public void Distant_resource_evidence_is_not_attached() {
        var r=GameDiagnostics.Analyze(Enumerable.Range(0,9).Select(i=>Sample(i,i==8?60:10)).ToArray(),[new(Now,99,"unrelated",100)]);
        Assert.Null(Assert.Single(r.Slow).Resources);
    }
    [Fact] public void Disk_byte_counts_not_negative_and_keep_identity() {
        var m=new DiskWriteMeter();m.Record(0,44,1024);m.Record(0,44,10);m.Record(1,44,20);m.Record(-1,40,999);m.Record(0,44,-2);
        var r=m.Snapshot(_=>"actual",0,null); Assert.Equal(1054,r.Bytes);Assert.Equal(2,r.Rows.Count);Assert.Equal(0,r.UnlistedBytes);
    }
    [Fact] public void Disk_bounded_rows_reconcile_to_total() {
        var m=new DiskWriteMeter();for(int i=0;i<1100;i++)m.Record(1,i,100);
        var r=m.Snapshot(_=>null,9,"trace-unavailable");
        Assert.Equal(20,r.Rows.Count);Assert.Equal(110000,r.Bytes);Assert.Equal(r.Bytes-r.Rows.Sum(x=>x.Bytes),r.UnlistedBytes);
        Assert.Equal(9,r.EventsLost);Assert.All(r.Rows,x=>Assert.Null(x.Process));
    }
    [Fact] public void Live_disk_rates_use_nonoverlapping_actual_elapsed_windows_and_keep_totals()
    {
        var meter = new DiskWriteMeter();
        meter.Record(1, 44, 3000, @"C:\test\one.bin");
        var first = meter.TakeInterval(_ => "writer", 0, null, 1.5);
        Assert.Equal(2000, first.BytesPerSecond); Assert.Equal(3000, first.Bytes);
        Assert.Equal(2000, Assert.Single(first.Rows).BytesPerSecond);
        Assert.Equal(@"C:\test\one.bin", Assert.Single(first.Rows).LastPath);
        meter.Record(1, 44, 200, @"C:\test\two.bin");
        var second = meter.TakeInterval(_ => "writer", 0, null, 2);
        Assert.Equal(100, second.BytesPerSecond); Assert.Equal(3200, second.Bytes);
        Assert.Equal(@"C:\test\two.bin", Assert.Single(second.Rows).LastPath);
        var idle = meter.TakeInterval(_ => "writer", 0, null, 1);
        Assert.Equal(0, idle.BytesPerSecond); Assert.Equal(3200, idle.Bytes);
        Assert.Equal(0, Assert.Single(idle.Rows).BytesPerSecond); Assert.Null(Assert.Single(idle.Rows).LastPath);
        var stopped = meter.Snapshot(_ => "writer", 0, null);
        Assert.Null(stopped.BytesPerSecond); Assert.Null(Assert.Single(stopped.Rows).LastPath);
    }

    [Fact] public void Real_time_disk_rows_rank_recent_writes_and_reconcile_overflow()
    {
        var meter = new DiskWriteMeter();
        for (int i = 1; i <= 1100; i++) meter.Record(0, i, 200);
        meter.TakeInterval(_ => null, 0, null, 1);
        meter.Record(0, 991, 15_000);
        meter.Record(1, 9999, 20_000); // Beyond bounded tracked rows, still counted.
        var live = meter.TakeInterval(_ => null, 3, null, 2);
        Assert.Equal(991, live.Rows[0].Pid);
        Assert.Equal(7500, live.Rows[0].BytesPerSecond);
        Assert.Equal(17500, live.BytesPerSecond);
        Assert.Equal(10000, live.UnlistedBytesPerSecond);
        Assert.Equal(live.Bytes, live.Rows.Sum(r => r.Bytes) + live.UnlistedBytes);
        Assert.Equal(live.BytesPerSecond, live.Rows.Sum(r => r.BytesPerSecond) + live.UnlistedBytesPerSecond);
        Assert.Equal(3, live.EventsLost); Assert.Equal(20, live.Rows.Count);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("unknown")]
    [InlineData("relative\\file")]
    [InlineData("C:\\bad\nname")]
    public void Live_disk_does_not_replace_unknown_etw_path_with_stale_or_guessed_path(string? missing)
    {
        var meter = new DiskWriteMeter();
        meter.Record(0, 4, 20, @"\Device\HarddiskVolume1\first");
        meter.Record(0, 4, 10, missing);
        var result = meter.TakeInterval(_ => "System", 0, null, 1);
        Assert.Equal(30, result.Bytes); Assert.Null(Assert.Single(result.Rows).LastPath);
    }

    [Fact] public void Disk_diagnostics_start_requires_elevation_and_single_active_trace()
    {
        Assert.Equal("needs-admin", DiskWriteResult.CheckStart(false, false)!.Problem);
        Assert.Equal("capture-in-use", DiskWriteResult.CheckStart(true, true)!.Problem);
        Assert.Null(DiskWriteResult.CheckStart(true, false));
        var unavailable = DiskWriteResult.CheckStart(false, false)!;
        Assert.Empty(unavailable.Rows); Assert.Null(unavailable.BytesPerSecond);
    }

    [Fact] public void Disk_ui_sample_coalescer_has_only_one_pending_value_even_when_ui_is_busy()
    {
        var mailbox = new DiskWriteLatestSample();
        for (int i = 1; i <= 10000; i++) mailbox.Offer(new([], i, 0, 0, null));
        Assert.Equal(10000, mailbox.Take()!.Bytes);
        Assert.Null(mailbox.Take());
    }

    [Theory] [InlineData(0)] [InlineData(-1)] [InlineData(.01)] [InlineData(double.NaN)]
    public void Disk_invalid_or_too_short_interval_never_reports_a_fake_rate(double seconds)
    {
        var meter = new DiskWriteMeter(); meter.Record(0, 4, 1024);
        var sample = meter.TakeInterval(_ => "System", 2, "trace-failed", seconds);
        Assert.Null(sample.BytesPerSecond); Assert.Equal(1024, sample.Bytes);
        Assert.Null(Assert.Single(sample.Rows).BytesPerSecond);
        Assert.Equal(2, sample.EventsLost); Assert.Equal("trace-failed", sample.Problem);
    }
    [Theory] [InlineData("example.com",true)] [InlineData("https://example.com",false)] [InlineData("127.0.0.1",false)] [InlineData("-x.example.com",false)] [InlineData("example.com/path",false)] [InlineData("example.com.",true)]
    public void Network_accepts_only_dns_hostnames(string host,bool valid) => Assert.Equal(valid,ConnectionDiagnostics.Host(host)!=null);
    [Fact] public void Dns_response_must_match_transaction_and_be_response() {
        var q=ConnectionDiagnostics.Question("example.com",0x1234);
        Assert.Equal(0x12,q[0]); Assert.Equal(0x34,q[1]); Assert.Null(ConnectionDiagnostics.ResponseCode(q,0x1234));
        q[2]|=128;q[3]=3;Assert.Equal(3,ConnectionDiagnostics.ResponseCode(q,0x1234));Assert.Null(ConnectionDiagnostics.ResponseCode(q,0x3456));Assert.Null(ConnectionDiagnostics.ResponseCode(q.AsSpan(0,8),0x1234));
    }
    [Fact] public void Ping_loss_and_jitter_reuse_real_calculation_and_zero() {
        var p=PingStats.From([0,5,null,15]);Assert.Equal(4,p.Samples);Assert.Equal(25,p.LossPercent);Assert.Equal(7.5,p.Jitter);Assert.Equal(15,p.Last);
        var fail=PingStats.From([null,null]);Assert.Null(fail.Last);Assert.Equal(100,fail.LossPercent);
    }
    [Fact] public void Recovery_filter_excludes_other_logs_and_redacts_user_path() {
        var s=RecoveryReport.Filter("2026-01-01 10:00:00 secret unrelated\n2026-01-01 10:00:01 ui stall: C:\\Users\\Alice\\AppData");
        Assert.Single(s);Assert.DoesNotContain("Alice",s[0]);Assert.Contains("<user>",s[0]);Assert.DoesNotContain("secret",s[0]);
    }
    [Fact] public void Recovery_missing_folder_does_not_create_files() {
        var path=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
        var r=RecoveryReport.Read(path);Assert.Empty(r.Lines);Assert.Null(r.LastHeartbeat);Assert.False(Directory.Exists(path));
    }
    [Fact] public void Shader_scan_counts_bytes_without_deleting_and_honors_cap() {
        var path=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));Directory.CreateDirectory(path);
        try {
            File.WriteAllBytes(Path.Combine(path,"one"),new byte[39]);File.WriteAllBytes(Path.Combine(path,"two"),new byte[60]);
            var all=ShaderDetails.One("test",path,default);Assert.Equal(99,all.Bytes);Assert.Equal(2,all.Files);Assert.False(all.Partial);
            var partial=ShaderDetails.One("test",path,default,1);Assert.True(partial.Partial);Assert.Equal(2,Directory.GetFiles(path).Length);
        } finally {Directory.Delete(path,true);}
    }
}
