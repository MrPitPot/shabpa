namespace Shabpa.Core;

internal enum DeskPose { Standing, Hop, Flying, Landing, Perched, Held, Thrown, Impact, Sulking }

// The Pro rig uses a uniform 100 x 120 viewbox, bottom-centred in a transparent HWND.
// The folded silhouette runs from the cap to the underside of both 12 x 6 feet.
// Simulation uses the visible box. Only the final HWND position includes padding.
internal readonly record struct DeskFootprint(int Left, int Top, int Width, int Height)
{
    internal const double VisualPad = 80, HostWidth = 108 + 2 * VisualPad, HostHeight = 104 + 2 * VisualPad, ArtWidth = 76, ArtHeight = 90;
    internal static bool Hit(double x, double y, double dpi)
    {
        // Keep only the original owl interaction rectangle, excluding artwork overflow.
        x /= dpi; y /= dpi;
        return x >= (HostWidth - ArtWidth) / 2 && x < (HostWidth + ArtWidth) / 2 &&
            y >= HostHeight - VisualPad - ArtHeight && y < HostHeight - VisualPad;
    }
    internal static DeskFootprint At(double dpi)
    {
        double unit = Math.Min(ArtWidth / 100, ArtHeight / 120);
        int X(double x) => (int)Math.Round((HostWidth / 2 + (x - 50) * unit) * dpi);
        double Y(double y) => (HostHeight - VisualPad - (120 - y) * unit) * dpi;
        int top = (int)Math.Round(Y(18));
        int foot = (int)Math.Round(Y(107 + 6)); // lower tangent of the feet, excluding the shadow
        return new(X(4), top, X(96) - X(4), foot - top);
    }

    internal (int x,int y) Host(Pt p) => ((int)Math.Round(p.X) - Left, (int)Math.Round(p.Y) - Top);
}

internal static class DeskSpace
{
    internal static bool Dragged(Pt start, Pt current, double scale) => Pt.Distance(start, current) >= 5 * scale;
    internal static bool Thrown(double vx, double vy, double scale) => Math.Sqrt(vx * vx + vy * vy) >= 380 * scale;

    internal static bool Covers(PxBox front, PxBox screen) => front.X <= screen.X && front.Y <= screen.Y &&
        front.Right >= screen.Right && front.Bottom >= screen.Bottom;

    internal static Pt? Perch(PxBox window, PxBox work, int width, int height, double scale)
    {
        // Leave both ends free, including custom and RTL caption controls.
        int margin = (int)Math.Ceiling(165 * scale);
        var left = Math.Max(window.X + margin, work.X);
        var right = Math.Min(window.Right - margin, work.Right) - width;
        int y = window.Y - height;
        return right >= left && y >= work.Y && window.Y < work.Bottom ? new Pt((left + right) / 2, y) : null;
    }

    internal static Pt Fit(Pt pos, PxBox work, int width, int height) =>
        new(Math.Clamp(pos.X, work.X, Math.Max(work.X, work.Right - width)),
            Math.Clamp(pos.Y, work.Y, Math.Max(work.Y, work.Bottom - height)));

    // Open a shared edge only where the owl's full cross-section can pass through.
    internal static void Bounds(DeskBody body, PxBox work, int w, int h, Func<int,int,PxBox> at)
    {
        body.MinX = work.X; body.MaxX = work.Right - w;
        body.MinY = work.Y; body.Floor = work.Bottom - h;
        int x = (int)body.X, y = (int)body.Y;
        bool FitsY(PxBox b) => y >= b.Y && y + h <= b.Bottom;
        bool FitsX(PxBox b) => x >= b.X && x + w <= b.Right;
        if (x < work.X + 120 && at(work.X - 1, y + h/2) is var l && l.Right == work.X && FitsY(l)) body.MinX = l.X;
        if (x + w > work.Right - 120 && at(work.Right, y + h/2) is var r && r.X == work.Right && FitsY(r)) body.MaxX = r.Right - w;
        if (y < work.Y + 120 && at(x + w/2, work.Y - 1) is var t && t.Bottom == work.Y && FitsX(t)) body.MinY = t.Y;
        if (y + h > work.Bottom - 120 && at(x + w/2, work.Bottom) is var b && b.Y == work.Bottom && FitsX(b)) body.Floor = b.Bottom - h;
    }
}
