using System.IO;
using System.Text.Json;

namespace Shabpa.Tests;

public sealed class RetiredSettingsPolicyTests
{
    [Fact]
    public void An_old_state_cannot_hide_donations_or_keep_the_retired_halloween_option_off()
    {
        var folder = Path.Combine(Path.GetTempPath(), "shabpa-retired-settings-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var old = new AppState();
            old.Settings.Halloween = false;
            old.Settings.HalloweenSeenYear = 2026;
            old.Settings.HiddenTabs = ["rgb", "donate", "files", "donate"];
            old.Settings.GpuMaxWatts = 315;
            old.Settings.BaseWatts = 62;
            old.Settings.ShowSideWatts = false;
            old.Settings.Animations = false;
            old.Settings.RecorderProcesses = "my-recorder";
            old.Settings.ExtraMirrorUrl = "https://mirror.example/shabpa";
            var file = Path.Combine(folder, "state.json");
            File.WriteAllText(file, JsonSerializer.Serialize(old));
            var contents = File.ReadAllText(file);

            var store = new Store(folder) { ReadOnly = true };
            store.Load();
            var current = store.State.Settings;
            Assert.True(current.Halloween);
            Assert.Equal(2026, current.HalloweenSeenYear);
            Assert.False(Halloween.Due(current.Halloween, current.HalloweenSeenYear, new DateTime(2026, 10, 31)));
            Assert.Equal(["rgb", "files"], current.HiddenTabs);
            Assert.Equal(315, current.GpuMaxWatts);
            Assert.Equal(62, current.BaseWatts);
            Assert.False(current.ShowSideWatts);
            Assert.False(current.Animations);
            Assert.Equal("my-recorder", current.RecorderProcesses);
            Assert.Equal("https://mirror.example/shabpa", current.ExtraMirrorUrl);
            // No write to the user's previous settings during the read-only migration.
            Assert.Equal(contents, File.ReadAllText(file));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Theory]
    [InlineData("http://mirror.example/update", "")]
    [InlineData("not a URL", "")]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("https://mirror.example/update", "https://mirror.example/update")]
    public void Restoring_older_settings_preserves_other_options_and_valid_mirrors(string? mirror, string expected)
    {
        var state = new AppState();
        state.Settings.HalloweenSeenYear = 2026;
        var pack = new SettingsPack
        {
            Settings = new Settings
            {
                Halloween = false,
                HalloweenSeenYear = 2025,
                HiddenTabs = ["donate", "rgb", "tasks"],
                ExtraMirrorUrl = mirror!,
                AutoUpdateCheck = false,
                GameReports = false,
                Tariff = 500,
            },
        };
        SettingsBackup.Apply(pack, state);
        Assert.True(state.Settings.Halloween);
        Assert.Equal(2026, state.Settings.HalloweenSeenYear);
        Assert.Equal(["rgb", "tasks"], state.Settings.HiddenTabs);
        Assert.Equal(expected, state.Settings.ExtraMirrorUrl);
        Assert.False(state.Settings.AutoUpdateCheck);
        Assert.False(state.Settings.GameReports);
        Assert.Equal(500, state.Settings.Tariff);
    }

    [Fact]
    public void Donation_is_not_listed_as_an_optional_section_at_all()
    {
        Assert.False(OptionalTabs.Contains("donate"));
        Assert.DoesNotContain(OptionalTabs.All, t => t.Key == "donate" || t.Fa == "حمایت مالی" || t.En == "Donate");
        Assert.Equal(["rgb", "support"], OptionalTabs.Clean(["donate", "rgb", "donate", "support"]));
        Assert.True(OptionalTabs.Contains("support")); // ordinary support remains optional
    }
}
