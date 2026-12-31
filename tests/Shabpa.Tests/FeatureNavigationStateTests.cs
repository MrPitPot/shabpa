using Shabpa.Core;

namespace Shabpa.Tests;

public class FeatureNavigationStateTests
{
    [Fact]
    public void OpeningAndClosingCategoryChangesOnlyPresentation()
    {
        var state = new FeatureNavigationState();
        var planning = FeatureCatalog.All.Single(c => c.Key == "planning");
        var gaming = FeatureCatalog.All.Single(c => c.Key == "gaming");
        var enabledBefore = FeatureNavigationState.EnabledKeys(_ => false).ToArray();
        Assert.False(state.IsExpanded("planning"));
        Assert.False(state.IsExpanded("gaming"));
        Assert.All(planning.Modules, m => Assert.False(state.IsVisible(planning, m, _ => false)));
        Assert.True(state.Toggle("planning", _ => false));
        Assert.All(planning.Modules, m => Assert.True(state.IsVisible(planning,m,_=>false)));
        Assert.True(state.Toggle("gaming", _ => false));
        Assert.All(planning.Modules, m => Assert.True(state.IsVisible(planning,m,_=>false)));
        Assert.All(gaming.Modules, m => Assert.True(state.IsVisible(gaming,m,_=>false)));
        Assert.True(state.Toggle("gaming", _ => false));
        Assert.False(state.IsExpanded("gaming"));
        Assert.True(state.IsExpanded("planning"));
        Assert.True(state.Toggle("planning", _ => false));
        Assert.False(state.IsExpanded("planning"));
        Assert.Equal(enabledBefore, FeatureNavigationState.EnabledKeys(_ => false));
    }

    [Fact]
    public void DeepLinksRevealTheirCategoryWithoutClosingOtherDrawers()
    {
        var state = new FeatureNavigationState();
        Assert.True(state.Reveal("ping:diagnostics", _ => false));
        Assert.True(state.IsExpanded("internet"));
        Assert.False(state.Reveal("ping:live", _ => false));
        Assert.False(state.Reveal("home", _ => false));
        Assert.True(state.IsExpanded("internet"));
        Assert.False(state.Reveal("rgb", key => key == "rgb"));
        Assert.False(state.Reveal("unknown", _ => false));
        Assert.True(state.Reveal("health:diagnostics:game", _ => false));
        Assert.True(state.IsExpanded("gaming"));
        Assert.True(state.IsExpanded("internet"));
    }

    [Fact]
    public void DisabledModulesAreNeverRevealedAndEmptySectionsCollapse()
    {
        var state = new FeatureNavigationState();
        var internet = FeatureCatalog.All.Single(c => c.Key == "internet");
        Assert.True(state.Toggle("internet", _ => false));
        bool DisableOne(string key) => key == "dns";
        Assert.True(state.IsVisible(internet, internet.Modules.Single(m => m.Key == "ping"), DisableOne));
        Assert.False(state.IsVisible(internet, internet.Modules.Single(m => m.Key == "dns"), DisableOne));
        Assert.DoesNotContain("dns", FeatureNavigationState.EnabledKeys(DisableOne));
        bool DisableBoth(string key) => internet.Modules.Any(m => m.Key == key);
        Assert.True(state.Toggle("gaming", _ => false));
        state.Reconcile(DisableBoth);
        Assert.True(state.IsExpanded("gaming"));
        Assert.False(state.IsExpanded("internet"));
        Assert.False(state.Toggle("internet", DisableBoth));
    }
}
