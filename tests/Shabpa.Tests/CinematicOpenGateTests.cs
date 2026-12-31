using Xunit;
using Shabpa.Core;

namespace Shabpa.Tests;

public class CinematicOpenGateTests
{
    [Fact]
    public void OnlyOneFileCheckAndEligibleResultAreAccepted()
    {
        var gate = new CinematicOpenGate();
        Assert.True(gate.TryBegin(out long first));
        Assert.False(gate.TryBegin(out _));
        Assert.True(gate.Complete(first, eligible: true));
        Assert.False(gate.Complete(first, eligible: true));
        Assert.True(gate.TryBegin(out long second));
        Assert.NotEqual(first, second);
        Assert.False(gate.Complete(first, eligible: true));
        Assert.False(gate.TryBegin(out _));
        Assert.False(gate.Complete(second, eligible: false)); // hidden or obsolete surface
        Assert.True(gate.TryBegin(out long third));
        Assert.True(gate.Complete(third, eligible: true));
    }
}
