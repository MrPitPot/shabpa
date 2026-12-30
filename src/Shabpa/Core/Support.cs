using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Shabpa.Core;

/// <summary>Support settings kept on this PC. The device id is random and only ties tickets to this installation.</summary>
public sealed class SupportSettings
{
    public string DeviceId { get; set; } = "";
    /// <summary>Overrides <see cref="SupportClient.DefaultEndpoint"/>; the owner can paste a server address here.</summary>
    public string Endpoint { get; set; } = "";
    public string Contact { get; set; } = "";
    /// <summary>The owner's admin key, protected for this Windows user. Empty for everyone else.</summary>
    public string AdminKeyProtected { get; set; } = "";
    /// <summary>The exact HTTPS endpoint at which the saved key was verified. Never transfer it to another server.</summary>
    public string AdminEndpoint { get; set; } = "";
}

/// <summary>A ticket the user sent from this PC (kept so GitHub tickets, which have no server list, still show up).</summary>
public sealed class TicketRecord
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public DateTime Created { get; set; }
    /// <summary>"server" or "github".</summary>
    public string Via { get; set; } = "server";
}

public sealed class TicketReply
{
    [JsonPropertyName("text")] public string Text { get; set; } = "";
    [JsonPropertyName("at")] public DateTime At { get; set; }
    [JsonPropertyName("admin")] public bool Admin { get; set; }
}

public sealed class TicketInfo
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("body")] public string Body { get; set; } = "";
    [JsonPropertyName("category")] public string Category { get; set; } = "other";
    [JsonPropertyName("status")] public string Status { get; set; } = "open";
    [JsonPropertyName("created")] public DateTime Created { get; set; }
    [JsonPropertyName("contact")] public string Contact { get; set; } = "";
    [JsonPropertyName("diag")] public string Diag { get; set; } = "";
    [JsonPropertyName("app")] public string App { get; set; } = "";
    [JsonPropertyName("replies")] public List<TicketReply> Replies { get; set; } = [];
}

public static class SupportInfo
{
    public static readonly string[] Categories = ["bug", "idea", "question", "game", "other"];

    public static string CategoryName(string key) => key switch
    {
        "bug" => L.T("مشکل / باگ", "Problem / bug"),
        "idea" => L.T("پیشنهاد", "Idea"),
        "question" => L.T("سؤال", "Question"),
        "game" => L.T("بازی و اورلی", "Games & overlay"),
        _ => L.T("سایر", "Other"),
    };

    /// <summary>The colour family of a status pill (names of theme brushes).</summary>
    public static string StatusTint(string key) => key switch { "answered" => "Green", "closed" => "Gold", "reviewing" => "Accent", _ => "Red" };

    public static readonly string[] Filters = ["all", "open", "answered", "closed"];

    public static string FilterName(string key) => key switch
    {
        "open" => L.T("باز", "Open"),
        "answered" => L.T("جواب‌داده", "Answered"),
        "closed" => L.T("بسته", "Closed"),
        _ => L.T("همه", "All"),
    };

    /// <summary>"open" also covers tickets being looked at; "all" lets everything through.</summary>
    public static bool Matches(string filter, string status) => filter switch
    {
        "open" => status is "open" or "reviewing",
        "answered" => status == "answered",
        "closed" => status == "closed",
        _ => true,
    };

    public static string StatusName(string key) => key switch
    {
        "reviewing" => L.T("در حال بررسی", "Being looked at"),
        "answered" => L.T("جواب داده شد", "Answered"),
        "closed" => L.T("بسته شد", "Closed"),
        _ => L.T("باز", "Open"),
    };

    /// <summary>Technical details that help to fix a problem. No name, no files, no network addresses, nothing from other programs.</summary>
    public static string Diagnostics(bool elevated) =>
        string.Join("\n",
        [
            $"Shabpa {Updater.Current.ToString(3)}",
            $"Windows {Environment.OSVersion.Version}",
            $"64-bit: {Environment.Is64BitOperatingSystem}",
            $"Administrator: {elevated}",
            $"Language: {(L.En ? "en" : "fa")}",
            $"CPU threads: {Environment.ProcessorCount}",
        ]);
}

/// <summary>Public navigation only. Never include ticket or profile data.</summary>
public static class RepoIssue
{
    public const string Repo = "MrPitPot/shabpa";
    public const string RepoUrl = "https://github.com/" + Repo;
    public const string IssuesUrl = RepoUrl + "/issues";
}

/// <summary>Talks to the owner's support server (see server/support-worker). Disabled until an address is set.</summary>
public sealed class SupportClient
{
    /// <summary>The address of the owner's support server, built in so nobody has to type it (the setting can override it).</summary>
    public const string DefaultEndpoint = "https://shabpa-support.amber-garden-174c.workers.dev";

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    private readonly Func<SupportSettings> _settings;
    private readonly Func<string> _proxy;
    private readonly Action? _save;
    private readonly HttpMessageHandler? _testHandler;
    private readonly Func<string, string> _protect, _unprotect;
    private readonly object _ownerGate = new();
    private long _ownerEpoch;
    private long _verifiedEpoch = -1;
    private string _verifiedEndpoint = "", _verifiedProtected = "";
    private bool _signingIn;

    // An ephemeral request snapshot only; no password property, record ToString, or logging.
    private sealed class OwnerGrant(long epoch, SupportSettings settings, string endpoint, string protectedKey, string key)
    {
        internal long Epoch { get; } = epoch;
        internal SupportSettings Settings { get; } = settings;
        internal string Endpoint { get; } = endpoint;
        internal string ProtectedKey { get; } = protectedKey;
        internal string Key { get; } = key;
    }

    public SupportClient(Func<SupportSettings> settings, Func<string> proxy, Action? save = null)
        : this(settings, proxy, save, null, Secret.Protect, Secret.Unprotect) { }

    internal SupportClient(Func<SupportSettings> settings, Func<string> proxy, Action? save,
        HttpMessageHandler? testHandler, Func<string, string> protect, Func<string, string> unprotect)
    {
        _settings = settings;
        _proxy = proxy;
        _save = save;
        _testHandler = testHandler;
        _protect = protect;
        _unprotect = unprotect;
    }

    public event Action? OwnerAccessChanged;

    private static string EndpointOf(SupportSettings settings) =>
        CanonicalEndpoint(settings.Endpoint) ?? "";

    internal static string? CanonicalEndpoint(string? value)
    {
        var text = value?.Trim() ?? "";
        if (text.Length == 0) return DefaultEndpoint;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            uri.Host.Length == 0 || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
            return null;
        return uri.GetLeftPart(UriPartial.Path).TrimEnd('/');
    }

    public string Endpoint => EndpointOf(_settings());
    public static bool IsValidEndpoint(string value) => !string.IsNullOrWhiteSpace(value) && CanonicalEndpoint(value) is not null;
    public bool Available => Endpoint.Length > 0;

    internal static bool ValidOwnerKey(string? value) =>
        value is { Length: > 0 and <= 256 } && value.All(c => c is >= '!' and <= '~');

    private bool HasBoundKey(SupportSettings settings, string endpoint)
    {
        var binding = settings.AdminEndpoint ?? "";
        // Earlier versions had no binding. Only migrate a legacy key to the built-in endpoint, never a custom host.
        return !_signingIn && endpoint.Length > 0 && !string.IsNullOrEmpty(settings.AdminKeyProtected) &&
            (binding.Length == 0 ? endpoint == DefaultEndpoint : endpoint == binding);
    }

    private OwnerGrant? SavedGrant()
    {
        var settings = _settings();
        var endpoint = EndpointOf(settings);
        if (!HasBoundKey(settings, endpoint)) return null;
        var key = _unprotect(settings.AdminKeyProtected);
        return ValidOwnerKey(key) ? new(_ownerEpoch, settings, endpoint, settings.AdminKeyProtected, key) : null;
    }

    private bool IsVerified(OwnerGrant grant) => _verifiedEpoch == grant.Epoch &&
        _verifiedEndpoint == grant.Endpoint && _verifiedProtected == grant.ProtectedKey;

    private bool Matches(OwnerGrant grant) => _ownerEpoch == grant.Epoch && !_signingIn &&
        ReferenceEquals(_settings(), grant.Settings) && EndpointOf(grant.Settings) == grant.Endpoint &&
        grant.Settings.AdminKeyProtected == grant.ProtectedKey &&
        (grant.Settings.AdminEndpoint == grant.Endpoint ||
         string.IsNullOrEmpty(grant.Settings.AdminEndpoint) && grant.Endpoint == DefaultEndpoint);

    /// <summary>A saved key permits a fresh server check, not a signed-in role.</summary>
    public bool HasSavedAdminKey
    {
        get { lock (_ownerGate) { var settings = _settings(); return HasBoundKey(settings, EndpointOf(settings)); } }
    }

    /// <summary>Only successful validation with the configured server establishes an owner session.</summary>
    public bool IsAdmin
    {
        get
        {
            lock (_ownerGate)
            {
                var settings = _settings();
                var endpoint = EndpointOf(settings);
                return HasBoundKey(settings, endpoint) && _verifiedEpoch == _ownerEpoch &&
                    _verifiedEndpoint == endpoint && _verifiedProtected == settings.AdminKeyProtected;
            }
        }
    }

    private void Invalidate()
    {
        _verifiedEpoch = -1;
        _verifiedEndpoint = _verifiedProtected = "";
    }

    public void SignOut()
    {
        lock (_ownerGate)
        {
            _ownerEpoch++;
            _signingIn = false;
            Invalidate();
            var settings = _settings();
            settings.AdminKeyProtected = settings.AdminEndpoint = "";
        }
        _save?.Invoke();
        OwnerAccessChanged?.Invoke();
    }

    private HttpClient Http(bool owner = false)
    {
        HttpClient http;
        if (_testHandler is not null) http = new HttpClient(_testHandler, disposeHandler: false);
        else
        {
            // .NET redirects can retain a custom X-Admin-Key header. Never follow redirects on an owner request.
            var handler = new HttpClientHandler { AllowAutoRedirect = !owner };
            var proxy = _proxy().Trim();
            if (proxy.Length > 0)
            {
                try { handler.Proxy = new WebProxy(proxy); handler.UseProxy = true; }
                catch { /* invalid proxy: use the system one */ }
            }
            http = new HttpClient(handler);
        }
        http.Timeout = TimeSpan.FromSeconds(15);
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Shabpa");
        return http;
    }

    private sealed record Created([property: JsonPropertyName("id")] string Id, [property: JsonPropertyName("status")] string Status);
    private sealed record Listing([property: JsonPropertyName("tickets")] List<TicketInfo> Tickets);

    private static string Describe(HttpStatusCode code) => code switch
    {
        HttpStatusCode.TooManyRequests => L.T("تعداد تیکت‌های این ساعت به سقف رسید؛ بعداً دوباره امتحان کن.", "Too many tickets this hour; try again later."),
        HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized => L.T("کلید مدیر درست نیست.", "The admin key is not right."),
        HttpStatusCode.BadRequest => L.T("سرور تیکت رو قبول نکرد (متن خیلی کوتاه یا نامعتبره).", "The server did not accept the ticket (too short or invalid)."),
        _ => L.T($"سرور جواب خطا داد ({(int)code}).", $"The server answered with an error ({(int)code})."),
    };

    /// <summary>Sends a ticket. Returns (id, null) or (null, error text).</summary>
    public async Task<(string? id, string? error)> SendAsync(string title, string body, string category, string contact, string diag, CancellationToken ct = default)
    {
        if (!Available) return (null, L.T("سرور پشتیبانی تنظیم نشده.", "The support server is not set up."));
        try
        {
            await Task.Run(static () => { }).ConfigureAwait(false); // first request work (proxy lookup, name resolution) must not run on the window thread
            using var http = Http();
            var payload = JsonSerializer.Serialize(new
            {
                device = _settings().DeviceId, title, body, category, contact, diag,
                app = Updater.Current.ToString(3),
            });
            using var response = await http.PostAsync(Endpoint + "/tickets", new StringContent(payload, Encoding.UTF8, "application/json"), ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return (null, Describe(response.StatusCode));
            var created = JsonSerializer.Deserialize<Created>(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false), Json);
            return created is null ? (null, L.T("جواب سرور خوانده نشد.", "The server's answer could not be read.")) : (created.Id, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return (null, L.T("اتصال به سرور پشتیبانی برقرار نشد.", "Could not reach the support server."));
        }
    }

    /// <summary>The tickets sent from this PC, with the replies they got. Never attaches an owner key.</summary>
    public async Task<(List<TicketInfo>? tickets, string? error)> MineAsync(CancellationToken ct = default)
    {
        var endpoint = Endpoint;
        if (endpoint.Length == 0) return (null, NoServer());
        try
        {
            await Task.Run(static () => { }).ConfigureAwait(false);
            using var http = Http();
            using var response = await http.GetAsync($"{endpoint}/tickets?device={Uri.EscapeDataString(_settings().DeviceId)}", ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return (null, Describe(response.StatusCode));
            return (ParseListing(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false)), null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        { return (null, NetworkError()); }
    }

    internal static List<TicketInfo> ParseListing(string json) => JsonSerializer.Deserialize<Listing>(json, Json)?.Tickets ?? [];
    private static string NoServer() => L.T("سرور پشتیبانی تنظیم نشده.", "The support server is not set up.");
    private static string NoOwner() => L.T("ابتدا با کلید مدیر در سرور پشتیبانی وارد شو.", "Sign in with the support server’s owner key first.");
    private static string NetworkError() => L.T("اتصال به سرور پشتیبانی برقرار نشد.", "Could not reach the support server.");
    private static string OwnerCancelled() => L.T("ورود تغییر کرد؛ دوباره بررسی کن.", "Owner sign-in changed; try again.");
    private static string BadListing() => L.T("پاسخ معتبر مدیر از سرور دریافت نشد.", "The server did not return a valid owner ticket list.");

    private static List<TicketInfo>? OwnerListing(string? body)
    {
        try
        {
            if (body is null) return null;
            var tickets = JsonSerializer.Deserialize<Listing>(body, Json)?.Tickets;
            // A 200 HTML/empty/malformed response is not evidence of a successful owner check.
            return tickets is not null && tickets.All(t => t is not null && t.Id is { Length: 10 } id &&
                id.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f') &&
                t.Title is not null && t.Body is not null && t.Status is not null &&
                t.Category is not null && t.Contact is not null && t.Diag is not null &&
                t.Replies is not null && t.Replies.All(r => r is not null && r.Text is not null))
                ? tickets : null;
        }
        catch (JsonException) { return null; }
    }

    private async Task<(string? body, HttpStatusCode? status, string? error)> OwnerRequestAsync(
        string endpoint, string key, HttpMethod method, string path, string? body, CancellationToken ct)
    {
        try
        {
            await Task.Run(static () => { }).ConfigureAwait(false);
            using var http = Http(owner: true);
            using var request = new HttpRequestMessage(method, endpoint + path);
            request.Headers.Add("X-Admin-Key", key);
            if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return (null, response.StatusCode, Describe(response.StatusCode));
            return (await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false), response.StatusCode, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or FormatException or ArgumentException or InvalidOperationException)
        { return (null, null, NetworkError()); }
    }

    /// <summary>Validate a candidate at its explicit endpoint before retaining it with current-user DPAPI.
    /// A wrong key, malformed response, cancelled request, or network failure cannot establish an owner role.</summary>
    public async Task<(List<TicketInfo>? tickets, string? error)> SignInAsync(string endpoint, string key, CancellationToken ct = default)
    {
        endpoint = CanonicalEndpoint(endpoint) ?? "";
        if (endpoint.Length == 0) return (null, NoServer());
        if (!ValidOwnerKey(key)) return (null, L.T("قالب کلید مدیر معتبر نیست.", "The owner key format is invalid."));
        long epoch;
        SupportSettings settings;
        string before;
        lock (_ownerGate)
        {
            epoch = ++_ownerEpoch;
            _signingIn = true;
            Invalidate();
            settings = _settings();
            before = EndpointOf(settings);
            settings.AdminKeyProtected = settings.AdminEndpoint = "";
        }
        _save?.Invoke();
        OwnerAccessChanged?.Invoke();
        var (body, _, error) = await OwnerRequestAsync(endpoint, key, HttpMethod.Get, "/admin/tickets", null, ct);
        var tickets = error is null ? OwnerListing(body) : null;
        if (error is null && tickets is null) error = BadListing();
        string? protectedKey = null;
        if (error is null && !ct.IsCancellationRequested)
        {
            try { protectedKey = _protect(key); }
            catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or InvalidOperationException or PlatformNotSupportedException)
            { /* never store an unprotected key */ }
            if (string.IsNullOrEmpty(protectedKey))
                error = L.T("ذخیرهٔ امن کلید ممکن نشد؛ ورود انجام نشد.", "The key could not be securely stored; sign-in was not completed.");
        }
        lock (_ownerGate)
        {
            if (_ownerEpoch != epoch) return (null, OwnerCancelled());
            _signingIn = false;
            if (!ReferenceEquals(_settings(), settings) || EndpointOf(settings) != before || ct.IsCancellationRequested)
                return (null, OwnerCancelled());
            if (error is null && protectedKey is not null)
            {
                settings.Endpoint = endpoint == DefaultEndpoint ? "" : endpoint;
                settings.AdminEndpoint = endpoint;
                settings.AdminKeyProtected = protectedKey;
                _verifiedEpoch = epoch;
                _verifiedEndpoint = endpoint;
                _verifiedProtected = protectedKey;
            }
            else return (null, error ?? OwnerCancelled());
        }
        _save?.Invoke();
        OwnerAccessChanged?.Invoke();
        return (tickets, null);
    }

    private void Rejected(OwnerGrant grant, HttpStatusCode? status)
    {
        bool forgot, changed;
        lock (_ownerGate)
        {
            if (!Matches(grant)) return;
            changed = IsVerified(grant);
            Invalidate();
            forgot = status is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized;
            if (forgot)
            {
                _ownerEpoch++;
                grant.Settings.AdminKeyProtected = grant.Settings.AdminEndpoint = "";
            }
        }
        if (forgot) _save?.Invoke();
        if (changed || forgot) OwnerAccessChanged?.Invoke();
    }

    public sealed record InstallMetricSummary(int Participating, int Active30, string AsOf);

    /// <summary>Aggregate only. Owner role and endpoint must be verified; no identifiers returned.</summary>
    public async Task<(InstallMetricSummary? summary, string? error)> InstallMetricSummaryAsync(CancellationToken ct = default)
    {
        OwnerGrant? grant;
        lock (_ownerGate)
        {
            grant=SavedGrant();
            // Metrics reside at the project server, not a custom support server.
            if (grant is null || !IsVerified(grant) || grant.Endpoint != DefaultEndpoint) return (null, NoOwner());
        }
        var (body,status,error)=await OwnerRequestAsync(grant.Endpoint,grant.Key,HttpMethod.Get,"/admin/install-metrics",null,ct);
        if (status is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized) Rejected(grant,status);
        if(error is not null || body is null || body.Length>1024 || ct.IsCancellationRequested) return (null,error ?? BadListing());
        InstallMetricSummary? summary;
        try
        {
            using var document=JsonDocument.Parse(body);
            var r=document.RootElement;
            if(r.ValueKind != JsonValueKind.Object || !r.TryGetProperty("participating",out var p) ||
               !p.TryGetInt32(out int participating) || participating<0 || !r.TryGetProperty("active30",out var a) ||
               !a.TryGetInt32(out int active) || active<0 || active>participating ||
               !r.TryGetProperty("asOf",out var d) || d.ValueKind!=JsonValueKind.String ||
               !DateOnly.TryParseExact(d.GetString(),"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out _)) return (null,BadListing());
            summary=new(participating,active,d.GetString()!);
        }
        catch(JsonException){return (null,BadListing());}
        lock(_ownerGate) if (!Matches(grant) || !IsVerified(grant)) return (null,OwnerCancelled());
        return (summary,null);
    }

    /// <summary>Every ticket, only after the server checks the saved credential again. This also re-verifies after restart.</summary>
    public async Task<(List<TicketInfo>? tickets, string? error)> AllAsync(CancellationToken ct = default)
    {
        OwnerGrant? grant;
        lock (_ownerGate) grant = SavedGrant();
        if (grant is null) return (null, NoOwner());
        var (body, status, error) = await OwnerRequestAsync(grant.Endpoint, grant.Key, HttpMethod.Get, "/admin/tickets", null, ct);
        var tickets = error is null ? OwnerListing(body) : null;
        if (tickets is null || ct.IsCancellationRequested)
        {
            Rejected(grant, status);
            return (null, error ?? BadListing());
        }
        bool changed, migrated;
        lock (_ownerGate)
        {
            if (!Matches(grant)) return (null, OwnerCancelled());
            changed = !IsVerified(grant);
            migrated = string.IsNullOrEmpty(grant.Settings.AdminEndpoint);
            if (migrated) grant.Settings.AdminEndpoint = grant.Endpoint;
            _verifiedEpoch = grant.Epoch;
            _verifiedEndpoint = grant.Endpoint;
            _verifiedProtected = grant.ProtectedKey;
        }
        if (migrated) _save?.Invoke();
        if (changed) OwnerAccessChanged?.Invoke();
        return (tickets, null);
    }

    /// <summary>Owner only: answers a ticket and/or changes its status; every request is authorized by the server.</summary>
    public Task<string?> ReplyAsync(string id, string text, string status, CancellationToken ct = default) =>
        OwnerMutationAsync(HttpMethod.Post, $"/admin/tickets/{Uri.EscapeDataString(id)}/reply", JsonSerializer.Serialize(new { text, status }), ct);

    public Task<string?> AdminDeleteAsync(string id, CancellationToken ct = default) =>
        OwnerMutationAsync(HttpMethod.Delete, $"/admin/tickets/{Uri.EscapeDataString(id)}", null, ct);

    private async Task<string?> OwnerMutationAsync(HttpMethod method, string path, string? body, CancellationToken ct)
    {
        OwnerGrant? grant;
        lock (_ownerGate)
        {
            grant = SavedGrant();
            if (grant is null || !IsVerified(grant)) return NoOwner();
        }
        var (_, status, error) = await OwnerRequestAsync(grant.Endpoint, grant.Key, method, path, body, ct);
        if (error is not null && status != HttpStatusCode.NotFound)
        {
            Rejected(grant, status);
            return error;
        }
        lock (_ownerGate)
            if (!Matches(grant) || !IsVerified(grant)) return OwnerCancelled();
        return method == HttpMethod.Delete && status == HttpStatusCode.NotFound ? null : error;
    }

    /// <summary>The person closes one of their own tickets (the server checks the device id).</summary>
    public Task<string?> CloseAsync(string id, CancellationToken ct = default) =>
        Simple(HttpMethod.Post, $"/tickets/{Uri.EscapeDataString(id)}/close", ct);

    /// <summary>The person deletes one of their own tickets for good.</summary>
    public Task<string?> DeleteAsync(string id, CancellationToken ct = default) =>
        Simple(HttpMethod.Delete, $"/tickets/{Uri.EscapeDataString(id)}", ct);

    private async Task<string?> Simple(HttpMethod method, string path, CancellationToken ct)
    {
        var endpoint = Endpoint;
        if (endpoint.Length == 0) return NoServer();
        try
        {
            await Task.Run(static () => { }).ConfigureAwait(false);
            using var http = Http();
            using var request = new HttpRequestMessage(method, endpoint + path + "?device=" + Uri.EscapeDataString(_settings().DeviceId));
            using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
            return response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.NotFound ? null : Describe(response.StatusCode);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return NetworkError(); }
    }
}
