using System.IO;
using Shabpa.Core;

namespace Shabpa.Tests;

/// <summary>Switching the lights on and off with their fade effects, against a fake lighting server (never the real OpenRGB: the folder it would be fetched into is an empty one).</summary>
[Collection("OpenRgbHost")]
public class RgbSwitchTests : IDisposable
{
    private readonly string _saved = OpenRgbHost.Folder;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "shabpa-sw-" + Guid.NewGuid().ToString("N"));

    public RgbSwitchTests() => OpenRgbHost.Folder = Path.Combine(_root, "none");

    public void Dispose()
    {
        OpenRgbHost.Folder = _saved;
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private static bool LastFrameIsBlack(OpenRgbClientTests.FakeServer server, uint device)
    {
        lock (server.Seen)
        {
            var last = server.Seen.LastOrDefault(s => s.id == 1050 && s.device == device);
            if (last.payload is null) return false;
            var leds = BitConverter.ToUInt16(last.payload, 4);
            for (var i = 0; i < leds * 4; i++) if (i % 4 != 3 && last.payload[6 + i] != 0) return false;
            return true;
        }
    }

    private static bool WaitFor(Func<bool> condition, int ms = 8000)
    {
        var end = Environment.TickCount64 + ms;
        while (Environment.TickCount64 < end) { if (condition()) return true; Thread.Sleep(40); }
        return condition();
    }

    [Fact]
    public void Lighting_that_was_left_on_starts_with_the_app_without_a_visit_to_the_lighting_page()
    {
        var on = new Settings();
        on.Rgb.Enabled = true;
        Assert.True(Hub.WantsRgbAtStart(on, dryRun: false, demo: false, tabOff: false));      // a restart or a boot: the lights come back by themselves
        Assert.False(Hub.WantsRgbAtStart(new Settings(), false, false, false));                // untouched installation: nothing starts
        on.Rgb.Enabled = false;
        Assert.True(Hub.WantsRgbAtStart(on, false, false, false));                         // configured OFF also restores automatically
        Assert.True(Hub.WantsRgbAtStart(new Settings(), false, false, false, localHelperInstalled: true)); // migration from old managed installations
        Assert.False(Hub.WantsRgbAtStart(on, false, false, tabOff: true));                     // the tab is switched off
        Assert.False(Hub.WantsRgbAtStart(on, dryRun: true, demo: false, tabOff: false));       // test runs and demos never touch hardware
        Assert.False(Hub.WantsRgbAtStart(on, false, demo: true, false));
    }

    [Fact]
    public void Configured_off_survives_serialization_and_applies_to_late_devices_without_a_visit_to_the_page()
    {
        using var server = new OpenRgbClientTests.FakeServer([(3, "Case fan", 12), (1, "RAM stick", 5), (0, "Excluded RGB", 8)]);
        server.Count = 0;
        var original = new Settings();
        original.Rgb.Enabled = true; original.Rgb.Enabled = false;
        original.Rgb.Port = server.Port;
        original.Rgb.DeviceSetting("0|Excluded RGB").Enabled = false;
        var settings = System.Text.Json.JsonSerializer.Deserialize<Settings>(System.Text.Json.JsonSerializer.Serialize(original))!;
        Assert.False(settings.Rgb.Enabled);
        Assert.True(settings.Rgb.RestoreSavedState);
        using var service = new RgbService(() => settings, () => null, () => 0);
        service.Refresh();
        Assert.True(WaitFor(() => { lock (server.Seen) return server.Seen.Any(x => x.id == 0); }));
        server.Count = 3;
        Assert.True(WaitFor(() => LastFrameIsBlack(server, 0) && LastFrameIsBlack(server, 1), 12000));
        Assert.Equal(RgbLink.Off, service.Link);
        lock (server.Seen) Assert.DoesNotContain(server.Seen, x => x.device == 2 && (x.id == 1050 || x.id == 1100 || x.id == 1000));
        int before; lock (server.Seen) before = server.Seen.Count(x => x.id == 1050);
        // Wait for the finite startup blackout, then force a real connection loss.
        Thread.Sleep(600);
        lock (server.Seen) before = server.Seen.Count(x => x.id == 1050);
        server.DisconnectClients();
        Assert.True(WaitFor(() => { lock (server.Seen) return server.Seen.Count(x => x.id == 1050) > before; }, 16000));
        Assert.True(LastFrameIsBlack(server, 0) && LastFrameIsBlack(server, 1));
        Assert.False(settings.Rgb.Enabled);
    }

    [Fact]
    public void Untouched_off_does_not_connect_or_write_even_when_server_is_available()
    {
        using var server = new OpenRgbClientTests.FakeServer([(3, "Case fan", 12)]);
        var settings = new Settings(); settings.Rgb.Port = server.Port;
        using var service = new RgbService(() => settings, () => null, () => 0);
        service.Refresh(); Thread.Sleep(300);
        lock (server.Seen) Assert.Empty(server.Seen);
        Assert.False(settings.Rgb.RestoreSavedState);
    }

    [Fact]
    public void Saved_wide_rainbow_is_sent_saturated_with_only_nearby_hues_to_real_led_counts()
    {
        using var server = new OpenRgbClientTests.FakeServer([(3, "Case fan", 120), (1, "RAM stick", 5), (0, "Board", 40)]);
        var settings = new Settings(); settings.Rgb.Port = server.Port;
        settings.Rgb.Enabled = true; settings.Rgb.StartupEffect = false;
        settings.Rgb.Transition = "none"; settings.Rgb.Sync = false;
        settings.Rgb.All.Effect = "rainbowwide"; settings.Rgb.All.Brightness = 30;
        settings.Rgb.ZoneSetting("ram").Effect = "rainbowwide";
        settings.Rgb.DeviceSetting("0|Board").OneColour = true;
        using var service = new RgbService(() => settings, () => null, () => 0);
        service.Refresh();
        Assert.True(WaitFor(() => { lock (server.Seen) return server.Seen.Where(x => x.id == 1050).Select(x => x.device).Distinct().Count() == 3; }));
        lock (server.Seen)
        {
            foreach (var entry in server.Seen.Where(x => x.id == 1050).GroupBy(x => x.device).Select(g => g.Last()))
            {
                var count = BitConverter.ToUInt16(entry.payload, 4);
                Assert.Equal(entry.device == 0 ? 120 : entry.device == 1 ? 5 : 40, count);
                var colors = Enumerable.Range(0, count).Select(i => new Rgb(entry.payload[6 + i * 4], entry.payload[7 + i * 4], entry.payload[8 + i * 4])).ToArray();
                Assert.All(colors, c => { Assert.True(c.Saturation > 0.99); Assert.InRange((int)Math.Max(c.R, Math.Max(c.G, c.B)), 75, 77); });
                var hues = colors.Select(c => c.Hue).ToArray();
                double span = 0; for (int i = 1; i < hues.Length; i++) { var delta = Math.Abs(hues[i] - hues[i - 1]); span += Math.Min(delta, 1 - delta); }
                if (entry.device == 2) Assert.Single(colors.Distinct()); else {
                    Assert.InRange(span, 0.32, 0.52);
                    var middle = colors[count / 2];
                    Assert.NotEqual(colors[0], middle);
                    Assert.NotEqual(colors[^1], middle);
                }
            }
        }
    }

    [Theory]
    [InlineData("blaze")]
    [InlineData("sunrise")]
    [InlineData("none")]
    public void Switching_the_lights_off_always_ends_with_every_device_dark_even_with_nothing_open(string fade)
    {
        using var server = new OpenRgbClientTests.FakeServer([(3, "Case fan", 12), (1, "RAM stick", 5), (0, "Board", 40)]);
        var settings = new Settings();
        settings.Rgb.Host = "127.0.0.1";
        settings.Rgb.Port = server.Port;
        settings.Rgb.Transition = fade;
        settings.Rgb.StartupEffect = false;
        settings.Rgb.All.Effect = "rainbow";
        settings.Rgb.All.Brightness = 100;
        using var service = new RgbService(() => settings, () => null, () => 0);
        settings.Rgb.Enabled = true;
        service.Refresh();
        Assert.True(WaitFor(() => service.Link == RgbLink.Sending), "the lights should be sent");
        Assert.True(WaitFor(() => { lock (server.Seen) return server.Seen.Count(s => s.id == 1050) >= 6; }));
        Assert.False(LastFrameIsBlack(server, 0));                                               // the rainbow is on

        settings.Rgb.Enabled = false;                                                            // switched off with no page open: only the loop can put the lights out
        service.BlackOut();
        Assert.True(WaitFor(() => LastFrameIsBlack(server, 0) && LastFrameIsBlack(server, 1) && LastFrameIsBlack(server, 2), 9000), "every device is dark");
        Assert.True(WaitFor(() => service.Link == RgbLink.Off, 3000));
    }

    [Fact]
    public void Switching_the_lights_on_and_off_again_and_again_always_ends_the_way_the_last_click_said()
    {
        using var server = new OpenRgbClientTests.FakeServer([(3, "Case fan", 12), (1, "RAM stick", 5)]);
        var settings = new Settings();
        settings.Rgb.Host = "127.0.0.1";
        settings.Rgb.Port = server.Port;
        settings.Rgb.StartupEffect = false;
        settings.Rgb.All.Effect = "rainbow";
        settings.Rgb.All.Brightness = 100;
        using var service = new RgbService(() => settings, () => null, () => 0);
        settings.Rgb.Enabled = true;
        service.Refresh();
        Assert.True(WaitFor(() => service.Link == RgbLink.Sending));
        for (var i = 0; i < 8; i++)
        {
            settings.Rgb.Enabled = i % 2 == 1;
            service.Refresh();
            if (!settings.Rgb.Enabled) service.BlackOut();
            Thread.Sleep(90 + i * 40);
        }
        // the last click was «on» (i = 7): the lights are lit and moving again
        Assert.True(settings.Rgb.Enabled);
        Assert.True(WaitFor(() => { lock (server.Seen) return !LastFrameIsBlack(server, 0) && server.Seen.Count(s => s.id == 1050) > 10; }), "on means lit");
        settings.Rgb.Enabled = false;
        service.BlackOut();
        Assert.True(WaitFor(() => LastFrameIsBlack(server, 0) && LastFrameIsBlack(server, 1), 9000), "the last click was off: every device is dark");
    }
}
