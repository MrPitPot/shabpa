using System.IO;
using Shabpa.Core;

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
    [Fact]
    public void First_show_reserves_seven_days_and_clock_rollback_never_repeats()
    {
        Assert.True(PotioPromo.TryReserve(_folder, Now));
        Assert.False(PotioPromo.TryReserve(_folder, Now.AddDays(-2)));
        Assert.False(PotioPromo.TryReserve(_folder, Now.AddDays(7).AddTicks(-1)));
        Assert.True(PotioPromo.TryReserve(_folder, Now.AddDays(7)));
    }
    [Fact]
    public void Optout_persists_independently_and_prevents_every_future_show()
    {
        Assert.True(PotioPromo.TryReserve(_folder, Now));
        Assert.True(PotioPromo.TryHideForever(_folder));
        Assert.False(PotioPromo.TryReserve(_folder, Now.AddYears(5)));
        Assert.False(PotioPromo.TryReserve(_folder, Now.AddYears(-5)));
    }
    [Fact]
    public void Damaged_preference_fails_closed_without_overwriting_it()
    {
        Directory.CreateDirectory(_folder);
        var file = Path.Combine(_folder, PotioPromo.FileName);
        File.WriteAllText(file, "{bad json");
        Assert.False(PotioPromo.TryReserve(_folder, Now));
        Assert.Equal("{bad json", File.ReadAllText(file));
    }
    [Fact]
    public void Inaccessible_destination_does_not_show_or_claim_saved_optout()
    {
        File.WriteAllText(_folder, "not a directory");
        Assert.False(PotioPromo.TryReserve(_folder, Now));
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
