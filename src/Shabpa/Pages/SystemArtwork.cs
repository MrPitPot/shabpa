using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Shabpa.Kit;

namespace Shabpa.Pages;

internal static class SystemArtwork
{
    public static GlassCard Apply(GlassCard card, string scene, double opacity = .56)
    {
        DashboardArt.Apply(card, "system", scene, Ui.Theme.Light ? opacity * .32 : opacity, atEnd: true);
        return card;
    }

    public static void Heading(StackPanel body, string icon, string tint, string? title = null)
    {
        if (title is not null)
        {
            body.Children.Insert(0, TitleRow(NetParts.Title(title), icon, tint));
        }
        else if (body.Children.Count > 0 && body.Children[0] is TextBlock heading)
        {
            body.Children.RemoveAt(0);
            body.Children.Insert(0, TitleRow(heading, icon, tint));
        }
    }

    public static FrameworkElement TitleRow(TextBlock title, string icon, string tint)
    {
        var badge = new IconBadge("system-" + icon, tint, 34, 18, 10)
        {
            Margin = new Thickness(0, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var row = new DockPanel();
        row.Children.Add(badge);
        title.VerticalAlignment = VerticalAlignment.Center;
        title.TextWrapping = TextWrapping.Wrap;
        row.Children.Add(title);
        return row;
    }

    public static Border OverlayScene(double opacity)
    {
        var image = new ImageBrush(DashboardArt.Load("system", "overlay")) { Stretch = Stretch.UniformToFill, Opacity = opacity };
        image.Freeze();
        return new Border
        {
            Background = Brushes.Black, CornerRadius = new CornerRadius(14), IsHitTestVisible = false,
            Child = new Border { Background = image, CornerRadius = new CornerRadius(14) },
        };
    }
}
