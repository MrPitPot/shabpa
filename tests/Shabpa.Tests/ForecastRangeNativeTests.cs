using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Shabpa.Pages;

namespace Shabpa.Tests;

/// <summary>Run on Windows: the actual WPF gradient must remain physically correct inside a mirrored parent.</summary>
public class ForecastRangeNativeTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PhysicalGradientAndAlignmentRespectWpfParentFlow(bool rtl)
    {
        Exception? failure = null;
        var worker = new Thread(() =>
        {
            try
            {
                var stage = new Grid { Width = 200, Height = 20, FlowDirection = FlowDirection.LeftToRight };
                var parent = new Grid { FlowDirection = rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight };
                var bar = new ForecastTemperatureScale(0, 20).Describe(0, 20, rtl)!.Value;
                var track = WeatherPage.TemperatureTrack(bar, "temperature", false, Brushes.Black);
                parent.Children.Add(track); stage.Children.Add(parent);
                stage.Measure(new Size(200, 20)); stage.Arrange(new Rect(0, 0, 200, 20)); stage.UpdateLayout();
                var bmp = new RenderTargetBitmap(200, 20, 96, 96, PixelFormats.Pbgra32);
                bmp.Render(stage);
                Color At(int x)
                {
                    var p = new byte[4];
                    bmp.CopyPixels(new Int32Rect(x, 10, 1, 1), p, 4, 0);
                    return Color.FromArgb(p[3], p[2], p[1], p[0]);
                }
                var left = At(20); var right = At(180);
                Assert.True(rtl ? left.R > left.B : left.B > left.R);
                Assert.True(rtl ? right.B > right.R : right.R > right.B);
            }
            catch (Exception ex) { failure = ex; }
        });
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        Assert.True(worker.Join(TimeSpan.FromSeconds(15)));
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
