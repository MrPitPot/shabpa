namespace Shabpa.Kit;

/// <summary>Pure, testable timing and gating for the shared click feel.</summary>
internal static class TactileProfile
{
    internal const double PressScale = .95;
    internal const double PressDepth = 3;
    internal const int PressMs = 85;
    internal const int ReleaseMs = 140;

    internal static bool CanAnimate(bool enabled, bool loaded, bool visible, bool usable, bool richMotion) =>
        enabled && loaded && visible && usable && richMotion;

    internal static (double Scale, double Depth) ReleaseStart(double scale, double depth) =>
        (Math.Min(.965, scale), Math.Max(2, depth));

    internal static bool IsDuplicateClick(double sincePressMs) =>
        sincePressMs >= 0 && sincePressMs < ReleaseMs + 80;
}
