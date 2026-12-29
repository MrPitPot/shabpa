using Shabpa.Core;
using Xunit;

namespace Shabpa.Tests;

public sealed class ForecastTemperatureScaleTests
{
    [Fact]
    public void ScaleUsesAllShownValidDaysAndDoesNotStretchEachDaysRangeIndependently()
    {
        var scale = ForecastTemperatureScale.From([(5, 19), (1, 10), (8, 21)])!.Value;
        Assert.Equal(1, scale.Minimum); Assert.Equal(21, scale.Maximum);
        var en = scale.Describe(5, 19, false)!.Value;
        Assert.Equal(.2, en.Left, 10); Assert.Equal(.9, en.Right, 10);
        Assert.Equal(.2, en.LeftColorFraction, 10); Assert.Equal(.9, en.RightColorFraction, 10);
        Assert.Equal(0, en.AnimationOrigin);
        var fa = scale.Describe(5, 19, true)!.Value;
        Assert.Equal(.1, fa.Left, 10); Assert.Equal(.8, fa.Right, 10);
        Assert.Equal(.9, fa.LeftColorFraction, 10); Assert.Equal(.2, fa.RightColorFraction, 10);
        Assert.Equal(1, fa.AnimationOrigin);
        Assert.Equal(en.LowFraction, fa.LowFraction); Assert.Equal(en.HighFraction, fa.HighFraction);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NegativeTemperaturesAndFlatDaysUseFiniteClampedVisibleMarkers(bool rtl)
    {
        var scale = ForecastTemperatureScale.From([(-20, -5), (0, 0), (10, 15)])!.Value;
        var point = scale.Describe(0, 0, rtl)!.Value;
        Assert.Equal(point.Left, point.Right, 10);
        var marker = point.Pixels(100);
        Assert.Equal(3, marker.Width);
        Assert.InRange(marker.Left, 0, 97);
        var fullFlat = ForecastTemperatureScale.From([(-2, -2), (-2, -2)])!.Value.Describe(-2, -2, rtl)!.Value;
        Assert.Equal(.5, fullFlat.Left); Assert.Equal(.5, fullFlat.Right);
        Assert.Equal((48.5, 3d), fullFlat.Pixels(100));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MarkerAtEitherBoundaryNeverOverflowsEvenInVeryNarrowTrack(bool rtl)
    {
        var scale = new ForecastTemperatureScale(0, 10);
        foreach (double day in new[] { 0d, 10d })
        {
            var bar = scale.Describe(day, day, rtl)!.Value;
            foreach (double width in new[] { .5, 2, 10, 500 })
            {
                var pixels = bar.Pixels(width);
                Assert.InRange(pixels.Left, 0, width);
                Assert.InRange(pixels.Width, 0, width);
                Assert.True(pixels.Left + pixels.Width <= width);
            }
        }
    }

    [Fact]
    public void BadRowsDoNotPoisonValidRangeAndNeverInventData()
    {
        Assert.Null(ForecastTemperatureScale.From([]));
        Assert.Null(ForecastTemperatureScale.From([(double.NaN, 10), (30, 1), (1, double.PositiveInfinity)]));
        var scale = ForecastTemperatureScale.From([(double.NaN, 99), (30, 1), (2, 20)])!.Value;
        Assert.Equal(2, scale.Minimum); Assert.Equal(20, scale.Maximum);
        Assert.Null(scale.Describe(10, double.NaN, true));
        Assert.Null(scale.Describe(10, 1, true));
        Assert.Null(scale.Describe(1, 20, false));
        Assert.Equal((0d, 0d), scale.Describe(2, 20, true)!.Value.Pixels(double.NaN));
    }

    [Fact]
    public void ProportionsResizeWithoutRoundingOrOverflow()
    {
        var scale = new ForecastTemperatureScale(0, 100);
        var en = scale.Describe(25, 75, false)!.Value;
        Assert.Equal((50d, 100d), en.Pixels(200));
        Assert.Equal((25d, 50d), en.Pixels(100));
        Assert.Equal((0d, 0d), en.Pixels(0));
        var extreme = new ForecastTemperatureScale(-double.MaxValue, double.MaxValue).Describe(0, double.MaxValue, true)!.Value;
        Assert.Equal(0, extreme.Left); Assert.Equal(.5, extreme.Right, 10);
    }
}
