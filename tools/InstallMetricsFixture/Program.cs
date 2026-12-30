using Shabpa.Core;
using System.Text.Json;
using System.Net.Http;
using System.Threading;
using System.Diagnostics;

static void Check(bool ok,string msg){if(!ok)throw new Exception(msg);Console.WriteLine("PASS "+msg);}
var fixture=Path.GetFullPath(args[0]);
using var server=Process.Start(new ProcessStartInfo("node",fixture){RedirectStandardOutput=true,UseShellExecute=false})!;
var port=await server.StandardOutput.ReadLineAsync() ?? throw new Exception("No fixture port");
using var http=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false});
var root=new Uri("http://127.0.0.1:"+port);
var endpoint=new Uri(root,"/install-metrics/v1");
var local=Path.Combine(Path.GetTempPath(),"shabpa-metrics-e2e-"+Guid.NewGuid().ToString("N"));
var clock=new DateTimeOffset(2026,12,30,0,0,0,TimeSpan.Zero);
bool online=true;
InstallMetrics Create(string name)=>new(Path.Combine(local,name),true,()=>"3.20.43",s=>"wrapped:"+new string(s.Reverse().ToArray()),s=>s.StartsWith("wrapped:")?new string(s[8..].Reverse().ToArray()):"",()=>clock,
 async (token,version,ct)=>online&&await InstallMetricsTransport.SendCoreAsync(http,endpoint,token,version,ct));
async Task<int> Count(){using var req=new HttpRequestMessage(HttpMethod.Get,new Uri(root,"/admin/install-metrics"));req.Headers.Add("x-admin-key","synthetic-owner-test-key");using var response=await http.SendAsync(req);response.EnsureSuccessStatusCode();using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync());return json.RootElement.GetProperty("active30").GetInt32();}
try {
 using var a=Create("a");using var b=Create("b");
 await a.RunDueAsync();await b.RunDueAsync();Check(await Count()==0,"fresh opt-out no report");
 Check(a.SetConsent(true),"explicit opt in A");await a.RunDueAsync();Check(await Count()==1 && a.Status==InstallMetricsStatus.Reported,"real C# transport -> Worker SQLite count 1");
 await a.RunDueAsync();Check(await Count()==1,"duplicate same day unchanged");
 Check(b.SetConsent(true),"explicit opt in B");await b.RunDueAsync();Check(await Count()==2,"different installs counted");
 online=false;Check(a.SetConsent(false),"offline revoke persisted");await a.RunDueAsync();Check(await Count()==2 && a.Status==InstallMetricsStatus.DeletionPending,"offline deletion pending, no false ack");
 online=true;clock=clock.AddDays(1);await a.RunDueAsync();Check(await Count()==1 && a.Status==InstallMetricsStatus.Off,"actual deletion after reconnect");
 Check(a.SetConsent(true),"new consent rotates");await a.RunDueAsync();Check(await Count()==2,"new consent after deletion counts once");
 using var anon=await http.GetAsync(new Uri(root,"/admin/install-metrics"));Check((int)anon.StatusCode==403,"aggregate owner-only");
}finally{if(!server.HasExited){server.Kill(entireProcessTree:true);await server.WaitForExitAsync();}if(Directory.Exists(local))Directory.Delete(local,true);}
