using Shabpa.Core;
using Xunit;

namespace Shabpa.Tests;
public class FeatureCatalogTests
{
    [Fact]
    public void RegistryRetainsEveryOptionalIdAndCoreRoutes()
    {
        var keys=FeatureCatalog.Modules.Select(m=>m.Key).ToArray();
        Assert.Equal(keys.Length,keys.Distinct().Count());
        Assert.Equal(19,keys.Length);
        Assert.Equal(16,FeatureCatalog.Optional.Count());
        Assert.Equal(FeatureCatalog.Optional.Select(m=>m.Key),OptionalTabs.All.Select(m=>m.Key));
        foreach(var core in new[]{"home","settings","update"})Assert.False(OptionalTabs.Contains(core));
        Assert.All(FeatureCatalog.Modules,m=>{
            Assert.Equal(m.Key,FeatureCatalog.Root(m.Route));
            Assert.False(string.IsNullOrWhiteSpace(m.DescriptionFa));
            Assert.False(string.IsNullOrWhiteSpace(m.DescriptionEn));
        });
    }
    [Fact]
    public void DisabledContextsHideWithoutChangingPersistedChoices()
    {
        var hidden=new HashSet<string>(OptionalTabs.All.Select(m=>m.Key));
        Assert.Equal(new[]{"start","app"},FeatureCatalog.VisibleContexts(hidden.Contains).Select(c=>c.Key));
        Assert.False(FeatureCatalog.Available("system:power",hidden.Contains));
        Assert.True(FeatureCatalog.Available("settings",hidden.Contains));
        Assert.False(FeatureCatalog.Available("unknown",hidden.Contains));
        Assert.Equal(16,hidden.Count);
        Assert.Equal(new[]{"ping","system","tasks"},OptionalTabs.Clean(["ping","home","system","tasks","ping","donate"]));
    }
    [Fact]
    public void StopPoliciesCoverExistingBackgroundOwnersWithoutInventingNewDefaults()
    {
        Assert.Equal(FeatureStop.Lighting,FeatureCatalog.Find("rgb")!.Stop);
        Assert.Equal(FeatureStop.Overlay,FeatureCatalog.Find("gaming")!.Stop);
        Assert.Equal(FeatureStop.Traffic,FeatureCatalog.Find("ping")!.Stop);
        Assert.Equal(FeatureStop.Tasks,FeatureCatalog.Find("tasks")!.Stop);
        Assert.Equal(FeatureStop.Comfort,FeatureCatalog.Find("comfort")!.Stop);
        Assert.Equal(FeatureStop.Microphone,FeatureCatalog.Find("mic")!.Stop);
        foreach(var k in new[]{"download","profiles","files"})Assert.Equal(FeatureStop.Gated,FeatureCatalog.Find(k)!.Stop);
    }
    [Fact]
    public void EssentialsIsExplicitSuggestionOnlyAndContainsSupport()
    {
        Assert.Contains("support",FeatureCatalog.EssentialOptional);
        Assert.All(FeatureCatalog.EssentialOptional,k=>Assert.True(OptionalTabs.Contains(k)));
        Assert.True(FeatureCatalog.EssentialOptional.Count<FeatureCatalog.Optional.Count());
    }
}
