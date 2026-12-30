using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace Shabpa.Core;

internal static class PortableProfileProjection
{
    private static bool SafeText(string name, int max) => name.Length <= max && !name.Any(c =>
        char.IsControl(c) || (char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format && c != '\u200c') || "<>/\\".Contains(c));
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
    internal static Dictionary<string, object?> Build(Hub hub, PortableSnapshot snapshot, PortableConsent approved)
    {
        if (!snapshot.Profile.TryGetProperty("progress", out var p) || !RewardsCloudProgress.TryRead(p, out var remote) || remote is null)
            throw new InvalidDataException("Invalid progress");
        var r = hub.Rewards.State;
        var local = RewardsCloudProgress.From(r);
        var merged = RewardsCloudProgress.Merge(local, remote);
        var changes = new Dictionary<string, object?>();
        if (!RewardsCloudProgress.Same(remote, merged)) changes["progress"] = merged;
        if (approved.Name)
        {
            string n = hub.Settings.Birthday.Name;
            if (!SafeText(n, 60)) throw new InvalidDataException("Invalid name");
            var old = snapshot.Profile.GetProperty("name");
            // Never overwrite a different nonempty name without a separate review.
            if (n.Length > 0 && old.ValueKind == JsonValueKind.Null) changes["name"] = n;
        }
        if (approved.History)
        {
            var data = hub.GameLog.Games.Where(g => g.Name.Length > 0 && SafeText(g.Name, 80)).SelectMany(g => g.Sessions
                .Where(s => s.Seconds is > 0 and <= 604800 && s.Start.Year is >= 2000 and <= 2200)
                .Select(s => { var start = s.Start.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture);
                    return new { id = PortableHistory.IdFor(g.Name,s.Id,start), game = g.Name, startUtc = start, seconds = s.Seconds }; }))
                .DistinctBy(s => s.id).ToArray();
            var existing = snapshot.Profile.GetProperty("history").EnumerateArray().Select(x => x.GetProperty("id").GetString()).ToHashSet();
            var missing = data.Where(s => !existing.Contains(s.id)).ToArray();
            if (missing.Length > 0) changes["history"] = missing;
        }
        if (approved.Archive && !r.Unlimited && r.BotTakes.Count == 0)
        {
            // Preserve only catalogue-recognized ownership IDs, never arbitrary paths.
            var owned = r.Owned.Where(x => BoofiCatalog.Find(x) is not null ||
                x.StartsWith(PremiumTheme.Prefix, StringComparison.Ordinal) && PremiumTheme.Find(x[PremiumTheme.Prefix.Length..]) is not null)
                .Where(x => Regex.IsMatch(x, "^(?:[A-Za-z0-9_-]{1,100}|theme:[A-Za-z0-9_-]{1,94})$")).Distinct().Order(StringComparer.Ordinal).ToArray();
            var worn = r.Worn.Where(x => owned.Contains(x.Value) && new[] {"hat", "glasses", "neck", "watch", "lantern", "fur"}.Contains(x.Key))
                .OrderBy(x => x.Key, StringComparer.Ordinal).ToDictionary(x => x.Key, x => x.Value);
            var theme = Regex.IsMatch(hub.Settings.Theme, "^[A-Za-z0-9_-]{1,100}$") ? hub.Settings.Theme : null;
            var content = new { localFeathers = r.Balance, earnedXp = local.EarnedXp, owned, worn, theme };
            var id = Hash(JsonSerializer.Serialize(content, PortableCloudClient.Json));
            var archives = snapshot.Profile.GetProperty("archives").EnumerateArray().ToArray();
            // Archive slots are immutable; never silently evict a prior record.
            if (archives.Length < 3 && !archives.Any(x => x.GetProperty("id").GetString() == id))
                changes["archive"] = new { kind = "local-unverified", id, content.localFeathers, content.earnedXp, owned, worn, theme };
        }
        return changes;
    }
}
