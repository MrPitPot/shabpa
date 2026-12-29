namespace Shabpa.Kit;

/// <summary>Pure, testable timing and gating for the shared click feel.</summary>
internal static class TactileProfile
{
    internal const double PressScale = .975;
    internal const double PressDepth = 1.25;
    internal const int PressMs = 90;
    internal const int ReleaseMs = 135;

    internal static bool CanAnimate(bool enabled, bool loaded, bool visible, bool usable, bool richMotion) =>
        enabled && loaded && visible && usable && richMotion;

    internal static (double Scale, double Depth) ReleaseStart(double scale, double depth) =>
        (Math.Min(.99, scale), Math.Max(.4, depth));

    internal static bool IsDuplicateClick(double sincePressMs) =>
        sincePressMs >= 0 && sincePressMs < ReleaseMs + 80;
}
