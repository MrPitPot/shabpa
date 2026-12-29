using Shabpa.Core;

namespace Shabpa.Tests;

public sealed class DiagnosticsTelemetryIntegrationTests
{
    private static TelemetrySample Fresh() => new()
    {
        SampledAt = 100, InGame = true, Game = "game", FpsProcess = "game", FrameMs = 12,
        CpuLoadAvailable = true, CpuLoad = 0, RamTotalGb = 16, RamPercent = 0,
        Gpu = new GpuReading { LoadPercent = 0, VramTotalMb = 8192, VramUsedMb = 0 }
    };
    [Fact] public void Supported_zero_is_attached_to_live_game_window() {
        var o=GameDiagnostics.Observe(Fresh(),100);
        Assert.True(GameDiagnostics.Valid(o));
        Assert.Equal(0,o.CpuLoad); Assert.Equal(0,o.GpuLoad); Assert.Equal(0,o.RamPercent); Assert.Equal(0,o.VramPercent);
    }
    [Theory] [InlineData(0L)] [InlineData(4000L)]
    public void Stale_or_future_sample_is_not_game_evidence(long now) {
        var o=GameDiagnostics.Observe(Fresh(),now);
        Assert.False(GameDiagnostics.Valid(o)); Assert.Null(o.CpuLoad); Assert.Null(o.GpuLoad);
    }
    [Fact] public void Missing_timestamp_is_not_live_evidence() {
        var o=GameDiagnostics.Observe(Fresh() with { SampledAt=null },100);
        Assert.False(GameDiagnostics.Valid(o)); Assert.Null(o.CpuLoad);
    }
    [Fact] public void Unsupported_or_invalid_values_stay_absent() {
        var o=GameDiagnostics.Observe(Fresh() with { CpuLoadAvailable=false, RamTotalGb=0, Gpu=new GpuReading { LoadPercent=101, VramUsedMb=200, VramTotalMb=100 } },100);
        Assert.True(GameDiagnostics.Valid(o)); Assert.Null(o.CpuLoad); Assert.Null(o.GpuLoad); Assert.Null(o.RamPercent); Assert.Null(o.VramPercent);
    }
}
