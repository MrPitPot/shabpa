using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using Shabpa.Core;

/// <summary>Actual C# protocol client talks to the actual Node Worker through a local process,
/// using in-memory synthetic SQLite and a fake Telegram webhook. No production endpoint or socket.</summary>
internal static class WorkerIntegration
{
    internal static async Task Run(string harness)
    {
        using var node = new NodeWorker(harness);
        var origin=PortableCloudClient.StagingOrigin("https://staging.invalid")!;
        bool linked=!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("PORTABLE_RELAY_TEST_ROOT"));
        int walletBalance=0; string? item=null; string? themeItem=null;
        var dir=Directory.CreateTempSubdirectory();
        try
        {
            var path=Path.Combine(dir.FullName,"first-device");
            Directory.CreateDirectory(path);
            string account;
            using(var client=new PortableCloudClient(origin,new Bridge(node)))
            {
                var login=await client.Begin(default);
                await node.Telegram(login.Code,777);
                var session=(await client.Poll(login,default))!;
                account=session.AccountId;
                await client.Consent(session,new(true,true,false,true,linked),default);
                var current=await client.Get(session,default);
                var record=new PortableHistory(PortableHistory.Hash("synthetic-game-1"),"Test Game","2026-12-28T00:00:00Z",3600);
                var progress=new {earnedXp=600,bestStreak=2,tourDone=true,tourOffered=true,medals=new Dictionary<string,string>(),claims=Array.Empty<string>()};
                var changes=JsonSerializer.SerializeToElement(new {progress,name="Synthetic Boofi",history=new[]{record}},PortableCloudClient.Json);
                var journal=new PortableJournal(Path.Combine(path,"pending.json"));
                PortableBinding.Bind(Path.Combine(path,"binding.json"),origin,account);
                var pending=journal.Create(origin,account,current.Rev,changes);
                node.DropNextWriteReply=true;
                try { await client.Put(session,pending,default); throw new Exception("expected lost response"); }
                catch(HttpRequestException){ }
                if(journal.Read()!=pending)throw new Exception("lost response lost journal");
                if(!await client.Put(session,pending,default))throw new Exception("exact retry rejected");
                journal.Complete(pending);
                if(linked)
                {
                    var w=await client.Wallet(session,default);
                    var product=w.Catalog!.First(x=>x.Item=="hat-earflap");
                    var purchaseJournal=new PortablePurchaseJournal(Path.Combine(path,"purchase.json"));
                    var purchase=purchaseJournal.Create(origin,session.AccountId,w.Wallet!,product);
                    node.DropNextWriteReply=true;
                    try { await client.Buy(session,purchase,default); throw new Exception("expected lost purchase response"); }
                    catch(HttpRequestException){ }
                    if(purchaseJournal.Read()!=purchase)throw new Exception("lost purchase journal");
                    var confirmed=await client.Buy(session,purchase,default);
                    if(confirmed.Charged!=0||confirmed.Wallet!.Balance!=w.Wallet!.Balance-product.Price||!confirmed.Wallet.Owned.Contains(product.Item))
                        throw new Exception("purchase retry double-charge or lost ownership");
                    item=product.Item;
                    purchaseJournal.Complete(purchase);
                    var refreshed=await client.Wallet(session,default);
                    var theme=refreshed.Catalog!.First(x=>x.Item=="theme:rainglass");
                    var themePurchase=purchaseJournal.Create(origin,session.AccountId,refreshed.Wallet!,theme);
                    var themeResult=await client.Buy(session,themePurchase,default);
                    purchaseJournal.Complete(themePurchase);
                    walletBalance=themeResult.Wallet!.Balance;themeItem=theme.Item;
                    var look=await client.ReadLook(session,themeResult.Wallet,default);
                    var chosen=new PortableLook(new(){{"hat",item}},themeItem);
                    var op=Guid.NewGuid().ToString("N");
                    var saved=await client.SaveLook(session,themeResult.Wallet,look.Rev,op,chosen,default);
                    var replay=await client.SaveLook(session,themeResult.Wallet,look.Rev,op,chosen,default);
                    if(saved.Rev!=replay.Rev||saved.Look.Theme!=themeItem||saved.Look.Worn["hat"]!=item)
                        throw new Exception("look retry lost account preference");
                }
                await client.Logout(session,default);
            }
            Directory.Delete(path,true); // simulated reinstall: no local profile or session retained
            using(var client=new PortableCloudClient(origin,new Bridge(node)))
            {
                var login=await client.Begin(default);
                await node.Telegram(login.Code,777);
                var session=(await client.Poll(login,default))!;
                if(session.AccountId!=account)throw new Exception("different account after reinstall");
                await client.Consent(session,new(true,true,false,true,linked),default);
                var restored=await client.Get(session,default);
                if(restored.Rev!=1||restored.Profile.GetProperty("name").GetString()!="Synthetic Boofi"||
                    restored.Profile.GetProperty("progress").GetProperty("earnedXp").GetInt32()!=600||
                    PortableHistory.Parse(restored.Profile.GetProperty("history")).Single().Seconds!=3600||
                    restored.WalletStatus!="unavailable")throw new Exception("invalid restored profile");
                if(linked)
                {
                    var wallet=await client.Wallet(session,default);
                    if(wallet.Wallet?.Balance!=walletBalance||!wallet.Wallet.Owned.Contains(item!)||!wallet.Wallet.Owned.Contains(themeItem!))throw new Exception("wallet reinstall failed");
                    var restoredLook=await client.ReadLook(session,wallet.Wallet,default);
                    if(restoredLook.Look.Worn["hat"]!=item||restoredLook.Look.Theme!=themeItem)throw new Exception("account look reinstall failed");
                }
                // A different Telegram account has no access to this profile.
                var otherLogin=await client.Begin(default);
                await node.Telegram(otherLogin.Code,888);
                var other=(await client.Poll(otherLogin,default))!;
                await client.Consent(other,new(true,true,false,true,linked),default);
                var empty=await client.Get(other,default);
                if(other.AccountId==account||empty.Rev!=0||empty.Profile.GetProperty("history").GetArrayLength()!=0)
                    throw new Exception("account isolation failed");
                if(linked)
                {
                    var otherWallet=await client.Wallet(other,default);
                    if(otherWallet.Wallet?.Balance!=123||otherWallet.Wallet.Owned.Length!=0)throw new Exception("wallet isolation failed");
                    if(await client.ProfileRevision(session,default)!=restored.Rev)throw new Exception("revision mismatch");
                    await client.DeleteProfile(session,restored.Rev,default);
                    try { await client.Wallet(session,default); throw new Exception("revoked token accepted"); } catch(HttpRequestException) { }
                    var againLogin=await client.Begin(default);await node.Telegram(againLogin.Code,777);
                    var again=(await client.Poll(againLogin,default))!;
                    await client.Consent(again,new(true,true,false,true,true),default);
                    var after=await client.Wallet(again,default);
                    if((await client.Get(again,default)).Rev!=0||after.Wallet?.Balance!=walletBalance||!after.Wallet.Owned.Contains(themeItem!)||
                        (await client.ReadLook(again,after.Wallet,default)).Rev!=0)
                        throw new Exception("profile/appearance deletion affected wallet or profile persisted");
                }
            }
            Console.WriteLine(linked?"E2E PASS: actual C# client -> portable Worker SQLite -> actual relay Worker/Hub SQLite; verified Telegram association, first save, wallet purchase lost ACK/retry, reinstall restores balance+ownership+profile+verified outfit/theme look, account isolation, delete profile preserves wallet":"E2E PASS: actual C# client -> actual Worker + SQLite, verified synthetic Telegram, first save, lost acknowledgement retry, reinstall restore, account isolation; wallet unaffected");
        }
        finally {dir.Delete(true);}
    }

    private sealed class Bridge(NodeWorker worker):HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            if(request.RequestUri?.Host!="staging.invalid")throw new InvalidOperationException("non-staging URL");
            var body=request.Content is null?null:await request.Content.ReadAsStringAsync(ct);
            return await worker.Send(request.Method.Method,request.RequestUri.AbsolutePath,request.Headers.Authorization?.Parameter,body,false,ct);
        }
    }
    private sealed class NodeWorker:IDisposable
    {
        private readonly Process _process;
        internal bool DropNextWriteReply;
        internal NodeWorker(string harness)
        {
            var start=new ProcessStartInfo("node") {RedirectStandardInput=true,RedirectStandardOutput=true,UseShellExecute=false};
            start.ArgumentList.Add(Path.GetFullPath(harness));
            _process=Process.Start(start)??throw new InvalidOperationException("Node unavailable");
        }
        internal async Task Telegram(string code,int id)
        {
            var body=JsonSerializer.Serialize(new {message=new {text="/start login_v3_"+code,from=new{id,is_bot=false},chat=new{id,type="private"}}});
            using var result=await Send("POST","/telegram/test-hook",null,body,true,default);
            result.EnsureSuccessStatusCode();
        }
        internal async Task<HttpResponseMessage> Send(string method,string path,string? bearer,string? body,bool webhook,CancellationToken ct)
        {
            await _process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new{method,path,bearer,body,webhook}).AsMemory(),ct);
            await _process.StandardInput.FlushAsync(ct);
            var line=await _process.StandardOutput.ReadLineAsync(ct)??throw new InvalidDataException("Worker stopped");
            using var doc=JsonDocument.Parse(line);
            if(DropNextWriteReply&&((method=="PUT"&&path=="/v3/profile")||(method=="POST"&&path=="/v3/wallet")))
            {DropNextWriteReply=false;throw new HttpRequestException("synthetic response lost after commit");}
            return new((HttpStatusCode)doc.RootElement.GetProperty("status").GetInt32())
                {Content=new StringContent(doc.RootElement.GetProperty("body").GetString()!,Encoding.UTF8,"application/json")};
        }
        public void Dispose(){_process.StandardInput.Close();if(!_process.WaitForExit(3000))_process.Kill();_process.Dispose();}
    }
}
