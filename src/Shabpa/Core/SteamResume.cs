using System.Drawing;

namespace Shabpa.Core;

// Retain the result type shared with Epic and Riot and the pure parsers.
// There is no client automation or access to Steam files here.
public static class SteamResume
{
    public enum Outcome { Resumed, AlreadyRunning, NothingQueued, NoWindow, ScreenLocked }

    /// <summary>The round button's colour: a clear blue (about 40,135,225) and not the dark page around it.</summary>
    internal static bool IsButtonBlue(Color c) => c.B >= 190 && c.G is >= 95 and <= 175 && c.R <= 90 && c.B - c.R >= 110;

    /// <summary>Centre of the largest blue blob in <paramref name="pixels"/> (scanned on a coarse grid), or null.
    /// The button is a filled circle roughly 40 px across, so a blob needs a handful of hits to count.</summary>
    internal static (int x, int y)? FindButton(int width, int height, Func<int, int, Color> pixel)
    {
        const int Step = 3;
        var hits = new List<(int x, int y)>();
        for (var y = 0; y < height; y += Step)
            for (var x = 0; x < width; x += Step)
                if (IsButtonBlue(pixel(x, y))) hits.Add((x, y));
        if (hits.Count < 12) return null;

        // Group hits that touch (within two grid steps) and keep the biggest group.
        var groups = new List<List<(int x, int y)>>();
        foreach (var hit in hits)
        {
            List<(int x, int y)>? home = null;
            foreach (var group in groups)
            {
                if (!group.Any(p => Math.Abs(p.x - hit.x) <= Step * 2 && Math.Abs(p.y - hit.y) <= Step * 2)) continue;
                if (home is null) { group.Add(hit); home = group; }
                else { home.AddRange(group); group.Clear(); break; }
            }
            if (home is null) groups.Add([hit]);
            groups.RemoveAll(g => g.Count == 0);
        }
        var best = groups.OrderByDescending(g => g.Count).First();
        return best.Count < 12 ? null : ((int)best.Average(p => p.x), (int)best.Average(p => p.y));
    }

    /// <summary>The time of the last "Current download rate" line in a piece of content log, or null.</summary>
    internal static DateTime? LastDownloadRateAt(string log)
    {
        DateTime? last = null;
        foreach (var line in log.Split((char)10))
        {
            if (!line.Contains("Current download rate", StringComparison.Ordinal) || line.Length < 21 || line[0] != '[') continue;
            if (DateTime.TryParseExact(line.AsSpan(1, 19), "yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var at))
                last = at;
        }
        return last;
    }
}
