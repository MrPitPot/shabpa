using Shabpa.Core;

namespace Shabpa.Tests;

public class SteamBoofiVisualTests
{
    [Theory]
    [InlineData("ln-blue_b.png")]
    [InlineData("ln-moon_b.png")]
    [InlineData("ln-jar_b.png")]
    [InlineData("ln-plasma_b.png")]
    [InlineData("ln-phoenix_b.png")]
    [InlineData("ln-sun_b.png")]
    public void FullHaloExtendsBeyondFormerClippedSource(string file)
    {
        var glow = BoofiGlow.For(file)!.Value;
        Assert.True(glow.X + glow.Radius > 768);
        Assert.True(glow.Y + glow.Radius > 768);
        Assert.True(glow.A > 0);
        Assert.True(BoofiGlow.FadeFront(file.Replace("_b", "")));
        // At original art scale the entire unrotated glow fits the desktop host.
        Assert.InRange(-25.6 + (glow.X + glow.Radius) * 151.2 / 768, 100, 170);
        Assert.InRange(-19.2 + (glow.Y + glow.Radius) * 151.2 / 768, 120, 170);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(2)]
    public void VisualPaddingDoesNotChangePhysicalSilhouetteOrInteraction(double scale)
    {
        var newBox = DeskFootprint.At(scale);
        var host = newBox.Host(new Pt(100, 200));
        double oldY = 104 - 102 * .75;
        Assert.InRange(Math.Abs(host.y + (oldY + DeskFootprint.VisualPad) * scale - 200), 0, 1);
        Assert.True(DeskFootprint.Hit(DeskFootprint.HostWidth / 2 * scale, (DeskFootprint.HostHeight - DeskFootprint.VisualPad - 45) * scale, scale));
        Assert.False(DeskFootprint.Hit(10 * scale, 10 * scale, scale));
        Assert.False(DeskFootprint.Hit((DeskFootprint.HostWidth - 10) * scale, (DeskFootprint.HostHeight - DeskFootprint.VisualPad - 45) * scale, scale));
    }

    [Fact]
    public void ManualSteamTestIsRestrictedToExactlyTheSavedLesson()
    {
        var id = Guid.NewGuid();
        var path = OperatingSystem.IsWindows() ? @"C:\Steam\steam.exe" : "/Steam/steam.exe";
        var launcher = new LauncherInfo { Key = "steam", ExePath = path };
        var lesson = new LauncherMacro { LauncherKey = "steam", LessonId = id, SteamClient = path,
            WindowClass = "SDL_app", WindowProcess = "steamwebhelper", Steps = [new()] };
        Assert.True(SteamManualTest.Eligible(launcher, lesson, id, false, false));
        Assert.False(SteamManualTest.Eligible(launcher, lesson, Guid.NewGuid(), false, false));
        Assert.False(SteamManualTest.Eligible(launcher, lesson, id, true, false));
        Assert.False(SteamManualTest.Eligible(launcher, lesson, id, false, true));
        Assert.False(SteamManualTest.Eligible(launcher, null, id, false, false));
        launcher.ExePath = OperatingSystem.IsWindows() ? @"D:\Other\steam.exe" : "/Other/steam.exe";
        Assert.False(SteamManualTest.Eligible(launcher, lesson, id, false, false));
        launcher.ExePath = path;
        lesson.Steps.Clear();
        Assert.False(SteamManualTest.Eligible(launcher, lesson, id, false, false));
    }
}
