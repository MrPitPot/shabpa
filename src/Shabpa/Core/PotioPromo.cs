using System.IO;
using System.Text.Json;

namespace Shabpa.Core;

/// <summary>Local preference only; no identifiers or telemetry. Stored separately from settings backup/recovery
/// so restoring an older settings snapshot cannot re-enable a permanently dismissed promotion.</summary>
internal sealed record PotioPromoState(DateTimeOffset? LastShownUtc = null, bool HiddenForever = false);
internal static class PotioPromo
{
    internal const string Handle = "@PotioVPN_Bot";
    internal const string Url = "https://t.me/PotioVPN_Bot";
    internal const string FileName = "potio-promo.json";
    internal static readonly TimeSpan Interval = TimeSpan.FromDays(7);
    internal static readonly TimeSpan ForegroundDelay = TimeSpan.FromSeconds(45);
    internal static readonly TimeSpan InputQuietPeriod = TimeSpan.FromSeconds(3);
    internal static readonly TimeSpan RecentInputWindow = TimeSpan.FromSeconds(45);
    // A genuine interaction in this window, followed by a brief pause. No ads in an abandoned window or while typing.
    internal static bool ReadyAfterInput(long now, long? lastInput, bool editingOrDragging) =>
        !editingOrDragging && lastInput is { } last && now >= last &&
        now - last >= InputQuietPeriod.TotalMilliseconds && now - last <= RecentInputWindow.TotalMilliseconds;

    internal static bool Due(PotioPromoState state, DateTimeOffset now) =>
        !state.HiddenForever && (state.LastShownUtc is not { } last || now >= last && now - last >= Interval);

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

    // Reserve before showing: failure, a corrupt preference, or a crash never causes repeated ads.
    internal static bool TryReserve(string folder, DateTimeOffset now)
    {
        lock (Gate)
        {
            try
            {
                var file = Path.Combine(folder, FileName);
                var state = Read(file);
                if (!Due(state, now)) return false;
                Write(file, state with { LastShownUtc = now.ToUniversalTime() });
                return true;
            }
            catch { return false; } // fail closed: no durable preference, no promotion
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
