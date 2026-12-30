using System.IO;
using System.Text.Json;
using System.Windows.Threading;

namespace Shabpa.Core;

internal sealed record PortableSavedSession(string Origin, string AccountId, string ProtectedToken, PortableConsent Consent);
internal sealed record PortableAutoState(string Origin, string AccountId, bool Enabled, bool Dirty, string Day, int Attempts);

/// <summary>Private staging owner; subscribes only after explicit opt-in. One-shot wake after actual changed state,
/// at most four attempts/day across restarts; no idle polling. Conflicts stop retries until user reviews manually.</summary>
internal sealed class PortableSyncBackground : IDisposable
{
    private readonly Hub _hub;
    private readonly Uri _origin;
    private readonly string _stateFile, _sessionFile, _bindingFile;
    private readonly PortableJournal _journal;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _timer;
    private readonly CancellationTokenSource _stop = new();
    private PortableAutoState? _state;
    private bool _subscribed, _paused, _running, _changedDuringRun, _disposed;

    internal static PortableSyncBackground? Create(Hub hub)
    {
        var origin=PortableCloudClient.QaOrigin(PrivateQa.Enabled,hub.Demo,hub.Store.ReadOnly,
            Environment.GetCommandLineArgs().Contains("--portable-account-staging",StringComparer.Ordinal),
            Environment.GetEnvironmentVariable("SHABPA_PORTABLE_ACCOUNT_STAGING"));
        return origin is null ? null : new(hub, origin);
    }

    private PortableSyncBackground(Hub hub, Uri origin)
    {
        _hub = hub; _origin = origin; _dispatcher = Dispatcher.CurrentDispatcher;
        _stateFile = Path.Combine(hub.Store.Folder, "portable-v3-auto.json");
        _sessionFile = Path.Combine(hub.Store.Folder, "portable-v3-session.json");
        _bindingFile = Path.Combine(hub.Store.Folder, "portable-v3-binding.json");
        _journal = new(Path.Combine(hub.Store.Folder, "portable-v3-pending.json"));
        _timer = new(DispatcherPriority.Background, _dispatcher);
        _timer.Tick += Tick;
        try
        {
            if (File.Exists(_stateFile))
            {
                var saved = JsonSerializer.Deserialize<PortableAutoState>(File.ReadAllText(_stateFile), PortableCloudClient.Json);
                if (saved is { Enabled:true } && saved.Origin == origin.AbsoluteUri && PortableCloudClient.Id(saved.AccountId,43) &&
                    saved.Attempts is >= 0 and <= 4 && Session(saved.AccountId) is not null)
                { _state = saved; Subscribe(); Schedule(); }
            }
        }
        catch { /* malformed or expired local session: disabled */ }
    }
    internal bool Enabled => _state?.Enabled == true;
    private static string Today => PortableAutoPolicy.Day(DateTime.UtcNow);
    private void Save(PortableAutoState state)
    {
        PortableJournal.AtomicWrite(_stateFile, JsonSerializer.Serialize(state, PortableCloudClient.Json), true);
        _state = state;
    }
    private (PortableSession Session, PortableConsent Consent)? Session(string account)
    {
        if (!File.Exists(_sessionFile) || !PortableBinding.Matches(_bindingFile,_origin,account)) return null;
        var saved = JsonSerializer.Deserialize<PortableSavedSession>(File.ReadAllText(_sessionFile), PortableCloudClient.Json);
        if (saved is null || saved.Origin != _origin.AbsoluteUri || saved.AccountId != account || !saved.Consent.Progress) return null;
        var token = Secret.Unprotect(saved.ProtectedToken);
        return PortableCloudClient.Id(token,43) ? (new(account,token), saved.Consent with { Archive = false }) : null;
    }
    private void Subscribe()
    {
        if (_subscribed) return;
        _hub.Rewards.Changed += Changed; _hub.GameLog.Changed += Changed; _subscribed = true;
    }
    private void Unsubscribe()
    {
        if (!_subscribed) return;
        _hub.Rewards.Changed -= Changed; _hub.GameLog.Changed -= Changed; _subscribed = false;
    }
    internal void Enable(string account)
    {
        if (Session(account) is null) throw new InvalidOperationException("Consent required");
        var old = _state;
        Save(new(_origin.AbsoluteUri,account,true,true,Today,old?.Day == Today ? old.Attempts : 0));
        Subscribe(); Schedule();
    }
    internal void Disable()
    {
        _timer.Stop(); Unsubscribe();
        if (_state is { } state)
        {
            // Local stop is immediate, even if writing the disabled preference fails.
            _state = state with { Enabled = false };
            Save(_state);
        }
    }
    // The modal configuration window and background must never concurrently write the same journal.
    internal bool TryPause() { if (_running) return false; _paused = true; _timer.Stop(); return true; }
    internal void Resume() { _paused = false; Schedule(); }
    internal void MarkChanged() => Changed();
    private void Changed()
    {
        if (!_dispatcher.CheckAccess())
        { _ = _dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(Changed)); return; }
        if (_disposed || _state is not { Enabled:true } state) return;
        if (_running) _changedDuringRun = true;
        if (!state.Dirty)
        {
            try { Save(state with { Dirty=true }); } catch { DisableSafely(); return; }
        }
        Schedule();
    }
    private void Schedule()
    {
        if (_disposed || _paused || _running || _timer.IsEnabled || _state is not { Enabled:true, Dirty:true } state) return;
        var due=PortableAutoPolicy.Wake(state.Enabled,state.Dirty,_paused,_running,state.Day,state.Attempts,DateTime.UtcNow);
        if (due is null) return;
        _timer.Interval=due.Value;
        _timer.Start();
    }
    private void DisableSafely()
    {
        _timer.Stop(); Unsubscribe();
        if (_state is { } state)
        {
            _state = state with {Enabled=false};
            try { Save(_state); } catch { /* disabled in this run, no request */ }
        }
    }
    private async void Tick(object? sender, EventArgs args)
    {
        _timer.Stop();
        if (_disposed || _paused || _running || _state is not { Enabled:true, Dirty:true } state) return;
        _running = true; _changedDuringRun = false;
        try
        {
            var session = Session(state.AccountId);
            if (session is null) { DisableSafely(); return; }
            int attempts = PortableAutoPolicy.Attempts(state.Day,state.Attempts,DateTime.UtcNow);
            if (attempts >= 4) return;
            Save(state with { Day=Today, Attempts=attempts+1 });
            using var client = new PortableCloudClient(_origin);
            var pending = _journal.Read();
            if (pending is null)
            {
                var remote = await client.Get(session.Value.Session, _stop.Token);
                if (_disposed || !Enabled) return;
                var projection = PortableProfileProjection.Build(_hub,remote,session.Value.Consent);
                if (projection.Count > 0)
                    pending = _journal.Create(_origin,state.AccountId,remote.Rev,JsonSerializer.SerializeToElement(projection,PortableCloudClient.Json));
            }
            if (pending is not null)
            {
                using var doc = JsonDocument.Parse(pending.Body);
                foreach (var field in doc.RootElement.GetProperty("changes").EnumerateObject())
                    if (!(field.Name switch { "progress"=>session.Value.Consent.Progress, "name"=>session.Value.Consent.Name, "history"=>session.Value.Consent.History, _=>false }))
                    { DisableSafely(); return; } // leave manual archive or revoked category intact
                if (!await client.Put(session.Value.Session,pending,_stop.Token))
                { DisableSafely(); return; } // explicit review needed, never loop on a CAS conflict
                _journal.Complete(pending);
            }
            if (!_disposed && Enabled && _state is { } updated) Save(updated with { Dirty=_changedDuringRun });
        }
        catch (OperationCanceledException) { }
        catch (System.Net.Http.HttpRequestException ex) when (ex.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
        { DisableSafely(); }
        catch { /* offline/quota/corrupt journal preserved; bounded retry */ }
        finally { _running=false; Schedule(); }
    }
    public void Dispose()
    {
        _disposed=true; _timer.Stop(); _timer.Tick -= Tick; Unsubscribe(); _stop.Cancel();
    }
}
