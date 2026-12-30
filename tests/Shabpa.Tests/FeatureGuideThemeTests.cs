using System.IO;
using Shabpa.Core;
using Xunit;

namespace Shabpa.Tests;

/// <summary>Source and registry regression checks; actual visual inspection remains Windows QA.</summary>
public class FeatureGuideThemeTests
{
    private static string Src(string file)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while(dir is not null && !File.Exists(Path.Combine(dir.FullName,"Shabpa.slnx")))dir=dir.Parent;
        return File.ReadAllText(Path.Combine(dir!.FullName,"src","Shabpa",file));
    }

    [Fact]
    public void GuideUsesActualAppFontPaletteChromeAndControlStyles()
    {
        var guide=Src("FeatureGuideWindow.cs");
        var theme=Src("Theme.xaml");
        var main=Src("MainWindow.xaml");
        Assert.Contains("SetResourceReference(FontFamilyProperty,\"Ui\")",guide);
        Assert.Contains("FlowDirection=Ui.Flow",guide);
        Assert.Contains("WindowChrome.SetWindowChrome",guide);
        Assert.Contains("main.FindResource(\"WinClose\")",guide);
        Assert.Contains("x:Key=\"WinClose\"",main);
        Assert.Contains("Ui.Chrome(this)",guide);
        foreach(var key in new[]{"Ui","H1","H2","Body","Label","Btn","ToggleBase","Switch","Card"})
            Assert.Contains($"x:Key=\"{key}\"",theme);
        foreach(var key in new[]{"Bg","Text","Wallpaper","FlyoutFill"})
            Assert.Contains($"\"{key}\"",guide);
        Assert.Contains("new Switch",guide);
        Assert.Contains("ConfirmWindow.AskOwned(this",guide);
        Assert.DoesNotContain("MessageBox.Show",guide);
        Assert.DoesNotContain("new Expander",guide);
        Assert.DoesNotContain("new SolidColorBrush",guide);
        Assert.DoesNotContain("new FontFamily",guide);
    }

    [Fact]
    public void AllPreviouslySwitchableModulesStillAppearInCatalog()
    {
        Assert.Equal(new[]{"system","download","profiles","tasks","gaming","playtime","mic","health","ping","dns","rewards","rgb","comfort","files","weather","support"},OptionalTabs.All.Select(x=>x.Key));
        Assert.Equal(19,FeatureCatalog.Modules.Count());
        Assert.Contains("context.Modules.Where(m=>!_modules||m.Optional)",Src("FeatureGuideWindow.cs"));
        Assert.Contains("_hub.SetTab(feature.Key",Src("FeatureGuideWindow.cs"));
    }
}
