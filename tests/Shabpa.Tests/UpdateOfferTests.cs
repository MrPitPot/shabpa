using System.Text.Json;

namespace Shabpa.Tests;

public class UpdateOfferTests
{
    [Fact]
    public void Dismissal_survives_reload_and_only_suppresses_its_own_version()
    {
        var settings = new Settings { DismissedUpdateOffer = "3.20.21" };
        settings = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(settings))!;
        Assert.False(Updater.ShouldOffer(settings, UpdateState.Available, "3.20.21", null));
        Assert.True(Updater.ShouldOffer(settings, UpdateState.Available, "3.20.22", null));
        Assert.False(Updater.ShouldOffer(settings, UpdateState.Available, "3.20.22", "3.20.22"));
        Assert.False(Updater.ShouldOffer(settings, UpdateState.Available, null, null));
        Assert.False(Updater.ShouldOffer(settings, UpdateState.Checking, "3.20.22", null));
        settings.AutoUpdateCheck = false;
        Assert.False(Updater.ShouldOffer(settings, UpdateState.Available, "3.20.22", null));
    }
}
