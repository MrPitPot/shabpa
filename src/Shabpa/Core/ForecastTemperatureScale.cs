using System;
using System.Collections.Generic;

namespace Shabpa.Core;

/// <summary>One shared scale for the displayed daily lows/highs, independent of UI language and width.</summary>
public readonly record struct ForecastTemperatureScale(double Minimum, double Maximum)
{
    private static bool Valid(double low, double high) =>
        double.IsFinite(low) && double.IsFinite(high) && low <= high;

    public static ForecastTemperatureScale? From(IEnumerable<(double Low, double High)> days)
    {
        double min = double.PositiveInfinity, max = double.NegativeInfinity;
        foreach (var (low, high) in days)
        {
            if (!Valid(low, high)) continue;
            min = Math.Min(min, low);
            max = Math.Max(max, high);
        }
        return Valid(min, max) ? new(min, max) : null;
    }

    public TemperatureBar? Describe(double low, double high, bool rightToLeft)
    {
        if (!Valid(Minimum, Maximum) || !Valid(low, high) || low < Minimum || high > Maximum)
            return null;
        // A completely flat forecast is a point at the middle, not a false full-width range.
        static double Fraction(double value, double min, double max)
        {
            if (min == max) return .5;
            double span = max - min;
            // Even an extreme but finite range must not yield an invalid WPF dimension.
            if (!double.IsFinite(span))
            {
                double scale = Math.Max(Math.Abs(min), Math.Abs(max));
                return Math.Clamp((value / scale - min / scale) / (max / scale - min / scale), 0, 1);
            }
            return Math.Clamp((value - min) / span, 0, 1);
        }
        return new TemperatureBar(Fraction(low, Minimum, Maximum), Fraction(high, Minimum, Maximum), rightToLeft);
    }
}

/// <summary>The left/right properties are physical screen coordinates; fractions remain exact forecast data.</summary>
public readonly record struct TemperatureBar(double LowFraction, double HighFraction, bool RightToLeft)
{
    public double Left => RightToLeft ? 1 - HighFraction : LowFraction;
    public double Right => RightToLeft ? 1 - LowFraction : HighFraction;
    public double LeftColorFraction => RightToLeft ? HighFraction : LowFraction;
    public double RightColorFraction => RightToLeft ? LowFraction : HighFraction;
    public double AnimationOrigin => RightToLeft ? 1 : 0;

    public (double Left, double Width) Pixels(double available)
    {
        if (!double.IsFinite(available) || available <= 0) return (0, 0);
        double start = Math.Clamp(Left, 0, 1) * available;
        double end = Math.Clamp(Right, 0, 1) * available;
        double width = Math.Max(0, end - start);
        // Keep a point or subpixel range visible without changing its underlying fractions.
        double marker = Math.Min(3, available);
        if (width >= marker) return (start, width);
        return (Math.Clamp((start + end - marker) / 2, 0, available - marker), marker);
    }
}
