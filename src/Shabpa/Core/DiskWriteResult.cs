using System.Collections.Generic;

namespace Shabpa.Core;

public sealed record DiskWriteResult(IReadOnlyList<DiskWriteRow> Rows, long Bytes, long UnlistedBytes,
    long EventsLost, string? Problem, double? BytesPerSecond = null, double? UnlistedBytesPerSecond = null)
{
    internal static DiskWriteResult? CheckStart(bool elevated, bool inUse)
    {
        if (elevated && !inUse) return null;
        return new DiskWriteResult(System.Array.Empty<DiskWriteRow>(), 0, 0, 0,
            !elevated ? "needs-admin" : "capture-in-use");
    }
}

/// <summary>Drop superseded samples rather than queue updates during a busy UI.</summary>
internal sealed class DiskWriteLatestSample
{
    private DiskWriteResult? _latest;
    internal void Offer(DiskWriteResult result) => System.Threading.Interlocked.Exchange(ref _latest, result);
    internal DiskWriteResult? Take() => System.Threading.Interlocked.Exchange(ref _latest, null);
}
