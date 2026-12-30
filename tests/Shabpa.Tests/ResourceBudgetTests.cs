using Xunit;
using Shabpa.Core;

namespace Shabpa.Tests;

public sealed class ResourceBudgetTests
{
    [Fact]
    public void Cache_is_bounded_by_bytes_and_retains_most_recently_used_asset()
    {
        var cache = new ResourceBudget<string, string>();
        cache.Put("a", "A", 3, 10);
        cache.Put("b", "B", 3, 10);
        cache.Put("c", "C", 3, 10);
        Assert.True(cache.TryGet("a", out var a));
        Assert.Equal("A", a);
        cache.Put("d", "D", 4, 10);
        Assert.False(cache.TryGet("b", out _));
        Assert.True(cache.TryGet("a", out _));
        Assert.True(cache.TryGet("c", out _));
        Assert.True(cache.TryGet("d", out _));
        Assert.Equal(10, cache.Bytes);
        Assert.Equal(3, cache.Count);
    }

    [Fact]
    public void Oversized_items_are_not_retained_and_replacement_is_counted_once()
    {
        var cache = new ResourceBudget<string, string>();
        cache.Put("a", "A", 4, 10);
        cache.Put("a", "A2", 2, 10);
        Assert.Equal(2, cache.Bytes);
        Assert.Equal(1, cache.Count);
        cache.Put("tooBig", "B", 12, 10);
        Assert.False(cache.TryGet("tooBig", out _));
        Assert.Equal(2, cache.Bytes);
        cache.Trim(0);
        Assert.Equal(0, cache.Count);
        Assert.Equal(0, cache.Bytes);
    }

    [Fact]
    public void Switching_many_themes_and_resize_variants_cannot_expand_the_cache_without_bound()
    {
        var cache = new ResourceBudget<int, object>();
        long item = ArtworkBudget.DecodedBytes(960, 540, 24);
        for (int i = 0; i < 1_000; ++i)
        {
            cache.Put(i, new object(), item, ArtworkBudget.LowBytes);
            Assert.InRange(cache.Bytes, 0L, ArtworkBudget.LowBytes);
        }
        Assert.Equal(3, cache.Count);
        cache.Trim(0);
        Assert.Equal(0L, cache.Bytes);
    }

    [Fact]
    public void All_new_artwork_caches_remain_bounded_under_repeated_theme_and_outfit_changes()
    {
        var bytes = ArtworkBudget.DecodedBytes(768, 768, 32);
        var limits = new[] { ArtworkBudget.DashboardBytes, ArtworkBudget.BoofiLayerBytes,
            ArtworkBudget.BoofiCompositeBytes, ArtworkBudget.ShadowBytes };
        foreach (var limit in limits)
        {
            var cache = new ResourceBudget<int, object>();
            for (int i = 0; i < 512; i++)
                cache.Put(i, new object(), bytes, limit);
            Assert.InRange(cache.Bytes, 1, limit);
            Assert.True(cache.TryGet(511, out _));
            Assert.False(cache.TryGet(0, out _));
            cache.Trim(0);
            Assert.Equal(0L, cache.Bytes);
        }
    }

    [Theory]
    [InlineData(320, 320)]
    [InlineData(500, 640)]
    [InlineData(1280, 960)]
    [InlineData(1920, 960)]
    [InlineData(3840, 960)]
    public void Low_memory_decodes_only_the_needed_pixels_with_a_fixed_ceiling(int pixels, int expected) =>
        Assert.Equal(expected, ArtworkBudget.PlateWidth(pixels, true));

    [Fact]
    public void Low_only_decorative_budget_changes_leave_normal_dimensions_and_caps_unchanged()
    {
        Assert.Equal(0, ArtworkBudget.DashboardWidth(false));
        Assert.Equal(640, ArtworkBudget.DashboardWidth(true));
        Assert.Equal(ArtworkBudget.DashboardBytes, ArtworkBudget.DashboardCache(false));
        Assert.Equal(4L * 1024 * 1024, ArtworkBudget.DashboardCache(true));
        Assert.Equal(ArtworkBudget.BoofiLayerBytes, ArtworkBudget.BoofiLayerCache(false));
        Assert.Equal(ArtworkBudget.BoofiCompositeBytes, ArtworkBudget.BoofiCompositeCache(false));
        Assert.Equal(6L * 1024 * 1024, ArtworkBudget.BoofiLayerCache(true));
        Assert.Equal(3L * 1024 * 1024, ArtworkBudget.BoofiCompositeCache(true));
        Assert.Equal(768, ArtworkBudget.BoofiDecode(768, false));
        Assert.Equal(448, ArtworkBudget.BoofiDecode(768, true));
        Assert.Equal(224, ArtworkBudget.BoofiDecode(224, true));
        Assert.Equal(2.0, ArtworkBudget.BoofiDpi(2, false));
        Assert.Equal(1.0, ArtworkBudget.BoofiDpi(2, true));
        Assert.True(ArtworkBudget.DecodedBytes(448,448,32) < ArtworkBudget.DecodedBytes(768,768,32)/2);
    }

    [Fact]
    public void Low_memory_budget_and_decoded_pixel_estimate_are_substantially_lower()
    {
        Assert.Equal(0, ArtworkBudget.PlateWidth(3840, false)); // original source resolution
        Assert.Equal(1600, ArtworkBudget.PlateWidth(1440, false));
        Assert.True(ArtworkBudget.LowBytes < ArtworkBudget.StandardBytes / 4);
        Assert.Equal(320, ArtworkBudget.ThumbWidth(true));
        Assert.Equal(0, ArtworkBudget.ThumbWidth(false));
        var full = ArtworkBudget.DecodedBytes(2400, 1350, 24);
        var reduced = ArtworkBudget.DecodedBytes(960, 540, 24);
        Assert.Equal(12_960_000, full);
        Assert.Equal(2_073_600, reduced);
        Assert.True(reduced < full / 5); // same aspect ratio, not a claim about whole-process working set
    }
}
