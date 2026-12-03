using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;
using Shabpa.Core;

namespace Shabpa.Pages;

internal static class WeatherArt
{
    public static Path Glyph(string name, double size, Brush tint) => new()
    {
        Data = (Geometry)Application.Current.FindResource($"Wx.{name}"),
        Stroke = tint, StrokeThickness = 1.65,
        StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
        Width = size, Height = size, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false,
    };

    public static Path Condition(int code, bool day, double size, bool onSky = false)
    {
        var (icon, tint) = WeatherCodes.SkyOf(code) switch
        {
            Sky.Clear => (day ? "Sun" : "Moon", "Gold"),
            Sky.PartlyCloudy => (day ? "Partly" : "Cloud", day ? "Gold" : "HueA"),
            Sky.Fog => ("Fog", "Muted"),
            Sky.Drizzle or Sky.Rain or Sky.Showers => ("Rain", "HueB"),
            Sky.Snow => ("Snow", "HueB"),
            Sky.Thunder => ("Thunder", "Gold"),
            _ => ("Cloud", "HueA"),
        };
        return Glyph(icon, size, onSky ? (tint == "Gold" ? Brushes.PeachPuff : Brushes.LightCyan) : Ui.Live(tint));
    }

    public static LinearGradientBrush Fade(Color start, Color end)
    {
        var brush = new LinearGradientBrush(start, end, new Point(0, 0), new Point(1, 0));
        brush.Freeze();
        return brush;
    }
}
