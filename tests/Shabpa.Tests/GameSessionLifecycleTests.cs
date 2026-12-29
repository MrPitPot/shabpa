namespace Shabpa.Tests;

public sealed class GameSessionLifecycleTests
{
    private static readonly DateTime Start = new(2026, 12, 28, 18, 0, 0);
    private static readonly GameInfo Fortnite = new(211, "fortniteclient-win64-shipping", "Fortnite", Start.ToUniversalTime());
    private static readonly GameInfo Valorant = new(311, "valorant-win64-shipping", "Valorant", Start.ToUniversalTime());

    private static SensorSnapshot Sensor(GameLifetime life, DateTime time, bool foreground) => new()
    {
        Time = time, GameRunning = foreground,
        GameKey = life.Current?.Process ?? "", GameName = life.Current?.Name ?? "",
        GameIdentity = life.Current?.Identity, GameSince = life.Current?.SessionStart,
        GameAwaitingExit = life.AwaitingExit,
    };

    private static TelemetrySample Reading(GameIdentity identity, string key, bool foreground = true, double fps = 90, long sampledAt = 10_000) => new()
    {
        GameIdentity = identity, GameKey = key, Game = key, GameMetricsAttributable = foreground,
        CpuLoad = 40, CpuLoadAvailable = true, CpuTempC = 60, RamPercent = 50, RamTotalGb = 32,
        Gpu = new GpuReading { TempC = 70, LoadPercent = 75 },
        Fps = fps, FpsProcess = key, DownMbps = 2, UpMbps = 1, NetworkRatesAvailable = true,
        SampledAt = sampledAt,
    };

    [Fact]
    public void Two_hours_with_repeated_alt_tab_keep_one_report_without_other_app_metrics()
    {
        var lifetime = new GameLifetime(Start);
        var recorder = new GameSessionRecorder();
        var reports = new List<FinishedSession>();
        for (int elapsed = 0; elapsed <= 7200; elapsed += 3)
        {
            // Every minute, 15 seconds in another program (including a graphics-heavy IDE).
            var focused = elapsed % 60 < 45;
            var frontId = focused ? Fortnite.Identity : new GameIdentity(711, Start.ToUniversalTime());
            var inGame = lifetime.Update(elapsed == 0 ? Fortnite : null, frontId, GamePresence.Alive, Start.AddSeconds(elapsed));
            Assert.Equal(focused, inGame);
            Assert.Equal(Start, lifetime.Current!.DetectedAt);
            var sensor = Sensor(lifetime, Start.AddSeconds(elapsed), inGame);
            var telemetry = focused
                ? Reading(Fortnite.Identity, Fortnite.Process)
                : Reading(frontId, "codex", fps: 999) with { CpuTempC = 120, Gpu = new GpuReading { TempC = 120, LoadPercent = 99 } };
            var input = GameReportInput.From(sensor, telemetry, true, 10_001, 1000 + elapsed * 100, 10 + elapsed, true);
            Assert.Null(recorder.Feed(input));
        }
        Assert.True(recorder.Active);
        Assert.Equal(Fortnite.Identity, recorder.Identity);
        Assert.Equal(Start, recorder.Started);
        Assert.False(lifetime.Update(null, null, GamePresence.Exited, Start.AddSeconds(7201)));
        if (recorder.Feed(GameReportInput.From(Sensor(lifetime, Start.AddSeconds(7201), false), new(), true, 10_001)) is { } done) reports.Add(done);
        Assert.Null(recorder.Feed(GameReportInput.From(Sensor(lifetime, Start.AddSeconds(7204), false), new(), true, 10_001)));
        Assert.Single(reports);
        Assert.InRange(reports[0].Record.Seconds, 7200, 7201);
        Assert.Equal(90, reports[0].Record.Stat(GameMetric.Fps)!.Avg);
        Assert.Equal(60, reports[0].Record.Stat(GameMetric.CpuTemp)!.Max);
        Assert.Equal(70, reports[0].Record.Stat(GameMetric.GpuTemp)!.Max);
        Assert.InRange(reports[0].Record.DownBytes, 719_000, 720_000);
        Assert.False(reports[0].Record.NetApprox);
    }

    [Fact]
    public void Missing_or_unverifiable_process_is_not_exit_until_confirmed()
    {
        var lifetime = new GameLifetime(Start);
        lifetime.Update(Fortnite, Fortnite.Identity, GamePresence.Unknown, Start);
        Assert.False(lifetime.Update(null, null, GamePresence.Unknown, Start.AddMinutes(1)));
        Assert.Equal(Fortnite.Identity, lifetime.Current!.Identity);
        Assert.True(lifetime.AwaitingExit);
        Assert.False(lifetime.Update(null, null, GamePresence.Missing, Start.AddMinutes(1).AddSeconds(3)));
        Assert.NotNull(lifetime.Current);
        Assert.True(lifetime.Update(null, Fortnite.Identity, GamePresence.Alive, Start.AddMinutes(1).AddSeconds(6)));
        Assert.False(lifetime.AwaitingExit);
        Assert.Equal(Start, lifetime.Current!.DetectedAt);
        lifetime.Update(null, null, GamePresence.Missing, Start.AddMinutes(2));
        Assert.NotNull(lifetime.Current);
        lifetime.Update(null, null, GamePresence.Missing, Start.AddMinutes(2).AddSeconds(3));
        Assert.Null(lifetime.Current);
    }

    [Fact]
    public void A_second_game_cannot_replace_the_primary_but_becomes_eligible_on_its_exit()
    {
        var lifetime = new GameLifetime(Start);
        lifetime.Update(Fortnite, Fortnite.Identity, GamePresence.Alive, Start);
        Assert.False(lifetime.Update(Valorant, Valorant.Identity, GamePresence.Alive, Start.AddMinutes(10)));
        Assert.Equal(Fortnite.Identity, lifetime.Current!.Identity);
        Assert.True(lifetime.Update(Valorant, Valorant.Identity, GamePresence.Exited, Start.AddMinutes(30)));
        Assert.Equal(Valorant.Identity, lifetime.Current!.Identity);
        Assert.Equal(Start.AddMinutes(30), lifetime.Current.DetectedAt);
        Assert.Equal(Start.AddMinutes(30), lifetime.Current.SessionStart);
    }

    [Fact]
    public void Same_name_and_pid_reuse_creates_a_distinct_report_and_rejects_stale_process_look()
    {
        var life = new GameLifetime(Start);
        var rec = new GameSessionRecorder();
        life.Update(Fortnite, Fortnite.Identity, GamePresence.Alive, Start);
        for (int i = 0; i <= 120; i += 3)
            Assert.Null(rec.Feed(GameReportInput.From(Sensor(life, Start.AddSeconds(i), true), Reading(Fortnite.Identity, Fortnite.Process), true, 10001)));
        var newGame = Fortnite with { Start = Fortnite.Start.AddMinutes(3) };
        Assert.True(life.Update(newGame, newGame.Identity, GamePresence.Exited, Start.AddMinutes(3)));
        var first = rec.Feed(GameReportInput.From(Sensor(life, Start.AddMinutes(3), true), Reading(newGame.Identity, newGame.Process), true, 10001));
        Assert.NotNull(first);
        Assert.Equal(newGame.Identity, rec.Identity);
        rec.AddProcessLook(Fortnite.Process, [new ProcUse("old", 20, 300)], Fortnite.Identity);
        Assert.Equal(0, rec.ProcessLooks);
        for (int i = 183; i <= 300; i += 3)
            Assert.Null(rec.Feed(GameReportInput.From(Sensor(life, Start.AddSeconds(i), true), Reading(newGame.Identity, newGame.Process), true, 10001)));
        life.Update(null, null, GamePresence.Exited, Start.AddSeconds(301));
        var second = rec.Feed(GameReportInput.From(Sensor(life, Start.AddSeconds(301), false), new(), true, 10001));
        Assert.NotNull(second);
        Assert.NotEqual(first!.Record.Id, second!.Record.Id);
        Assert.Equal(first.Key, second.Key);
        Assert.Empty(second.Record.Programs);
        Assert.Null(rec.Feed(GameReportInput.From(Sensor(life, Start.AddSeconds(304), false), new(), true, 10001)));
    }

    [Theory]
    [InlineData("Codex")]
    [InlineData("chatgpt")]
    [InlineData("codex-app-server")]
    [InlineData("notepad")]
    [InlineData("fortniteclient-win64-shipping_eac")]
    public void Nongames_are_not_auto_detected_but_explicit_user_list_remains_supported(string process)
    {
        Assert.False(GameRules.Decide(3, 99, true, true, @"C:\Games\x.exe", process, []));
        Assert.True(GameRules.Decide(3, 99, true, true, null, process, [process]));
    }

    [Fact]
    public void Loading_time_is_included_only_while_monitoring_and_logging_were_available()
    {
        var game = Fortnite with { Start = Start.AddMinutes(2).ToUniversalTime() };
        var life = new GameLifetime(Start);
        life.Update(game, game.Identity, GamePresence.Alive, Start.AddMinutes(5));
        Assert.Equal(Start.AddMinutes(2), life.Current!.SessionStart);
        var sensor = Sensor(life, Start.AddMinutes(5), true);
        var rec = new GameSessionRecorder();
        rec.Feed(GameReportInput.From(sensor, Reading(game.Identity, game.Process), true, 10_001));
        Assert.Equal(Start.AddMinutes(2), rec.Started);
        var capped = new GameLifetime(Start.AddMinutes(4));
        capped.Update(game, game.Identity, GamePresence.Alive, Start.AddMinutes(5));
        Assert.Equal(Start.AddMinutes(4), capped.Current!.SessionStart);
        var enabledLater = new GameSessionRecorder();
        enabledLater.Feed(GameReportInput.From(sensor, new(), true, 10_001, enabledSince: Start.AddMinutes(4)));
        Assert.Equal(Start.AddMinutes(4), enabledLater.Started);
    }

    [Fact]
    public void Stale_or_wrong_identity_or_unverified_metrics_are_omitted_without_ending_session()
    {
        var life = new GameLifetime(Start);
        life.Update(Fortnite, Fortnite.Identity, GamePresence.Alive, Start);
        var sensor = Sensor(life, Start, true);
        var fresh = Reading(Fortnite.Identity, Fortnite.Process);
        foreach (var bad in new[] { fresh with { SampledAt = 1 }, fresh with { GameIdentity = Valorant.Identity },
            fresh with { GameMetricsAttributable = false }, fresh with { GameKey = Valorant.Process } })
        {
            var input = GameReportInput.From(sensor, bad, true, 10_001);
            Assert.Equal(Fortnite.Identity, input.Identity);
            Assert.Null(input.CpuTemp);
            Assert.Null(input.GpuLoad);
            Assert.Null(input.DownMbps);
            Assert.Equal(0, input.Fps);
        }
        var wrongFps = GameReportInput.From(sensor, fresh with { FpsProcess = "codex" }, true, 10_001);
        Assert.Equal(0, wrongFps.Fps);
        Assert.Equal(70, wrongFps.GpuTemp);
        var valid = GameReportInput.From(sensor, fresh, true, 10_001);
        Assert.Equal(90, valid.Fps);
        var background = GameReportInput.From(sensor with { GameRunning = false }, fresh, true, 10_001, 10, 20, true);
        Assert.Equal(Fortnite.Identity, background.Identity);
        Assert.True(background.AppKnown);
        Assert.Null(background.GpuTemp);
        Assert.Equal(0, background.Fps);
    }
}
