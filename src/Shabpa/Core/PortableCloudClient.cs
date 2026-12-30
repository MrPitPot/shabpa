using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Shabpa.Core;

internal sealed record PortableConsent(bool Progress, bool Name, bool Archive, bool History, bool Wallet = false);
internal sealed record PortableLogin(string Code, string PollSecret, string Url, int ExpiresIn, int PollAfter);
internal sealed record PortableSession(string AccountId, string Token);
internal sealed record PortableSnapshot(int Schema, string AccountId, int Rev, JsonElement Profile, string WalletStatus);
internal sealed record PortablePending(string Origin, string AccountId, int Revision, string Body);
internal sealed record PortableWallet(bool Managed,string WalletId,int Balance,string[] Owned,string CatalogVersion);
internal sealed record PortableProduct(string Item,int Price);
internal sealed record PortableWalletRead(string Status,PortableWallet? Wallet,PortableProduct[]? Catalog);
internal sealed record PortableWalletResult(string Status,PortableWallet? Wallet,int Charged,bool Already);
internal sealed record PortableLook(Dictionary<string,string> Worn,string? Theme);
internal sealed record PortableLookSnapshot(string WalletId,int Rev,PortableLook Look);
internal sealed record PortablePurchase(string Origin,string AccountId,string WalletId,string Item,string RequestId,int ExpectedPrice,string CatalogVersion);

internal sealed class PortablePurchaseJournal(string file)
{
    internal PortablePurchase? Read()
    {
        if(!File.Exists(file))return null;
        if(new FileInfo(file).Length>4096)throw new InvalidDataException("Invalid purchase journal");
        var p=JsonSerializer.Deserialize<PortablePurchase>(File.ReadAllText(file),PortableCloudClient.Json);
        if(p is null||PortableCloudClient.StagingOrigin(p.Origin) is null||!PortableCloudClient.Id(p.AccountId,43)||
            !PortableCloudClient.HexId(p.WalletId)||!PortableCloudClient.HexId(p.RequestId)||!PortableCloudClient.WalletItem(p.Item)||
            p.ExpectedPrice is <=0 or >10000000||!PortableCloudClient.VersionId(p.CatalogVersion))
            throw new InvalidDataException("Invalid purchase journal");
        return p;
    }
    internal PortablePurchase Create(Uri origin,string account,PortableWallet wallet,PortableProduct product)
    {
        if(Read() is not null)throw new InvalidOperationException("Pending purchase");
        var p=new PortablePurchase(origin.AbsoluteUri,account,wallet.WalletId,product.Item,Guid.NewGuid().ToString("N"),product.Price,wallet.CatalogVersion);
        PortableJournal.AtomicWrite(file,JsonSerializer.Serialize(p,PortableCloudClient.Json),false);
        return p;
    }
    internal void Complete(PortablePurchase sent)
    {
        if(Read()!=sent)throw new InvalidDataException("Purchase journal changed");
        File.Delete(file);
    }
}

internal sealed record PortableBinding(string Origin,string AccountId)
{
    internal static PortableBinding? Read(string file)
    {
        if (!File.Exists(file)) return null;
        var binding=JsonSerializer.Deserialize<PortableBinding>(File.ReadAllText(file),PortableCloudClient.Json);
        if (binding is null || PortableCloudClient.StagingOrigin(binding.Origin) is null ||
            !PortableCloudClient.Id(binding.AccountId,43)) throw new InvalidDataException("Corrupt account binding");
        return binding;
    }
    internal static bool Matches(string file,Uri origin,string id)=>Read(file) is { } saved &&
        saved.Origin==origin.AbsoluteUri && saved.AccountId==id;
    internal static void Bind(string file,Uri origin,string id)
    {
        if (!PortableCloudClient.Id(id,43)) throw new InvalidDataException("Invalid account");
        var old=Read(file);
        if (old is not null)
        {
            if (old.Origin!=origin.AbsoluteUri || old.AccountId!=id) throw new InvalidDataException("Profile already bound");
            return;
        }
        PortableJournal.AtomicWrite(file,JsonSerializer.Serialize(new PortableBinding(origin.AbsoluteUri,id),PortableCloudClient.Json),false);
    }
}

/// <summary>Staging-only transport. A token can never follow a redirect or be sent to another origin.</summary>
internal sealed class PortableCloudClient : IDisposable
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    internal static bool Id(string? s, int n) => s is not null && s.Length == n && Regex.IsMatch(s, "^[A-Za-z0-9_-]+$");
    internal static bool HexId(string? s)=>s is not null&&Regex.IsMatch(s,"^[0-9a-f]{32}$");
    internal static bool WalletItem(string? s)=>s is not null&&Regex.IsMatch(s,"^[a-zA-Z0-9_:-]{1,100}$");
    internal static bool VersionId(string? s)=>s is not null&&Regex.IsMatch(s,"^[a-zA-Z0-9_.-]{1,64}$");
    private static bool WalletValid(PortableWallet? w)=>w is {Managed:true,Balance:>=0}&&HexId(w.WalletId)&&VersionId(w.CatalogVersion)&&
        w.Owned is {Length:<=300}&&w.Owned.All(WalletItem)&&w.Owned.Distinct(StringComparer.Ordinal).Count()==w.Owned.Length;
    internal static Uri? StagingOrigin(string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            uri.UserInfo.Length != 0 || uri.PathAndQuery != "/" || uri.Fragment.Length != 0 ||
            uri.IsLoopback || !uri.IsDefaultPort) return null;
        return uri;
    }
    // Private QA always dry-runs hardware; a separate launch switch authorizes only this isolated staging transport.
    internal static Uri? QaOrigin(bool privateQa,bool demo,bool readOnly,bool explicitLaunch,string? value)
    {
        if (!privateQa || demo || readOnly || !explicitLaunch) return null;
        var uri=StagingOrigin(value);
        if (uri is null || uri.Host.Equals("shabpa.ir",StringComparison.OrdinalIgnoreCase) ||
            uri.Host.EndsWith(".shabpa.ir",StringComparison.OrdinalIgnoreCase) ||
            uri.Host.Equals("shabpa-bot.amber-garden-174c.workers.dev",StringComparison.OrdinalIgnoreCase))
            return null;
        return uri;
    }
    internal Uri Origin { get; }
    private readonly HttpClient _http;
    internal PortableCloudClient(Uri origin, HttpMessageHandler? handler = null)
    {
        Origin = StagingOrigin(origin.AbsoluteUri) ?? throw new ArgumentException("Invalid staging origin");
        _http = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = TimeSpan.FromSeconds(20) };
    }
    public void Dispose() => _http.Dispose();
    private async Task<(HttpStatusCode Status, JsonElement Value)> Exchange(HttpMethod method, string path,
        string? bearer, string? body, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(method, new Uri(Origin, path));
        if (bearer is not null)
        {
            if (!Id(bearer, 43)) throw new InvalidDataException("Invalid credential");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        }
        if (body is not null) req.Content = new StringContent(body, Encoding.UTF8, "application/json");
        using var response = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var ms = new MemoryStream();
        byte[] buf = new byte[8192];
        int n;
        while ((n = await stream.ReadAsync(buf, ct)) != 0)
        {
            if (ms.Length + n > 256 * 1024) throw new InvalidDataException("Oversize response");
            ms.Write(buf, 0, n);
        }
        using var doc = JsonDocument.Parse(ms.ToArray());
        return (response.StatusCode, doc.RootElement.Clone());
    }
    private static T Read<T>((HttpStatusCode Status, JsonElement Value) response)
    {
        if (response.Status != HttpStatusCode.OK) throw new HttpRequestException("Portable service unavailable", null, response.Status);
        return response.Value.Deserialize<T>(Json) ?? throw new InvalidDataException("Malformed response");
    }
    internal async Task<PortableLogin> Begin(CancellationToken ct)
    {
        var login = Read<PortableLogin>(await Exchange(HttpMethod.Post, "/v3/login/start", null, null, ct));
        if (!Id(login.Code, 24) || !Id(login.PollSecret, 43) || login.ExpiresIn is < 1 or > 300 ||
            login.PollAfter is < 5 or > 60 || !Uri.TryCreate(login.Url, UriKind.Absolute, out var uri) ||
            uri.Scheme != "https" || uri.Host != "t.me" || uri.UserInfo.Length > 0 || !uri.IsDefaultPort ||
            uri.Fragment.Length > 0 || !Regex.IsMatch(uri.AbsolutePath, "^/[A-Za-z0-9_]{5,32}$") ||
            uri.Query != "?start=login_v3_" + login.Code)
            throw new InvalidDataException("Invalid login challenge");
        return login;
    }
    internal async Task<PortableSession?> Poll(PortableLogin login, CancellationToken ct)
    {
        var response = await Exchange(HttpMethod.Post, "/v3/login/poll", login.PollSecret,
            JsonSerializer.Serialize(new { code = login.Code }, Json), ct);
        if (response.Status == HttpStatusCode.Accepted) return null;
        var session = Read<PortableSession>(response);
        if (!Id(session.AccountId, 43) || !Id(session.Token, 43)) throw new InvalidDataException("Malformed session");
        return session;
    }
    internal async Task Consent(PortableSession session, PortableConsent consent, CancellationToken ct)
    {
        if (!consent.Progress && (consent.Name || consent.Archive || consent.History)) throw new ArgumentException("Progress consent required");
        _ = Read<JsonElement>(await Exchange(HttpMethod.Put, "/v3/consent", session.Token, JsonSerializer.Serialize(consent, Json), ct));
    }
    internal async Task<PortableSnapshot> Get(PortableSession session, CancellationToken ct)
    {
        var snapshot = Read<PortableSnapshot>(await Exchange(HttpMethod.Get, "/v3/profile", session.Token, null, ct));
        if (snapshot.Schema != 3 || snapshot.AccountId != session.AccountId || snapshot.Rev < 0 ||
            snapshot.Profile.ValueKind != JsonValueKind.Object || snapshot.WalletStatus != "unavailable")
            throw new InvalidDataException("Account/profile mismatch");
        return snapshot;
    }
    internal async Task<bool> Put(PortableSession session, PortablePending pending, CancellationToken ct)
    {
        if (pending.AccountId != session.AccountId || pending.Origin != Origin.AbsoluteUri)
            throw new InvalidDataException("Pending changes belong to another account or origin");
        var response = await Exchange(HttpMethod.Put, "/v3/profile", session.Token, pending.Body, ct);
        if (response.Status == HttpStatusCode.Conflict) return false;
        var result = Read<JsonElement>(response);
        if (!result.TryGetProperty("rev", out var revision) || !revision.TryGetInt32(out int rev) ||
            rev < pending.Revision || rev > pending.Revision + 1)
            throw new InvalidDataException("Invalid write acknowledgement");
        return true;
    }
    internal async Task<PortableWalletRead> Wallet(PortableSession session,CancellationToken ct)
    {
        var value=Read<PortableWalletRead>(await Exchange(HttpMethod.Get,"/v3/wallet",session.Token,null,ct));
        if(value.Status=="unavailable"&&value.Wallet is null&&value.Catalog is null)return value;
        if(value.Status!="ok"||!WalletValid(value.Wallet)||value.Catalog is not {Length:<=300}||
            value.Catalog.Any(x=>x is null||!WalletItem(x.Item)||x.Price is <=0 or >10000000)||
            value.Catalog.Select(x=>x.Item).Distinct(StringComparer.Ordinal).Count()!=value.Catalog.Length)
            throw new InvalidDataException("Invalid wallet response");
        return value;
    }
    private static bool ValidLook(PortableLook? look,PortableWallet wallet)
    {
        if(look?.Worn is not {Count:<=6})return false;
        var prefixes=new Dictionary<string,string>{{"hat","hat-"},{"glasses","gl-"},{"neck","nk-"},{"watch","wt-"},{"lantern","ln-"},{"fur","fu-"}};
        return look.Worn.All(x=>prefixes.TryGetValue(x.Key,out var prefix)&&WalletItem(x.Value)&&x.Value.StartsWith(prefix,StringComparison.Ordinal)&&wallet.Owned.Contains(x.Value))&&
            (look.Theme is null || WalletItem(look.Theme)&&look.Theme.StartsWith("theme:",StringComparison.Ordinal)&&wallet.Owned.Contains(look.Theme));
    }
    private static PortableLookSnapshot VerifyLook(PortableLookSnapshot s,PortableWallet wallet)
    {
        if(s.WalletId!=wallet.WalletId||s.Rev<0||!ValidLook(s.Look,wallet))throw new InvalidDataException("Invalid account look");
        return s;
    }
    internal async Task<PortableLookSnapshot> ReadLook(PortableSession session,PortableWallet wallet,CancellationToken ct)=>
        VerifyLook(Read<PortableLookSnapshot>(await Exchange(HttpMethod.Get,"/v3/wallet/look",session.Token,null,ct)),wallet);
    internal async Task<PortableLookSnapshot> SaveLook(PortableSession session,PortableWallet wallet,int rev,string operation,PortableLook look,CancellationToken ct)
    {
        if(rev<0||!HexId(operation)||!ValidLook(look,wallet))throw new InvalidDataException("Invalid account look");
        var body=JsonSerializer.Serialize(new {rev,opId=operation,look},Json);
        return VerifyLook(Read<PortableLookSnapshot>(await Exchange(HttpMethod.Put,"/v3/wallet/look",session.Token,body,ct)),wallet);
    }
    internal async Task<PortableWalletResult> Buy(PortableSession session,PortablePurchase pending,CancellationToken ct)
    {
        if(pending.Origin!=Origin.AbsoluteUri||pending.AccountId!=session.AccountId)throw new InvalidDataException("Purchase account mismatch");
        var current=await Wallet(session,ct);
        if(current.Wallet?.WalletId!=pending.WalletId)throw new InvalidDataException("Wallet identity changed");
        var body=JsonSerializer.Serialize(new {pending.Item,pending.RequestId,pending.ExpectedPrice,pending.CatalogVersion},Json);
        var value=Read<PortableWalletResult>(await Exchange(HttpMethod.Post,"/v3/wallet",session.Token,body,ct));
        if(value.Status!="ok"||!WalletValid(value.Wallet)||value.Wallet!.WalletId!=pending.WalletId||
            !value.Wallet.Owned.Contains(pending.Item)||value.Charged<0||value.Charged>pending.ExpectedPrice)
            throw new InvalidDataException("Purchase acknowledgement invalid");
        return value;
    }
    internal async Task<int> ProfileRevision(PortableSession session,CancellationToken ct)
    {
        var r=Read<JsonElement>(await Exchange(HttpMethod.Get,"/v3/profile/revision",session.Token,null,ct));
        if(r.GetProperty("accountId").GetString()!=session.AccountId||!r.GetProperty("rev").TryGetInt32(out int rev)||rev<0)
            throw new InvalidDataException("Invalid profile revision");
        return rev;
    }
    internal async Task DeleteProfile(PortableSession session,int rev,CancellationToken ct)
    {
        var r=Read<JsonElement>(await Exchange(HttpMethod.Delete,"/v3/profile",session.Token,JsonSerializer.Serialize(new {schema=3,rev,confirm="delete-portable-profile"},Json),ct));
        if(!r.GetProperty("ok").GetBoolean()||!r.GetProperty("walletUnchanged").GetBoolean())throw new InvalidDataException("Deletion not confirmed");
    }
    internal async Task Logout(PortableSession session, CancellationToken ct) =>
        _ = Read<JsonElement>(await Exchange(HttpMethod.Post, "/v3/logout", session.Token, null, ct));
}

/// <summary>Exact request is durable before the send. Lost replies retry the identical operation, never
/// generate a new one. Conflicts and account changes preserve the pending file for review.</summary>
internal sealed class PortableJournal(string file)
{
    internal PortablePending? Read()
    {
        if (!File.Exists(file)) return null;
        var f = new FileInfo(file);
        if (f.Length > 400 * 1024) throw new InvalidDataException("Corrupt pending journal");
        var p = JsonSerializer.Deserialize<PortablePending>(File.ReadAllText(file), PortableCloudClient.Json);
        if (p is null || PortableCloudClient.StagingOrigin(p.Origin) is null ||
            !PortableCloudClient.Id(p.AccountId, 43) || p.Revision < 0 || p.Body is null ||
            Encoding.UTF8.GetByteCount(p.Body) > 192 * 1024) throw new InvalidDataException("Corrupt pending journal");
        using var doc = JsonDocument.Parse(p.Body);
        if (doc.RootElement.GetProperty("rev").GetInt32() != p.Revision ||
            doc.RootElement.GetProperty("schema").GetInt32() != 3 ||
            !PortableCloudClient.Id(doc.RootElement.GetProperty("opId").GetString(), 32))
            throw new InvalidDataException("Corrupt pending journal");
        return p;
    }
    internal PortablePending Create(Uri origin, string id, int rev, JsonElement changes)
    {
        if (Read() is not null) throw new InvalidOperationException("Pending change already exists");
        var body = JsonSerializer.Serialize(new { schema = 3, rev, opId = Guid.NewGuid().ToString("N"), changes }, PortableCloudClient.Json);
        if (Encoding.UTF8.GetByteCount(body) > 192 * 1024) throw new InvalidDataException("Oversize changes");
        var p = new PortablePending(origin.AbsoluteUri, id, rev, body);
        AtomicWrite(file, JsonSerializer.Serialize(p, PortableCloudClient.Json), overwrite: false);
        return p;
    }
    internal void Complete(PortablePending sent)
    {
        if (Read() != sent) throw new InvalidDataException("Pending changes changed while sending");
        File.Delete(file);
    }
    internal static void AtomicWrite(string file, string json, bool overwrite)
    {
        string tmp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(Encoding.UTF8.GetBytes(json));
                stream.Flush(flushToDisk: true);
            }
            File.Move(tmp, file, overwrite);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
}
