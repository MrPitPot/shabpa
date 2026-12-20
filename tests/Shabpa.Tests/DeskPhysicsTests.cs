using Shabpa.Core;
using Xunit;

namespace Shabpa.Tests;

public class DeskPhysicsTests
{
    private static DeskBody Body() => new() { MinX = 0, MaxX = 1000, MinY = 0, Floor = 800, X = 500, Y = 800 };

    private static int Run(DeskBody b, int max = 2000)
    {
        for (var i = 0; i < max; i++) { b.Step(1 / 60.0); if (b.Resting) return i; }
        return max;
    }

    [Fact]
    public void ThrownUpFallsBackAndRests()
    {
        var b = Body();
        b.Throw(0, -1500);
        var steps = Run(b);
        Assert.True(b.Resting);
        Assert.Equal(800, b.Y, 3);
        Assert.True(steps < 600);
    }

    [Fact]
    public void BouncesOffTheWalls()
    {
        var b = Body();
        b.Y = 400;
        b.Throw(2000, 0);
        for (var i = 0; i < 40; i++) b.Step(1 / 60.0);
        Assert.InRange(b.X, 0, 1000);
        Assert.True(b.TakeImpact() > 500);
    }

    [Fact]
    public void SpeedIsCapped()
    {
        var b = Body();
        b.Throw(100000, 0);
        Assert.True(Math.Abs(b.VX) <= DeskBody.MaxSpeed + 1e-6);
    }

    [Fact]
    public void VelocityFromSamples()
    {
        var (vx, vy) = DeskBody.Velocity([(0.00, 0, 0), (0.05, 50, 0), (0.10, 100, 0)]);
        Assert.Equal(1000, vx, 3);
        Assert.Equal(0, vy, 3);
        Assert.Equal((0.0, 0.0), DeskBody.Velocity([(0, 1, 1)]));
    }

    [Fact]
    public void AngerBuildsAndForgives()
    {
        var a = new AngerMeter();
        var t = new DateTime(2026, 1, 1, 12, 0, 0);
        for (var i = 1; i <= 2; i++) { Assert.Equal(i, a.Threw(t.AddSeconds(i))); Assert.False(a.Sulking(t.AddSeconds(i))); }
        Assert.Equal(3, a.Threw(t.AddSeconds(5)));
        Assert.True(a.Sulking(t.AddSeconds(6)));
        Assert.False(a.Forgave(t.AddSeconds(16)));
        Assert.True(a.Forgave(t.AddSeconds(18)));
        Assert.False(a.Sulking(t.AddMinutes(4)));
    }

    [Fact]
    public void OldThrowsAreForgotten()
    {
        var a = new AngerMeter();
        var t = new DateTime(2026, 1, 1, 12, 0, 0);
        a.Threw(t); a.Threw(t.AddSeconds(1));
        Assert.Equal(1, a.Threw(t.AddSeconds(120)));
    }
}
