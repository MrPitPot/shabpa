using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Shabpa.Core;

internal sealed record PortableHistory(string Id,string Game,string StartUtc,int Seconds)
{
    internal static string Hash(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant();
    internal static bool SafeText(string name,int max) => name.Length <= max && !name.Any(c =>
        char.IsControl(c) || (char.GetUnicodeCategory(c) == UnicodeCategory.Format && c != '\u200c') || "<>/\\".Contains(c));
    internal static string Utc(DateTime start) => start.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ",CultureInfo.InvariantCulture);
    internal static bool IsId(string? id) => id is not null && Regex.IsMatch(id,"^[0-9a-f]{64}$");
    internal static string IdFor(string name,string sessionId,string startUtc) =>
        sessionId.StartsWith("portable-",StringComparison.Ordinal) && IsId(sessionId[9..]) ? sessionId[9..] : Hash(name+"\n"+sessionId+"\n"+startUtc);
    internal bool Valid => IsId(Id) && Game is { Length:>0 } && SafeText(Game,80) && Seconds is >0 and <=604800 &&
        DateTime.TryParseExact(StartUtc,"yyyy-MM-ddTHH:mm:ssZ",CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out var d) && d.Year is >=2000 and <=2200 && Utc(d)==StartUtc;
    internal DateTime Start => DateTime.ParseExact(StartUtc,"yyyy-MM-ddTHH:mm:ssZ",CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal).ToLocalTime();
    internal static IReadOnlyList<PortableHistory> Parse(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength()>1000) throw new InvalidDataException("History limit");
        var records = new List<PortableHistory>();
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || item.EnumerateObject().Count()!=4 ||
                !item.TryGetProperty("id",out _) || !item.TryGetProperty("game",out _) ||
                !item.TryGetProperty("startUtc",out _) || !item.TryGetProperty("seconds",out _))
                throw new InvalidDataException("Invalid history format");
            var entry=item.Deserialize<PortableHistory>(PortableCloudClient.Json);
            if (entry is null || !entry.Valid) throw new InvalidDataException("Invalid history record");
            records.Add(entry);
        }
        if (records.Select(x=>x.Id).Distinct(StringComparer.Ordinal).Count()!=records.Count) throw new InvalidDataException("Duplicate history IDs");
        return records;
    }
}
