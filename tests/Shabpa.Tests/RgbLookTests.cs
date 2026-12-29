using Shabpa.Core;

namespace Shabpa.Tests;

/// <summary>The look of the lights: a rainbow is two or three neighbouring colours on every light (not the whole circle, not one colour per device), blends stay rich, and
/// colours are corrected for LEDs so mixed colours do not look pale.</summary>
public class RgbLookTests
{
    private static double HueSpan(Rgb[] frame)
    {
        var hues = frame.Select(c => c.Hue).ToList();
        // the span of hues along the strip, measured the short way round (no jump at red)
        double total = 0;
        for (var i = 1; i < hues.Count; i++)
        {
            var d = hues[i] - hues[i - 1];
            if (d > 0.5) d -= 1; else if (d < -0.5) d += 1;
            total += Math.Abs(d);
        }
        return total;
    }

    [Fact]
    public void A_rainbow_shows_two_or_three_neighbouring_colours_on_every_light_and_every_length()
    {
        var look = new RgbLook(RgbEffects.Find("rainbow"), new Rgb(255, 45, 85), 1, 1);
        foreach (var leds in new[] { 2, 3, 5, 8, 12, 36, 120, 1024 })
        foreach (var t in new[] { 0.0, 0.5, 1.75, 3.0, 7.0, 42.3 })
        {
            var narrow = RgbEngine.Frame(look, leds, t);
            var wide = RgbEngine.Frame(look with { Effect = RgbEffects.Find("rainbowwide") }, leds, t);
            Assert.InRange(HueSpan(narrow), 0.31, 0.33);
            Assert.InRange(HueSpan(wide), 0.41, 0.43);
            Assert.All(narrow.Concat(wide), c => Assert.Equal(1, c.Saturation));
        }
        // Even a custom/legacy excessive spread never lays the whole spectrum out at once.
        Assert.InRange(HueSpan(RgbEngine.Frame(look with { Spread = 99 }, 60, 3)), 0.41, 0.43);
        Assert.Equal(RgbEngine.Frame(look, 1, 3)[0], RgbEngine.Frame(look, 3, 3)[1]);
    }

    [Fact]
    public void Wide_rainbow_has_three_large_colour_bands_with_moving_soft_boundaries()
    {
        var look = new RgbLook(RgbEffects.Find("rainbowwide"), Rgb.Black, 1, 1);
        var frame = RgbEngine.Frame(look, 120, 0);
        var later = RgbEngine.Frame(look, 120, 1.8);
        var anchors = RgbEngine.Frame(look, 3, 0);
        var laterAnchors = RgbEngine.Frame(look, 3, 1.8);
        Assert.Equal(3, anchors.Distinct().Count());
        Assert.All(anchors, anchor => Assert.True(frame.Count(c => c == anchor) >= 19));
        Assert.All(laterAnchors, anchor => Assert.True(later.Count(c => c == anchor) >= 19));
        Assert.NotEqual(frame.Count(c => c == anchors[0]), later.Count(c => c == laterAnchors[0]));
        Assert.Equal(anchors[1], RgbEngine.Frame(look, 1, 0)[0]);
        var soon = RgbEngine.Frame(look, 120, 0.02);
        Assert.All(frame.Zip(soon), pair => Assert.InRange(HueDistance(pair.First, pair.Second), 0, 0.025));
        foreach (var t in new[] { 0.0, 0.25, 1.4, 3.0, 9.0 })
        {
            var physical = RgbEngine.Frame(look with { Brightness = 0.5 }, 3, t).Select(c => c.ForLight()).ToArray();
            Assert.All(physical, c => { Assert.InRange(c.Value, .49, .51); Assert.True(c.Saturation > .99); });
            Assert.InRange(HueDistance(physical[0], physical[1]), .11, .31);
            Assert.InRange(HueDistance(physical[1], physical[2]), .11, .31);
        }
    }

    private static double HueDistance(Rgb a, Rgb b)
    {
        var delta = Math.Abs(a.Hue - b.Hue);
        return Math.Min(delta, 1 - delta);
    }

    [Fact]
    public void Physical_groups_get_their_own_bands_and_single_colour_zones_are_honest()
    {
        var look = new RgbLook(RgbEffects.Find("rainbowwide"), Rgb.Black, 1, 1);
        var device = new RgbDevice(0, "Mixed hub", "test", 3, 20, "fans")
        {
            Zones = [new(0, "ring", 1, 12, 12, 12), new(1, "ram", 1, 5, 5, 5), new(2, "single", 0, 3, 3, 3)]
        };
        var colors = RgbEngine.DeviceFrame(look, device, false, 3);
        Assert.Equal(RgbEngine.Frame(look, 12, 3), colors[..12]);
        Assert.Equal(RgbEngine.Frame(look, 5, 3), colors[12..17]);
        Assert.Single(colors[17..].Distinct());
        Assert.Single(RgbEngine.DeviceFrame(look, device, true, 3));
        var single = device with { Leds = 3, Zones = [new(0, "single", 0, 3, 3, 3)] };
        Assert.All(RgbEngine.DeviceFrame(look, single, false, 3), c => Assert.Equal(RgbEngine.Frame(look, 1, 3)[0], c));
        var unknown = device with { Leds = 22 };
        Assert.Equal(RgbEngine.Frame(look, 22, 3), RgbEngine.DeviceFrame(look, unknown, false, 3));
    }

    [Fact]
    public void Oversized_argb_header_shows_multiple_hues_in_actual_first_leds()
    {
        var look = new RgbLook(RgbEffects.Find("rainbowwide"), Rgb.Black, 1, 1);
        var d = new RgbDevice(0, "MSI header", "MSI", 0, 240, "board")
            { Zones = [new(0, "ARGB", 1, 1, 240, 240)] };
        foreach (var t in new[] { 0.0, .25, 2.0, 6.0 })
        {
            var f = RgbEngine.DeviceFrame(look,d,false,t);
            Assert.Equal(240,f.Length);
            Assert.True(f.Take(8).Distinct().Count() >= 2);
            Assert.All(f.Take(12),c => { Assert.True(c.Saturation > .99); Assert.Equal(1,c.Value); });
        }
        Assert.NotEqual(RgbEngine.DeviceFrame(look,d,false,0)[0], RgbEngine.DeviceFrame(look,d,false,1)[0]);
        Assert.True(RgbEngine.DeviceFrame(look,d with {Zones=[]},false,0).Take(8).Distinct().Count()>=2);
        var fixedHeader=d with {Zones=[new(0,"ARGB",1,240,240,240)]};
        Assert.True(RgbEngine.DeviceFrame(look,fixedHeader,false,0).Take(8).Distinct().Count()>=2);

    }

    [Fact]
    public void Independent_fan_controllers_get_simultaneous_hues_without_touching_ram_or_own_look()
    {
        var settings = new RgbSettings();
        settings.All.Effect = "rainbow";
        RgbDevice[] devices = [new(0,"Fan A","",3,1,"fans"){Key="fan-a"},
            new(1,"Fan B","",3,1,"fans"){Key="fan-b"},
            new(2,"Pump","",3,1,"cooler"){Key="pump"},
            new(3,"DIMM","",1,8,"ram"){Key="ram"},
            new(4,"Disabled","",3,1,"fans"){Key="off"}];
        settings.DeviceSetting("off").Enabled=false;
        var offsets=RgbService.RainbowControllerOffsets(devices,settings);
        Assert.Equal(3,offsets.Count); Assert.False(offsets.ContainsKey(3));Assert.False(offsets.ContainsKey(4));
        var look=RgbService.LookOf(settings,"fans");
        var colors=devices.Take(3).Select(d=>RgbEngine.DeviceFrame(look,d,true,2,0,offsets[d.Index])[0]).ToArray();
        Assert.Equal(3,colors.Distinct().Count());
        Assert.All(colors,c=>Assert.True(c.Saturation>.99));
        Assert.Empty(RgbService.RainbowControllerOffsets([devices[0]],settings));
    }

    [Fact]
    public void Every_builtin_palette_has_visible_chromatic_stops_not_near_white_or_black()
    {
        foreach (var effect in RgbEffects.All)
        foreach (var c in effect.Colors)
        {
            Assert.True(c.Saturation >= .55, $"{effect.Key}: {c.Hex} lacks colour");
            Assert.True(c.Value >= .58, $"{effect.Key}: {c.Hex} is too dark");
        }
    }

    [Fact]
    public void Preset_animations_remain_chromatic_except_for_intentional_darkness()
    {
        foreach (var effect in RgbEffects.Special)
        {
            var look = new RgbLook(effect, Rgb.Black, 1, 1);
            foreach (var t in Enumerable.Range(0, 20).Select(i => i * .37))
            {
                var frame = RgbEngine.Frame(look, 36, t);
                Assert.All(frame.Where(c => c.Value >= .15), c =>
                    Assert.True(c.Saturation >= .5, $"{effect.Key}: {c.Hex} is washed out"));
                Assert.All(RgbEngine.Frame(look with { Brightness = .25 }, 36, t), c =>
                    Assert.InRange(c.Value, 0, .251));
                Assert.All(RgbEngine.Frame(look with { Brightness = 0 }, 36, t), c => Assert.Equal(Rgb.Black, c));
            }
        }
    }

    [Fact]
    public void User_white_black_and_custom_colours_are_still_valid_and_transition_obeys_brightness()
    {
        var white = new Rgb(255, 255, 255);
        var look = new RgbLook(RgbEffects.Find("static"), white, 1, 1);
        Assert.All(RgbEngine.Frame(look, 5, 1), c => Assert.Equal(white, c));
        Assert.All(RgbEngine.Frame(look with { Color = Rgb.Black }, 5, 1), c => Assert.Equal(Rgb.Black, c));
        Assert.All(RgbEngine.Frame(look with { CustomPalette = [new Rgb(1, 2, 3)] }, 5, 1), c => Assert.Equal(new Rgb(1, 2, 3), c));
        var dim = new Rgb(0, 0, 64);
        foreach (var fraction in Enumerable.Range(0, 10).Select(i => i * .1))
        {
            var transition = RgbTransitions.Apply([dim, dim, dim], "blaze", fraction);
            Assert.All(transition, c => { Assert.InRange(c.Value, 0, dim.Value); if (c.Value > .1) Assert.True(c.Saturation > .95); });
            Assert.All(RgbTransitions.Apply([Rgb.Black], "blaze", fraction), c => Assert.Equal(Rgb.Black, c));
        }
    }

    [Fact]
    public void Revised_wave_looks_keep_colour_and_brightness_after_LED_correction()
    {
        foreach (var key in new[] { "deepsea", "forest", "ocean", "emerald", "carpet" })
        {
            var look = new RgbLook(RgbEffects.Find(key), Rgb.Black, 0.6, 1);
            var frame = RgbEngine.Frame(look, 72, 1).Select(c => c.ForLight()).ToArray();
            Assert.True(frame.Max(c => c.Value) >= .48);
            Assert.All(frame, c => Assert.True(c.Saturation >= .45, key));
        }
    }

    [Fact]
    public void The_rainbow_runs_slowly_and_without_jumps()
    {
        var look = new RgbLook(RgbEffects.Find("rainbow"), new Rgb(255, 45, 85), 1, 1);
        var a = RgbEngine.Frame(look, 20, 5.00)[10];
        var b = RgbEngine.Frame(look, 20, 5.05)[10];
        Assert.True(Math.Abs(a.Hue - b.Hue) < 0.02 || Math.Abs(a.Hue - b.Hue) > 0.98);
        Assert.True(RgbEngine.Frame(look, 20, 5)[0].Saturation > 0.99);                      // fully saturated, never whitish
    }

    [Fact]
    public void Blending_two_saturated_colours_stays_saturated_where_a_straight_mix_goes_grey()
    {
        var blue = new Rgb(0, 0, 255);
        var yellow = new Rgb(255, 255, 0);
        Assert.True(Rgb.Lerp(blue, yellow, 0.5).Saturation < 0.05);                         // the old mix: plain grey
        Assert.True(Rgb.Blend(blue, yellow, 0.5).Saturation > 0.95);
        Assert.Equal(new Rgb(0, 0, 255), Rgb.Blend(blue, yellow, 0));
        Assert.Equal(new Rgb(255, 255, 0), Rgb.Blend(blue, yellow, 1));
        Assert.Equal(new Rgb(100, 100, 100), Rgb.Blend(new Rgb(100, 100, 100), new Rgb(100, 100, 100), 0.5));
    }

    [Fact]
    public void Colour_correction_makes_pale_mixes_deeper_and_keeps_black_and_full_values()
    {
        Assert.Equal(Rgb.Black, Rgb.Black.ForLight());
        Assert.Equal(new Rgb(255, 255, 255), new Rgb(255, 255, 255).ForLight());
        var pink = new Rgb(255, 158, 207).ForLight();
        Assert.True(pink.Saturation > new Rgb(255, 158, 207).Saturation + 0.2);
        Assert.Equal(255, pink.R);
        var dim = new Rgb(76, 47, 62);
        Assert.Equal(76, dim.ForLight().R);   // correction must retain brightness, not turn 30% into ~7%
        Assert.Equal(0.5, new Rgb(255, 255, 255).Scale(0.5).ForLight().Value, 2);
    }

    [Fact]
    public void Every_effect_has_a_unique_key_and_valid_colours_and_the_new_flowing_looks_have_several_hues()
    {
        var all = RgbEffects.All;
        Assert.Equal(all.Count, all.Select(e => e.Key).Distinct().Count());
        foreach (var e in all) Assert.All(e.Palette, hex => Assert.True(Rgb.TryParse(hex, out _), e.Key));
        foreach (var key in new[] { "spectrum", "sunsetdrive", "tropical", "northern", "neonduo", "firewave", "oceandeep" })
        {
            var e = RgbEffects.Find(key);
            Assert.Equal(key, e.Key);
            Assert.True(e.Span < 1 && e.Colors.Length >= 4);
            var frame = RgbEngine.Frame(new RgbLook(e, Rgb.Black, 1, 1), 24, 2);
            Assert.True(frame.Max(c => c.Value) > 0.9);
        }
    }

    [Fact]
    public void In_step_lights_every_device_shows_the_same_colours_at_the_same_moment()
    {
        // two devices of different length laid with the same look at the same time: same first, middle and last colour
        var look = new RgbLook(RgbEffects.Find("rainbow"), new Rgb(255, 45, 85), 1, 1);
        var a = RgbEngine.Frame(look, 12, 7.3);
        var b = RgbEngine.Frame(look, 120, 7.3);
        Assert.Equal(a[0], b[0]);
        Assert.Equal(a[^1], b[^1]);
        Assert.True(Math.Abs(a[6].Hue - b[Math.Min(119, (int)Math.Round(6 * 119 / 11.0))].Hue) < 0.01);
    }
}
