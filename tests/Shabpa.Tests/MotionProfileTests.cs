using Shabpa.Core;
namespace Shabpa.Tests;

public class MotionProfileTests
{
    [Fact]
    public void DampedCurveIsMonotonicSmoothAndBounded()
    {
        Assert.Equal(0, MotionProfile.Ease(0));
        Assert.Equal(1, MotionProfile.Ease(1));
        var last = 0d;
        for (var i = 1; i <= 1000; i++)
        {
            var value = MotionProfile.Ease(i / 1000d);
            Assert.InRange(value, last, 1);
            last = value;
        }
        Assert.InRange(MotionProfile.Ease(.001), 0, .001);
        Assert.InRange(1 - MotionProfile.Ease(.999), 0, .001);
        Assert.InRange(MotionProfile.Ease(.5), .7, .97);
    }

    [Theory]
    [InlineData(0, 100, false)]
    [InlineData(200, 200, true)]
    [InlineData(500, 700, true)]
    [InlineData(501, 700, false)]
    [InlineData(int.MaxValue, int.MaxValue, false)]
    public void OutgoingMenuSnapshotIsStrictlyBounded(int w, int h, bool expected)
        => Assert.Equal(expected, MotionProfile.CanSnapshot(w, h));

    [Fact]
    public void DisclosureMovesAQuarterTurnAndReversesFromTheCurrentAngle()
    {
        Assert.Equal(0d, MotionProfile.DisclosureAngle(false, false));
        Assert.Equal(90d, MotionProfile.DisclosureAngle(true, false));
        Assert.Equal(180d, MotionProfile.DisclosureAngle(false, true));
        Assert.Equal(90d, MotionProfile.DisclosureAngle(true, true));
        Assert.Equal(MotionProfile.DrawerMs, MotionProfile.DisclosureDuration(0, 90));
        Assert.Equal(MotionProfile.DrawerMs, MotionProfile.DisclosureDuration(90, 0));
        Assert.InRange(MotionProfile.DisclosureDuration(40, 0), 95, 135);
        Assert.InRange(MotionProfile.DisclosureDuration(86, 90), 90, 100);
    }

    [Fact]
    public void EntranceStaggerIsBounded()
    {
        Assert.Equal(0, MotionProfile.StaggerDelay(-1));
        Assert.Equal(18, MotionProfile.StaggerDelay(1));
        Assert.Equal(72, MotionProfile.StaggerDelay(999));
        Assert.InRange(MotionProfile.DrawerMs, 200, 300);
        Assert.InRange(MotionProfile.PageMs, 260, 360);
    }
}
