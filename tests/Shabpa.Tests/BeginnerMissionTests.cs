using Shabpa.Core;

namespace Shabpa.Tests;

public sealed class BeginnerMissionTests
{
    private static RewardsContext Context(RewardsState rewards) =>
        new(rewards, new AppState(), new DateTime(2026, 12, 29), 30);

    private static QuestDef Quest(string id) => RewardsCatalog.Once.Single(q => q.Id == id);

    [Fact]
    public void History_requires_both_a_recorded_game_and_a_visit()
    {
        var rewards = new RewardsState();
        var mission = Quest("o.gamehistory");
        Assert.Equal(0, mission.Value(Context(rewards)));
        rewards.Pages.Add("playtime");
        Assert.Equal(1, mission.Value(Context(rewards)));
        rewards.Counters["gameSessions"] = 1;
        Assert.Equal(2, mission.Value(Context(rewards)));
    }

    [Fact]
    public void Second_game_must_be_distinct_not_a_different_letter_case()
    {
        var rewards = new RewardsState();
        var mission = Quest("o.twogames");
        rewards.Games.AddRange(["Fortnite", "FORTNITE", "fortnite"]);
        Assert.Equal(1, mission.Value(Context(rewards)));
        rewards.Games.Add("Valorant");
        Assert.Equal(2, mission.Value(Context(rewards)));
    }

    [Theory]
    [InlineData("o.connectioncheck", "connectionCheckCompleted")]
    [InlineData("o.shadercheck", "shaderScanCompleted")]
    [InlineData("o.framecheck", "frameCaptureCompleted")]
    [InlineData("o.backupverify", "backupVerifyCompleted")]
    public void The_diagnostic_missions_require_their_actual_completion_marker(string id, string key)
    {
        var rewards = new RewardsState();
        rewards.Pages.AddRange(["health", "files", "ping"]);
        var mission = Quest(id);
        Assert.Equal(0, mission.Value(Context(rewards)));
        rewards.Counters[key] = 1;
        Assert.Equal(mission.Target, mission.Value(Context(rewards)));
        Assert.Equal(id, RewardsCatalog.ClaimKey(mission, new DateTime(2026, 12, 29)));
        Assert.Equal(id, RewardsCatalog.ClaimKey(mission, new DateTime(2030, 1, 1)));
    }
}
