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
                var root = (FrameworkElement)VisualTreeHelper.GetChild(control, 0);
                Assert.True(TactilePress.GetEnabled(root), style);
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
    public void Press_is_short_and_reduced_motion_never_adds_a_transform()
    {
        Assert.InRange(TactilePress.PressMs, 70, 110);
        Assert.InRange(TactilePress.ReleaseMs, 100, 150);
        Assert.InRange(TactilePress.PressScale, .96, .99);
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
                var surface = (FrameworkElement)VisualTreeHelper.GetChild(button, 0);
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
