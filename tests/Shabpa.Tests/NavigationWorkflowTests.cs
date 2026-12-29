using Shabpa.Core;
using Shabpa.Pages;

namespace Shabpa.Tests;

public class NavigationWorkflowTests
{
    [Fact]
    public void Optional_parts_keep_their_ids_in_workflow_order()
    {
        Assert.Equal(new[]
        {
            "gaming", "playtime", "mic", "rewards",
            "ping", "dns", "download",
            "system", "profiles", "health", "files",
            "comfort", "rgb", "tasks", "weather", "support"
        }, OptionalTabs.All.Select(t => t.Key));
        // Existing hidden-tab choices remain meaningful, even after moving them to another heading.
        Assert.Equal(new[] { "ping", "system", "tasks", "files" },
            OptionalTabs.Clean(["ping", "system", "tasks", "files", "ping", "home", "donate", "kit"]));
        Assert.All(OptionalTabs.All, row =>
        {
            Assert.False(string.IsNullOrWhiteSpace(row.Fa));
            Assert.False(string.IsNullOrWhiteSpace(row.En));
        });
        Assert.Equal(OptionalTabs.All.Count, OptionalTabs.All.Select(t => t.Key).Distinct().Count());
    }

    [Fact]
    public void Related_subtabs_are_adjacent_and_existing_route_keys_remain()
    {
        Assert.Equal(new[] { "power", "history", "energy", "optimize", "remote" }, SystemPage.TabKeys);
        Assert.Equal(new[] { "live", "diagnostics", "usage" }, NetworkPage.TabKeys);
        Assert.Equal(new[] { "space", "activity", "duplicates", "cleanup", "backup" }, FilesPage.TabKeys);
        Assert.Equal(new[] { "overview", "diagnostics", "security", "updates", "report" }, HealthPage.TabKeys);
        Assert.Equal(new[] { "game", "recovery" }, DiagnosticsPage.TabKeys);
        Assert.Equal(new[] { "focus", "todo", "report" }, TasksPage.TabKeys);
        Assert.Equal(new[] { "profiles", "automation", "history" }, ProfilesPage.TabKeys);
    }
}
