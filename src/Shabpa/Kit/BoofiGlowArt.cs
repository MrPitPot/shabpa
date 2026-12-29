using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;
using Shabpa.Core;

namespace Shabpa.Kit;

// Visual-only drawing. All original outfit art and animations are retained.
internal static class BoofiGlowArt
{
    internal static (Rect Bounds, Brush Brush)? Shape(string file, double left, double top, double side)
    {
        if (BoofiGlow.For(file) is not { } g) return null;
        var unit = side / 768;
        var bounds = new Rect(left + (g.X - g.Radius) * unit, top + (g.Y - g.Radius) * unit,
            2 * g.Radius * unit, 2 * g.Radius * unit);
        Color C(double opacity) => Color.FromArgb((byte)Math.Round(g.A * opacity), g.R, g.G, g.B);
        var brush = new RadialGradientBrush { Center = new(.5, .5), GradientOrigin = new(.5, .5), RadiusX = .5, RadiusY = .5,
            GradientStops = new GradientStopCollection {
                new(C(1), 0), new(C(.86), .16), new(C(.66), .32), new(C(.48), .49),
                new(C(.28), .66), new(C(.10), .84), new(C(0), 1)
            }};
        brush.Freeze();
        return (bounds, brush);
    }

    // Some original lantern sprites have a spark at the bitmap edge. Fade only
    // the outer 4% so particles don't end in a rectangular hard line.
    internal static LinearGradientBrush EdgeMask(bool horizontal)
    {
        var b = new LinearGradientBrush(Colors.White, Colors.Transparent, 0)
        {
            StartPoint = new(0, 0), EndPoint = horizontal ? new(1, 0) : new(0, 1),
            GradientStops = new GradientStopCollection { new(Colors.White, 0), new(Colors.White, .96), new(Colors.Transparent, 1) }
        };
        b.Freeze();
        return b;
    }
}
