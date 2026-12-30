using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.IO;

namespace Shabpa.Core;

// Consent is deliberately not part of Settings, cloud sync, or the backup/checkpoint
// allowlist. An installation token is random, local and DPAPI-protected on Windows.
internal sealed record InstallMetricsState
{
    public bool Enabled { get; init; }
    public bool RevocationPending { get; init; }
    public string ProtectedToken { get; init; } = "";
    public DateOnly? LastReportAttempt { get; init; }
    public DateOnly? LastReportSuccess { get; init; }
    public DateOnly? LastRevokeAttempt { get; init; }
}

internal enum InstallMetricsStatus { Off, WaitingForReport, Reported, DeletionPending, DisabledInTest }

internal sealed class InstallMetrics : IDisposable
{
    private static readonly Regex TokenPattern = new("^[0-9a-f]{64}$", RegexOptions.CultureInvariant);
    private static readonly Regex VersionPattern = new("^[0-9]{1,5}\\.[0-9]{1,5}\\.[0-9]{1,5}$", RegexOptions.CultureInvariant);
    private readonly object _gate = new();
    private readonly SemaphoreSlim _serial = new(1, 1);
    private readonly string _path, _revocationMarker;
    private readonly bool _allowed;
    private readonly Func<string> _version;
    private readonly Func<DateTimeOffset> _now;
    private readonly Func<string,string> _protect, _unprotect;
    private readonly Func<string, string?, CancellationToken, Task<bool>> _send;
    private readonly CancellationTokenSource _lifetime = new();
    private InstallMetricsState _state = new();
    private bool _disposed;
    public event Action? Changed;

    public InstallMetrics(string folder, bool allowed, Func<string> version, Func<string,string> protect,
        Func<string,string> unprotect, Func<DateTimeOffset>? now = null,
        Func<string,string?,CancellationToken,Task<bool>>? transport = null)
    {
        _path = Path.Combine(folder, "install-metrics.json");
        _revocationMarker = Path.Combine(folder, "install-metrics-off.flag");
        _allowed = allowed;
        _version = version;
        _protect = protect;
        _unprotect = unprotect;
        _now = now ?? (() => DateTimeOffset.UtcNow);
        _send = transport ?? InstallMetricsTransport.SendAsync;
        if (allowed)
        {
            try
            {
                // No file, no identifier, no network until an explicit opt-in.
                var f = new FileInfo(_path);
                if (f.Exists && f.Length <= 8192 &&
                    JsonSerializer.Deserialize<InstallMetricsState>(File.ReadAllText(_path)) is { } saved &&
                    (saved.Enabled ^ saved.RevocationPending) && ValidToken(_unprotect(saved.ProtectedToken)))
                    _state = File.Exists(_revocationMarker) && saved.Enabled
                        ? saved with { Enabled=false, RevocationPending=true, LastRevokeAttempt=null }
                        : saved;
            }
            catch { /* fail closed: corrupt or unreadable consent never grants permission */ }
        }
    }

    public bool Allowed => _allowed;
    public bool Enabled { get { lock (_gate) return _allowed && _state.Enabled; } }
    public InstallMetricsStatus Status
    {
        get
        {
            lock (_gate)
                return !_allowed ? InstallMetricsStatus.DisabledInTest
                    : _state.RevocationPending ? InstallMetricsStatus.DeletionPending
                    : !_state.Enabled ? InstallMetricsStatus.Off
                    : _state.LastReportSuccess.HasValue ? InstallMetricsStatus.Reported : InstallMetricsStatus.WaitingForReport;
        }
    }

    private static bool ValidToken(string? token) => token is not null && TokenPattern.IsMatch(token);
    private DateOnly Today => DateOnly.FromDateTime(_now().UtcDateTime);
    // Persist every permission and attempt before the network request. A crash or failed write cannot create an unconsented report or repeat attempts.
    private bool Save(InstallMetricsState next)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temp = _path + ".tmp";
            using (var f = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(f, next); f.Flush(true);
            }
            File.Move(temp, _path, overwrite: true);
            _state = next;
            return true;
        }
        catch { return false; }
    }

    private bool WriteRevocationMarker()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            using var f = new FileStream(_revocationMarker,FileMode.Create,FileAccess.Write,FileShare.None);
            f.WriteByte(1); f.Flush(true);
            return true;
        }
        catch { return false; }
    }

    public bool SetConsent(bool enable)
    {
        bool changed;
        lock (_gate)
        {
            if (!_allowed || _disposed || (enable && _state.RevocationPending)) return false;
            if (_state.Enabled == enable) return true;
            if (enable)
            {
                // New consent = a fresh token. Never share an account ID, hardware ID or old revoked token.
                string protectedToken;
                try { protectedToken = _protect(Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant()); }
                catch { return false; }
                if (string.IsNullOrWhiteSpace(protectedToken)) return false;
                // If an old off marker remains, remove it before writing an entirely new consent;
                // an already revoked state still cannot report if saving new consent fails.
                try { if(File.Exists(_revocationMarker)) File.Delete(_revocationMarker); } catch { return false; }
                changed = Save(new InstallMetricsState { Enabled = true, ProtectedToken = protectedToken });
            }
            else
            {
                // Keep only the encrypted secret temporarily to revoke the previous server record. Never send a usage report again.
                var next = _state with { Enabled = false, RevocationPending = true, LastRevokeAttempt = null };
                var markerWritten=WriteRevocationMarker();
                changed = Save(next);
                if (!changed)
                {
                    // Fail closed for this process even on disk failure. Tell the UI persistence failed.
                    _state = next;
                    changed = markerWritten; // durable opt-out even when replacing the JSON failed
                }
            }
        }
        Changed?.Invoke();
        return changed;
    }

    // One cheap call from the existing minute save. Disabled mode starts no timer,
    // opens no HttpClient, and writes nothing. At most one attempt per UTC day.
    public async Task RunDueAsync()
    {
        if (!_allowed) return;
        lock (_gate) { if (_disposed || (!_state.Enabled && !_state.RevocationPending)) return; }
        try { await _serial.WaitAsync(_lifetime.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }
        try
        {
            string token, protectedToken;
            string? version;
            bool revoke;
            DateOnly day;
            lock (_gate)
            {
                if (_disposed || (!_state.Enabled && !_state.RevocationPending)) return;
                day = Today; revoke = _state.RevocationPending;
                // Clock jumps backwards cannot cause multiple sends for an already attempted day.
                var lastAttempt = revoke ? _state.LastRevokeAttempt : _state.LastReportAttempt;
                if (lastAttempt.HasValue && day <= lastAttempt.Value) return;
                protectedToken = _state.ProtectedToken;
                try { token = _unprotect(protectedToken); }
                catch { return; }
                if (!ValidToken(token)) return;
                version = revoke ? null : _version();
                if (version is not null && !VersionPattern.IsMatch(version)) return;
                var reserved = revoke ? _state with { LastRevokeAttempt = day } : _state with { LastReportAttempt = day };
                if (!Save(reserved)) return;
            }
            bool ok;
            try { ok = await _send(token, version, _lifetime.Token).ConfigureAwait(false); }
            catch { ok = false; }
            if (!ok) return; // offline: retry at most once on the next day
            lock (_gate)
            {
                if (_disposed || _state.ProtectedToken != protectedToken) return;
                // A report was allowed when it was started, but opt-out may have happened mid-flight.
                if (revoke && _state.RevocationPending) Save(new InstallMetricsState());
                else if (!revoke && _state.Enabled) Save(_state with { LastReportSuccess = day });
            }
        }
        finally
        {
            _serial.Release();
            Changed?.Invoke();
        }
    }

    public void Dispose()
    {
        lock (_gate) { if (_disposed) return; _disposed = true; }
        _lifetime.Cancel();
        // Do not block app shutdown on a telemetry request, revoke is retried next launch.
    }
}

internal static class InstallMetricsTransport
{
    // Built-in HTTPS destination only, never a user-configurable support/Telegram endpoint.
    // No cookies, credentials, redirects, IP/hardware fields, or persistent idle connections.
    internal const string Endpoint = "https://shabpa-support.amber-garden-174c.workers.dev/install-metrics/v1";
    internal const string StagingEndpoint = "https://shabpa-support-metrics-staging.amber-garden-174c.workers.dev/install-metrics/v1";
    internal static Task<bool> SendAsync(string token, string? version, CancellationToken ct) =>
        SendAtAsync(new Uri(Endpoint), token, version, ct);
    internal static Task<bool> SendStagingAsync(string token, string? version, CancellationToken ct) =>
        SendAtAsync(new Uri(StagingEndpoint), token, version, ct);
    private static async Task<bool> SendAtAsync(Uri endpoint,string token,string? version,CancellationToken ct)
    {
        using var handler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(8) };
        return await SendCoreAsync(client,endpoint,token,version,ct).ConfigureAwait(false);
    }
    // Internal transport seam for the isolated loopback integration fixture only.
    internal static async Task<bool> SendCoreAsync(HttpClient client, Uri endpoint, string token, string? version, CancellationToken ct)
    {
        var payload = version is null ? JsonSerializer.Serialize(new { token }) : JsonSerializer.Serialize(new { token, version });
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint.AbsoluteUri.TrimEnd('/') + (version is null ? "/revoke" : "/report"))
        { Content = new StringContent(payload, Encoding.UTF8, "application/json") };
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.OK) return false;
        // Never treat the website's HTML success page as a successful report/deletion.
        using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        byte[] buffer = new byte[129]; int total = 0;
        while (total < buffer.Length)
        {
            int n = await stream.ReadAsync(buffer.AsMemory(total), ct).ConfigureAwait(false);
            if (n == 0) break; total += n;
        }
        if (total == 0 || total > 128) return false;
        try
        {
            using var json = JsonDocument.Parse(buffer.AsMemory(0, total));
            var root = json.RootElement;
            return root.ValueKind == JsonValueKind.Object && root.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True;
        }
        catch (JsonException) { return false; }
    }
}
