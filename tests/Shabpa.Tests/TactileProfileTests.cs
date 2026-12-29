using Shabpa.Kit;

namespace Shabpa.Tests;

public class TactileProfileTests
{
    [Fact]
    public void Movement_is_short_and_small_enough_not_to_disturb_layout()
    {
        Assert.InRange(TactileProfile.PressMs, 70, 110);
        Assert.InRange(TactileProfile.ReleaseMs, 100, 150);
        Assert.InRange(TactileProfile.PressScale, .96, .99);
        Assert.InRange(TactileProfile.PressDepth, 0, 2);
        Assert.Equal((.99, .4), TactileProfile.ReleaseStart(1, 0));
        Assert.Equal((.975, 1.25), TactileProfile.ReleaseStart(.975, 1.25));
    }

    [Theory]
    [InlineData(true, true, true, true, true, true)]
    [InlineData(false, true, true, true, true, false)]
    [InlineData(true, false, true, true, true, false)]
    [InlineData(true, true, false, true, true, false)]
    [InlineData(true, true, true, false, true, false)]
    [InlineData(true, true, true, true, false, false)]
    public void Animation_requires_a_loaded_visible_enabled_surface_and_rich_motion(bool enabled, bool loaded, bool visible, bool usable, bool motion, bool expected) =>
        Assert.Equal(expected, TactileProfile.CanAnimate(enabled, loaded, visible, usable, motion));

    [Theory]
    [InlineData(0, true)]
    [InlineData(100, true)]
    [InlineData(214, true)]
    [InlineData(215, false)]
    [InlineData(-1, false)]
    public void Physical_click_does_not_trigger_second_keyboard_pulse(double elapsed, bool expected) =>
        Assert.Equal(expected, TactileProfile.IsDuplicateClick(elapsed));
}
