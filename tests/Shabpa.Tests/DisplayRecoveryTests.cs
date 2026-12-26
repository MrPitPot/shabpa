using Shabpa.Core;
using Xunit;

namespace Shabpa.Tests;

public class DisplayRecoveryTests
{
    [Fact]
    public void Reentering_the_window_needs_new_evidence_of_a_stall()
    {
        var watch = new RenderSwapChainWatch();
        for (int i = 0; i < 8; i++) watch.ObserveCreation(1280, 720, i * 100, 1000 + i * 100);
        watch.ObserveCreation(1280, 720, 990, 1990);
        watch.ObserveCreation(1280, 720, 1290, 2290);
        Assert.Null(watch.StalledSize(2300, 1800));
        for (int i = 0; i < 8; i++) watch.ObserveCreation(1280, 720, 1400 + i * 100, 2400 + i * 100);
        Assert.Equal((1280, 720), watch.StalledSize(3120, 1800));
    }

    [Fact]
    public void Out_of_order_notifications_coalesce_without_consuming_each_others_signal()
    {
        var net = new AdapterChanges();
        var window = new DisplayRecovery();
        Assert.True(net.TakeScan());
        Assert.False(net.TakeScan());
        Parallel.For(0, 100000, i => net.Notify(i));
        Assert.Equal(99999, net.Last);
        Assert.True(net.TakeScan());
        Assert.False(net.TakeScan());
        Assert.False(window.TakeRepaint(100001, net.Last));
        Assert.True(window.TakeRepaint(100599, net.Last));
        Assert.False(window.TakeRepaint(105000, net.Last));
        net.RequestScan(); // list unavailable, independent of actual address changes
        Assert.True(net.TakeScan());
        Assert.False(window.TakeRepaint(106000, net.Last));
        net.Notify(106001);
        Assert.True(window.TakeRepaint(106601, net.Last));
        Assert.True(net.TakeScan());
        Assert.Equal(DisplayPath.Default, window.Path);
    }

    [Fact]
    public void Constant_churn_cannot_starve_repaint_or_the_single_retry()
    {
        var display = new DisplayRecovery();
        display.Applied(display.Recovery, 0);
        Assert.True(display.Pending);
        Assert.Equal(600, display.RetryDelay(0, -1));
        Assert.Equal(0, display.RetryDelay(600, -1));
        Assert.Equal(500, display.RetryDelay(600, 500));
        int paints = 0;
        for (int t = 0; t <= 3000; t++)
        {
            if (display.TakeRepaint(t, t)) paints++;
            Assert.Equal(Math.Min(600, 3000 - t), display.RetryDelay(t, t));
        }
        Assert.Equal(1, paints);
        display.Applied(DisplayPath.Retried, 3000);
        Assert.False(display.Pending);
        Assert.True(display.CanRecover);
        display.Applied(display.Recovery, 4000);
        Assert.Equal(DisplayPath.Fallback, display.Path);
        Assert.False(display.CanRecover);
        Assert.False(display.Pending);
        Assert.True(DisplayRecovery.Software(display.Path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_manual_choice_wins_even_during_an_automatic_retry(bool recover)
    {
        var display = new DisplayRecovery();
        if (recover) display.Applied(display.Recovery, 0);
        for (int i = 0; i < 1000; i++)
        {
            display.Applied(display.Toggle, i + 1);
            Assert.Equal((i % 2 == 0) != recover, DisplayRecovery.Software(display.Path));
            Assert.False(display.Pending);
            Assert.False(display.CanRecover);
        }
    }

    [Fact]
    public void Only_persistent_automatic_recovery_keeps_main_rain_moving_in_software()
    {
        foreach (var path in Enum.GetValues<DisplayPath>())
        for (int mask = 0; mask < 32; mask++)
        {
            bool Flag(int bit) => (mask & bit) != 0;
            var rich = !DisplayRecovery.Software(path) && Flag(8);
            var expected = (mask & 7) == 1 && (rich || path == DisplayPath.Fallback && (mask & 24) == 24);
            Assert.Equal(expected, RestorePolicy.Animate(Flag(1), Flag(2), Flag(4), rich,
                Flag(16), Flag(8), path == DisplayPath.Fallback));
        }
    }
}
