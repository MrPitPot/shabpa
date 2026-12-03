using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Shabpa.Kit;

namespace Shabpa.Pages;

internal static class SectionArtwork
{
    public static GlassCard Apply(GlassCard card, string scene, double opacity = .62)
    {
        DashboardArt.Apply(card, "tools", scene, Ui.Theme.Light ? opacity * .32 : opacity, atEnd: true);
        return card;
    }

    public static void Card(GlassCard card, StackPanel body, string scene, string tint)
    {
        Heading(body, scene, tint);
        Apply(card, scene);
    }

    public static void Heading(StackPanel body, string icon, string tint)
    {
        if (body.Children.Count == 0 || body.Children[0] is not TextBlock title) return;

        body.Children.RemoveAt(0);
        var badge = new IconBadge("tools-" + icon, tint, 34, 18, 10)
        {
            Margin = new Thickness(0, 0, 10, 0),
        };
        title.TextWrapping = TextWrapping.Wrap;
        title.VerticalAlignment = VerticalAlignment.Center;
        body.Children.Insert(0, new DockPanel { Children = { badge, title } });
    }

    public static FrameworkElement Top(FrameworkElement card)
    {
        card.VerticalAlignment = VerticalAlignment.Top;
        return card;
    }

    public static Border OverlayMap()
    {
        var brush = new ImageBrush(DashboardArt.Load("tools", "overlay-layout"))
        {
            Stretch = Stretch.UniformToFill,
            Opacity = .56,
        };
        brush.Freeze();
        return new Border
        {
            Background = Brushes.Black,
            CornerRadius = new CornerRadius(12),
            IsHitTestVisible = false,
            Child = new Border { Background = brush, CornerRadius = new CornerRadius(12) },
        };
    }
}
