using Shabpa.Core;
using Xunit;

namespace Shabpa.Tests;

public class RenderSwapChainWatchTests
{
    [Fact]
    public void Recreating_the_same_window_without_present_detects_a_fresh_stall()
    {
        var watch = new RenderSwapChainWatch();
        for (var i = 0; i < 8; i++)
        {
            watch.ObserveCreation(1936, 1048, i * 90, 1000 + i * 90);
            watch.ObserveCreation(128, 128, i * 90 + 2, 1002 + i * 90);
        }

        Assert.Equal((1936, 1048), watch.StalledSize(1700, 1000));
        Assert.Null(watch.StalledSize(2100, 1000));
        Assert.Null(watch.StalledSize(1700, 1650));
        watch.ObservePresent();
        Assert.Null(watch.StalledSize(1700, 1000));
    }

    [Fact]
    public void Resizing_occasional_creations_and_successful_presents_do_not_trigger_recovery()
    {
        var watch = new RenderSwapChainWatch();
        for (var i = 0; i < 12; i++)
            watch.ObserveCreation(1000 + i, 800, i * 90, i * 90);
        Assert.Null(watch.StalledSize(1000, 0));

        for (var i = 0; i < 12; i++)
            watch.ObserveCreation(1280, 800, 2000 + i * 400, 2000 + i * 400);
        Assert.Null(watch.StalledSize(6400, 0));

        for (var i = 0; i < 12; i++)
        {
            watch.ObserveCreation(1280, 800, 7000 + i * 90, 7000 + i * 90);
            watch.ObservePresent();
        }
        Assert.Null(watch.StalledSize(8000, 0));
    }
}
