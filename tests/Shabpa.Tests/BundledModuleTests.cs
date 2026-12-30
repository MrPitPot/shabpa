using Shabpa.Core;
using Xunit;

namespace Shabpa.Tests;

public class BundledModuleTests
{
    private sealed record Pilot(CancellationToken Token);
    [Fact]
    public void DisabledOrEnabledButUnusedDoesNotConstructService()
    {
        int creates = 0;
        using var host = new BundledModuleHost<Pilot>("weather", false, token => { creates++; return new(token); });
        Assert.Null(host.Acquire());
        host.SetEnabled(true);
        Assert.False(host.IsCreated);
        Assert.Equal(0, creates);
        Assert.Same(host.Acquire(), host.Acquire());
        Assert.Equal(1, creates);
    }
    [Fact]
    public async Task DisableCancelsOutstandingWorkAndNewActivationNeverReusesOldLease()
    {
        using var host = new BundledModuleHost<Pilot>("weather", true, token => new(token));
        var first = host.Acquire()!;
        var task = Task.Delay(TimeSpan.FromHours(1), first.Token);
        host.SetEnabled(false);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.False(host.IsCreated);
        Assert.Null(host.Acquire());
        host.SetEnabled(false);
        Assert.Equal(1,host.Generation);
        host.SetEnabled(true);
        Assert.False(host.IsCreated);
        var next = host.Acquire()!;
        Assert.NotSame(first,next);
        Assert.False(next.Token.IsCancellationRequested);
        host.Dispose();
        Assert.True(next.Token.IsCancellationRequested);
        host.SetEnabled(true);
        Assert.Null(host.Acquire());
    }
    [Fact]
    public void FailedConstructionCanBeRetriedWithoutStickyInstance()
    {
        int calls = 0;
        using var host = new BundledModuleHost<Pilot>("weather", true, token => ++calls == 1 ? throw new InvalidOperationException() : new(token));
        Assert.Throws<InvalidOperationException>(() => host.Acquire());
        Assert.False(host.IsCreated);
        Assert.NotNull(host.Acquire());
    }
}
