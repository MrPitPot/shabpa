using System.IO;
using System.Text.Json;
using Shabpa.Core;
using Xunit;

namespace Shabpa.Tests;
public class SteamOpeningTests
{
    static readonly string Root = Path.Combine(Path.GetTempPath(), "OtherDrive");
    static readonly string Exe = Path.Combine(Root, "Custom", "steam.exe");
    [Theory]
    [InlineData(@"HKCU\Software\Valve\Steam","SteamExe")]
    [InlineData(@"HKCU\Software\Valve\Steam","SteamPath")]
    [InlineData(@"HKLM\SOFTWARE\Valve\Steam","InstallPath")]
    [InlineData(@"HKLM\SOFTWARE\WOW6432Node\Valve\Steam","InstallPath")]
    public void Registry(string key,string field)
    {
        bool present = true;
        var probe = new LauncherProbe {
            Registry = (k,f) => k == key && f == field ? (field == "SteamExe" ? Exe : Path.GetDirectoryName(Exe)) : null,
            Exists = p => present && p == Exe };
        Assert.Equal("steam", Assert.Single(LauncherDetector.Detect(probe)).Key);
        present = false;
        Assert.Empty(LauncherDetector.Detect(probe));
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Discovery(bool games)
    {
        var path = Path.Combine(games ? Path.Combine(Root,"Games") : Root,"Steam","steam.exe");
        var probe = new LauncherProbe { Roots = games ? [] : [Root], Drives = games ? [Root] : [],
            Registry = (_,f) => f == "SteamExe" ? Path.Combine(Root,"wrong.exe") : null,
            Exists = p => p == path || p.EndsWith("wrong.exe") };
        Assert.Equal(path, LauncherDetector.Detect(probe).Single(x => x.Key=="steam").ExePath);
    }
    [Theory]
    [InlineData(SteamOpenTarget.Client)]
    [InlineData(SteamOpenTarget.Downloads)]
    public void LegacyOpeningStaysDisabled(SteamOpenTarget choice)
    {
        var plan = new DownloadPlan { LauncherKey="steam", ExePath=Exe, SteamOpen=choice, OpenOnly=true, UseMacro=false, RepeatDays=[DayOfWeek.Friday] };
        var copy = JsonSerializer.Deserialize<DownloadPlan>(JsonSerializer.Serialize(plan))!;
        Assert.True(copy.Disabled && copy.OpenOnly && !copy.UseMacro);
        Assert.Equal(choice, copy.SteamOpen);
        Assert.Equal(DayOfWeek.Friday, Assert.Single(copy.RepeatDays));
        copy.ActAtEnd = true;
        Assert.True(copy.Disabled);
        plan.UseMacro = true;
        Assert.True(plan.Disabled);
        plan.UseMacro = false;
        plan.ExePath = "steam.exe";
        Assert.True(plan.Disabled);
    }
    [Fact] public void Legacy()
    {
        var old = JsonSerializer.Deserialize<DownloadPlan>("""{"LauncherKey":"steam","OpenOnly":true,"UseMacro":false,"NightGames":[]}""")!;
        Assert.NotNull(old.NightGames);
        Assert.True(old.Disabled);
        old.NightGames = null;
        old.ExePath = Exe;
        Assert.True(old.Disabled);
        Assert.False(new DownloadPlan { LauncherKey = "epic" }.Disabled);
    }
    [Fact] public void SharedTotalAvailability()
    {
        Assert.False(EnergyPower.HasTotal(new SensorSnapshot()));
        Assert.True(EnergyPower.HasTotal(new SensorSnapshot { RestWatts = 0, TotalWatts = 0 }));
        Assert.False(EnergyPower.HasTotal(new SensorSnapshot { RestWatts = 0, TotalWatts = double.NaN }));
    }
    [Fact] public void Totals()
    {
        var gpu = new EnergyPower(55,EnergySource.Asic,10);
        Assert.Equal(550d,EnergyPower.Total(69,EnergyPower.Select(231,1,3011,gpu),250));
        Assert.Equal(374d,EnergyPower.Total(69,EnergyPower.Select(231,1,11,gpu),250));
    }
}
