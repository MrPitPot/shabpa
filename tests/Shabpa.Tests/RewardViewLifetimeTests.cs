using Shabpa.Core;
using Xunit;

namespace Shabpa.Tests;

public class RewardViewLifetimeTests
{
    [Fact]
    public void Snapshots_keep_filter_sort_and_preview_identifier_without_visuals()
    {
        var shop = new BoofiShopState("hat", "rare", "own", "cheap");
        var ward = new BoofiWardrobeState("hat", "example-hat");
        Assert.Equal("hat", shop.Slot);
        Assert.Equal("rare", shop.Rarity);
        Assert.Equal("own", shop.Status);
        Assert.Equal("cheap", shop.Sort);
        Assert.Equal("example-hat", ward.PreviewId);
    }

    [Fact]
    public void Medal_render_key_retains_earned_date_and_visible_progress_but_ignores_hidden_progress()
    {
        var day = new DateTime(2026, 12, 1);
        Assert.Equal(MedalVisualKey.Of("secret", null, true, 1, 10),
            MedalVisualKey.Of("secret", null, true, 9, 10));
        Assert.Equal(MedalVisualKey.Of("simple", null, false, 0, 1),
            MedalVisualKey.Of("simple", null, false, 1, 1));
        Assert.NotEqual(MedalVisualKey.Of("visible", null, false, 2, 10),
            MedalVisualKey.Of("visible", null, false, 3, 10));
        Assert.NotEqual(MedalVisualKey.Of("visible", null, false, 2, 10),
            MedalVisualKey.Of("visible", null, false, 2, 20));
        Assert.NotEqual(MedalVisualKey.Of("visible", null, false, 2, 10),
            MedalVisualKey.Of("visible", day, false, 2, 10));
        Assert.NotEqual(MedalVisualKey.Of("visible", day, false, 2, 10),
            MedalVisualKey.Of("visible", day.AddDays(1), false, 2, 10));
        Assert.Equal(MedalVisualKey.Of("visible", day, false, 2, 10),
            MedalVisualKey.Of("visible", day, false, 9, 10));
    }

    [Theory]
    [InlineData(true, false, false, false, 0, 90000, false)]
    [InlineData(false, true, false, false, 0, 90000, false)]
    [InlineData(false, false, true, false, 0, 90000, false)]
    [InlineData(false, false, false, false, 0, 59999, false)]
    [InlineData(false, false, false, false, 0, 60000, true)]
    [InlineData(true, false, false, true, 0, 150000, true)]
    [InlineData(true, true, false, true, 0, 150000, false)]
    [InlineData(true, false, true, true, 0, 150000, false)]
    public void Release_only_hidden_idle_view_without_open_interaction(bool selected, bool visible, bool busy, bool longHidden, long left, long now, bool expected)
        => Assert.Equal(expected, RewardViewLifetime.CanRelease(selected, visible, busy, longHidden, left, now));

    [Fact]
    public void Sprite_release_is_idempotent_and_rapid_rehide_keeps_pending_rebuild()
    {
        var gate = new SceneSpriteRestore();
        Assert.False(gate.MarkReleased(0));
        Assert.True(gate.MarkReleased(12));
        Assert.False(gate.MarkReleased(12));
        Assert.True(gate.Pending);
        Assert.Equal(200, gate.BuildDelay(1));
        Assert.Equal(260, gate.BuildDelay(260));
        // A hidden/rapidly reopened window postpones Build; only an actual build takes it.
        Assert.True(gate.Pending);
        Assert.True(gate.TakeBuild());
        Assert.False(gate.TakeBuild());
        Assert.Equal(1, gate.BuildDelay(1));
        Assert.True(gate.MarkReleased(12));
        gate.Reset(); // theme change/unload must not leave a delayed rebuild behind
        Assert.False(gate.Pending);
    }
}
