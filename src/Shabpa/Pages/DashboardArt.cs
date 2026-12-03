using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Shabpa.Kit;

namespace Shabpa.Pages;

internal static class DashboardArt
{
    private static readonly Dictionary<(string Folder, string Name), BitmapImage> Pictures = [];

    public static BitmapImage Load(string folder, string name)
    {
        var key = (folder, name);
        if (!Pictures.TryGetValue(key, out var picture))
        {
            picture = new BitmapImage(new Uri($"pack://application:,,,/Shabpa;component/Assets/{folder}/{name}.jpg"));
            picture.Freeze();
            Pictures.Add(key, picture);
        }
        return picture;
    }

    public static void Apply(GlassCard card, string folder, string name, double opacity, bool atEnd = false)
    {
        var artwork = new ImageBrush(Load(folder, name)) { Stretch = Stretch.UniformToFill, Opacity = opacity };
        if (atEnd) artwork.RelativeTransform = new ScaleTransform(-1, 1, .5, .5);
        artwork.Freeze();
        var shade = new LinearGradientBrush(Color.FromArgb(105, 0, 0, 0), Colors.Black, new Point(0, 0), new Point(1, .2));
        if (atEnd)
        {
            shade.StartPoint = new Point(0, .5);
            shade.EndPoint = new Point(1, .5);
            shade.GradientStops[0].Color = Colors.Transparent;
            shade.GradientStops.Insert(1, new GradientStop(Color.FromArgb(28, 0, 0, 0), .48));
            shade.GradientStops.Insert(2, new GradientStop(Colors.Black, .88));
        }
        shade.Freeze();
        var content = card.Child;
        var padding = card.Padding;
        card.Child = null;
        card.Padding = new Thickness(0);
        var surface = new Grid();
        surface.Children.Add(new Border
        {
            CornerRadius = card.CornerRadius, Background = artwork, OpacityMask = shade,
            IsHitTestVisible = false,
        });
        surface.Children.Add(new Border { Padding = padding, Child = content });
        card.Child = surface;
    }
}
