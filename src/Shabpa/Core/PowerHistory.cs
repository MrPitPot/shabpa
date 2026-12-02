using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Xml.Linq;

namespace Shabpa.Core;

public enum PowerEventKind { Boot, Shutdown, Restart, Sleep, Hibernate, Wake, Unexpected }

public sealed record PowerEvent(DateTime Time, PowerEventKind Kind, string Detail = "")
{
    /// <summary>Counted for on-time but not shown on the timeline.</summary>
    public bool Hidden { get; init; }
    internal DateTime? DetectedAt { get; init; }
    public bool TimeUnknown { get; init; }

    public bool TurnsOn => Kind is PowerEventKind.Boot or PowerEventKind.Wake;
    public bool TurnsOff => Kind is PowerEventKind.Shutdown or PowerEventKind.Restart or PowerEventKind.Sleep or PowerEventKind.Hibernate;

    public string Title => Kind switch
    {
        PowerEventKind.Boot => L.T("روشن شد", "Turned on"),
        PowerEventKind.Shutdown => L.T("خاموش شد", "Shut down"),
        PowerEventKind.Restart => L.T("ری‌استارت شد", "Restarted"),
        PowerEventKind.Sleep => L.T("خوابید", "Went to sleep"),
        PowerEventKind.Hibernate => L.T("هایبرنیت شد", "Hibernated"),
        PowerEventKind.Wake => L.T("بیدار شد", "Woke up"),
        _ => L.T("ناگهانی خاموش شد", "Unexpected shutdown"),
    };
}

/// <summary>Reads power transitions from the Windows System event log (no admin needed).</summary>
public static class PowerHistory
{
    private const string KernelGeneral = "Microsoft-Windows-Kernel-General";
    private const string KernelPower = "Microsoft-Windows-Kernel-Power";
    private const string Troubleshooter = "Microsoft-Windows-Power-Troubleshooter";

    public static List<PowerEvent> Read(DateTime from)
    {
        var raw = new List<PowerEvent>();
        try
        {
            var ms = (long)(DateTime.Now - from).TotalMilliseconds;
            var query = new EventLogQuery("System", PathType.LogName,
                $"*[System[(EventID=1 or EventID=12 or EventID=13 or EventID=41 or EventID=42 or EventID=107 or EventID=1074 or EventID=6008) and TimeCreated[timediff(@SystemTime) <= {ms}]]]");
            using var reader = new EventLogReader(query);
            while (reader.ReadEvent() is { } record)
            {
                using (record)
                {
                    if (record.TimeCreated is not { } time) continue;
                    var ev = Map(record.ProviderName ?? "", record.Id, time, () => Data(record));
                    if (ev is not null) raw.Add(ev);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Write($"event log read failed: {ex.Message}");
        }
        return Tidy(raw).Where(e => e.Time >= from).ToList();
    }

    private static Dictionary<string, string> Data(EventRecord record)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var index = 0;
            var eventData = XDocument.Parse(record.ToXml()).Descendants().FirstOrDefault(e => e.Name.LocalName == "EventData");
            if (eventData is null) return result;
            foreach (var item in eventData.Elements())
            {
                if (item.Name.LocalName == "Data") result[item.Attribute("Name")?.Value ?? $"param{++index}"] = item.Value;
                else if (item.Name.LocalName == "Binary") result["binary"] = item.Value;
            }
        }
        catch { /* malformed event; treat as no data */ }
        return result;
    }

    internal static PowerEvent? Map(string provider, int id, DateTime time, Func<Dictionary<string, string>> data)
    {
        switch (provider, id)
        {
            case (KernelGeneral, 12): return new PowerEvent(time, PowerEventKind.Boot);
            case (KernelGeneral, 13): return new PowerEvent(time, PowerEventKind.Shutdown);
            case (KernelPower, 41): return new PowerEvent(time, PowerEventKind.Unexpected) { TimeUnknown = true };
            case ("EventLog", 6008):
                return PreviousShutdown(data(), time) is { } shutdown
                    ? new PowerEvent(shutdown, PowerEventKind.Unexpected) { DetectedAt = time }
                    : new PowerEvent(time, PowerEventKind.Unexpected) { TimeUnknown = true };
            case (KernelPower, 107): return new PowerEvent(time, PowerEventKind.Wake);
            case (KernelPower, 42):
            {
                // SYSTEM_POWER_STATE: 5 = S4 (hibernate), 2..4 = S1..S3 (sleep).
                var hibernate = data().TryGetValue("TargetState", out var state) && state.Trim() == "5";
                return new PowerEvent(time, hibernate ? PowerEventKind.Hibernate : PowerEventKind.Sleep);
            }
            case (Troubleshooter, 1):
            {
                var d = data();
                d.TryGetValue("WakeSourceText", out var source);
                return new PowerEvent(time, PowerEventKind.Wake, WakeSource(source));
            }
            case ("User32", 1074):
            {
                var d = data();
                var process = d.GetValueOrDefault("param1", "");
                var type = d.GetValueOrDefault("param5", "").ToLowerInvariant();
                var restart = type.Contains("restart") || type.Contains("راه");
                return new PowerEvent(time, restart ? PowerEventKind.Restart : PowerEventKind.Shutdown, Initiator(process));
            }
            default: return null;
        }
    }

    private static DateTime? PreviousShutdown(Dictionary<string, string> data, DateTime detected)
    {
        // EventLog 6008 contains two SYSTEMTIME values: local time followed by UTC.
        // The text inserts are localized to the Windows date/time format.
        var binary = data.GetValueOrDefault("binary", "").Trim();
        Span<byte> payload = stackalloc byte[32];
        if (binary.Length >= 64 && Convert.FromHexString(binary.AsSpan(0, 64), payload, out _, out _) == OperationStatus.Done
            && ReadSystemTime(payload[..16]) is { } local && ReadSystemTime(payload[16..]) is { } utc
            && (utc - local).Duration() <= TimeSpan.FromHours(14))
        {
            var shutdown = DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime();
            if (shutdown <= detected) return shutdown;
        }

        var time = data.GetValueOrDefault("param1", "");
        var date = data.GetValueOrDefault("param2", "");
        var text = string.Concat((date + " " + time).Where(c => char.GetUnicodeCategory(c) != UnicodeCategory.Format));
        foreach (var culture in new[] { CultureInfo.CurrentCulture, CultureInfo.InstalledUICulture })
            if (!string.IsNullOrWhiteSpace(date) && !string.IsNullOrWhiteSpace(time)
                && DateTime.TryParse(text, culture, DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.AssumeLocal, out var parsed)
                && parsed <= detected)
                return parsed;
        return null;
    }

    private static DateTime? ReadSystemTime(ReadOnlySpan<byte> bytes)
    {
        static ushort Field(ReadOnlySpan<byte> value, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(value[offset..]);
        try { return new DateTime(Field(bytes, 0), Field(bytes, 2), Field(bytes, 6), Field(bytes, 8), Field(bytes, 10), Field(bytes, 12), Field(bytes, 14)); }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    internal static string WakeSource(string? source)
    {
        if (string.IsNullOrWhiteSpace(source)) return "";
        if (source.Contains("Shabpa", StringComparison.OrdinalIgnoreCase)) return L.T("بیدارباش شب‌پا", "Shabpa wake timer");
        return source.Trim();
    }

    internal static string Initiator(string process)
    {
        var p = process.ToLowerInvariant();
        if (p.Contains("explorer.exe") || p.Contains("startmenuexperiencehost")) return L.T("از منوی استارت", "From the Start menu");
        if (p.Contains("shabpa")) return L.T("با شب‌پا", "By Shabpa");
        if (p.Contains("shutdown.exe")) return L.T("با دستور shutdown", "By the shutdown command");
        if (p.Contains("mousocoreworker") || p.Contains("trustedinstaller") || p.Contains("usoclient")) return L.T("به‌روزرسانی ویندوز", "Windows Update");
        if (p.Contains("winlogon") || p.Contains("wininit") || p.Contains("svchost") || p.Contains("runtimebroker") || p.Contains("logonui")) return L.T("ویندوز", "Windows");
        var name = process.Split(' ')[0].Split('\\', '/')[^1];
        return name.Length == 0 ? "" : L.T($"با {name}", $"By {name}");
    }

    /// <summary>Collapses the several log entries one transition produces into a single timeline entry.</summary>
    internal static List<PowerEvent> Tidy(IEnumerable<PowerEvent> raw)
    {
        var ordered = raw.OrderBy(e => e.Time).ToList();
        var result = new List<PowerEvent>();
        var reports = ordered.Where(e => e.DetectedAt.HasValue).ToList();
        var boots = ordered.Where(e => e.Kind == PowerEventKind.Boot).Select(e => e.Time).ToList();
        DateTime? ReportingBoot(DateTime detected) => boots.Where(t => t <= detected && detected - t < TimeSpan.FromMinutes(10))
            .Select(t => (DateTime?)t).LastOrDefault();
        foreach (var ev in ordered)
        {
            if (result.Count == 0) { result.Add(ev); continue; }
            var prev = result[^1];
            var gap = ev.Time - prev.Time;

            if (ev.Kind == PowerEventKind.Unexpected)
            {
                if (ev.TimeUnknown && reports.Any(e => e.DetectedAt is { } at && (ev.Time - at).Duration() < TimeSpan.FromMinutes(10)
                        && ReportingBoot(ev.Time) == ReportingBoot(at)))
                    continue;
                if (ev.DetectedAt.HasValue)
                {
                    if (!result.Contains(ev)) result.Add(ev);
                    continue;
                }
                if (result.TakeLast(2).Any(e => e.Kind == PowerEventKind.Unexpected && !e.DetectedAt.HasValue
                        && ev.Time - e.Time < TimeSpan.FromMinutes(10) && ReportingBoot(ev.Time) == ReportingBoot(e.Time)))
                    continue;
                // Windows only learns about a crash on the next boot, so the entry lands just after the
                // boot entry. Put it before the boot, where it belongs on a timeline.
                if (!ev.TimeUnknown && prev.Kind == PowerEventKind.Boot && gap < TimeSpan.FromMinutes(10))
                    result.Insert(result.Count - 1, ev with { Time = prev.Time });
                else
                    result.Add(ev);
                continue;
            }

            // A shutdown/restart request is followed by the kernel's own shutdown (or, with fast
            // startup, hibernate) entry.
            if (ev.TurnsOff && prev.Kind is PowerEventKind.Shutdown or PowerEventKind.Restart && gap < TimeSpan.FromMinutes(10))
                continue;

            if (ev.TurnsOn && prev.TurnsOn && gap < TimeSpan.FromMinutes(2))
            {
                if (prev.Kind == PowerEventKind.Wake && ev.Detail.Length > 0) result[^1] = prev with { Detail = ev.Detail };
                continue;
            }

            if (ev.TurnsOn && prev.Kind == PowerEventKind.Restart && gap < TimeSpan.FromMinutes(10))
            {
                // The boot that completes a restart is part of the restart: keep it for the on-time
                // maths but leave it off the timeline.
                result.Add(new PowerEvent(ev.Time, PowerEventKind.Boot) { Hidden = true });
                continue;
            }

            // Fast startup resumes a hibernated kernel, but to the user that is a boot.
            if (ev.Kind == PowerEventKind.Wake && prev.Kind == PowerEventKind.Shutdown)
            {
                result.Add(new PowerEvent(ev.Time, PowerEventKind.Boot));
                continue;
            }

            result.Add(ev);
        }
        return result;
    }

    /// <summary>How long the machine was on during each of the days in [from, now].</summary>
    public static Dictionary<DateOnly, TimeSpan> OnTime(IReadOnlyList<PowerEvent> events, DateTime from, DateTime now)
    {
        var result = new Dictionary<DateOnly, TimeSpan>();
        for (var d = DateOnly.FromDateTime(from); d <= DateOnly.FromDateTime(now); d = d.AddDays(1))
            result[d] = TimeSpan.Zero;

        // If the first thing we see is the machine turning off, it was on before that.
        var first = events.FirstOrDefault(e => e.TurnsOn || e.TurnsOff || e.Kind == PowerEventKind.Unexpected);
        DateTime? onSince = first is null || first.TurnsOff || first.DetectedAt.HasValue ? from : null;
        var lastSeen = from;

        foreach (var ev in events)
        {
            if (ev.TurnsOn)
            {
                // Still "on" from an earlier marker means the off transition was never logged (a crash).
                if (onSince is { } stale) AddSpan(result, stale, lastSeen);
                onSince = ev.Time;
            }
            else if (ev.TurnsOff || ev.DetectedAt.HasValue)
            {
                if (onSince is { } start) AddSpan(result, start, ev.Time);
                onSince = null;
            }
            if (ev.Kind != PowerEventKind.Unexpected) lastSeen = ev.Time;
        }
        if (onSince is { } open) AddSpan(result, open, now);
        return result;
    }

    private static void AddSpan(Dictionary<DateOnly, TimeSpan> result, DateTime start, DateTime end)
    {
        while (start < end)
        {
            var dayEnd = start.Date.AddDays(1);
            var until = end < dayEnd ? end : dayEnd;
            var key = DateOnly.FromDateTime(start);
            if (result.ContainsKey(key)) result[key] += until - start;
            start = until;
        }
    }
}
