namespace Shabpa.Tests;

public sealed class GameClassificationTests
{
    private const string Windows = @"C:\Windows";
    private static bool Auto(string process, string? path = null, GameExecutableMetadata? metadata = null, string? root = Windows) =>
        GameRules.Decide(3, 99, true, true, path, process, [], metadata, root);

    [Theory]
    [InlineData("SnippingTool")]
    [InlineData("SNIPPINGTOOL.EXE")]
    [InlineData("ScreenSketch")]
    [InlineData("ScreenClippingHost")]
    [InlineData("CapturePicker")]
    [InlineData("RuntimeBroker")]
    [InlineData("TextInputHost")]
    [InlineData("StartMenuExperienceHost")]
    [InlineData("ShellExperienceHost")]
    [InlineData("SearchApp")]
    [InlineData("GameBar")]
    [InlineData("ApplicationFrameHost")]
    [InlineData("SystemSettings")]
    [InlineData("msedgewebview2")]
    [InlineData("WindowsTerminal")]
    [InlineData("Codex")]
    public void Capture_shell_and_known_apps_do_not_become_games_even_if_foreground_gpu_activity_is_high(string executable)
    {
        Assert.True(GameRules.IsNotAGame(executable));
        Assert.False(Auto(executable));
        Assert.False(GameRules.Decide(2, 99, true, true, @"D:\Games\foo.exe", executable, []));
        Assert.False(GameRules.Decide(0, 99, true, true, null, executable, []));
    }

    [Theory]
    [InlineData(@"C:\Windows\System32\unlisted.exe")]
    [InlineData(@"c:\WINDOWS\SysWOW64\unlisted.exe")]
    [InlineData(@"C:\Windows\SystemApps\Microsoft.Windows.Client.CBS\unlisted.exe")]
    [InlineData(@"C:/Windows/ImmersiveControlPanel/unlisted.exe")]
    [InlineData(@"\\?\C:\Windows\explorer-new.exe")]
    [InlineData(@"\??\C:\Windows\System32\unlisted.exe")]
    public void Unknown_executable_under_the_actual_windows_root_is_not_a_game(string path) =>
        Assert.False(Auto("unlisted", path));

    [Fact]
    public void Alternate_installation_root_uses_segment_boundary_not_a_hard_coded_c_drive()
    {
        Assert.False(Auto("unlisted", @"E:\Win11\System32\unlisted.exe", root: @"E:\Win11"));
        Assert.True(Auto("realgame", @"E:\Win11Games\realgame.exe", root: @"E:\Win11"));
        Assert.True(Auto("realgame", @"C:\Windows.old\Games\realgame.exe"));
        Assert.True(Auto("realgame", @"D:\Windows\Games\realgame.exe"));
    }

    [Theory]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.ScreenSketch_11.2401.1.0_x64__8wekyb3d8bbwe\newapp.exe")]
    [InlineData(@"D:\WindowsApps\Microsoft.Windows.SnippingTool_12.1.0_x64__8wekyb3d8bbwe\newapp.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.XboxGamingOverlay_7.0_x64__8wekyb3d8bbwe\newapp.exe")]
    [InlineData(@"D:\WindowsApps\MicrosoftWindows.Client.CBS_1.2_x64__cw5n1h2txyewy\newapp.exe")]
    public void Known_utility_package_is_excluded_even_with_an_unknown_executable_name(string path) =>
        Assert.False(Auto("newapp", path));

    [Theory]
    [InlineData("Microsoft® Windows® Operating System", null)]
    [InlineData("Microsoft Windows Operating System", null)]
    [InlineData("Windows Operating System", null)]
    [InlineData(null, "Microsoft® Windows® Operating System")]
    public void Exact_os_version_identity_cannot_be_the_reported_game_title(string? product, string? description) =>
        Assert.False(Auto("unlisted", null, new(product, description, null, null)));

    [Theory]
    [InlineData("Snipping Tool", null, null)]
    [InlineData("Windows tools", "Snip & Sketch", null)]
    [InlineData("Windows", "Shell Infrastructure Host", null)]
    [InlineData("Windows", null, "ScreenClippingHost.exe")]
    public void Specific_microsoft_utility_metadata_blocks_renamed_or_repackaged_tools(string product, string? description, string? original) =>
        Assert.False(Auto("unlisted", @"D:\Tools\unlisted.exe", new(product, description, "Microsoft Corporation", original)));

    [Theory]
    [InlineData("ABDownloadManager")]
    [InlineData("ABDownloadManager.exe")]
    [InlineData("ABDOWNLOADMANAGER.EXE")]
    public void Exact_download_client_is_not_an_automatic_game_but_manual_override_still_wins(string process)
    {
        Assert.True(GameRules.IsNotAGame(process));
        Assert.False(GameRules.Decide(3, 99, true, true, @"D:\Games\ABDownloadManager.exe", process, []));
        Assert.False(GameRules.Decide(2, 99, true, true, null, process, []));
        Assert.True(GameRules.Decide(0, 0, false, false, null, process, ["abdownloadmanager.exe"]));
        // A different executable with a similar name is not excluded by substring.
        Assert.True(GameRules.Decide(3, 99, true, true, null, "ABDownloadManagerAdventure.exe", []));
        Assert.True(GameRules.Decide(3, 99, true, true, null, "realgame.exe", []));
    }

    [Fact]
    public void Explicit_user_game_list_still_wins_except_for_shabpa()
    {
        var os = new GameExecutableMetadata("Microsoft® Windows® Operating System", null, "Microsoft Corporation", "SnippingTool.exe");
        Assert.True(GameRules.Decide(0, 0, false, false, @"C:\Windows\System32\SnippingTool.exe", "SnippingTool.EXE",
            ["SNIPPINGTOOL.exe"], os, Windows));
        Assert.True(GameRules.Decide(0, 0, false, false, null, "realgame", ["RealGame.exe"]));
        Assert.False(GameRules.Decide(3, 99, true, true, null, "SHABPA.EXE", ["Shabpa.exe"]));
    }

    [Theory]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.MinecraftUWP_1.0_x64__8wekyb3d8bbwe\Minecraft.Windows.exe", "Minecraft.Windows", "Minecraft")]
    [InlineData(@"D:\WindowsApps\Microsoft.OpusPG_2.0_x64__8wekyb3d8bbwe\ForzaHorizon.exe", "ForzaHorizon", "Forza Horizon")]
    [InlineData(@"D:\WindowsApps\Microsoft.FlightSimulator_1.2_x64__8wekyb3d8bbwe\FlightSimulator.exe", "FlightSimulator", "Microsoft Flight Simulator")]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.ScreenSketchAdventure_1.0_x64__8wekyb3d8bbwe\game.exe", "game", "ScreenSketch Adventure")]
    [InlineData(@"D:\XboxGames\Halo Infinite\Content\HaloInfinite.exe", "HaloInfinite", "Halo Infinite")]
    public void Publisher_and_store_packaging_alone_do_not_exclude_real_games(string path, string process, string product) =>
        Assert.True(Auto(process, path, new(product, product, "Microsoft Corporation", process + ".exe")));

    [Theory]
    [InlineData(@"D:\Epic Games\Fortnite\FortniteGame\Binaries\Win64\FortniteClient-Win64-Shipping.exe", "fortniteclient-win64-shipping")]
    [InlineData(@"D:\Riot Games\VALORANT\live\ShooterGame\Binaries\Win64\VALORANT-Win64-Shipping.exe", "valorant-win64-shipping")]
    public void Known_game_folder_detection_still_works_in_windowed_mode(string path, string process) =>
        Assert.True(GameRules.Decide(0, 8, false, true, path, process, [], null, Windows));

    [Fact]
    public void Protected_game_with_no_readable_executable_metadata_retains_fullscreen_detection()
    {
        Assert.True(GameRules.Decide(3, 80, true, false, null, "valorant-win64-shipping", [], null, Windows));
        // Non-Microsoft game metadata with a similar (but not exact OS product) title cannot trigger utility exclusion.
        Assert.True(Auto("realgame", @"D:\Games\realgame.exe", new("Snipping Tool Adventure", "Snipping Tool", "Another Studio", "realgame.exe")));
    }
}
