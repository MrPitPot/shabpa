using System.IO;
using System.Buffers.Binary;
using System.Globalization;
using System.Management;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Shabpa.Core;

public enum DiskMedium { Unknown, Hdd, Ssd, Nvme }

/// <summary>One read-only observation of an OS-visible physical disk. Null is unavailable, never a fabricated zero.
/// Remaining endurance is not a prediction of time-to-failure. NVMe byte counters can be controller-wide.</summary>
public sealed record DiskHealthReading(int Number, string Model, ulong? CapacityBytes, string Bus, DiskMedium Medium)
{
    public int? TemperatureC { get; init; }
    public int? RemainingEndurance { get; init; }
    public int? WearPercent { get; init; }
    public int? SparePercent { get; init; }
    public BigInteger? PowerOnHours { get; init; }
    public BigInteger? PowerCycles { get; init; }
    public BigInteger? HostReadBytes { get; init; }
    public BigInteger? HostWrittenBytes { get; init; }
    public BigInteger? MediaErrors { get; init; }
    public BigInteger? ErrorInfoLogEntries { get; init; }
    public BigInteger? UnsafeShutdowns { get; init; }
    public ulong? ReadErrorsUncorrected { get; init; }
    public ulong? WriteErrorsUncorrected { get; init; }
    public ulong? ReallocatedRaw { get; init; }
    public ulong? PendingRaw { get; init; }
    public ulong? OfflineUncorrectableRaw { get; init; }
    public bool? PredictFailure { get; init; }
    public byte? NvmeWarningFlags { get; init; }
    public int? WindowsHealthStatus { get; init; }
    public bool IdentityChanged { get; init; }
    public bool NativeNvme { get; init; }
    public bool NativePrediction { get; init; }
    public bool WindowsReliability { get; init; }
}

public sealed record DiskHealthSnapshot(DateTimeOffset CheckedAt, IReadOnlyList<DiskHealthReading> Drives, string? Problem = null);

internal static class DiskHealthParser
{
    // NVMe SMART/Health Information Log page 02h, from Microsoft NVME_HEALTH_INFO_LOG.
    // Data units are thousands of 512-byte units, not the disk's logical sector size.
    internal static DiskHealthReading? Nvme(DiskHealthReading disk, ReadOnlySpan<byte> log)
    {
        if (log.Length < 512) return null;
        log = log[..512];
        // Discard blank or invalid-filled blocks from a driver that did not return valid SMART data.
        if (log.IndexOfAnyExcept((byte)0) < 0 || log.IndexOfAnyExcept((byte)255) < 0) return null;
        var kelvin = BinaryPrimitives.ReadUInt16LittleEndian(log[1..]);
        int? temp = kelvin is >= 233 and <= 423 ? kelvin - 273 : null;
        int? spare = log[3] <= 100 ? log[3] : null;
        var used = log[5];
        // Reserved bytes alone aren't evidence of an actual health page.
        if (temp is null && spare is not > 0 && log[0] == 0 && used == 0 && log[32..192].IndexOfAnyExcept((byte)0) < 0) return null;
        // 255 is an over-range sentinel, not an exact wear percentage. 0 is legitimate only
        // after a validated, nonblank response; >=100 below the sentinel is consumed endurance.
        int? wear = used == 255 ? null : used;
        return disk with
        {
            TemperatureC = temp, SparePercent = spare, WearPercent = wear,
            RemainingEndurance = wear is { } w ? Math.Max(0, 100 - w) : null,
            HostReadBytes = Units(log[32..48]), HostWrittenBytes = Units(log[48..64]),
            PowerCycles = Counter(log[112..128]), PowerOnHours = Counter(log[128..144]),
            UnsafeShutdowns = Counter(log[144..160]), MediaErrors = Counter(log[160..176]),
            ErrorInfoLogEntries = Counter(log[176..192]),
            NvmeWarningFlags = log[0], NativeNvme = true,
        };
    }

    internal static BigInteger? Counter(ReadOnlySpan<byte> raw) => raw.Length == 16 && raw.IndexOfAnyExcept((byte)255) >= 0
        ? new BigInteger(raw, isUnsigned: true, isBigEndian: false) : null;

    internal static BigInteger? Units(ReadOnlySpan<byte> raw)
    {
        // For NVMe data units, zero explicitly means not reported. Do not infer writes from ETW.
        var units = Counter(raw);
        return units is { } n && n > 0 ? n * 512_000 : null;
    }

    internal static DiskHealthReading? NvmeDescriptor(DiskHealthReading disk, ReadOnlySpan<byte> descriptor)
    {
        // STORAGE_PROTOCOL_DATA_DESCRIPTOR = 8-byte header + 40-byte protocol structure.
        if (descriptor.Length < 48 || U32(descriptor, 0) != 48 || U32(descriptor, 4) != 48 ||
            U32(descriptor, 8) != 3 || U32(descriptor, 12) != 2) return null;
        uint offset = U32(descriptor, 24), length = U32(descriptor, 28);
        if (offset < 40 || length < 512 || (ulong)8 + offset + length > (ulong)descriptor.Length) return null;
        return Nvme(disk, descriptor.Slice(8 + (int)offset, 512));
    }

    internal static byte[] NvmeQuery()
    {
        // STORAGE_DEVICE_PROTOCOL_SPECIFIC_PROPERTY=50, standard query, NVMe=3,
        // Get Log Page=2 / Health Info=02h. No set, format, test, firmware, or admin command.
        var b = new byte[8 + 40 + 512];
        Put(b, 0, 50); Put(b, 8, 3); Put(b, 12, 2); Put(b, 16, 2); Put(b, 24, 40); Put(b, 28, 512);
        return b;
    }

    internal static DiskHealthReading? Prediction(DiskHealthReading disk, ReadOnlySpan<byte> response, bool ata)
    {
        // STORAGE_PREDICT_FAILURE: ULONG status then 512 vendor-specific bytes. The status
        // is trustworthy when the IOCTL succeeded even if the vendor data cannot be decoded.
        if (response.Length < 516) return null;
        var observation = disk with { NativePrediction = true, PredictFailure = U32(response, 0) != 0 };
        // Only decode conventional raw sector attributes on known rotating ATA/SATA drives.
        // SATA SSD attributes and units are vendor-specific, and must never be guessed.
        if (!ata || disk.Medium != DiskMedium.Hdd) return observation;
        var data = response.Slice(4, 512);
        if (data[0] == 0 && data[1] == 0 || data[0] == 255 && data[1] == 255) return observation;
        int sum = 0; foreach (byte b in data) sum += b;
        if (sum % 256 != 0) return observation;
        ulong? reallocated = RawAta(data, 5), pending = RawAta(data, 197), offline = RawAta(data, 198);
        return observation with { ReallocatedRaw = reallocated, PendingRaw = pending, OfflineUncorrectableRaw = offline };
    }

    private static ulong? RawAta(ReadOnlySpan<byte> data, byte id)
    {
        ulong? value = null;
        for (int i = 2; i < 362; i += 12)
        {
            if (data[i] != id) continue;
            if (value.HasValue) return null; // ambiguous duplicate SMART id
            ulong raw = 0;
            for (int j = 0; j < 6; j++) raw |= (ulong)data[i + 5 + j] << (8 * j);
            if (raw == 0xFFFFFFFFFFFFUL) return null;
            value = raw;
        }
        return value;
    }

    internal static DiskHealthReading AddReliability(DiskHealthReading disk, int? temp, int? wear, ulong? hours, ulong? readErrors, ulong? writeErrors)
    {
        // Some drivers supply zero for unspecified WMI wear. Do not infer a perfect SATA SSD
        // from that default. Only a positive in-range SSD endurance counter is usable here.
        var validWear = (disk.Medium is DiskMedium.Ssd or DiskMedium.Nvme) && wear is > 0 and <= 100 ? wear : null;
        bool available = temp is > 0 and <= 150 || validWear.HasValue || hours is > 0 and < ushort.MaxValue || readErrors.HasValue || writeErrors.HasValue;
        return disk with
        {
            TemperatureC = disk.TemperatureC ?? (temp is > 0 and <= 150 ? temp : null),
            WearPercent = disk.WearPercent ?? (disk.NativeNvme ? null : validWear),
            RemainingEndurance = disk.RemainingEndurance ?? (disk.NativeNvme ? null : validWear is { } w ? 100 - w : null),
            PowerOnHours = disk.PowerOnHours ?? (hours is > 0 and < ushort.MaxValue ? new BigInteger(hours.Value) : null),
            ReadErrorsUncorrected = readErrors == ulong.MaxValue ? null : readErrors,
            WriteErrorsUncorrected = writeErrors == ulong.MaxValue ? null : writeErrors,
            WindowsReliability = available,
        };
    }

    internal static uint U32(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(data[offset..]);
    internal static void Put(Span<byte> data, int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(data[offset..], value);
    internal static bool VirtualBus(int bus) => bus is 14 or 15 or 16;
    internal static DiskMedium Medium(int bus, bool? seekPenalty) => bus == 17 ? DiskMedium.Nvme
        : bus is 3 or 11 or 1 or 10 && seekPenalty.HasValue ? (seekPenalty.Value ? DiskMedium.Hdd : DiskMedium.Ssd) : DiskMedium.Unknown;
    internal static string Bus(int bus) => bus switch { 1 => "SCSI", 3 => "ATA", 7 => "USB", 8 => "RAID", 10 => "SAS", 11 => "SATA", 12 => "SD", 13 => "MMC", 17 => "NVMe", _ => "" };
}

/// <summary>Local, on-demand storage information. No driver, installation, SMART enable, repair or self-test.
/// The bundled LHM storage path can enable SMART on unsupported drives; intentionally not used here.
/// Only storage property queries and the OS read-only failure prediction IOCTL are issued.</summary>
public static class DiskHealthService
{
    private static int _running;
    private const string StorageScope = @"root\Microsoft\Windows\Storage";
    private sealed record DiskInfo(int Number, string Model, ulong? Size, int Bus, int? Health, string? ObjectPath);
    private static readonly TimeSpan QueryLimit = TimeSpan.FromSeconds(4);
    public static async Task<DiskHealthSnapshot> ReadAsync(CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows()) return new(DateTimeOffset.Now, [], "unavailable");
        if (Interlocked.CompareExchange(ref _running, 1, 0) != 0) return new(DateTimeOffset.Now, [], "busy");
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(TimeSpan.FromSeconds(24));
        var token = budget.Token;
        var task = Task.Run(() =>
        {
            try { return Read(token); }
            finally { Interlocked.Exchange(ref _running, 0); }
        }); // Only this worker releases the lease, even when an unresponsive driver outlives the UI timeout.
        try { return await task.WaitAsync(token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return new(DateTimeOffset.Now, [], "timeout"); }
    }

    private static DiskHealthSnapshot Read(CancellationToken ct)
    {
        var drives = new List<DiskHealthReading>();
        try
        {
            var disks = Inventory(ct);
            foreach (var item in disks.Take(64))
            {
                ct.ThrowIfCancellationRequested();
                DiskHealthReading? row = new DiskHealthReading(item.Number, item.Model, item.Size, DiskHealthParser.Bus(item.Bus), DiskHealthParser.Medium(item.Bus, null)) { WindowsHealthStatus = item.Health };
                row = QueryDevice(item, row, ct);
                if (row is null) continue; // a virtual/storage-space device, not physical hardware
                ct.ThrowIfCancellationRequested();
                if (item.ObjectPath is { Length: > 0 } && !row.IdentityChanged) row = Reliability(item, row, ct);
                drives.Add(row);
            }
            return new(DateTimeOffset.Now, drives, drives.Count == 0 ? "no-devices" : null);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return new(DateTimeOffset.Now, drives, "partial"); }
    }

    private static IReadOnlyList<DiskInfo> Inventory(CancellationToken ct)
    {
        var disks = new List<DiskInfo>();
        Each(StorageScope, "SELECT Number, FriendlyName, Size, BusType, HealthStatus FROM MSFT_Disk", o =>
        {
            if (Int(o, "Number") is not { } n || n < 0) return;
            var bus = Int(o, "BusType") ?? 0;
            if (DiskHealthParser.VirtualBus(bus)) return;
            disks.Add(new(n, Model(o, "FriendlyName", n), ULong(o, "Size"), bus, Int(o, "HealthStatus"), o.Path.RelativePath));
        }, ct);
        // If the Storage provider isn't available, still include the physical-drive inventory
        // exposed by Windows. Never match SMART counters by model text or serial numbers.
        if (disks.Count == 0)
            Each(@"root\cimv2", "SELECT Index, Model, Size FROM Win32_DiskDrive", o =>
            {
                if (Int(o, "Index") is { } n && n >= 0)
                    disks.Add(new(n, Model(o, "Model", n), ULong(o, "Size"), 0, null, null));
            }, ct);
        return disks.GroupBy(d => d.Number).Where(g => g.Count() == 1).Select(g => g.First()).OrderBy(x => x.Number).ToArray();
    }

    private static DiskHealthReading Reliability(DiskInfo item, DiskHealthReading row, CancellationToken ct)
    {
        // Explicit association to this MSFT_Disk object; DeviceId is validated again. Identical
        // model names and Storage Spaces provider IDs must never attach another disk's counters.
        var counters = new List<(int? Temp, int? Wear, ulong? Hours, ulong? Read, ulong? Write)>();
        Each(StorageScope, $"ASSOCIATORS OF {{{item.ObjectPath}}} WHERE AssocClass=MSFT_DiskToStorageReliabilityCounter ResultClass=MSFT_StorageReliabilityCounter", o =>
        {
            if (int.TryParse(Value(o, "DeviceId")?.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number == item.Number)
                counters.Add((Int(o, "Temperature"), Int(o, "Wear"), ULong(o, "PowerOnHours"), ULong(o, "ReadErrorsUncorrected"), ULong(o, "WriteErrorsUncorrected")));
        }, ct);
        return counters.Count == 1 ? DiskHealthParser.AddReliability(row, counters[0].Temp, counters[0].Wear, counters[0].Hours, counters[0].Read, counters[0].Write) : row;
    }

    private static void Each(string scope, string query, Action<ManagementObject> consume, CancellationToken ct)
    {
        try
        {
            ct.ThrowIfCancellationRequested();
            using var search = new ManagementObjectSearcher(scope, query) { Options = { Timeout = QueryLimit, ReturnImmediately = true, Rewindable = false } };
            using var list = search.Get();
            foreach (ManagementObject o in list)
            {
                using (o) { ct.ThrowIfCancellationRequested(); consume(o); }
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException or InvalidOperationException) { }
    }

    internal static bool ModelMatches(string inventory, string product)
    {
        static string Norm(string value) => new(value.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());
        var a = Norm(inventory); var b = Norm(product);
        return a.Length == 0 || b.Length == 0 || a == b || (Math.Min(a.Length, b.Length) >= 6 && (a.Contains(b, StringComparison.Ordinal) || b.Contains(a, StringComparison.Ordinal)));
    }

    private static string DescriptorText(byte[] descriptor, int field)
    {
        var offset = DiskHealthParser.U32(descriptor, field);
        if (offset == 0 || offset >= descriptor.Length) return "";
        var tail = descriptor.AsSpan((int)offset);
        var end = tail.IndexOf((byte)0);
        return end is > 0 and <= 128 ? Encoding.ASCII.GetString(tail[..end]).Trim() : "";
    }

    private static object? Value(ManagementObject o, string key) { try { return o[key]; } catch (ManagementException) { return null; } }
    private static int? Int(ManagementObject o, string key) => Value(o, key) is { } v && int.TryParse(v.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : null;
    private static ulong? ULong(ManagementObject o, string key) => Value(o, key) is { } v && ulong.TryParse(v.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong n) && n != ulong.MaxValue ? n : null;
    private static string Model(ManagementObject o, string key, int n) => (Value(o, key)?.ToString() ?? "").Trim() is { Length: > 0 } model ? model : $"Disk {n}";

    private const uint QueryProperty = 0x002D1400, PredictFailure = 0x002D1100;
    private static DiskHealthReading? QueryDevice(DiskInfo item, DiskHealthReading row, CancellationToken ct)
    {
        try
        {
            // A read-only query handle, sharing normal OS reads/writes/deletes. Never request GENERIC_WRITE.
            using var handle = OpenReadOnly(item.Number);
            if (handle.IsInvalid) return row;
            var property = new byte[12];
            var descriptor = Query(handle, QueryProperty, property, 1024);
            int bus = item.Bus;
            if (descriptor is { Length: >= 36 } && DiskHealthParser.U32(descriptor, 4) >= 36)
            {
                var actualBus = (int)DiskHealthParser.U32(descriptor, 28);
                if (actualBus != 0) bus = actualBus;
                // A changed bus indicates a possible hotplug/reused index. Do not merge earlier
                // inventory/counter identity with this newly observed physical device.
                var product = DescriptorText(descriptor, 16);
                if (item.Bus != 0 && actualBus != 0 && actualBus != item.Bus ||
                    product.Length > 0 && !item.Model.Equals($"Disk {item.Number}", StringComparison.Ordinal) && !ModelMatches(item.Model, product))
                    return row with { IdentityChanged = true, WindowsHealthStatus = null };
            }
            if (DiskHealthParser.VirtualBus(bus)) return null;
            ct.ThrowIfCancellationRequested();
            DiskHealthParser.Put(property, 0, 7); // StorageDeviceSeekPenaltyProperty (read-only)
            var seek = Query(handle, QueryProperty, property, 12);
            bool? penalty = seek is { Length: >= 9 } && DiskHealthParser.U32(seek, 4) >= 9 && seek[8] <= 1 ? seek[8] != 0 : null;
            row = row with { Bus = DiskHealthParser.Bus(bus), Medium = DiskHealthParser.Medium(bus, penalty) };
            ct.ThrowIfCancellationRequested();
            if (bus == 17)
            {
                var query = DiskHealthParser.NvmeQuery();
                var result = Query(handle, QueryProperty, query, query.Length);
                return result is null ? row : DiskHealthParser.NvmeDescriptor(row, result) ?? row;
            }
            if (bus is 1 or 3 or 7 or 10 or 11)
            {
                var result = Query(handle, PredictFailure, [], 516);
                if (result is not null) return DiskHealthParser.Prediction(row, result, bus is 3 or 11) ?? row;
            }
            return row;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException) { return row; }
    }

    private static SafeFileHandle OpenReadOnly(int index)
    {
        var path = $@"\\.\PhysicalDrive{index}";
        var handle = CreateFile(path, 0x80000000, 7, IntPtr.Zero, 3, 0, IntPtr.Zero); // GENERIC_READ only
        if (!handle.IsInvalid) return handle;
        handle.Dispose();
        return CreateFile(path, 0, 7, IntPtr.Zero, 3, 0, IntPtr.Zero); // metadata-only without elevation when supported
    }

    private static byte[]? Query(SafeFileHandle handle, uint code, byte[] input, int capacity)
    {
        var output = new byte[capacity];
        if (!DeviceIoControl(handle, code, input, input.Length, output, capacity, out int returned, IntPtr.Zero) || returned <= 0 || returned > capacity) return null;
        return output[..returned];
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle handle, uint code, [In] byte[] input, int inputSize, [Out] byte[] output, int outputSize, out int returned, IntPtr overlapped);
}
