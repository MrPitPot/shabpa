using System.IO;
using Shabpa.Core;
using Xunit;

namespace Shabpa.Tests;

public sealed class UsageResetTests : IDisposable
{
    private readonly string _dir=Path.Combine(Path.GetTempPath(),"shabpa-usage-reset-"+Guid.NewGuid().ToString("N"));
    private string FileName=>Path.Combine(_dir,"usage.json");
    private static DateTime Now=>DateTime.Today.AddHours(10);
    private static TrafficMeter Meter()=>new(_=>new ProcInfo("steam","Steam","steam.exe"));
    public void Dispose(){try{Directory.Delete(_dir,true);}catch{}}

    [Fact]
    public void PrivateEtwCannotReuseProductionSessionName()
    {
        Assert.Equal("Shabpa-Net",NetMonitor.SessionNameFor(false));
        Assert.Equal("Shabpa-Net-DiagnosticsQA2",NetMonitor.SessionNameFor(true));
        Assert.NotEqual(NetMonitor.SessionNameFor(false),NetMonitor.SessionNameFor(true));
        Assert.Equal(NetMonitor.SessionNameFor(PrivateQa.Enabled),NetMonitor.SessionName);
    }

    [Fact]
    public void ClearDropsTotalsPendingAndLateEventsButCountsNewBytes()
    {
        var t=Now; var date=DateOnly.FromDateTime(t);
        var meter=Meter();var history=new UsageHistory();
        meter.Record(1,39_000_000,false,eventTime:t.AddSeconds(-2));
        history.Update(t,meter.Snapshot(1,t));
        meter.Record(1,500,true,eventTime:t.AddSeconds(-1)); // not yet sampled
        history.Clear();meter.Clear(t);
        meter.Record(1,800,false,eventTime:t.AddMilliseconds(-1)); // late ETW callback
        meter.Record(1,100,false,eventTime:t.AddMilliseconds(1));
        meter.Record(1,15,true,eventTime:t.AddMilliseconds(1));
        history.Update(t.AddSeconds(1),meter.Snapshot(1,t.AddSeconds(1)));
        Assert.Equal((100L,15L),history.Total(date,date));
        Assert.Equal(100L,history.Hourly(date).down[t.Hour]);
        Assert.Equal(100L,meter.Export().Apps["steam"].Down);
    }

    [Fact]
    public void ResumeFromCommittedHistoryDoesNotDuplicateOrImportStaleState()
    {
        var t=Now;var date=DateOnly.FromDateTime(t);var meter=Meter();var history=new UsageHistory();
        meter.Record(1,1000,false);history.Update(t,meter.Snapshot(1,t));history.Save(FileName);
        var stale=meter.Export();stale.Apps["steam"].Down=39_000_000; // state can be older or inconsistent
        var loaded=new UsageHistory();loaded.Load(FileName);
        var resumed=Meter();resumed.Load(loaded.ResumeMeter(t.AddHours(1),stale),t.AddHours(1));
        resumed.Record(1,30,false);
        loaded.Update(t.AddHours(1),resumed.Snapshot(1,t.AddHours(1)));
        Assert.Equal((1030L,0L),loaded.Total(date,date));
        Assert.Equal(1000L,loaded.Hourly(date).down[t.Hour]);
        Assert.Equal(30L,loaded.Hourly(date).down[t.Hour+1]);
        Assert.Equal(1030L,resumed.Export().Apps["steam"].Down);
    }

    [Fact]
    public void ResetGenerationRejectsOldPrimaryBackupAndCheckpointAfterRestart()
    {
        var t=Now;var date=DateOnly.FromDateTime(t);var meter=Meter();var history=new UsageHistory();
        meter.Record(1,39_000,false);history.Update(t,meter.Snapshot(1,t));history.Save(FileName);
        var oldBytes=File.ReadAllBytes(FileName);var stale=meter.Export();
        Assert.True(history.ClearPersisted(FileName));meter.Clear(t);
        // Simulate an older checkpoint/backup restored after a crash, with stale state.json counters.
        File.WriteAllBytes(FileName,oldBytes);File.WriteAllBytes(FileName+".bak",oldBytes);
        var restarted=new UsageHistory();restarted.Load(FileName);
        Assert.Equal(0,restarted.Days);
        var resumed=Meter();resumed.Load(restarted.ResumeMeter(t,stale),t);
        resumed.Record(1,200,false,eventTime:t.AddSeconds(1));
        restarted.Update(t.AddSeconds(1),resumed.Snapshot(1,t.AddSeconds(1)));restarted.Save(FileName);
        var reopened=new UsageHistory();reopened.Load(FileName);
        Assert.Equal((200L,0L),reopened.Total(date,date));
        var next=Meter();next.Load(reopened.ResumeMeter(t,stale),t);
        reopened.Update(t,next.Snapshot(1,t));
        Assert.Equal((200L,0L),reopened.Total(date,date));
    }

    [Fact]
    public async Task ConcurrentSaveCannotUndoCommittedReset()
    {
        var history=new UsageHistory();var t=Now;
        for(int i=0;i<10;i++)
        {
            history.Update(t,[new AppTraffic("steam","Steam","",0,0,39_000,0,default)]);
            using var start=new ManualResetEventSlim(false);
            var writer=Task.Run(()=>{start.Wait();history.Save(FileName);});
            var clearer=Task.Run(()=>{start.Wait();Assert.True(history.ClearPersisted(FileName));});
            start.Set();await Task.WhenAll(writer,clearer);
            var loaded=new UsageHistory();loaded.Load(FileName);
            Assert.Equal(0,loaded.Days);
        }
    }

    [Fact]
    public async Task InflightUnresolvedCarryCannotCrossClear()
    {
        using var entered=new ManualResetEventSlim(false);using var release=new ManualResetEventSlim(false);
        bool first=true;
        var meter=new TrafficMeter(_=>{if(first){first=false;entered.Set();if(!release.Wait(5000))throw new TimeoutException();return ProcessResolver.Pending;}return new ProcInfo("steam","Steam","");});
        var t=Now;meter.Record(1,1000,false);
        var sampling=Task.Run(()=>meter.Snapshot(1,t));
        Assert.True(entered.Wait(5000));
        var reset=Task.Run(()=>meter.Clear(t));
        release.Set();await Task.WhenAll(sampling,reset);
        meter.Record(1,5,false,eventTime:t.AddSeconds(1));
        Assert.Equal(5L,Assert.Single(meter.Snapshot(1,t.AddSeconds(1))).DownBytes);
    }

    [Fact]
    public void CurrentGenerationBackupRemainsRecoverableAndPriorGenerationCannotReturn()
    {
        var t=Now;var history=new UsageHistory();var meter=Meter();
        Assert.True(history.ClearPersisted(FileName));meter.Clear(t);
        meter.Record(1,500,false);history.Update(t,meter.Snapshot(1,t));history.Save(FileName);
        meter.Record(1,10,false);history.Update(t.AddSeconds(1),meter.Snapshot(1,t));history.Save(FileName);
        File.WriteAllText(FileName,"broken");
        var loaded=new UsageHistory();loaded.Load(FileName);var date=DateOnly.FromDateTime(t);
        Assert.Equal((500L,0L),loaded.Total(date,date));
    }

    [Fact]
    public void FailedResetMarkerLeavesHistoryIntact()
    {
        var t=Now;var history=new UsageHistory();var meter=Meter();
        meter.Record(1,500,false);history.Update(t,meter.Snapshot(1,t));history.Save(FileName);
        Directory.CreateDirectory(FileName+".reset"); // cannot atomically replace directory with marker
        Assert.False(history.ClearPersisted(FileName));
        var day=DateOnly.FromDateTime(t);Assert.Equal((500L,0L),history.Total(day,day));
    }
}
