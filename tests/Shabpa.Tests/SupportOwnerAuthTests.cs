using System.Net;
using System.Net.Http;
using System.Text;
using Shabpa.Core;

namespace Shabpa.Tests;

public class SupportOwnerAuthTests
{
    private const string TestKey = "fake-key-for-tests-only";
    private const string Listing = """{"tickets":[{"id":"1234567890","title":"Test","status":"open"}]}""";

    private sealed class Mock : HttpMessageHandler
    {
        public List<(string Method, string Uri, string Key)> Requests { get; } = [];
        public Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> Answer { get; set; } =
            (r, _) => Task.FromResult(
                r.RequestUri!.AbsolutePath.StartsWith("/admin/") && OwnerKey(r) != TestKey ? Response(HttpStatusCode.Forbidden, "{}") :
                Response(HttpStatusCode.OK, r.Method == HttpMethod.Get ? Listing : """{"ok":true}"""));
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.Method.Method, request.RequestUri!.AbsoluteUri, OwnerKey(request)));
            return Answer(request, cancellationToken);
        }
    }

    private static string OwnerKey(HttpRequestMessage request) =>
        request.Headers.TryGetValues("X-Admin-Key", out var values) ? values.Single() : "";

    private static HttpResponseMessage Response(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static SupportClient Client(SupportSettings settings, Mock mock, Action? save = null) =>
        new(() => settings, () => "", save, mock, s => "wrapped:" + s,
            s => s.StartsWith("wrapped:", StringComparison.Ordinal) ? s[8..] : "");

    [Fact]
    public async Task Incorrect_keys_never_become_saved_or_verified_owners()
    {
        var s = new SupportSettings();
        using var mock = new Mock();
        var client = Client(s, mock);
        var (tickets, error) = await client.SignInAsync(client.Endpoint, "wrong");
        Assert.Null(tickets); Assert.NotNull(error);
        Assert.False(client.IsAdmin); Assert.False(client.HasSavedAdminKey);
        Assert.Empty(s.AdminKeyProtected); Assert.Empty(s.AdminEndpoint);
        Assert.NotNull(await client.ReplyAsync("1234567890", "hello", "answered"));
        Assert.NotNull(await client.AdminDeleteAsync("1234567890"));
        Assert.Single(mock.Requests);
    }

    [Fact]
    public async Task Server_success_creates_a_bound_session_and_each_admin_request_carries_the_key()
    {
        var s = new SupportSettings();
        using var mock = new Mock();
        int saves = 0;
        var client = Client(s, mock, () => saves++);
        Assert.False(client.IsAdmin);
        var (tickets, error) = await client.SignInAsync(client.Endpoint, TestKey);
        Assert.Null(error); Assert.Single(tickets!); Assert.True(client.IsAdmin);
        Assert.Equal("wrapped:" + TestKey, s.AdminKeyProtected);
        Assert.Equal(SupportClient.DefaultEndpoint, s.AdminEndpoint);
        Assert.True(saves >= 1);
        Assert.Null((await client.AllAsync()).error);
        Assert.Null(await client.ReplyAsync("1234567890", "hello", "answered"));
        Assert.Null(await client.AdminDeleteAsync("1234567890"));
        Assert.All(mock.Requests, r => { Assert.Equal(TestKey, r.Key); Assert.DoesNotContain(TestKey, r.Uri); });
        await client.MineAsync();
        await client.SendAsync("title", "body", "bug", "", "");
        Assert.All(mock.Requests.Skip(4), r => Assert.Empty(r.Key));
    }

    [Fact]
    public async Task Install_metrics_requires_verified_owner_and_exact_support_endpoint()
    {
        var s=new SupportSettings();
        using var mock=new Mock();
        var client=Client(s,mock);
        Assert.Null((await client.InstallMetricSummaryAsync()).summary);
        Assert.Empty(mock.Requests);
        Assert.Null((await client.SignInAsync(client.Endpoint,TestKey)).error);
        mock.Answer=(_,_)=>Task.FromResult(Response(HttpStatusCode.OK,"""{"participating":25,"active30":10,"asOf":"2026-12-30"}"""));
        var (summary,error)=await client.InstallMetricSummaryAsync();
        Assert.Null(error);Assert.Equal(25,summary!.Participating);Assert.Equal(10,summary.Active30);
        Assert.EndsWith("/admin/install-metrics",mock.Requests.Last().Uri);
        Assert.Equal(TestKey,mock.Requests.Last().Key);
        mock.Answer=(_,_)=>Task.FromResult(Response(HttpStatusCode.OK,"""{"participating":1,"active30":5,"asOf":"2026-12-30"}"""));
        Assert.Null((await client.InstallMetricSummaryAsync()).summary);
        mock.Answer=(_,_)=>Task.FromResult(Response(HttpStatusCode.Forbidden,"{}"));
        Assert.Null((await client.InstallMetricSummaryAsync()).summary);Assert.False(client.IsAdmin);
    }

    [Fact]
    public async Task Saved_key_is_not_a_role_after_restart_and_is_reverified()
    {
        var s = new SupportSettings { AdminEndpoint = SupportClient.DefaultEndpoint, AdminKeyProtected = "wrapped:" + TestKey };
        using var mock = new Mock();
        var client = Client(s, mock);
        Assert.True(client.HasSavedAdminKey); Assert.False(client.IsAdmin);
        Assert.NotNull(await client.ReplyAsync("1234567890", "hello", "answered"));
        Assert.Empty(mock.Requests);
        Assert.Null((await client.AllAsync()).error);
        Assert.True(client.IsAdmin);
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    public async Task Revoked_owner_key_invalidates_and_forgets_on_any_admin_request(int status)
    {
        var s = new SupportSettings();
        using var mock = new Mock();
        var client = Client(s, mock);
        Assert.Null((await client.SignInAsync(client.Endpoint, TestKey)).error);
        mock.Answer = (_, _) => Task.FromResult(Response((HttpStatusCode)status, "{}"));
        Assert.NotNull(await client.ReplyAsync("1234567890", "hello", "answered"));
        Assert.False(client.IsAdmin); Assert.False(client.HasSavedAdminKey);
        Assert.Empty(s.AdminKeyProtected); Assert.Empty(s.AdminEndpoint);
        Assert.NotNull(await client.AdminDeleteAsync("1234567890"));
        Assert.Equal(2, mock.Requests.Count);
    }

    [Fact]
    public async Task Changing_endpoint_never_transmits_an_old_owner_key()
    {
        var s = new SupportSettings();
        using var mock = new Mock();
        var client = Client(s, mock);
        Assert.Null((await client.SignInAsync(client.Endpoint, TestKey)).error);
        s.Endpoint = "https://unrelated.test";
        Assert.False(client.IsAdmin);
        Assert.NotNull((await client.AllAsync()).error);
        Assert.NotNull(await client.AdminDeleteAsync("1234567890"));
        Assert.Single(mock.Requests);
    }

    [Fact]
    public async Task Legacy_key_only_migrates_to_the_known_default_endpoint_after_server_verification()
    {
        var s = new SupportSettings { Endpoint = "https://other.test", AdminKeyProtected = "wrapped:" + TestKey };
        using var mock = new Mock();
        var client = Client(s, mock);
        Assert.False(client.HasSavedAdminKey);
        Assert.NotNull((await client.AllAsync()).error);
        Assert.Empty(mock.Requests);
        s.Endpoint = "";
        Assert.True(client.HasSavedAdminKey); Assert.False(client.IsAdmin);
        Assert.Null((await client.AllAsync()).error);
        Assert.Equal(SupportClient.DefaultEndpoint, s.AdminEndpoint);
    }

    [Theory]
    [InlineData(200, "{}")]
    [InlineData(200, "not-json")]
    [InlineData(200, """{"tickets":null}""")]
    [InlineData(200, """{"tickets":[null]}""")]
    [InlineData(200, """{"tickets":[{}]}""")]
    [InlineData(302, "{}")]
    [InlineData(500, "{}")]
    public async Task Unexpected_response_or_redirect_does_not_grant_a_role(int status, string body)
    {
        var s = new SupportSettings();
        using var mock = new Mock { Answer = (_, _) => Task.FromResult(Response((HttpStatusCode)status, body)) };
        var client = Client(s, mock);
        Assert.NotNull((await client.SignInAsync(client.Endpoint, TestKey)).error);
        Assert.False(client.IsAdmin); Assert.Empty(s.AdminKeyProtected); Assert.Single(mock.Requests);
    }

    [Fact]
    public async Task Sign_out_while_validation_is_in_flight_cannot_restore_the_role()
    {
        var s = new SupportSettings();
        using var mock = new Mock();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var result = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        mock.Answer = (_, _) => { started.SetResult(); return result.Task; };
        var client = Client(s, mock);
        var signIn = client.SignInAsync(client.Endpoint, TestKey);
        await started.Task;
        client.SignOut();
        result.SetResult(Response(HttpStatusCode.OK, Listing));
        Assert.NotNull((await signIn).error);
        Assert.False(client.IsAdmin); Assert.False(client.HasSavedAdminKey); Assert.Empty(s.AdminKeyProtected);
    }

    [Fact]
    public async Task Malformed_header_key_is_never_sent()
    {
        var s = new SupportSettings();
        using var mock = new Mock();
        var client = Client(s, mock);
        Assert.NotNull((await client.SignInAsync(client.Endpoint, "bad\r\nheader")).error);
        Assert.Empty(mock.Requests); Assert.False(client.IsAdmin);
    }

    [Theory]
    [InlineData("ادمین پشتیبانی")]
    [InlineData("ورود مدیر پشتیبانی")]
    [InlineData("support owner")]
    [InlineData("support admin: fake-key")]
    [InlineData("ادمین پشتیبانی fake-key")]
    public void Owner_chat_command_requests_masked_login_only_never_carries_secret(string text)
    {
        Assert.True(SupportOwnerCommand.Matches(text));
        var cmd = CommandParser.Parse(text, DateTime.Now).Command!;
        Assert.Equal(SupportOwnerCommand.Kind, cmd.Value);
        Assert.Null(cmd.ToBotRequest(DateTime.Now));
    }
}
