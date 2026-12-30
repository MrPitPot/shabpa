using Shabpa.Core;
using Xunit;

namespace Shabpa.Tests;

public class RouteHistoryCoreTests
{
    [Fact]
    public void Back_replays_actual_nested_route_then_previous_root_without_forward_loop()
    {
        var h = new RouteHistory();
        h.Record("home");
        h.Record("health:overview");
        h.Record("health:diagnostics:game");
        h.Record("health:diagnostics:recovery");
        h.Record("health:diagnostics:recovery");
        Assert.Equal("health:diagnostics:game", h.Back(_ => true));
        Assert.Null(h.Back(_ => true)); // pending animation, no duplicate pop
        h.Record("health:diagnostics:game");
        Assert.Equal("health:overview", h.Back(_ => true));
        h.Record("health:overview");
        Assert.Equal("home", h.Back(_ => true));
        h.Record("home");
        Assert.Null(h.Back(_ => true));
    }

    [Fact]
    public void Disabled_routes_are_skipped_and_same_route_never_reenters_history()
    {
        var h = new RouteHistory();
        h.Record("home");
        h.Record("rgb");
        h.Record("rewards:shop");
        h.Record("rewards:shop");
        Assert.Equal("home", h.Back(r => r != "rgb"));
        h.Record("home");
        Assert.Null(h.Back(_ => true));
    }

    [Fact]
    public void New_navigation_can_supersede_a_pending_back_and_tour_reset_clears_history()
    {
        var h = new RouteHistory();
        h.Record("home");
        h.Record("ping:live");
        Assert.Equal("home", h.Back(_ => true));
        h.Record("settings");
        Assert.Equal("ping:live", h.Back(_ => true));
        h.Reset("home");
        Assert.Null(h.Back(_ => true));
    }

}
