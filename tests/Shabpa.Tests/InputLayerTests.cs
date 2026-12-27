using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Xunit;

namespace Shabpa.Tests;

public class InputLayerTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FadingLayerReleasesHitBeforeAnimationCompletes(bool tab)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                ButtonBase control = tab ? new RadioButton() : new Button();
                var target = new Border { Background = Brushes.White, Child = control };
                var layer = new Border { Background = Brushes.Transparent, Opacity = 0 };
                var grid = new Grid { Children = { target, layer } };
                grid.Measure(new Size(120, 60));
                grid.Arrange(new Rect(0, 0, 120, 60));
                // InputHitTest honors IsHitTestVisible during the fade, as mouse input does.
                DependencyObject Hit() => (DependencyObject)grid.InputHitTest(new Point(20, 20));
                InputLayer.Show(layer);
                Assert.Same(layer, Hit());
                Assert.True(InputLayer.BeginClose(layer));
                Assert.False(InputLayer.BeginClose(layer));
                var hit = Hit();
                Assert.True(hit == target || target.IsAncestorOf(hit));
                Assert.True(control.IsEnabled);
                InputLayer.Show(layer);
                Assert.Same(layer, Hit());
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)));
        Assert.Null(failure);
    }
}
