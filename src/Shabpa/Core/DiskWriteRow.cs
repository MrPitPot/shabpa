namespace Shabpa.Core;

public sealed record DiskWriteRow(int Disk, int Pid, string? Process, long Bytes,
    double? BytesPerSecond = null, string? LastPath = null);
