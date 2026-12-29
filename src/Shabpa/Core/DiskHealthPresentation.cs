using System.Numerics;

namespace Shabpa.Core;

/// <summary>Pure presentation policy: only reported metrics, including real zeroes.</summary>
internal static class DiskHealthPresentation
{
    internal enum Kind { Temperature, Endurance, Wear, Hours, Reads, Writes, Spare, Cycles, UnsafeShutdowns, MediaErrors, ErrorLogEntries, ReadErrors, WriteErrors, Reallocated, Pending, Uncorrectable }
    internal sealed record Metric(Kind Id, BigInteger Value, bool Caution = false);

    internal static bool MediaErrorWarning(DiskHealthReading d) => !d.IdentityChanged && d.MediaErrors is { } m && m > 0;
    internal static bool OtherDataErrorWarning(DiskHealthReading d) => !d.IdentityChanged &&
        (d.ReadErrorsUncorrected is > 0 || d.WriteErrorsUncorrected is > 0 ||
            d.Medium == DiskMedium.Hdd && (d.ReallocatedRaw is > 0 || d.PendingRaw is > 0 || d.OfflineUncorrectableRaw is > 0));

    internal static IReadOnlyList<Metric> Metrics(DiskHealthReading d)
    {
        if (d.IdentityChanged) return [];
        var rows = new List<Metric>();
        void Add(Kind kind, BigInteger? value, bool caution = false)
        {
            if (value is { } known) rows.Add(new(kind, known, caution));
        }
        Add(Kind.Temperature, d.TemperatureC);
        Add(Kind.Endurance, d.RemainingEndurance, d.RemainingEndurance is <= 10);
        Add(Kind.Wear, d.WearPercent, d.WearPercent is >= 90);
        Add(Kind.Hours, d.PowerOnHours);
        Add(Kind.Reads, d.HostReadBytes);
        Add(Kind.Writes, d.HostWrittenBytes);
        Add(Kind.Spare, d.SparePercent);
        Add(Kind.Cycles, d.PowerCycles);
        Add(Kind.UnsafeShutdowns, d.UnsafeShutdowns);
        Add(Kind.MediaErrors, d.MediaErrors, MediaErrorWarning(d));
        Add(Kind.ErrorLogEntries, d.ErrorInfoLogEntries);
        Add(Kind.ReadErrors, d.ReadErrorsUncorrected, d.ReadErrorsUncorrected is > 0);
        Add(Kind.WriteErrors, d.WriteErrorsUncorrected, d.WriteErrorsUncorrected is > 0);
        if (d.Medium == DiskMedium.Hdd)
        {
            Add(Kind.Reallocated, d.ReallocatedRaw, d.ReallocatedRaw is > 0);
            Add(Kind.Pending, d.PendingRaw, d.PendingRaw is > 0);
            Add(Kind.Uncorrectable, d.OfflineUncorrectableRaw, d.OfflineUncorrectableRaw is > 0);
        }
        return rows;
    }
}
