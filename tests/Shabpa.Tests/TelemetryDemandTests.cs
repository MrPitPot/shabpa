using Xunit;
using Shabpa.Core;

namespace Shabpa.Tests;

public class TelemetryDemandTests
{
    [Fact]
    public void Main_window_demand_sleeps_while_minimized_and_resumes_without_new_subscription()
    {
        var demand = new TelemetryDemand();
        demand.Acquire(page: true);
        Assert.False(demand.Active);
        Assert.True(demand.SetWindowShown(true));
        Assert.True(demand.Active);
        Assert.False(demand.SetWindowShown(false));
        Assert.False(demand.Active);
        Assert.True(demand.SetWindowShown(true));
        Assert.True(demand.Active);
        demand.Release(page: true);
        Assert.False(demand.Active);
    }

    [Fact]
    public void Independent_overlay_stays_active_when_main_window_is_hidden()
    {
        var demand = new TelemetryDemand();
        demand.SetWindowShown(true);
        demand.Acquire(page: true);
        demand.Acquire(page: false);
        demand.SetWindowShown(false);
        Assert.True(demand.Active);
        demand.Release(page: true);
        Assert.True(demand.Active);
        demand.Release(page: false);
        Assert.False(demand.Active);
        Assert.False(demand.SetWindowShown(true));
    }

    [Fact]
    public void Multiple_pages_are_counted_and_duplicate_visibility_does_not_wake_sampler()
    {
        var demand = new TelemetryDemand();
        demand.Acquire(page: true);
        demand.Acquire(page: true);
        Assert.True(demand.SetWindowShown(true));
        Assert.False(demand.SetWindowShown(true));
        demand.Release(page: true);
        Assert.True(demand.Active);
        demand.Release(page: true);
        Assert.False(demand.Active);
    }
}
