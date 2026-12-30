using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Shabpa.Pages;
using Xunit;

namespace Shabpa.Tests;

[Collection("Wpf")]
public class VisualIdleWpfTests
{
    private static Window OffScreen(UIElement content) => new()
    {
        Content = content, Width = 820, Height = 420, ShowActivated = false, ShowInTaskbar = false,
        WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = -30000,
    };

    [Fact]
    public void Collapsed_art_is_lazy_and_comes_back_at_original_resolution()
    {
        StaRunner.Run(() =>
        {
            StaRunner.EnsureApp();
            var art = new Border { Height = 220, Visibility = Visibility.Collapsed };
            DashboardArt.ApplyBackground(art, Border.BackgroundProperty, "tools", "reward-shop", .56);
            var window = OffScreen(art);
            try
            {
                window.Show();
                StaRunner.Pump(30);
                Assert.Null(art.Background);
                art.Visibility = Visibility.Visible;
                StaRunner.Pump(30);
                var initial = Assert.IsType<BitmapImage>(Assert.IsType<ImageBrush>(art.Background).ImageSource);
                var width = initial.PixelWidth;
                var height = initial.PixelHeight;
                art.Visibility = Visibility.Collapsed;
                DashboardArt.TrimInactive(includeHiddenWindow: false, Environment.TickCount64 + 60_000);
                Assert.Null(art.Background);
                art.Visibility = Visibility.Visible;
                StaRunner.Pump(100);
                var restored = Assert.IsType<BitmapImage>(Assert.IsType<ImageBrush>(art.Background).ImageSource);
                Assert.Equal(width, restored.PixelWidth);
                Assert.Equal(height, restored.PixelHeight);
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public void Interrupted_entrance_owns_its_cache_and_hidden_gallery_tiles_drop_theirs()
    {
        StaRunner.Run(() =>
        {
            StaRunner.EnsureApp();
            var panel = new StackPanel();
            var entrance = new Border { Height = 100 };
            var tile = new Border { Height = 100 };
            panel.Children.Add(entrance);
            panel.Children.Add(tile);
            BoofiArt.Cache(tile);
            var window = OffScreen(panel);
            var old = Motion.TestOverride;
            try
            {
                window.Show();
                StaRunner.Pump(40);
                Assert.IsType<BitmapCache>(tile.CacheMode);
                tile.Visibility = Visibility.Collapsed;
                Assert.Null(tile.CacheMode);
                tile.Visibility = Visibility.Visible;
                Assert.IsType<BitmapCache>(tile.CacheMode);

                Motion.TestOverride = true;
                if (!Motion.RichEnabled) return; // software-only fallback intentionally has no cache
                Motion.Rise(entrance, 0, seconds: 30);
                var first = Assert.IsType<BitmapCache>(entrance.CacheMode);
                Motion.Rise(entrance, 0, seconds: 30);
                Assert.IsType<BitmapCache>(entrance.CacheMode);
                Assert.NotSame(first, entrance.CacheMode);
                entrance.Visibility = Visibility.Collapsed;
                Assert.Null(entrance.CacheMode);
                Assert.Equal(1, entrance.Opacity);
                entrance.Visibility = Visibility.Visible;
                Motion.Rise(entrance, 0, seconds: 30);
                window.Hide();
                Motion.ReleaseHiddenRises(window);
                Assert.Null(entrance.CacheMode);
                Assert.Equal(1, entrance.Opacity);
            }
            finally { Motion.TestOverride = old; window.Close(); }
        });
    }

    [Fact]
    public void Weather_particles_release_only_after_detach_and_rebuild_on_return()
    {
        StaRunner.Run(() =>
        {
            StaRunner.EnsureApp();
            var scene = new WeatherScene { Width = 640, Height = 260 };
            var window = OffScreen(scene);
            try
            {
                window.Show();
                scene.Set(Shabpa.Core.Sky.Rain, true);
                StaRunner.Pump(50);
                Assert.True(scene.HasVisuals);
                Assert.False(scene.ReleaseDetachedVisuals());
                window.Content = null;
                StaRunner.Pump(50);
                Assert.True(scene.ReleaseDetachedVisuals());
                Assert.False(scene.HasVisuals);
                scene.Set(Shabpa.Core.Sky.Snow, false); // keep forecast condition without allocating hidden particles
                Assert.False(scene.HasVisuals);
                window.Content = scene;
                StaRunner.Pump(50);
                Assert.True(scene.HasVisuals);
            }
            finally { window.Close(); }
        });
    }
}
