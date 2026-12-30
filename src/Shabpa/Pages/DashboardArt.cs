using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Shabpa.Kit;
using Shabpa.Core;

namespace Shabpa.Pages;

internal static class DashboardArt
{
    private static readonly ResourceBudget<(string Folder, string Name, int Width), BitmapImage> Pictures = new();
    internal static void Trim() => Pictures.Trim(0);

    private sealed class Decoration(FrameworkElement element, DependencyProperty property)
    {
        internal WeakReference<FrameworkElement> Element { get; } = new(element);
        internal DependencyProperty Property { get; } = property;
        internal long? HiddenAt = Environment.TickCount64;
    }
    private static readonly List<Decoration> Decorations = [];

    internal static void TrimInactive(bool includeHiddenWindow, long? at = null)
    {
        var now = at ?? Environment.TickCount64;
        var released = false;
        for (var i = Decorations.Count - 1; i >= 0; i--)
        {
            var entry = Decorations[i];
            if (!entry.Element.TryGetTarget(out var element)) { Decorations.RemoveAt(i); continue; }
            if (!element.Dispatcher.CheckAccess() || entry.HiddenAt is not { } hidden) continue;
            var shown = Window.GetWindow(element) is { IsVisible: true, WindowState: not WindowState.Minimized };
            if (!VisualLifetime.CanReleaseArt(element.IsVisible, element.IsLoaded, shown, includeHiddenWindow, now - hidden) ||
                element.GetValue(entry.Property) is not ImageBrush) continue;
            element.ClearValue(entry.Property);
            released = true;
        }
        if (released) Pictures.Trim(0);
    }

    public static BitmapImage Load(string folder, string name)
    {
        var low = Hub.I?.Settings.LowMemory == true;
        var width = ArtworkBudget.DashboardWidth(low);
        var key = (folder, name, width);
        var limit = ArtworkBudget.DashboardCache(low);
        Pictures.Trim(limit);
        if (!Pictures.TryGet(key, out var picture))
        {
            // Normal retains source resolution; low mode decodes only decorative dashboard artwork at 640px.
            using var stream = Application.GetResourceStream(new Uri($"pack://application:,,,/Shabpa;component/Assets/{folder}/{name}.jpg"))!.Stream;
            picture = new BitmapImage();
            picture.BeginInit();
            picture.StreamSource = stream;
            if (width > 0) picture.DecodePixelWidth = width;
            picture.CacheOption = BitmapCacheOption.OnLoad;
            picture.EndInit();
            picture.Freeze();
            Pictures.Put(key, picture, ArtworkBudget.DecodedBytes(picture.PixelWidth, picture.PixelHeight, picture.Format.BitsPerPixel), limit);
        }
        return picture;
    }

    // Own the visual reference as well as the bounded static cache. Never decode artwork for a
    // card created by a collapsed gallery. First visible load is synchronous (same quality);
    // after an idle release reload on the dispatcher, as in the existing restore path.
    internal static void ApplyBackground(FrameworkElement element, DependencyProperty property,
        string folder, string name, double opacity, bool atEnd = false)
    {
        var entry = new Decoration(element, property);
        Decorations.Add(entry);
        bool loadedOnce = false, pending = false;
        void ShowArtwork()
        {
            if (!element.IsLoaded || !element.IsVisible || element.GetValue(property) is not null) return;
            try
            {
                var brush = new ImageBrush(Load(folder, name)) { Stretch = Stretch.UniformToFill, Opacity = opacity };
                if (atEnd) brush.RelativeTransform = new ScaleTransform(-1, 1, .5, .5);
                brush.Freeze();
                element.SetValue(property, brush);
                loadedOnce = true;
            }
            catch (Exception ex) { Log.Diagnostic("dashboard artwork reload: " + ex.GetType().Name); }
        }
        void VisibilityChanged()
        {
            if (!element.IsLoaded || !element.IsVisible) { entry.HiddenAt ??= Environment.TickCount64; return; }
            entry.HiddenAt = null;
            if (element.GetValue(property) is not null || pending) return;
            if (!loadedOnce) { ShowArtwork(); return; }
            pending = true;
            element.Dispatcher.BeginInvoke(() =>
            {
                pending = false;
                ShowArtwork();
            }, System.Windows.Threading.DispatcherPriority.Background);
        }
        element.Loaded += (_, _) => VisibilityChanged();
        element.Unloaded += (_, _) => entry.HiddenAt ??= Environment.TickCount64;
        element.IsVisibleChanged += (_, _) => VisibilityChanged();
        VisibilityChanged();
    }

    public static void Apply(GlassCard card, string folder, string name, double opacity, bool atEnd = false)
    {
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
        var decoration = new Border
        {
            CornerRadius = card.CornerRadius, OpacityMask = shade,
            IsHitTestVisible = false,
        };
        ApplyBackground(decoration, Border.BackgroundProperty, folder, name, opacity, atEnd);
        surface.Children.Add(decoration);
        surface.Children.Add(new Border { Padding = padding, Child = content });
        card.Child = surface;
    }
}
