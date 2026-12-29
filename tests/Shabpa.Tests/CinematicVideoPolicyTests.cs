using Shabpa.Core;

namespace Shabpa.Tests;

public sealed class CinematicVideoPolicyTests
{
    [Fact]
    public void Still_image_checked_stops_motion_and_unchecked_enables_it()
    {
        Assert.False(CinematicVideoPolicy.PreviewMotionAllowed(true));
        Assert.True(CinematicVideoPolicy.PreviewMotionAllowed(false));
        Assert.True(CinematicVideoPolicy.PreviewMotionAllowed(null));
    }

    [Fact]
    public void Only_approved_main_backgrounds_play_video()
    {
        foreach (var (scene, key) in new[] { (Scene.Snow, "snowfall"), (Scene.Christmas, "christmas"), (Scene.Storm, "storm"), (Scene.TropicalStorm, "tropicalstorm"), (Scene.Galaxy, "galaxy"), (Scene.Steam, "teahouse"), (Scene.Orbit, "orbit"), (Scene.Petals, "sakura"), (Scene.Smoke, "battlefield"), (Scene.Meteors, "meteors"), (Scene.Mist, "mistmorn"), (Scene.Prism, "prism"), (Scene.Ink, "inkwash"), (Scene.Embers, "embers"), (Scene.Fireflies, "fireflies") })
        {
            Assert.Equal(key, CinematicVideoPolicy.Key(scene));
            Assert.True(CinematicVideoPolicy.Play(scene, true, true, true, false, false, false));
            Assert.False(CinematicVideoPolicy.Play(scene, false, true, true, false, false, false)); // background store/gallery thumbnail
            Assert.False(CinematicVideoPolicy.Play(scene, true, false, true, false, false, false)); // hidden/minimized/deactivated
            Assert.False(CinematicVideoPolicy.Play(scene, true, true, false, false, false, false)); // reduced motion
            Assert.False(CinematicVideoPolicy.Play(scene, true, true, true, true, false, false)); // compatibility
            Assert.False(CinematicVideoPolicy.Play(scene, true, true, true, false, true, false)); // low memory
            Assert.False(CinematicVideoPolicy.Play(scene, true, true, true, false, false, true)); // live game even if switched away
        }
    }

    [Fact]
    public void Other_themes_retain_their_existing_implementation()
    {
        foreach (var scene in Enum.GetValues<Scene>().Where(s => s is not (Scene.Snow or Scene.Christmas or Scene.Storm or Scene.TropicalStorm or Scene.Galaxy or Scene.Steam or Scene.Orbit or Scene.Petals or Scene.Smoke or Scene.Meteors or Scene.Mist or Scene.Prism or Scene.Ink or Scene.Embers or Scene.Fireflies)))
        {
            Assert.Null(CinematicVideoPolicy.Key(scene));
            Assert.False(CinematicVideoPolicy.Play(scene, true, true, true, false, false, false));
        }
    }

    [Fact]
    public void Storm_replacement_preserves_existing_identity_and_tropical_has_its_own_catalog_entry()
    {
        var forest = Assert.IsType<PremiumTheme>(PremiumTheme.Find("storm"));
        var tropical = Assert.IsType<PremiumTheme>(PremiumTheme.Find("tropicalstorm"));
        Assert.Equal("theme:storm", forest.OwnedId);
        Assert.Equal("theme:tropicalstorm", tropical.OwnedId);
        Assert.Equal(1900, forest.Price);
        Assert.Equal(23, (int)forest.Scene); // existing persisted enum values have not shifted
        Assert.Equal(31, (int)tropical.Scene);
        Assert.Equal("طوفان گرمسیری", tropical.Fa);
        Assert.Equal("Tropical Storm", tropical.En);
        Assert.Equal(30, PremiumTheme.All.Count);
        Assert.Equal("theme:galaxy", PremiumTheme.Find("galaxy")!.OwnedId);
        Assert.Equal(2600, PremiumTheme.Find("galaxy")!.Price);
        Assert.Equal(PremiumTheme.All.Count, PremiumTheme.All.Select(t => t.OwnedId).Distinct().Count());
        Assert.Equal(Palette.Keys.Order(), tropical.Palette.Colors.Keys.Order());
        Assert.True(tropical.Palette.Contrast("Muted", "Panel") >= 4.5);
        Assert.True(tropical.Palette.Contrast("Text", "Hero") >= 7);
        Assert.True(tropical.Palette.Contrast("OnAccent", "Accent1") >= 3.5);
    }

    [Fact]
    public void Forest_cabin_preserves_previous_teahouse_purchase_and_price()
    {
        var cabin = Assert.IsType<PremiumTheme>(PremiumTheme.Find("teahouse"));
        Assert.Equal("theme:teahouse", cabin.OwnedId);
        Assert.Equal(1300, cabin.Price);
        Assert.Equal(Scene.Steam, cabin.Scene);
        Assert.Equal("کلبه جنگلی", cabin.Fa);
        Assert.Equal("Forest Cabin", cabin.En);
        Assert.Equal("teahouse", CinematicVideoPolicy.Key(Scene.Steam));
        Assert.True(cabin.Palette.Contrast("Muted", "Panel") >= 4.5);
        Assert.True(cabin.Palette.Contrast("Text", "Hero") >= 7);
        Assert.True(cabin.Palette.Contrast("OnAccent", "Accent1") >= 3.5);
    }

    [Fact]
    public void Space_station_preserves_purchase_and_price()
    {
        var station = Assert.IsType<PremiumTheme>(PremiumTheme.Find("orbit"));
        Assert.Equal("theme:orbit", station.OwnedId);
        Assert.Equal(2000, station.Price);
        Assert.Equal(Scene.Orbit, station.Scene);
        Assert.Equal("orbit", CinematicVideoPolicy.Key(Scene.Orbit));
        Assert.True(station.Palette.Contrast("Muted", "Panel") >= 4.5);
    }

    [Fact]
    public void Sakura_preserves_purchase_and_price()
    {
        var sakura = Assert.IsType<PremiumTheme>(PremiumTheme.Find("sakura"));
        Assert.Equal("theme:sakura", sakura.OwnedId);
        Assert.Equal(1400, sakura.Price);
        Assert.Equal(Scene.Petals, sakura.Scene);
        Assert.Equal("sakura", CinematicVideoPolicy.Key(Scene.Petals));
        Assert.True(sakura.Palette.Contrast("Muted", "Panel") >= 4.5);
    }

    [Fact]
    public void Apocalypse_remains_and_warzone_is_completely_removed()
    {
        var t = Assert.IsType<PremiumTheme>(PremiumTheme.Find("battlefield"));
        Assert.Equal("theme:battlefield", t.OwnedId);
        Assert.Equal(2200, t.Price);
        Assert.Equal(Scene.Smoke, t.Scene);
        Assert.Equal("آخرالزمان", t.Fa);
        Assert.Equal("Apocalypse", t.En);
        Assert.Equal("battlefield", CinematicVideoPolicy.Key(Scene.Smoke));
        Assert.DoesNotContain(PremiumTheme.All, t => t.Key == "warzone");
        Assert.False(PremiumTheme.IsAvailable("warzone"));
        Assert.Null(PremiumTheme.Find("warzone"));
        Assert.Null(CinematicVideoPolicy.Key(Scene.Tactical));
    }

    [Fact]
    public void Meteor_shower_preserves_purchase_and_price()
    {
        var t = Assert.IsType<PremiumTheme>(PremiumTheme.Find("meteors"));
        Assert.Equal("theme:meteors", t.OwnedId);
        Assert.Equal(2000, t.Price);
        Assert.Equal(Scene.Meteors, t.Scene);
        Assert.Equal("meteors", CinematicVideoPolicy.Key(Scene.Meteors));
        Assert.True(t.Palette.Contrast("Muted", "Panel") >= 4.5);
    }

    [Fact]
    public void Mist_preserves_identity_light_palette_and_price()
    {
        var t = Assert.IsType<PremiumTheme>(PremiumTheme.Find("mistmorn"));
        Assert.Equal("theme:mistmorn", t.OwnedId);
        Assert.Equal(800, t.Price);
        Assert.Equal(Scene.Mist, t.Scene);
        Assert.Equal("mistmorn", CinematicVideoPolicy.Key(Scene.Mist));
        Assert.True(t.Palette.Light);
        Assert.True(t.Palette.Contrast("Muted", "Panel") >= 4.5);
    }

    [Fact]
    public void Prism_preserves_identity_and_price()
    {
        var t = Assert.IsType<PremiumTheme>(PremiumTheme.Find("prism"));
        Assert.Equal("theme:prism", t.OwnedId);
        Assert.Equal(2200, t.Price);
        Assert.Equal(Scene.Prism, t.Scene);
        Assert.Equal("prism", CinematicVideoPolicy.Key(Scene.Prism));
        Assert.True(t.Palette.Contrast("Muted", "Panel") >= 4.5);
    }

    [Fact]
    public void Ink_wash_preserves_identity_and_price()
    {
        var t = Assert.IsType<PremiumTheme>(PremiumTheme.Find("inkwash"));
        Assert.Equal("theme:inkwash", t.OwnedId);
        Assert.Equal(1500, t.Price);
        Assert.Equal(Scene.Ink, t.Scene);
        Assert.Equal("inkwash", CinematicVideoPolicy.Key(Scene.Ink));
        Assert.False(t.Palette.Light);
        Assert.True(t.Palette.Contrast("Muted", "Panel") >= 4.5);
    }

    [Fact]
    public void Embers_preserves_identity_and_price()
    {
        var t = Assert.IsType<PremiumTheme>(PremiumTheme.Find("embers"));
        Assert.Equal("theme:embers", t.OwnedId);
        Assert.Equal(1200, t.Price);
        Assert.Equal(Scene.Embers, t.Scene);
        Assert.Equal("embers", CinematicVideoPolicy.Key(Scene.Embers));
        Assert.True(t.Palette.Contrast("Muted", "Panel") >= 4.5);
    }

    [Fact]
    public void Fireflies_preserves_ownership()
    {
        var t = Assert.IsType<PremiumTheme>(PremiumTheme.Find("fireflies"));
        Assert.Equal("theme:fireflies", t.OwnedId);
        Assert.Equal(1300, t.Price);
        Assert.Equal(Scene.Fireflies, t.Scene);
        Assert.Equal("fireflies", CinematicVideoPolicy.Key(Scene.Fireflies));
    }

    [Fact]
    public void Yalda_is_static_without_affecting_other_scenes_or_ownership()
    {
        Assert.True(SceneArtworkPolicy.IsStatic(Scene.Yalda));
        Assert.All(Enum.GetValues<Scene>().Where(s => s is not (Scene.Yalda or Scene.Cyrus or Scene.Tiles)), s => Assert.False(SceneArtworkPolicy.IsStatic(s)));
        Assert.True(SceneArtworkPolicy.IsStatic(Scene.Tiles));
        Assert.Null(CinematicVideoPolicy.Key(Scene.Tiles));
        Assert.False(CinematicVideoPolicy.Play(Scene.Tiles, true, true, true, false, false, false));
        var tiles = Assert.IsType<PremiumTheme>(PremiumTheme.Find("tilework"));
        Assert.Equal("theme:tilework", tiles.OwnedId);
        Assert.Equal(1800, tiles.Price);
        Assert.Equal(Scene.Tiles, tiles.Scene);
        Assert.True(SceneArtworkPolicy.IsStatic(Scene.Cyrus));
        Assert.Null(CinematicVideoPolicy.Key(Scene.Cyrus));
        var cyrus = Assert.IsType<PremiumTheme>(PremiumTheme.Find("cyrus"));
        Assert.Equal("theme:cyrus", cyrus.OwnedId);
        Assert.Equal(2800, cyrus.Price);
        Assert.Equal(Scene.Cyrus, cyrus.Scene);
        Assert.Null(CinematicVideoPolicy.Key(Scene.Yalda));
        Assert.False(CinematicVideoPolicy.Play(Scene.Yalda, true, true, true, false, false, false));
        var yalda = Assert.IsType<PremiumTheme>(PremiumTheme.Find("yalda"));
        Assert.Equal("theme:yalda", yalda.OwnedId);
        Assert.Equal(1700, yalda.Price);
    }

    [Fact]
    public void Opening_timeout_keeps_poster_and_clock_progress_reveals_video()
    {
        var watch = new CinematicVideoWatch();
        watch.Start(0);
        Assert.False(watch.Stalled(7999, false, 400));
        Assert.False(watch.Ready);
        Assert.True(watch.Stalled(8000, false, 400));
        watch.Start(10000);
        Assert.False(watch.Stalled(10100, true, 0));
        Assert.False(watch.Ready);
        Assert.False(watch.Stalled(10300, true, 100));
        Assert.True(watch.Ready);
        Assert.False(watch.Stalled(13299, true, 100));
        Assert.True(watch.Stalled(13300, true, 100));
    }

    [Fact]
    public void Loop_seek_retains_ready_layer_but_refreshes_timeout_and_new_open_resets_it()
    {
        var watch = new CinematicVideoWatch();
        watch.Start(0);
        Assert.False(watch.Stalled(100, true, 100));
        Assert.True(watch.Ready);
        watch.Loop(14000);
        Assert.True(watch.Ready);
        Assert.False(watch.Stalled(14500, true, 0));
        Assert.False(watch.Stalled(15000, true, 500));
        Assert.True(watch.Stalled(18000, true, 500));
        watch.Start(19000);
        Assert.False(watch.Ready);
        Assert.False(watch.Stalled(19050, true, double.NaN));
        Assert.False(watch.Ready);
    }
}
