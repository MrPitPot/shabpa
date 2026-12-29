using Shabpa.Core;

namespace Shabpa.Tests;

public class SupportTests
{
    [Fact]
    public void The_owner_card_is_hidden_from_everyone_else_and_the_server_address_is_built_in()
    {
        Assert.False(Shabpa.Pages.SupportPage.OwnerVisible(false, null));
        Assert.False(Shabpa.Pages.SupportPage.OwnerVisible(false, "0"));
        Assert.True(Shabpa.Pages.SupportPage.OwnerVisible(true, null));
        Assert.True(Shabpa.Pages.SupportPage.OwnerVisible(false, "1"));
        Assert.True(SupportClient.IsValidEndpoint(SupportClient.DefaultEndpoint));
    }

    [Theory]
    [InlineData("https://shabpa-support.example.workers.dev", true)]
    [InlineData("https://someone:password@x.test", false)]
    [InlineData("https://x.test?key=secret", false)]
    [InlineData("https://x.test#fragment", false)]
    [InlineData("http://shabpa-support.example.workers.dev", false)]
    [InlineData("ftp://x.test", false)]
    [InlineData("nonsense", false)]
    [InlineData("", false)]
    public void Only_https_server_addresses_are_accepted(string value, bool expected) => Assert.Equal(expected, SupportClient.IsValidEndpoint(value));

    [Fact]
    public void Github_link_is_constant_and_does_not_export_ticket_data()
    {
        Assert.Equal("https://github.com/MrPitPot/shabpa/issues", RepoIssue.IssuesUrl);
    }

    [Fact]
    public void Diagnostics_hold_only_simple_technical_facts()
    {
        var text = SupportInfo.Diagnostics(true);
        Assert.Contains("Shabpa", text);
        Assert.Contains("Administrator: True", text);
        Assert.DoesNotContain(Environment.UserName, text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Environment.MachineName, text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void The_servers_ticket_list_is_read()
    {
        const string json = """{"tickets":[{"id":"ab12cd34ef","title":"Hi","body":"Text here","category":"bug","status":"answered","created":"2026-10-15T10:00:00.000Z","replies":[{"text":"Run as admin","at":"2026-10-15T11:00:00.000Z","admin":true}],"diag":"v2.8.0"}]}""";
        var tickets = SupportClient.ParseListing(json);
        var t = Assert.Single(tickets);
        Assert.Equal("answered", t.Status);
        Assert.True(t.Replies[0].Admin);
        Assert.Equal("v2.8.0", t.Diag);
    }

    [Fact]
    public void The_built_in_address_makes_the_server_route_available_but_nobody_is_admin_without_a_key()
    {
        var settings = new SupportSettings();
        var client = new SupportClient(() => settings, () => "");
        Assert.True(client.Available);
        Assert.Equal(SupportClient.DefaultEndpoint, client.Endpoint);
        Assert.False(client.IsAdmin);
        settings.Endpoint = "https://x.example.workers.dev/";
        Assert.True(client.Available);
        Assert.Equal("https://x.example.workers.dev", client.Endpoint);
        settings.AdminKeyProtected = "not-a-verified-credential";
        Assert.False(client.IsAdmin);
        Assert.False(client.HasSavedAdminKey); // an unbound legacy key may never be sent to the new host
    }
}
