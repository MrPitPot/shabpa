using System.Net;
using System.Text;
using System.Text.Json;
using Shabpa.Core;

static void Check(bool result, string label) { if (!result) throw new Exception(label); }
static async Task Fails(Func<Task> call)
{
    try { await call(); }
    catch (Exception ex) when (ex is InvalidDataException or HttpRequestException or InvalidOperationException or JsonException) { return; }
    throw new Exception("expected failure");
}
var origin = PortableCloudClient.StagingOrigin("https://example.invalid")!;
Check(PortableCloudClient.StagingOrigin("http://example.invalid") is null, "HTTPS only");
Check(PortableCloudClient.StagingOrigin("https://example.invalid/path") is null, "origin only");
Check(PortableCloudClient.StagingOrigin("https://example.invalid@other.invalid") is null, "no userinfo");
Check(PortableCloudClient.StagingOrigin("https://localhost") is null, "no loopback");
Check(PortableCloudClient.QaOrigin(false,false,false,true,"https://example.invalid") is null,"production disabled");
Check(PortableCloudClient.QaOrigin(true,true,false,true,"https://example.invalid") is null,"demo disabled");
Check(PortableCloudClient.QaOrigin(true,false,true,true,"https://example.invalid") is null,"read-only disabled");
Check(PortableCloudClient.QaOrigin(true,false,false,false,"https://example.invalid") is null,"launch switch mandatory");
Check(PortableCloudClient.QaOrigin(true,false,false,true,"https://bot.shabpa.ir") is null,"production relay rejected");
Check(PortableCloudClient.QaOrigin(true,false,false,true,"https://example.invalid")==origin,"explicit QA origin");
var id = new string('a', 43); var token = new string('b', 43); var code = new string('c', 24); var poll = new string('d', 43);
var handler = new QueueHandler();
using var client = new PortableCloudClient(origin, handler);
handler.Enqueue(HttpStatusCode.OK, new { code, pollSecret = poll, url = "https://t.me/Staging_bot?start=login_v3_" + code, expiresIn = 300, pollAfter = 5 });
var login = await client.Begin(default);
Check(handler.LastBearer is null, "no token on login start");
handler.Enqueue(HttpStatusCode.Accepted, new { status = "pending" });
Check(await client.Poll(login, default) is null && handler.LastBearer == poll, "poll token only");
handler.Enqueue(HttpStatusCode.OK, new { accountId = id, token });
var session = (await client.Poll(login, default))!;
Check(session.AccountId == id, "verified account");
handler.Enqueue(HttpStatusCode.OK, new { code, pollSecret = poll, url = "https://evil.invalid/telegram?start=login_v3_" + code, expiresIn = 300, pollAfter = 5 });
await Fails(async () => { await client.Begin(default); });
handler.Enqueue(HttpStatusCode.OK, new { ok = true });
await client.Consent(session, new(true, false, false, false), default);
Check(handler.LastBearer == token, "session token");
handler.Enqueue(HttpStatusCode.OK, new { schema = 3, accountId = new string('z',43), rev = 0, profile = new {}, walletStatus = "unavailable" });
await Fails(async () => { await client.Get(session, default); });
handler.Enqueue(HttpStatusCode.OK, new { schema = 3, accountId = id, rev = 0, profile = new {}, walletStatus = "unavailable" });
var snap = await client.Get(session, default);
Check(snap.Rev == 0, "validated snapshot");
var dir = Directory.CreateTempSubdirectory();
try
{
    var file = Path.Combine(dir.FullName,"pending.json");
    var journal = new PortableJournal(file);
    var binding=Path.Combine(dir.FullName,"binding.json");
    PortableBinding.Bind(binding,origin,id);
    Check(PortableBinding.Matches(binding,origin,id),"first account bound");
    await Fails(()=>Task.Run(()=>PortableBinding.Bind(binding,origin,new string('z',43))));
    Check(PortableBinding.Matches(binding,origin,id),"different account cannot bind");
    var pending = journal.Create(origin,id,0,JsonSerializer.SerializeToElement(new { name = "Boofi" }));
    Check(journal.Read() == pending, "durable pending across restart");
    await Fails(async () => { await client.Put(new(new string('z',43), token), pending, default); });
    handler.Enqueue(HttpStatusCode.ServiceUnavailable, new { error = "offline" });
    await Fails(async () => { await client.Put(session,pending,default); });
    Check(journal.Read() == pending, "offline preserved");
    handler.Enqueue(HttpStatusCode.Conflict, new { error = "conflict" });
    Check(!await client.Put(session,pending,default), "conflict");
    Check(journal.Read() == pending, "conflict preserved");
    handler.Enqueue(HttpStatusCode.OK, new { rev = 1, replayed = true });
    Check(await client.Put(session,pending,default), "retry acknowledged");
    Check(handler.LastBody == pending.Body, "exact retry operation");
    journal.Complete(pending);
    Check(journal.Read() is null, "only acknowledged write removed");
    File.WriteAllText(file,"corrupt");
    await Fails(() => Task.FromResult(journal.Read()));
    Check(File.ReadAllText(file) == "corrupt", "corrupt journal retained");
}
finally { dir.Delete(true); }
var originalId = PortableHistory.IdFor("Game", "local-session","2026-12-28T00:00:00Z");
Check(PortableHistory.IdFor("Game","portable-"+originalId,"2026-12-28T00:00:00Z")==originalId,"restored session id stable");
var record=new PortableHistory(originalId,"Game","2026-12-28T00:00:00Z",3600);
Check(record.Valid,"valid record");
Check(PortableHistory.Parse(JsonSerializer.SerializeToElement(new[]{record},PortableCloudClient.Json)).Single()==record,"history parse");
Check(!(record with {Game="C:\\secret.exe"}).Valid,"reject game path");
Check(!(record with {Seconds=0}).Valid,"reject duration");
await Fails(()=>Task.FromResult(PortableHistory.Parse(JsonSerializer.SerializeToElement(new[]{record,record},PortableCloudClient.Json))));
var now=DateTime.Parse("2026-12-29T22:00:00Z").ToUniversalTime();
var day=PortableAutoPolicy.Day(now);
Check(PortableAutoPolicy.Wake(true,false,false,false,day,0,now) is null,"no idle polling");
Check(PortableAutoPolicy.Wake(false,true,false,false,day,0,now) is null,"opt out");
Check(PortableAutoPolicy.Wake(true,true,true,false,day,0,now) is null,"modal pause");
Check(PortableAutoPolicy.Wake(true,true,false,true,day,0,now) is null,"single active request");
Check(PortableAutoPolicy.Wake(true,true,false,false,day,0,now)==TimeSpan.FromMinutes(15),"debounce");
Check(PortableAutoPolicy.Wake(true,true,false,false,day,3,now)==TimeSpan.FromHours(2),"bounded retry");
Check(PortableAutoPolicy.Wake(true,true,false,false,day,4,now)==TimeSpan.FromMinutes(135),"daily cap until next day");
Check(PortableAutoPolicy.Attempts(day,4,now.AddDays(1))==0,"next day budget");
var walletDir=Directory.CreateTempSubdirectory();
try
{
    var w=new PortableWallet(true,new string('b',32),100,Array.Empty<string>(),"3.20.27-wallet-preview-1");
    var purchaseJournal=new PortablePurchaseJournal(Path.Combine(walletDir.FullName,"buy.json"));
    var pendingPurchase=purchaseJournal.Create(origin,id,w,new PortableProduct("hat-earflap",30));
    Check(purchaseJournal.Read()==pendingPurchase,"durable purchase id preserved");
    await Fails(async()=>{await client.Buy(new(new string('z',43),token),pendingPurchase,default);});
    Check(purchaseJournal.Read()==pendingPurchase,"account mismatch preserves pending purchase");
    purchaseJournal.Complete(pendingPurchase);
    Check(purchaseJournal.Read() is null,"only acknowledged purchase cleared");
}
finally{walletDir.Delete(true);}
Console.WriteLine("portable transport, durable retry, history validation and auto policy tests passed");
if(args.Length==1) await WorkerIntegration.Run(args[0]);

sealed class QueueHandler : HttpMessageHandler
{
    private readonly Queue<HttpResponseMessage> _responses = new();
    internal string? LastBearer, LastBody;
    internal void Enqueue(HttpStatusCode status, object payload) => _responses.Enqueue(new(status) { Content = new StringContent(JsonSerializer.Serialize(payload),Encoding.UTF8,"application/json") });
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
    {
        if (request.RequestUri?.Host != "example.invalid") throw new Exception("wrong origin");
        LastBearer = request.Headers.Authorization?.Parameter;
        LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
        return _responses.Dequeue();
    }
}
