using Shabpa.Core;
using Xunit;

namespace Shabpa.Tests;

public class BoofiRenderCadenceTests
{
    [Theory]
    [InlineData(20)]
    [InlineData(24)]
    [InlineData(30)]
    [InlineData(50)]
    [InlineData(59.94)]
    [InlineData(60)]
    [InlineData(75)]
    [InlineData(90)]
    [InlineData(120)]
    [InlineData(144)]
    [InlineData(165)]
    [InlineData(240)]
    public void FollowsSlowerDisplaysAndCapsFasterOnes(double refresh)
    {
        const int seconds = 12;
        var cadence = new BoofiRenderCadence();
        int updated = 0;
        var observed = (int)(seconds * refresh);
        for (int i = 0; i < observed; i++)
        {
            var time = TimeSpan.FromSeconds(i / refresh);
            if (cadence.Take(time)) updated++;
            Assert.False(cadence.Take(time)); // WPF can call twice per frame
        }
        if (refresh <= 60) Assert.Equal(observed, updated);
        else Assert.InRange(updated, seconds * 60 - 1, seconds * 60 + 1);
    }

    [Fact]
    public void AStallNeverCreatesABurstOfCatchUpFrames()
    {
        var cadence = new BoofiRenderCadence();
        Assert.True(cadence.Take(TimeSpan.Zero));
        Assert.False(cadence.Take(TimeSpan.FromMilliseconds(8)));
        Assert.True(cadence.Take(TimeSpan.FromMilliseconds(250)));
        Assert.False(cadence.Take(TimeSpan.FromMilliseconds(251)));
        Assert.False(cadence.Take(TimeSpan.FromMilliseconds(260)));
        Assert.True(cadence.Take(TimeSpan.FromMilliseconds(267)));
    }

    [Fact]
    public void ResetOrCompositorClockRestartAcceptsFirstFrame()
    {
        var cadence = new BoofiRenderCadence();
        Assert.True(cadence.Take(TimeSpan.FromSeconds(15)));
        Assert.True(cadence.Take(TimeSpan.FromSeconds(1)));
        Assert.False(cadence.Take(TimeSpan.FromSeconds(1)));
        cadence = default;
        Assert.True(cadence.Take(TimeSpan.FromSeconds(1)));
    }
}
