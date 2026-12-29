using System.IO;
using Shabpa.Core;
using Xunit;

namespace Shabpa.Tests;

public sealed class SteamBoofiRegressionTests
{
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "Steam");
    private static readonly string Client = Path.Combine(Folder, "steam.exe");
    private static string Helper(string dir) => Path.Combine(Folder, "bin", "cef", dir, "steamwebhelper.exe");

    [Theory]
    [InlineData("cef.win7x64")]
    [InlineData("cef.win7")]
    [InlineData("cef.win10x64")]
    [InlineData("cef.win11x86")]
    public void Trusted_client_and_versioned_cef_helper_are_recognized(string dir)
    {
        Assert.Equal("steam", SteamTarget.ProcessIdentity(Client, Client));
        Assert.Equal("steamwebhelper", SteamTarget.ProcessIdentity(Client, Helper(dir)));
        Assert.True(SteamTarget.Identity(Client, Helper(dir), "Steam"));
        Assert.True(SteamTarget.Identity(Client, Helper(dir), "Steam - Downloads"));
    }

    [Fact]
    public void Foreign_helper_sibling_install_and_non_cef_descendants_are_rejected()
    {
        foreach (var untrusted in new[] {
            Path.Combine(Folder + "-other", "steam.exe"), Path.Combine(Folder + "-other", "bin", "cef", "cef.win7x64", "steamwebhelper.exe"),
            Path.Combine(Folder, "steamapps", "common", "Game", "steamwebhelper.exe"), Helper("cef.win7x64-other"),
            Path.Combine(Folder, "bin", "cef", "cef.win7x64", "other.exe"), Path.Combine(Folder, "bin", "cef", "cef.win7x64", "extra", "steamwebhelper.exe"),
            "steam.exe", "steamwebhelper.exe" }) Assert.Null(SteamTarget.ProcessIdentity(Client, untrusted));
        Assert.Null(SteamTarget.ProcessIdentity(Client, null));
    }

    [Theory]
    [InlineData("Steam Sign In")]
    [InlineData("Steam - Purchase")]
    [InlineData("Steam Friends")]
    [InlineData("Steam - Settings")]
    [InlineData("Steam Browser")]
    [InlineData("")]
    public void Signin_purchase_friends_and_other_dialogs_are_not_main(string title) =>
        Assert.False(SteamTarget.Identity(Client, Client, title));

    [Fact]
    public void Same_root_trusted_cef_child_is_admitted_but_foreign_or_invalid_hit_is_not()
    {
        Assert.True(SteamTarget.ChildIdentity(100, 100, 10, 10, false));
        Assert.True(SteamTarget.ChildIdentity(100, 100, 10, 11, true));
        Assert.False(SteamTarget.ChildIdentity(100, 100, 10, 11, false));
        Assert.False(SteamTarget.ChildIdentity(100, 101, 10, 10, true));
        Assert.False(SteamTarget.ChildIdentity(100, 100, 10, 0, true));
        Assert.False(SteamTarget.ChildIdentity(0, 0, 10, 10, true));
    }

    [Fact]
    public void Capture_is_a_single_window_and_rejects_injected_or_unidentified_clicks()
    {
        Assert.True(SteamTarget.Recordable(0, 100, 0, true));
        Assert.True(SteamTarget.Recordable(100, 100, 0, true));
        Assert.False(SteamTarget.Recordable(100, 101, 0, true));
        Assert.False(SteamTarget.Recordable(0, 100, 1, true));
        Assert.False(SteamTarget.Recordable(0, 100, 2, true));
        Assert.False(SteamTarget.Recordable(0, 100, 0, false));
        Assert.False(SteamTarget.Recordable(0, 0, 0, true));
    }

    [Fact]
    public void Dispatch_never_sends_with_invalid_target_and_restricts_mouse_messages()
    {
        var steps = new List<uint>();
        bool Sent(uint msg, int _) { steps.Add(msg); return true; }
        Assert.False(SteamTarget.Dispatch(new MacroStep(), () => false, Sent));
        Assert.Empty(steps);
        Assert.False(SteamTarget.Dispatch(new MacroStep { Button = "unknown" }, () => true, Sent));
        Assert.Empty(steps);
        Assert.True(SteamTarget.Dispatch(new MacroStep(), () => true, Sent));
        Assert.Equal(new uint[] { 0x201, 0x202 }, steps);
        steps.Clear();
        Assert.True(SteamTarget.Dispatch(new MacroStep { Button = "wheel", Wheel = 2 }, () => true, Sent));
        Assert.Equal(new uint[] { 0x20A }, steps);
    }

    [Fact]
    public void Desktop_chat_is_only_available_while_visible_and_not_sulking_or_paused()
    {
        Assert.True(BoofiInteraction.CanChat(true,false,false,false));
        Assert.False(BoofiInteraction.CanChat(false,false,false,false));
        Assert.False(BoofiInteraction.CanChat(true,true,false,false));
        Assert.False(BoofiInteraction.CanChat(true,false,true,false));
        Assert.False(BoofiInteraction.CanChat(true,false,false,true));
    }

    [Theory]
    [InlineData(true,false,true)]
    [InlineData(true,true,false)]
    [InlineData(false,false,false)]
    [InlineData(false,true,false)]
    public void Main_dock_preserves_the_saved_preference_and_reappears_when_desktop_is_hidden(bool setting, bool visible, bool expected) =>
        Assert.Equal(expected, BoofiInteraction.MainDockAllowed(setting, visible));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Desktop_dialogues_have_variety_in_each_language(bool en)
    {
        var rng = new Random(73);
        int Variety(Func<string> next) => Enumerable.Range(0, 180).Select(_ => next()).Distinct().Count();
        Assert.True(Variety(() => AngerMeter.PlayLine(en, rng)) >= 8);
        Assert.True(Variety(() => AngerMeter.Line(1, en, rng)) >= 6);
        Assert.True(Variety(() => AngerMeter.Line(2, en, rng)) >= 5);
        Assert.True(Variety(() => AngerMeter.HardLine(en, rng)) >= 5);
        Assert.True(Variety(() => AngerMeter.Grumble(en, rng)) >= 6);
        Assert.True(Variety(() => AngerMeter.Forgive(en, rng)) >= 3);
    }
}
