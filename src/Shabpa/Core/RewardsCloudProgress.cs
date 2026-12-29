using System.Globalization;
using System.Text.Json;

namespace Shabpa.Core;

/// <summary>Opt-in account backup of non-wallet progress. This is XP/achievement metadata, not evidence of
/// spendable feathers, purchases or a server-authoritative balance. Personal information and detailed activity
/// remain in local backups. Explicit schema projection is required: never serialize RewardsState to a server.</summary>
public sealed class RewardsCloudProgress
{
    internal const int MaxXp = 10_000_000, MaxStreak = 10000, MaxClaims = 1200;
    private static readonly HashSet<string> MedalIds = new(StringComparer.Ordinal)
    {
        "hello", "tour", "curious", "explorer", "tinker", "firstgame", "gamenight", "allrounder", "marathon", "fiftyhours", "realowl", "firsttick", "doer", "focus", "calm", "broom", "housekeeper", "ontime", "nightdl", "teacher", "careful", "overlay", "friend", "sevennights", "companion", "hundred", "midnight", "pumpkin", "collector", "dnsvisit", "healthvisit", "weathervisit", "micvisit", "playtimevisit", "colourful", "backups3", "morningcall", "telegram", "showoff", "streak7", "streak30", "streak100", "streak365", "lvl10", "lvl25", "lvl50", "lvl75", "lvl100", "quests10", "quests50", "quests200", "quests1000", "sessions10", "sessions100", "chat25", "chat200", "chat1000", "marathon6", "games15", "earlybird", "nowruz", "yalda", "gamer100", "gamer500", "hours200", "hours500", "hours2000", "tasks100", "tasks500", "tasks2000", "focus50", "focus200", "focus1000", "ram100", "ram500", "days200", "days365", "days1000", "coll30", "coll45", "allmedals"
    };
    private static readonly HashSet<string> ClaimIds = new(StringComparer.Ordinal)
    {
        "d.game", "d.game2", "d.focus", "d.focus2", "d.task", "d.task3", "d.ram", "d.power", "d.explore", "d.chat", "d.net", "d.night", "w.days", "w.focus3", "w.chat", "w.focus", "w.task", "w.game6", "w.game12", "w.focus10", "w.streak", "o.profile", "o.tour", "o.birthday", "o.theme", "o.backup", "o.download", "o.bot", "o.power", "o.wake", "o.overlay", "o.game", "o.focus", "o.task", "o.ram", "o.ping", "o.dns", "o.health", "o.mic", "o.weather", "o.launcher", "o.chat", "o.share", "o.days3", "o.wardrobe", "o.firstbuy", "o.gamehistory", "o.twogames", "o.connectioncheck", "o.shadercheck", "o.framecheck", "o.backupverify"
    };

    public int EarnedXp { get; set; }
    public int BestStreak { get; set; }
    public bool TourDone { get; set; }
    public bool TourOffered { get; set; }
    public Dictionary<string, string> Medals { get; set; } = new(StringComparer.Ordinal);
    public List<string> Claims { get; set; } = [];

    private static string Day(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static bool ValidDay(string? date, bool compact = false) => DateTime.TryParseExact(date,
        compact ? "yyyyMMdd" : "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var value) &&
        value.Year is >= 2000 and <= 2200;

    private static bool ValidClaim(string marker)
    {
        if (marker == "gift-5k") return true;
        var split = marker.Split(':', 2);
        var id = split[0];
        if (split.Length == 1) return id.StartsWith("o.", StringComparison.Ordinal) && ClaimIds.Contains(id);
        var date = split[1];
        if (id == "streak") return ValidDay(date);
        return (id is "bonus.d" or "bonus.w" || ClaimIds.Contains(id) && (id.StartsWith("d.") || id.StartsWith("w."))) && ValidDay(date, compact: true);
    }

    internal static RewardsCloudProgress From(RewardsState r) => new()
    {
        EarnedXp = Math.Clamp(r.TotalFeathers, 0, MaxXp),
        BestStreak = Math.Clamp(r.BestStreak, 0, MaxStreak),
        TourDone = r.TourDone, TourOffered = r.TourOffered,
        Medals = r.Medals.Where(kv => MedalIds.Contains(kv.Key) && ValidDay(Day(kv.Value)))
            .ToDictionary(kv => kv.Key, kv => Day(kv.Value), StringComparer.Ordinal),
        Claims = LimitClaims(r.Claimed.Where(ValidClaim)),
    };

    private static List<string> LimitClaims(IEnumerable<string> values)
    {
        var distinct = values.Distinct(StringComparer.Ordinal).ToList();
        // Once-only markers must never be lost. Dated markers are bounded (most recent first).
        return [.. distinct.Where(x => !x.Contains(':')).Order(StringComparer.Ordinal),
                .. distinct.Where(x => x.Contains(':')).OrderByDescending(x => x.Split(':', 2)[1].Replace("-", ""), StringComparer.Ordinal)
                    .ThenBy(x => x, StringComparer.Ordinal).Take(MaxClaims - distinct.Count(x => !x.Contains(':')))];
    }

    internal bool IsValid() =>
        EarnedXp is >= 0 and <= MaxXp && BestStreak is >= 0 and <= MaxStreak &&
        Medals is not null && Medals.Count <= MedalIds.Count && Medals.All(kv => MedalIds.Contains(kv.Key) && ValidDay(kv.Value)) &&
        Claims is not null && Claims.Count <= MaxClaims && Claims.All(x => x is not null && ValidClaim(x)) &&
        Claims.Distinct(StringComparer.Ordinal).Count() == Claims.Count;

    internal static RewardsCloudProgress Merge(RewardsCloudProgress local, RewardsCloudProgress remote)
    {
        if (!local.IsValid() || !remote.IsValid()) throw new ArgumentException("Invalid progress snapshot");
        var combined = new RewardsCloudProgress
        {
            EarnedXp = Math.Max(local.EarnedXp, remote.EarnedXp),
            BestStreak = Math.Max(local.BestStreak, remote.BestStreak),
            TourDone = local.TourDone || remote.TourDone,
            TourOffered = local.TourOffered || remote.TourOffered,
            Medals = new(local.Medals, StringComparer.Ordinal),
            Claims = LimitClaims(local.Claims.Concat(remote.Claims)),
        };
        foreach (var (id, date) in remote.Medals)
            if (!combined.Medals.TryGetValue(id, out var old) || string.CompareOrdinal(old, date) > 0) combined.Medals[id] = date;
        return combined;
    }

    internal static bool Same(RewardsCloudProgress a, RewardsCloudProgress b) =>
        a.EarnedXp == b.EarnedXp && a.BestStreak == b.BestStreak && a.TourDone == b.TourDone && a.TourOffered == b.TourOffered &&
        a.Medals.Count == b.Medals.Count && a.Medals.All(kv => b.Medals.GetValueOrDefault(kv.Key) == kv.Value) &&
        a.Claims.Count == b.Claims.Count && !a.Claims.Except(b.Claims, StringComparer.Ordinal).Any();

    /// <summary>Apply only approved non-wallet metadata, preserving every local wallet and ownership field,
    /// pending bot-transfer receipt, skin, usage/person data and local accounting. No reward is paid here.</summary>
    internal bool ApplyTo(RewardsState local)
    {
        if (!IsValid()) throw new ArgumentException("Invalid progress snapshot");
        var previous = From(local);
        var merged = Merge(previous, this);
        if (Same(previous, merged)) return false;
        local.TotalFeathers = Math.Max(local.TotalFeathers, merged.EarnedXp);
        local.BestStreak = Math.Max(local.BestStreak, merged.BestStreak);
        local.TourDone |= merged.TourDone;
        local.TourOffered |= merged.TourOffered;
        foreach (var (id, date) in merged.Medals)
        {
            var when = DateTime.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (!local.Medals.TryGetValue(id, out var old) || old.Date > when) local.Medals[id] = when;
        }
        local.Claimed = [.. local.Claimed.Union(merged.Claims, StringComparer.Ordinal)];
        return true;
    }

    internal static bool TryRead(JsonElement value, out RewardsCloudProgress? progress)
    {
        progress = null;
        if (value.ValueKind != JsonValueKind.Object) return false;
        var names = value.EnumerateObject().Select(p => p.Name).ToArray();
        string[] fields = ["earnedXp", "bestStreak", "tourDone", "tourOffered", "medals", "claims"];
        if (names.Length != fields.Length || names.Distinct(StringComparer.Ordinal).Count() != fields.Length ||
            fields.Any(f => !names.Contains(f, StringComparer.Ordinal))) return false;
        try
        {
            progress = value.Deserialize<RewardsCloudProgress>(new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
            return progress?.IsValid() == true;
        }
        catch (JsonException) { return false; }
    }
}

/// <summary>Compatibility helper for local-only copies. It never transfers wallet funds/ownership between states.</summary>
public static class RewardsMerge
{
    public static RewardsState Merge(RewardsState local, RewardsState remote)
    {
        var clone = JsonSerializer.Deserialize<RewardsState>(JsonSerializer.Serialize(local))!;
        RewardsCloudProgress.From(remote).ApplyTo(clone);
        return clone;
    }
    public static bool Same(RewardsState a, RewardsState b) =>
        RewardsCloudProgress.Same(RewardsCloudProgress.From(a), RewardsCloudProgress.From(b));
}
