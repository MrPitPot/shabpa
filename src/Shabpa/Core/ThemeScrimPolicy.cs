namespace Shabpa.Core;

/// <summary>Compile the constant tint and disjoint top/bottom veils into one vertical gradient.
/// All veils have the same RGB, so source-over alpha is associative. At ordinary window sizes,
/// only the sidebar needs a second pass. Tiny windows keep the original overlapping treatment.</summary>
internal static class ThemeScrimPolicy
{
    internal const double HeaderHeight = 150;
    internal const double FooterHeight = 64;
    internal const double HeaderAlpha = .62;
    internal const double FooterAlpha = .72;

    internal static byte AlphaByte(double a) => (byte)Math.Round(Math.Clamp(a, 0, 1) * 255);

    internal static byte Over(byte lower, byte upper) => (byte)Math.Round(255 - (255 - lower) * (255 - upper) / 255d);

    internal static bool TryVerticalStops(double height, double baseAlpha, out (double Offset, byte Alpha)[] stops)
    {
        if (!double.IsFinite(height) || height < HeaderHeight + FooterHeight)
        {
            stops = [];
            return false;
        }
        var baseByte = AlphaByte(baseAlpha);
        stops = [(0, Over(baseByte, AlphaByte(HeaderAlpha))), (HeaderHeight / height, baseByte),
                 (1 - FooterHeight / height, baseByte), (1, Over(baseByte, AlphaByte(FooterAlpha)))];
        return true;
    }
}
