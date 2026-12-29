using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Shabpa.Kit;

namespace Shabpa.Tests;

[Collection("Wpf")]
public class RoundedControlTests
{
    [Fact]
    public void Every_shared_button_family_has_tactile_surface_and_rounded_focus()
    {
        StaRunner.Run(() =>
        {
            StaRunner.EnsureApp();
            var controls = new (Control Control, string Style)[]
            {
                (new Button(), "Btn"), (new Button(), "BtnPrimary"), (new Button(), "BtnIcon"),
                (new RadioButton(), "Chip"), (new RadioButton(), "Nav"), (new RadioButton(), "SegTab"),
                (new RadioButton(), "DonateChip"), (new CheckBox(), "Check"), (new Switch(), "Switch")
            };
            foreach (var (control, style) in controls)
            {
                control.Style = (Style)Application.Current.FindResource(style);
                control.ApplyTemplate();
                var root = Assert.IsType<Grid>(VisualTreeHelper.GetChild(control, 0));
                Assert.Equal(Colors.Transparent, Assert.IsType<SolidColorBrush>(root.Background).Color);
                Assert.False(TactilePress.GetEnabled(root)); // unchanged hit area
                Assert.True(TactilePress.GetEnabled(Assert.IsAssignableFrom<FrameworkElement>(VisualTreeHelper.GetChild(root, 0))), style);
                Assert.NotNull(control.FocusVisualStyle);
            }
        });
    }

    [Fact]
    public void Native_inputs_keep_required_template_parts_and_rounding()
    {
        StaRunner.Run(() =>
        {
            StaRunner.EnsureApp();
            var resource = Application.Current.Resources;
            var field = new TextBox { Style = (Style)resource["Input"] };
            field.ApplyTemplate();
            Assert.True(((Border)field.Template.FindName("b", field)).CornerRadius.TopLeft >= 12);
            Assert.IsType<ScrollViewer>(field.Template.FindName("PART_ContentHost", field));
            var combo = new ComboBox { Style = (Style)resource["RoundedComboBox"], IsEditable = true };
            combo.ApplyTemplate();
            Assert.IsType<Popup>(combo.Template.FindName("PART_Popup", combo));
            Assert.IsType<TextBox>(combo.Template.FindName("PART_EditableTextBox", combo));
        });
    }

    [Fact]
    public void Press_visual_sinks_and_releases_without_shrinking_the_hit_target()
    {
        StaRunner.Run(() =>
        {
            StaRunner.EnsureApp();
            var previous = Motion.TestOverride;
            Motion.TestOverride = true;
            var button = new Button
            {
                Style = (Style)Application.Current.FindResource("Btn"),
                Content = "Test", Width = 150, Height = 42,
            };
            var window = new Window { ShowActivated = false, ShowInTaskbar = false,
                Left = -30000, Top = -30000, Width = 300, Height = 200, Content = button };
            try
            {
                window.Show();
                button.ApplyTemplate();
                StaRunner.Pump(50);
                var root = Assert.IsType<Grid>(VisualTreeHelper.GetChild(button, 0));
                var surface = (FrameworkElement)VisualTreeHelper.GetChild(root, 0);
                var original = surface.RenderTransform;
                var hitRect = root.RenderSize;
                // A software-only host intentionally does not animate; the other
                // test asserts the disabled path, and native Windows exercises this.
                if (!Motion.RichEnabled) return;
                TactilePress.SetPressed(surface, true);
                StaRunner.Pump(TactilePress.PressMs + 50);
                var group = Assert.IsType<TransformGroup>(surface.RenderTransform);
                Assert.Equal(TactilePress.PressScale, group.Children.OfType<ScaleTransform>().Last().ScaleX, 2);
                Assert.Equal(TactilePress.PressDepth, group.Children.OfType<TranslateTransform>().Last().Y, 1);
                Assert.Equal(hitRect, root.RenderSize);
                Assert.NotNull(root.InputHitTest(new Point(1, 1)));
                TactilePress.SetPressed(surface, false);
                StaRunner.Pump(TactilePress.ReleaseMs + 100);
                Assert.Same(original, surface.RenderTransform);
                // Cancelling while held, e.g. a control becomes disabled, restores
                // its original transform rather than leaving the face depressed.
                TactilePress.SetPressed(surface, true);
                button.IsEnabled = false;
                StaRunner.Pump(50);
                Assert.Same(original, surface.RenderTransform);
                TactilePress.SetPressed(surface, false);
                button.IsEnabled = true;
                StaRunner.Pump(TactilePress.ReleaseMs + 100);
                // Click raised without a physical press (Enter/access/automation).
                button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                StaRunner.Pump(TactilePress.PressMs);
                Assert.IsType<TransformGroup>(surface.RenderTransform);
                StaRunner.Pump(TactilePress.ReleaseMs + 150);
                Assert.Same(original, surface.RenderTransform);
            }
            finally { window.Close(); Motion.TestOverride = previous; }
        });
    }

    [Fact]
    public void Press_is_short_and_reduced_motion_never_adds_a_transform()
    {
        Assert.InRange(TactilePress.PressMs, 70, 110);
        Assert.InRange(TactilePress.ReleaseMs, 100, 150);
        Assert.InRange(TactilePress.PressScale, .94, .97);
        StaRunner.Run(() =>
        {
            StaRunner.EnsureApp();
            var previous = Motion.TestOverride;
            Motion.TestOverride = false;
            var button = new Button { Style = (Style)Application.Current.FindResource("Btn"), Content = "Test" };
            var window = new Window { ShowActivated = false, ShowInTaskbar = false, Left = -30000, Top = -30000, Width = 300, Height = 200, Content = button };
            try
            {
                window.Show();
                button.ApplyTemplate();
                StaRunner.Pump(50);
                var root = (FrameworkElement)VisualTreeHelper.GetChild(button, 0);
                var surface = (FrameworkElement)VisualTreeHelper.GetChild(root, 0);
                var original = surface.RenderTransform;
                TactilePress.SetPressed(surface, true);
                Assert.Same(original, surface.RenderTransform);
                TactilePress.SetPressed(surface, false);
                Assert.Same(original, surface.RenderTransform);
            }
            finally { window.Close(); Motion.TestOverride = previous; }
        });
    }
}
