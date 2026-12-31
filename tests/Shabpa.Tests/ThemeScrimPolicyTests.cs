using Xunit;
using Shabpa.Core;

namespace Shabpa.Tests;

public class ThemeScrimPolicyTests
{
    [Theory]
    [InlineData(214, .12)]
    [InlineData(480, .36)]
    [InlineData(720, .64)]
    [InlineData(1080, .68)]
    [InlineData(2160, .66)]
    public void MergedTintMatchesSeparateSourceOverVeils(int height, double dim)
    {
        Assert.True(ThemeScrimPolicy.TryVerticalStops(height, dim, out var stops));
        Assert.Equal(4, stops.Length);
        var lower = ThemeScrimPolicy.AlphaByte(dim);
        // Sample every scan line, both where the sidebar overlaps and where it doesn't.
        for (var y = 0; y <= height; y++)
        {
            var header = ThemeScrimPolicy.AlphaByte(ThemeScrimPolicy.HeaderAlpha) * Math.Clamp(1 - y / ThemeScrimPolicy.HeaderHeight, 0, 1);
            var footer = ThemeScrimPolicy.AlphaByte(ThemeScrimPolicy.FooterAlpha) * Math.Clamp(1 - (height - y) / ThemeScrimPolicy.FooterHeight, 0, 1);
            var original = 255 - (255 - lower) * (1 - header / 255) * (1 - footer / 255);
            var offset = y / (double)height;
            var merged = (double)stops[0].Alpha;
            for (var j = 1; j < stops.Length; j++)
            {
                var right = stops[j];
                if (offset > right.Offset) continue;
                var left = stops[j - 1];
                var span = right.Offset - left.Offset;
                var t = span > 0 ? (offset - left.Offset) / span : 1;
                merged = left.Alpha + t * (right.Alpha - left.Alpha);
                break;
            }
            foreach (var side in new[] { 0d, .23, .78 })
            {
                // Source-over with the same RGB for the sidebar is commutative.
                var oldAtSide = 255 - (255 - original) * (1 - side);
                var newAtSide = 255 - (255 - merged) * (1 - side);
                Assert.InRange(Math.Abs(oldAtSide - newAtSide), 0, 1);
            }
        }
    }

    [Theory]
    [InlineData(80)]
    [InlineData(213)]
    [InlineData(0)]
    [InlineData(double.NaN)]
    public void OverlappingOrInvalidHeightKeepsOriginalScrim(double height)
    {
        Assert.False(ThemeScrimPolicy.TryVerticalStops(height, .64, out var stops));
        Assert.Empty(stops);
    }
}
