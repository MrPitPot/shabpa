using System.IO;
using Shabpa.Core;
using Xunit;

namespace Shabpa.Tests;

public class PotioPromoTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "potio-promo-test-" + Guid.NewGuid());
    private static readonly DateTimeOffset Now = new(2026, 12, 29, 10, 0, 0, TimeSpan.Zero);
    [Fact]
    public void Every_eligibility_condition_is_required()
    {
        Assert.True(PotioPromo.Eligible(true, true, true, true, true, true, true));
        for (int blocked = 0; blocked < 7; blocked++)
        {
            var flags = Enumerable.Range(0, 7).Select(n => n != blocked).ToArray();
            Assert.False(PotioPromo.Eligible(flags[0], flags[1], flags[2], flags[3], flags[4], flags[5], flags[6]));
        }
    }
    [Fact]
    public void Recent_real_input_and_a_quiet_pause_are_required()
    {
        Assert.False(PotioPromo.ReadyAfterInput(100000, null, false));
        Assert.False(PotioPromo.ReadyAfterInput(100000, 99000, false));
        Assert.False(PotioPromo.ReadyAfterInput(100000, 97000, true));
        Assert.True(PotioPromo.ReadyAfterInput(100000, 97000, false));
        Assert.True(PotioPromo.ReadyAfterInput(100000, 55000, false));
        Assert.False(PotioPromo.ReadyAfterInput(100000, 54999, false));
        Assert.False(PotioPromo.ReadyAfterInput(100000, 101000, false));
    }
    private PotioPromoState State() =>
        System.Text.Json.JsonSerializer.Deserialize<PotioPromoState>(File.ReadAllText(Path.Combine(_folder, PotioPromo.FileName)))!;
    private string Begin(DateTimeOffset at)
    {
        var token = PotioPromo.TryBeginAutomatic(_folder, at);
        Assert.NotNull(token);
        return token!;
    }

    [Fact]
    public void First_two_successes_have_one_week_between_then_thirty_days()
    {
        var token = Begin(Now);
        Assert.Equal(0, State().AutoShownCount);
        Assert.Null(State().LastShownUtc);
        Assert.True(PotioPromo.TryFinishAutomatic(_folder, token, Now, displayed: true));
        Assert.Equal(1, State().AutoShownCount);
        Assert.Equal(Now, State().LastShownUtc);
        Assert.Null(PotioPromo.TryBeginAutomatic(_folder, Now.AddDays(-2)));
        Assert.Null(PotioPromo.TryBeginAutomatic(_folder, Now.AddDays(7).AddTicks(-1)));
        var second = Now.AddDays(7);
        token = Begin(second);
        Assert.True(PotioPromo.TryFinishAutomatic(_folder, token, second, displayed: true));
        Assert.Equal(2, State().AutoShownCount);
        Assert.Null(PotioPromo.TryBeginAutomatic(_folder, second.AddDays(7)));
        Assert.Null(PotioPromo.TryBeginAutomatic(_folder, second.AddDays(30).AddTicks(-1)));
        token = Begin(second.AddDays(30));
        Assert.True(PotioPromo.TryFinishAutomatic(_folder, token, second.AddDays(30), true));
        Assert.Equal(3, State().AutoShownCount);
    }

    [Fact]
    public void Canceled_unshown_reservation_does_not_increase_count_or_advance_cadence()
    {
        var token = Begin(Now);
        Assert.Null(PotioPromo.TryBeginAutomatic(_folder, Now)); // no concurrent duplicate
        Assert.False(PotioPromo.TryFinishAutomatic(_folder, "wrong token", Now, true));
        Assert.True(PotioPromo.TryFinishAutomatic(_folder, token, Now, false));
        Assert.Equal(0, State().AutoShownCount);
        Assert.Null(State().LastShownUtc);
        var retry = Begin(Now);
        Assert.True(PotioPromo.TryFinishAutomatic(_folder, retry, Now, true));
        Assert.False(PotioPromo.TryFinishAutomatic(_folder, retry, Now, true));
        Assert.Equal(1, State().AutoShownCount);
    }

    [Fact]
    public void Legacy_timestamp_migrates_conservatively_to_monthly_without_inventing_a_count()
    {
        Directory.CreateDirectory(_folder);
        var file = Path.Combine(_folder, PotioPromo.FileName);
        File.WriteAllText(file, System.Text.Json.JsonSerializer.Serialize(new { LastShownUtc = Now, HiddenForever = false }));
        Assert.Null(PotioPromo.TryBeginAutomatic(_folder, Now.AddDays(7)));
        Assert.Null(PotioPromo.TryBeginAutomatic(_folder, Now.AddDays(30).AddTicks(-1)));
        var token = Begin(Now.AddDays(30));
        Assert.Equal(0, State().AutoShownCount);
        Assert.True(State().LegacyMonthly);
        Assert.Equal(Now, State().LastShownUtc);
        Assert.True(PotioPromo.TryFinishAutomatic(_folder, token, Now.AddDays(30), true));
        Assert.Equal(1, State().AutoShownCount);
    }

    [Fact]
    public void Legacy_optout_is_not_reset_by_migration()
    {
        Directory.CreateDirectory(_folder);
        var file = Path.Combine(_folder, PotioPromo.FileName);
        File.WriteAllText(file, System.Text.Json.JsonSerializer.Serialize(new { LastShownUtc = Now, HiddenForever = true }));
        var original = File.ReadAllText(file);
        Assert.Null(PotioPromo.TryBeginAutomatic(_folder, Now.AddYears(20)));
        Assert.Equal(original, File.ReadAllText(file));
    }

    [Fact]
    public void Pending_crash_reservation_does_not_count_and_prevents_immediate_duplicate()
    {
        _ = Begin(Now);
        Assert.Equal(0, State().AutoShownCount);
        Assert.Null(PotioPromo.TryBeginAutomatic(_folder, Now.AddHours(1)));
        Assert.NotNull(PotioPromo.TryBeginAutomatic(_folder, Now.AddDays(7)));
        Assert.Equal(0, State().AutoShownCount);
    }

    [Fact]
    public void Optout_persists_independently_and_prevents_every_future_automatic_show()
    {
        var token = Begin(Now);
        Assert.True(PotioPromo.TryFinishAutomatic(_folder, token, Now, true));
        Assert.True(PotioPromo.TryHideForever(_folder));
        Assert.Null(PotioPromo.TryBeginAutomatic(_folder, Now.AddYears(5)));
        Assert.Null(PotioPromo.TryBeginAutomatic(_folder, Now.AddYears(-5)));
        Assert.True(State().HiddenForever);
    }

    [Fact]
    public void Explicit_request_does_not_touch_the_automatic_preference_or_cadence()
    {
        var token = Begin(Now);
        Assert.True(PotioPromo.TryFinishAutomatic(_folder, token, Now, true));
        Assert.True(PotioPromo.TryHideForever(_folder));
        var file = Path.Combine(_folder, PotioPromo.FileName);
        var before = File.ReadAllText(file);
        Assert.True(PotioRequest.Matches("یه وی‌پی‌ان خوب معرفی کن"));
        Assert.Equal(before, File.ReadAllText(file));
        Assert.Null(PotioPromo.TryBeginAutomatic(_folder, Now.AddYears(99)));
    }
    [Fact]
    public void Damaged_preference_fails_closed_without_overwriting_it()
    {
        Directory.CreateDirectory(_folder);
        var file = Path.Combine(_folder, PotioPromo.FileName);
        File.WriteAllText(file, "{bad json");
        Assert.Null(PotioPromo.TryBeginAutomatic(_folder, Now));
        Assert.Equal("{bad json", File.ReadAllText(file));
    }
    [Fact]
    public void Inaccessible_destination_does_not_show_or_claim_saved_optout()
    {
        File.WriteAllText(_folder, "not a directory");
        Assert.Null(PotioPromo.TryBeginAutomatic(_folder, Now));
        Assert.False(PotioPromo.TryHideForever(_folder));
    }
    [Fact]
    public void Explicit_cta_has_one_exact_destination_and_fails_gracefully()
    {
        var opened = new List<string>();
        Assert.True(PotioPromo.TryOpen(opened.Add));
        Assert.Equal("https://t.me/PotioVPN_Bot", Assert.Single(opened));
        Assert.False(PotioPromo.TryOpen(_ => throw new InvalidOperationException()));
    }
    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
        else if (File.Exists(_folder)) File.Delete(_folder);
    }
}
