using Shabpa.Core;
using Xunit;

namespace Shabpa.Tests;

public class StartupVisualsTests
{
    [Theory]
    [InlineData(false, false, false, false, false)]
    [InlineData(true, false, false, false, true)]
    [InlineData(true, true, false, false, false)]
    [InlineData(true, false, true, false, false)]
    [InlineData(true, false, false, true, false)]
    public void Only_explicit_cold_tray_start_defers_visuals(bool minimized, bool updated, bool restarted, bool capture, bool expected)
        => Assert.Equal(expected, StartupVisuals.ShouldDefer(minimized, updated, restarted, capture));

    [Fact]
    public void Default_home_is_materialized_once_and_warm_restores_never_rebuild_it()
    {
        var gate = new StartupVisuals(true);
        Assert.True(gate.Pending);
        Assert.Equal("home", gate.TakeRoute());
        Assert.False(gate.Pending);
        Assert.Null(gate.TakeRoute());
        Assert.False(gate.QueueIfPending("settings"));
    }

    [Fact]
    public void Hidden_requests_preserve_the_latest_full_navigation_path_without_early_creation()
    {
        var gate = new StartupVisuals(true);
        Assert.True(gate.QueueIfPending("system:rules"));
        Assert.True(gate.QueueIfPending("health:diagnostics:network"));
        Assert.True(gate.Pending);
        Assert.Equal("health:diagnostics:network", gate.TakeRoute());
        Assert.Null(gate.TakeRoute());
    }

    [Fact]
    public void Normal_start_never_defers_a_navigation()
    {
        var gate = new StartupVisuals(false);
        Assert.False(gate.Pending);
        Assert.False(gate.QueueIfPending("home"));
        Assert.Null(gate.TakeRoute());
    }
}
