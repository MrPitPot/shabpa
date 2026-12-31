namespace Shabpa.Core;

/// <summary>Compact, consistent UI motion, with no overshoot or per-frame layout mutation.</summary>
public static class MotionProfile
{
    public const int DrawerMs = 270, PageMs = 320, HeaderMs = 260, HoverMs = 260;
    public const double PageLift = 12, PageScale = .99;
    // The arrow has an explicitly left-to-right local coordinate system; Persian
    // closes to the left and English to the right, while both open downwards.
    public static double DisclosureAngle(bool expanded, bool rightToLeft) => expanded ? 90 : rightToLeft ? 180 : 0;
    public static int DisclosureDuration(double from, double to) =>
        (int)Math.Round(DrawerMs * Math.Clamp(Math.Abs(to - from) / 90, .35, 1));
    public static double Ease(double t)
    {
        if (t <= 0) return 0;
        if (t >= 1) return 1;
        const double damping = 7.5;
        static double Response(double x) => 1 - (1 + damping * x) * Math.Exp(-damping * x);
        return Response(t) / Response(1);
    }
    public static bool CanSnapshot(int width, int height) => width > 0 && height > 0 && (long)width * height <= 350_000;
    public static int StaggerDelay(int index) => Math.Clamp(index, 0, 4) * 18;
}
