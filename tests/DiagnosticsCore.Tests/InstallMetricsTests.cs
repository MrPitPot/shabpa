using System.IO;
using Xunit;
using Shabpa.Core;

public sealed class InstallMetricsTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), "shabpa-install-metrics-test-"+Guid.NewGuid().ToString("N"));
    private readonly List<(string Token,string? Version)> _requests = [];
    private DateTimeOffset _clock = new(2026,12,30,0,0,0,TimeSpan.Zero);
    private bool _online = true;
    private Func<string,string?,CancellationToken,Task<bool>>? _custom;
    private InstallMetrics Create(bool allowed=true)=>new(_path,allowed,()=>"3.20.43",
        s=>"wrapped:"+new string(s.Reverse().ToArray()),
        s=>s.StartsWith("wrapped:")?new string(s[8..].Reverse().ToArray()):"",
        ()=>_clock, async (token,version,ct)=>
        {
            _requests.Add((token,version));
            return _custom is null ? _online : await _custom(token,version,ct);
        });

    [Fact] public async Task Default_off_creates_no_identifier_file_or_network()
    {
        using var service=Create();
        Assert.False(service.Enabled);Assert.Equal(InstallMetricsStatus.Off,service.Status);
        await service.RunDueAsync();Assert.Empty(_requests);Assert.False(Directory.Exists(_path));
    }

    [Fact] public async Task Qa_never_reads_or_sends_even_existing_consent()
    {
        using(var service=Create()){Assert.True(service.SetConsent(true));}
        using var qa=Create(false);
        Assert.False(qa.Enabled);Assert.False(qa.SetConsent(true));await qa.RunDueAsync();Assert.Empty(_requests);
    }

    [Fact] public async Task Explicit_consent_unique_token_protected_and_daily_bound_across_restart()
    {
        string token;
        using(var service=Create())
        {
            Assert.True(service.SetConsent(true));Assert.Empty(_requests);
            await Task.WhenAll(Enumerable.Range(0,8).Select(_=>service.RunDueAsync()));
            var request=Assert.Single(_requests);token=request.Token;Assert.Matches("^[a-f0-9]{64}$",token);
            Assert.Equal("3.20.43",request.Version);
            Assert.DoesNotContain(token,File.ReadAllText(Path.Combine(_path,"install-metrics.json")));
            Assert.Equal(InstallMetricsStatus.Reported,service.Status);
        }
        using var restart=Create();
        await restart.RunDueAsync();Assert.Single(_requests);
        _clock=_clock.AddDays(1);await restart.RunDueAsync();
        Assert.Equal(2,_requests.Count);Assert.Equal(token,_requests[1].Token);
    }

    [Fact] public async Task Failed_network_is_still_one_attempt_per_day()
    {
        _online=false;
        using(var s=Create()){Assert.True(s.SetConsent(true));await s.RunDueAsync();await s.RunDueAsync();}
        using var next=Create();await next.RunDueAsync();Assert.Single(_requests);
        _clock=_clock.AddDays(1);_online=true;await next.RunDueAsync();Assert.Equal(2,_requests.Count);
    }

    [Fact] public async Task Offline_opt_out_persists_and_revoke_only_retries_then_new_opt_in_rotates_token()
    {
        string first;
        using(var s=Create())
        {
            Assert.True(s.SetConsent(true));await s.RunDueAsync();first=_requests[0].Token;
            _online=false;Assert.True(s.SetConsent(false));Assert.False(s.Enabled);
            await s.RunDueAsync();Assert.Null(_requests[1].Version);
            Assert.Equal(InstallMetricsStatus.DeletionPending,s.Status);Assert.False(s.SetConsent(true));
        }
        using var next=Create();await next.RunDueAsync();Assert.Equal(2,_requests.Count);
        _online=true;_clock=_clock.AddDays(1);await next.RunDueAsync();Assert.Null(_requests[2].Version);Assert.Equal(first,_requests[2].Token);
        Assert.Equal(InstallMetricsStatus.Off,next.Status);Assert.True(next.SetConsent(true));await next.RunDueAsync();
        Assert.NotEqual(first,_requests[3].Token);Assert.NotNull(_requests[3].Version);
    }

    [Fact] public async Task In_flight_report_then_revoke_is_serial_and_never_reports_again()
    {
        var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _custom=(token,version,ct)=>{if(version is null)return Task.FromResult(true);entered.TrySetResult();return finish.Task;};
        using var s=Create();Assert.True(s.SetConsent(true));var a=s.RunDueAsync();await entered.Task;
        Assert.True(s.SetConsent(false));var b=s.RunDueAsync();Assert.Single(_requests);
        finish.TrySetResult(true);await Task.WhenAll(a,b);
        Assert.Equal(2,_requests.Count);Assert.Null(_requests[1].Version);
        _clock=_clock.AddDays(1);await s.RunDueAsync();Assert.Equal(2,_requests.Count);Assert.False(s.Enabled);
    }

    [Fact] public async Task Crash_between_off_marker_and_json_still_never_reports()
    {
        using(var first=Create()){Assert.True(first.SetConsent(true));await first.RunDueAsync();}
        File.WriteAllText(Path.Combine(_path,"install-metrics-off.flag"),"1");
        using var restarted=Create();
        Assert.False(restarted.Enabled);Assert.Equal(InstallMetricsStatus.DeletionPending,restarted.Status);
        await restarted.RunDueAsync();Assert.Equal(2,_requests.Count);Assert.Null(_requests[1].Version);
    }

    [Fact] public async Task Corrupt_or_copied_undecryptable_consent_fails_closed()
    {
        Directory.CreateDirectory(_path);
        File.WriteAllText(Path.Combine(_path,"install-metrics.json"),"{\"Enabled\":true,\"ProtectedToken\":\"broken\"}");
        using var s=Create();Assert.False(s.Enabled);await s.RunDueAsync();Assert.Empty(_requests);
    }

    [Fact] public async Task Clock_moving_backward_cannot_trigger_another_report()
    {
        using var s=Create();Assert.True(s.SetConsent(true));await s.RunDueAsync();
        _clock=_clock.AddDays(-2);await s.RunDueAsync();Assert.Single(_requests);
    }

    public void Dispose(){if(Directory.Exists(_path))Directory.Delete(_path,true);}
}
