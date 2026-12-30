using System.IO;
using System.Text.Json;

namespace Shabpa.Core;

/// <summary>Local preference only; no identifiers or telemetry. Stored separately from settings backup/recovery
/// so restoring an older settings snapshot cannot re-enable a permanently dismissed promotion.</summary>
internal sealed record PotioPromoState(DateTimeOffset? LastShownUtc = null, bool HiddenForever = false,
    int? AutoShownCount = null, bool LegacyMonthly = false, string? PendingToken = null,
    DateTimeOffset? PendingUtc = null);
internal static class PotioPromo
{
    internal const string Handle = "@PotioVPN_Bot";
    internal const string Url = "https://t.me/PotioVPN_Bot";
    internal const string FileName = "potio-promo.json";
    internal static readonly TimeSpan WeeklyInterval = TimeSpan.FromDays(7);
    internal static readonly TimeSpan MonthlyInterval = TimeSpan.FromDays(30);
    internal static readonly TimeSpan ForegroundDelay = TimeSpan.FromSeconds(45);
    internal static readonly TimeSpan InputQuietPeriod = TimeSpan.FromSeconds(3);
    internal static readonly TimeSpan RecentInputWindow = TimeSpan.FromSeconds(45);
    // A genuine interaction in this window, followed by a brief pause. No ads in an abandoned window or while typing.
    internal static bool ReadyAfterInput(long now, long? lastInput, bool editingOrDragging) =>
        !editingOrDragging && lastInput is { } last && now >= last &&
        now - last >= InputQuietPeriod.TotalMilliseconds && now - last <= RecentInputWindow.TotalMilliseconds;

    // Legacy state recorded reserves, not successful impressions. Do not invent a count:
    // if an old timestamp exists, conservatively continue on the monthly schedule.
    internal static PotioPromoState Migrate(PotioPromoState state) =>
        state.AutoShownCount is not null ? state : state with
        { AutoShownCount = 0, LegacyMonthly = state.LegacyMonthly || state.LastShownUtc.HasValue };

    internal static TimeSpan IntervalFor(PotioPromoState state)
    {
        state = Migrate(state);
        return state.LegacyMonthly || state.AutoShownCount.GetValueOrDefault() >= 2 ? MonthlyInterval : WeeklyInterval;
    }

    internal static bool Due(PotioPromoState state, DateTimeOffset now)
    {
        if (state.HiddenForever || state.AutoShownCount is < 0) return false;
        var last = state.LastShownUtc;
        // A crash after a pending reservation must not immediately repeat an offer.
        if (state.PendingUtc is { } pending && (last is null || pending > last)) last = pending;
        return last is null || now >= last && now - last >= IntervalFor(state);
    }

    // Pure eligibility gate; all inputs are measured by the actual window and hub.
    internal static bool Eligible(bool normalProfile, bool foreground, bool activeMain, bool onboardingComplete,
        bool dialogFree, bool gameFree, bool shutdownFree) =>
        normalProfile && foreground && activeMain && onboardingComplete && dialogFree && gameFree && shutdownFree;

    private static readonly object Gate = new();
    private static PotioPromoState Read(string file)
    {
        try { return JsonSerializer.Deserialize<PotioPromoState>(File.ReadAllText(file)) ?? throw new InvalidDataException(); }
        catch (FileNotFoundException) { return new(); }
        catch (DirectoryNotFoundException) { return new(); }
    }

    private static void Write(string file, PotioPromoState state)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, state);
                stream.Flush(true);
            }
            File.Move(temp, file, overwrite: true);
        }
        finally { try { File.Delete(temp); } catch { } }
    }

    // Persist a pending token before showing, but do not increment impressions until
    // the actual foreground card was successfully attached and made visible.
    internal static string? TryBeginAutomatic(string folder, DateTimeOffset now)
    {
        lock (Gate)
        {
            try
            {
                var file = Path.Combine(folder, FileName);
                var state = Migrate(Read(file));
                if (!Due(state, now)) return null;
                var token = Guid.NewGuid().ToString("N");
                Write(file, state with { PendingToken = token, PendingUtc = now.ToUniversalTime() });
                return token;
            }
            catch { return null; } // corrupt/inaccessible preference fails closed
        }
    }

    internal static bool TryFinishAutomatic(string folder, string token, DateTimeOffset now, bool displayed)
    {
        lock (Gate)
        {
            try
            {
                var file = Path.Combine(folder, FileName);
                var state = Migrate(Read(file));
                if (state.PendingToken != token || state.PendingUtc is not { } reserved || state.AutoShownCount is < 0) return false;
                var next = state with { PendingToken = null, PendingUtc = null };
                if (displayed)
                    next = next with { LastShownUtc = (now >= reserved ? now : reserved).ToUniversalTime(),
                        AutoShownCount = (int)Math.Min(int.MaxValue, (long)state.AutoShownCount.GetValueOrDefault() + 1) };
                Write(file, next);
                return true;
            }
            catch { return false; }
        }
    }

    internal static bool TryHideForever(string folder)
    {
        lock (Gate)
        {
            try
            {
                var file = Path.Combine(folder, FileName);
                Write(file, Read(file) with { HiddenForever = true });
                return true;
            }
            catch { return false; }
        }
    }

    internal static bool TryOpen(Action<string> open)
    {
        try { open(Url); return true; }
        catch { return false; }
    }
}
