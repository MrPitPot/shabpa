using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Shabpa.Core;

// Optional, separately authenticated progress backup. Telegram remote-control linking is NOT a cloud account.
// Neither the local cosmetic wallet nor transferred bot credits are authoritative account balances. Only
// allowlisted XP/medal/claim metadata crosses this interface; a wallet ledger requires a separate verified backend.

/// <summary>What this PC remembers about the account (state.json → Cloud). The token is encrypted for this Windows user.</summary>
public sealed class CloudState
{
    public string Token { get; set; } = "";
    /// <summary>The server-verified opaque progress account; retained on logout to avoid mixing accounts.</summary>
    public string AccountId { get; set; } = "";
    /// <summary>A token is used only with the HTTPS server that issued it.</summary>
    public string Server { get; set; } = "";
    /// <summary>Local recovery needs wallet reconciliation. Optional progress backup has no wallet authority.</summary>
    public bool NeedsWalletReconcile { get; set; }
    public int Rev { get; set; }
    public DateTime? LastSync { get; set; }
    /// <summary>The gentle «keep your progress» suggestion: when it was last shown, how often, and whether the person said no.</summary>
    public DateTime? LastSuggested { get; set; }
    public int Suggested { get; set; }
    public bool NoThanks { get; set; }
}

public sealed class AccountService
{
    /// <summary>The address of the deployed account worker (server/account-worker). Empty means the feature is hidden; set it when the server is live.</summary>
    public const string DefaultServer = "";

    private readonly Hub _hub;
    private readonly Func<string> _server;
    private readonly HttpMessageHandler? _handler;
    private HttpClient? _http;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private DateTime _lastAttempt = DateTime.MinValue;
    private int _tick;

    public AccountService(Hub hub, Func<string>? server = null, HttpMessageHandler? handler = null)
    {
        _hub = hub;
        _server = server ?? (() => DefaultServer);
        _handler = handler;
    }

    private CloudState State => _hub.State.Cloud;
    internal static string? SafeServer(string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0 || uri.AbsolutePath != "/") return null;
        return uri.GetLeftPart(UriPartial.Authority);
    }
    public bool Available => SafeServer(_server()) is not null;
    public bool SignedIn => Available && !string.IsNullOrEmpty(State.Token) &&
        string.Equals(State.Server, SafeServer(_server()), StringComparison.Ordinal);
    /// <summary>No authoritative wallet service is configured in this build.</summary>
    public bool WalletAvailable => false;
    public DateTime? LastSync => State.LastSync;
    /// <summary>The last problem, in words the person can read (empty when all is well).</summary>
    public string Problem { get; private set; } = "";
    public event Action? Changed;

    public void Start()
    {
        if (!Available) return;
        _hub.Second += OnSecond;
        if (SignedIn) _ = SyncAsync();
    }

    private void OnSecond()
    {
        _tick++;
        // Pull periodically even when not locally dirty, so a second PC's progress can arrive.
        // A failed request also advances this interval: avoid retry storms while disconnected.
        if (SignedIn && DateTime.UtcNow - _lastAttempt > TimeSpan.FromMinutes(5)) _ = SyncAsync();
        if (_tick % 60 == 0) MaybeSuggest();
    }

    /// <summary>Once in a while, never pushy: after real use, a notice that progress can be kept. «نه ممنون» stops it for good.</summary>
    public void MaybeSuggest()
    {
        var r = _hub.State.Rewards;
        if (!Available || SignedIn || State.NoThanks || State.Suggested >= 3) return;
        if (r.TotalFeathers < 60 || r.Days.Count < 2) return;                       // only after the person has something worth keeping
        if (State.LastSuggested is { } at && DateTime.Now - at < TimeSpan.FromDays(14)) return;
        if (_hub.GameModeActive) return;
        State.LastSuggested = DateTime.Now;
        State.Suggested++;
        _hub.Store.Save();
        _hub.Notify(L.T("پیشرفتت رو نگه دار", "Keep your progress"),
            L.T("اگه خواستی با ورود جداگانهٔ تلگرام، سطح و مدال‌ها رو ذخیره کن. موجودی و خریدها نیاز به پشتیبان محلی دارن.",
                "If you like, a separate Telegram sign-in backs up levels and medals. Feathers and purchases need a local backup."),
            "rewards");
    }

    public void SaidNoThanks() { State.NoThanks = true; _hub.Store.Save(); Changed?.Invoke(); }

    private HttpClient Http()
    {
        if (_http is not null) return _http;
        HttpMessageHandler handler;
        if (_handler is not null) handler = _handler;
        else
        {
            var real = new HttpClientHandler { AllowAutoRedirect = false };
            var proxy = _hub.Settings.ProxyUrl.Trim();
            if (proxy.Length > 0) { try { real.Proxy = new WebProxy(proxy); real.UseProxy = true; } catch { /* a bad proxy address is reported on the bot page */ } }
            handler = real;
        }
        _http = new HttpClient(handler, disposeHandler: _handler is null) { Timeout = TimeSpan.FromSeconds(20) };
        return _http;
    }

    private async Task<(HttpStatusCode status, JsonElement body)> Call(HttpMethod method, string server, string path,
        object? body, string? protectedToken, CancellationToken ct)
    {
        var endpoint = SafeServer(server) ?? throw new InvalidOperationException("Invalid account server");
        using var req = new HttpRequestMessage(method, new Uri(endpoint + path));
        if (protectedToken is not null)
        {
            var token = Secret.Unprotect(protectedToken);
            if (string.IsNullOrWhiteSpace(token)) return (HttpStatusCode.Unauthorized, default);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
        if (body is not null) req.Content = new StringContent(JsonSerializer.Serialize(body,
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }), Encoding.UTF8, "application/json");
        using var res = await Http().SendAsync(req, ct).ConfigureAwait(false);
        var text = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        JsonElement el = default;
        if (text.Length > 0) { try { using var doc = JsonDocument.Parse(text); el = doc.RootElement.Clone(); } catch (JsonException) { /* not JSON */ } }
        return (res.StatusCode, el);
    }

    private static bool AccountIdOk(string? id) => id is { Length: 43 } && id.All(c =>
        c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '-' or '_');

    internal static bool CanUseAccount(string? savedId, string? serverId) => AccountIdOk(serverId) &&
        (string.IsNullOrEmpty(savedId) || string.Equals(savedId, serverId, StringComparison.Ordinal));

    private bool Current(string server, string token) => SignedIn && State.Server == server && State.Token == token;

    // ---- login with Telegram -------------------------------------------------------------------------------

    /// <summary>Starts a login and returns the Telegram link to open, and the code to wait for.</summary>
    public async Task<(string Code, string Url)?> BeginLogin(CancellationToken ct = default)
    {
        if (!Available) return null;
        try
        {
            var server = SafeServer(_server())!;
            var (status, body) = await Call(HttpMethod.Post, server, "/v1/login/start", null, null, ct);
            if (status != HttpStatusCode.OK || body.ValueKind != JsonValueKind.Object ||
                !body.TryGetProperty("code", out var c) || c.ValueKind != JsonValueKind.String ||
                !body.TryGetProperty("url", out var u) || u.ValueKind != JsonValueKind.String ||
                !Uri.TryCreate(u.GetString(), UriKind.Absolute, out var link) || link.Scheme != "https" ||
                !link.Host.Equals("t.me", StringComparison.OrdinalIgnoreCase) || link.UserInfo.Length != 0)
            { Fail(status); return null; }
            Problem = "";
            return (c.GetString() ?? "", link.AbsoluteUri);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { Problem = Offline(); return null; }
    }

    /// <summary>Waits (up to about five minutes) until the person pressed Start in Telegram, then keeps the token and syncs.</summary>
    public async Task<bool> FinishLogin(string code, CancellationToken ct = default, TimeSpan? every = null)
    {
        var server = SafeServer(_server());
        if (server is null || SignedIn) return false;
        var delay = every ?? TimeSpan.FromSeconds(2);
        var until = DateTime.UtcNow.AddMinutes(5);
        while (DateTime.UtcNow < until && !ct.IsCancellationRequested && !SignedIn && SafeServer(_server()) == server)
        {
            try
            {
                var (status, body) = await Call(HttpMethod.Get, server, "/v1/login/poll?code=" + Uri.EscapeDataString(code), null, null, ct);
                if (status == HttpStatusCode.OK && body.ValueKind == JsonValueKind.Object && body.TryGetProperty("token", out var t) &&
                    t.ValueKind == JsonValueKind.String && (t.GetString() ?? "").Length > 0)
                {
                    if (ct.IsCancellationRequested || SignedIn || SafeServer(_server()) != server) return false;
                    // The server must supply and verify the account id before any local progress is sent.
                    State.Token = Secret.Protect(t.GetString()!);
                    State.Server = server;
                    State.Rev = 0;
                    State.LastSync = null;
                    _hub.Store.Save();
                    Problem = "";
                    Changed?.Invoke();
                    return await SyncAsync(ct);
                }
                if (status == HttpStatusCode.Gone) { Problem = L.T("لینک ورود منقضی شد. دوباره امتحان کن.", "The login link expired. Try again."); return false; }
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Security.Cryptography.CryptographicException) { Problem = Offline(); }
            try { await Task.Delay(delay, ct); } catch (TaskCanceledException) { return false; }
        }
        return false;
    }

    // ---- sync ----------------------------------------------------------------------------------------------

    /// <summary>Pull the authenticated account's versioned progress first, then perform compare-and-set writes.
    /// A wallet is never uploaded or restored from a legacy client save. Malformed/unknown/404 is not an empty cloud.</summary>
    public async Task<bool> SyncAsync(CancellationToken ct = default)
    {
        if (!SignedIn || _hub.State.Rewards.Unlimited || ct.IsCancellationRequested || !await _gate.WaitAsync(0, ct)) return false;
        var token = State.Token;
        var server = State.Server;
        _lastAttempt = DateTime.UtcNow;
        try
        {
            for (var attempt = 0; attempt < 3; attempt++)
            {
                var (status, body) = await Call(HttpMethod.Get, server, "/v2/progress", null, token, ct);
                if (!Current(server, token) || ct.IsCancellationRequested) return false;
                if (status == HttpStatusCode.Unauthorized) { SignedOutByServer(server, token); return false; }
                if (status != HttpStatusCode.OK || !TryReadProgress(body, out var accountId, out var rev, out var remote, out var legacy))
                { Fail(status); return false; }
                if (!CanUseAccount(State.AccountId, accountId))
                {
                    // Keep the current local profile and its binding. Switching Telegram ids is not permission to
                    // upload the old user's achievements or adopt the other account's progress.
                    SignedOutByServer(server, token);
                    Problem = L.T("این حساب تلگرام با حساب پیشرفت این پروفایل یکی نیست. هیچ داده‌ای جابه‌جا نشد.",
                        "This Telegram account does not match this profile's progress account. No data was transferred.");
                    Changed?.Invoke();
                    return false;
                }
                if (State.AccountId != accountId || legacy && !State.NeedsWalletReconcile)
                {
                    State.AccountId = accountId!;
                    State.NeedsWalletReconcile |= legacy; // a raw historical client blob is NOT proof of wallet funds
                    _hub.Store.Save();
                }
                if (remote is not null) _hub.Rewards.AdoptCloudProgress(remote);
                var local = RewardsCloudProgress.From(_hub.State.Rewards);
                if (!Current(server, token) || ct.IsCancellationRequested) return false;
                if (remote is not null && RewardsCloudProgress.Same(local, remote) && rev > 0)
                { Done(rev); return true; }

                var put = await Call(HttpMethod.Put, server, "/v2/progress", new { schema = 2, rev, progress = local }, token, ct);
                if (!Current(server, token) || ct.IsCancellationRequested) return false;
                if (put.status == HttpStatusCode.OK && put.body.ValueKind == JsonValueKind.Object &&
                    put.body.TryGetProperty("rev", out var nr) && nr.ValueKind == JsonValueKind.Number && nr.TryGetInt32(out var next) && next == rev + 1)
                { Done(next); return true; }
                if (put.status == HttpStatusCode.Conflict) continue;
                if (put.status == HttpStatusCode.Unauthorized) { SignedOutByServer(server, token); return false; }
                Fail(put.status); return false;
            }
            Problem = L.T("پیشرفت روی دستگاه دیگری تغییر کرد؛ بعداً دوباره بررسی می‌کنم.", "Another device changed the progress; a later sync will retry.");
            Changed?.Invoke();
            return false;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException or FormatException)
        { Problem = Offline(); Changed?.Invoke(); return false; }
        finally { _gate.Release(); }
    }

    internal static bool TryReadProgress(JsonElement body, out string? id, out int rev, out RewardsCloudProgress? progress, out bool legacy)
    {
        id = null; rev = 0; progress = null; legacy = false;
        if (body.ValueKind != JsonValueKind.Object ||
            !body.TryGetProperty("schema", out var schema) || schema.ValueKind != JsonValueKind.Number || !schema.TryGetInt32(out var version) || version != 2 ||
            !body.TryGetProperty("accountId", out var aid) || aid.ValueKind != JsonValueKind.String ||
            !AccountIdOk(aid.GetString()) ||
            !body.TryGetProperty("rev", out var revision) || revision.ValueKind != JsonValueKind.Number || !revision.TryGetInt32(out rev) || rev < 0 || rev == int.MaxValue ||
            !body.TryGetProperty("walletStatus", out var wallet) || wallet.ValueKind != JsonValueKind.String ||
            wallet.GetString() != "unavailable" || !body.TryGetProperty("progress", out var data)) return false;
        id = aid.GetString();
        legacy = body.TryGetProperty("legacyBackup", out var l) && l.ValueKind == JsonValueKind.True;
        if (data.ValueKind == JsonValueKind.Null) return rev == 0;
        return RewardsCloudProgress.TryRead(data, out progress);
    }

    private void Done(int rev)
    {
        State.Rev = rev; State.LastSync = DateTime.Now; Problem = "";
        _hub.Store.Save();
        Changed?.Invoke();
    }

    private void SignedOutByServer(string server, string token)
    {
        if (!Current(server, token)) return;
        State.Token = ""; State.Server = ""; State.LastSync = null; State.Rev = 0;
        Problem = L.T("ورودت منقضی شده؛ دوباره وارد شو.", "Your login expired; log in again.");
        _hub.Store.Save(); Changed?.Invoke();
    }

    private void Fail(HttpStatusCode status)
    {
        Problem = status == HttpStatusCode.TooManyRequests ? L.T("کمی بعد دوباره امتحان کن.", "Try again in a little while.") : L.T("سرور جواب درست نداد.", "The server did not answer properly.");
        Changed?.Invoke();
    }

    private static string Offline() => L.T("به سرور نرسیدم. اینترنت یا پروکسی رو ببین.", "Could not reach the server. Check your internet or proxy.");

    // ---- leaving -------------------------------------------------------------------------------------------

    /// <summary>Logs this PC out. The progress stays here and in the cloud.</summary>
    public async Task SignOut()
    {
        var token = SignedIn ? State.Token : "";
        var server = State.Server;
        State.Token = ""; State.Server = ""; State.LastSync = null; State.Rev = 0;
        // AccountId remains bound to the local profile (so a different Telegram id cannot inherit its progress).
        _hub.Store.Save(); Changed?.Invoke();
        try { if (token.Length > 0) await Call(HttpMethod.Post, server, "/v1/logout", null, token, CancellationToken.None); }
        catch { /* local sign-out is complete even if the server is offline */ }
    }

    /// <summary>Removes server account data only after server confirmation. The local profile remains bound to its
    /// prior identity and can explicitly start a new backup with the same Telegram account.</summary>
    public async Task<bool> DeleteAccount()
    {
        if (!SignedIn) return false;
        var token = State.Token;
        var server = State.Server;
        try
        {
            var (status, _) = await Call(HttpMethod.Delete, server, "/v1/account", null, token, CancellationToken.None);
            if (!Current(server, token)) return false;
            if (status != HttpStatusCode.OK) { Fail(status); return false; }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { Problem = Offline(); Changed?.Invoke(); return false; }
        State.Token = ""; State.Server = ""; State.LastSync = null; State.Rev = 0; State.NoThanks = false;
        _hub.Store.Save(); Changed?.Invoke();
        return true;
    }
}
