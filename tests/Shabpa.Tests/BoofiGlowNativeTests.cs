using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Shabpa.Kit;

namespace Shabpa.Tests;

public class BoofiGlowNativeTests
{
    [Theory]
    [InlineData(false, 1.0)]
    [InlineData(true, .75)]
    public void ActualOwlRendersGlowOutsideLayoutWithoutExtendingHitArea(bool desktop, double scale)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var stage = new Canvas { Width = 260, Height = 260 };
                var owl = new BidarOwl { Width = 100 * scale, Height = 120 * scale, Still = true };
                if (desktop) owl.EnableDesktopTurn();
                owl.ShowLook(new Dictionary<string, string> { ["lantern"] = "ln-blue" });
                Canvas.SetLeft(owl, 30); Canvas.SetTop(owl, 30);
                stage.Children.Add(owl);
                stage.Measure(new Size(260, 260)); stage.Arrange(new Rect(0, 0, 260, 260)); stage.UpdateLayout();
                var bitmap = new RenderTargetBitmap(260, 260, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(stage);
                var p = new byte[4];
                var x = (int)(30 + 136 * scale); var y = (int)(30 + 98 * scale);
                bitmap.CopyPixels(new Int32Rect(x, y, 1, 1), p, 4, 0);
                Assert.True(p[3] > 0, "the halo must remain visible past the original bitmap and owl width");
                Assert.Null(stage.InputHitTest(new Point(x, y)));
                Assert.Equal(100 * scale, owl.ActualWidth, 3);
            }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(15)));
        if (error is not null) ExceptionDispatchInfo.Capture(error).Throw();
    }

    [Theory]
    [InlineData("ln-blue_b.png")]
    [InlineData("ln-moon_b.png")]
    [InlineData("ln-jar_b.png")]
    [InlineData("ln-plasma_b.png")]
    [InlineData("ln-phoenix_b.png")]
    [InlineData("ln-sun_b.png")]
    public void HaloIsContinuousAcrossOldRightAndBottomCutoffs(string file)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var (bounds, brush) = BoofiGlowArt.Shape(file, 0, 0, 768)!.Value;
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen())
                    dc.DrawEllipse(brush, null, new Point(bounds.X+bounds.Width/2, bounds.Y+bounds.Height/2), bounds.Width/2, bounds.Height/2);
                var bitmap = new RenderTargetBitmap(1024, 1024, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(visual);
                int Alpha(int x, int y)
                {
                    var p = new byte[4];
                    bitmap.CopyPixels(new Int32Rect(x, y, 1, 1), p, 4, 0);
                    return p[3];
                }
                int cx = (int)(bounds.X + bounds.Width / 2), cy = (int)(bounds.Y + bounds.Height / 2);
                Assert.InRange(Math.Abs(Alpha(767, cy) - Alpha(768, cy)), 0, 3);
                Assert.InRange(Math.Abs(Alpha(cx, 767) - Alpha(cx, 768)), 0, 3);
                Assert.True(Alpha(770, cy) > 0);
                Assert.True(Alpha(cx, 770) > 0);
                Assert.Equal(0, Alpha(1020, cy));
                Assert.Equal(0, Alpha(cx, 1020));
            }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(15)));
        if (error is not null) ExceptionDispatchInfo.Capture(error).Throw();
    }
}
