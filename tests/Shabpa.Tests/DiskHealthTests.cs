using System.Buffers.Binary;
using System.Numerics;
using Shabpa.Core;

namespace Shabpa.Tests;

public sealed class DiskHealthTests
{
    private static DiskHealthReading NvmeDisk => new(1, "Test NVMe", 1_000_000_000_000, "NVMe", DiskMedium.Nvme);
    private static DiskHealthReading HddDisk => new(2, "Test HDD", 2_000_000_000_000, "SATA", DiskMedium.Hdd);
    private static byte[] ValidNvme(int used = 6)
    {
        var log = new byte[512]; log[0] = 0;
        BinaryPrimitives.WriteUInt16LittleEndian(log.AsSpan(1), 318);
        log[3] = 98; log[4] = 10; log[5] = (byte)used;
        log[32] = 20; log[48] = 100;
        log[112] = 9; log[128] = 77; log[144] = 3; log[160] = 2;
        return log;
    }

    [Fact]
    public void Valid_nvme_health_decodes_actual_remaining_endurance_counter_units_and_warning_flags()
    {
        var log = ValidNvme(); log[0] = 4;
        var read = DiskHealthParser.Nvme(NvmeDisk, log)!;
        Assert.True(read.NativeNvme);
        Assert.Equal(45, read.TemperatureC); Assert.Equal(94, read.RemainingEndurance);
        Assert.Equal(6, read.WearPercent); Assert.Equal(98, read.SparePercent);
        Assert.Equal((byte)4, read.NvmeWarningFlags);
        Assert.Equal(new BigInteger(20 * 512_000), read.HostReadBytes);
        Assert.Equal(new BigInteger(100 * 512_000), read.HostWrittenBytes);
        Assert.Equal(new BigInteger(77), read.PowerOnHours); Assert.Equal(new BigInteger(9), read.PowerCycles);
        Assert.Equal(new BigInteger(3), read.UnsafeShutdowns); Assert.Equal(new BigInteger(2), read.MediaErrors);
        Assert.Null(read.ReallocatedRaw); Assert.Null(read.PendingRaw); Assert.Null(read.OfflineUncorrectableRaw);
    }

    [Theory]
    [InlineData(0, 100, 0)]
    [InlineData(100, 0, 100)]
    [InlineData(132, 0, 132)]
    [InlineData(254, 0, 254)]
    [InlineData(255, null, null)]
    public void Nvme_percent_used_is_not_a_fake_normalized_score(int used, int? health, int? wear)
    {
        var read = DiskHealthParser.Nvme(NvmeDisk, ValidNvme(used))!;
        Assert.Equal(health, read.RemainingEndurance); Assert.Equal(wear, read.WearPercent);
    }

    [Fact]
    public void Blank_truncated_or_sentinel_data_never_creates_fake_perfect_health()
    {
        Assert.Null(DiskHealthParser.Nvme(NvmeDisk, new byte[512]));
        Assert.Null(DiskHealthParser.Nvme(NvmeDisk, new byte[511]));
        Assert.Null(DiskHealthParser.Nvme(NvmeDisk, Enumerable.Repeat((byte)255,512).ToArray()));
        var reservedOnly = new byte[512]; reservedOnly[500] = 7; Assert.Null(DiskHealthParser.Nvme(NvmeDisk, reservedOnly));
        var log = ValidNvme(255); log[1] = log[2] = log[3] = 255;
        log.AsSpan(32, 16).Clear(); log.AsSpan(48, 16).Fill(255);
        var read = DiskHealthParser.Nvme(NvmeDisk, log)!;
        Assert.Null(read.HostReadBytes); Assert.Null(read.HostWrittenBytes);
        Assert.Null(read.TemperatureC); Assert.Null(read.SparePercent); Assert.Null(read.RemainingEndurance);
        Assert.Null(DiskHealthParser.AddReliability(read, 40, 5, 100, 0, 0).RemainingEndurance); // invalid native wear not replaced with a guess
    }

    [Fact]
    public void Nvme_counter_uses_unsigned_128_bit_arithmetic_no_overflow()
    {
        var log = ValidNvme(); log.AsSpan(48, 16).Clear(); log[63] = 0x80;
        var read = DiskHealthParser.Nvme(NvmeDisk, log)!;
        Assert.Equal((BigInteger.One << 127) * 512_000, read.HostWrittenBytes);
        Assert.Null(DiskHealthParser.Counter(Enumerable.Repeat((byte)255,16).ToArray()));
    }

    [Fact]
    public void Native_query_is_get_health_log_and_rejects_wrong_descriptor_bounds_or_protocol()
    {
        var b = DiskHealthParser.NvmeQuery();
        Assert.Equal(560, b.Length);
        Assert.Equal(50u, DiskHealthParser.U32(b,0)); Assert.Equal(0u,DiskHealthParser.U32(b,4));
        Assert.Equal(3u,DiskHealthParser.U32(b,8)); Assert.Equal(2u,DiskHealthParser.U32(b,12)); Assert.Equal(2u,DiskHealthParser.U32(b,16));
        // Simulate the actual Windows descriptor, replacing the query header with version/size.
        DiskHealthParser.Put(b,0,48); DiskHealthParser.Put(b,4,48); ValidNvme().CopyTo(b,48);
        Assert.Equal(94, DiskHealthParser.NvmeDescriptor(NvmeDisk,b)!.RemainingEndurance);
        var wrong = b.ToArray(); DiskHealthParser.Put(wrong,8,2); Assert.Null(DiskHealthParser.NvmeDescriptor(NvmeDisk,wrong));
        wrong = b.ToArray(); DiskHealthParser.Put(wrong,24,uint.MaxValue); Assert.Null(DiskHealthParser.NvmeDescriptor(NvmeDisk,wrong));
        wrong = b.ToArray(); DiskHealthParser.Put(wrong,28,uint.MaxValue); Assert.Null(DiskHealthParser.NvmeDescriptor(NvmeDisk,wrong));
        Assert.Null(DiskHealthParser.NvmeDescriptor(NvmeDisk,b.AsSpan(0,559)));
    }

    private static byte[] PredictionData()
    {
        var response = new byte[516]; response[0] = 1; response[4] = 1;
        void Attr(int pos, byte id, byte normalized, ulong raw)
        {
            var i = 4 + 2 + pos * 12;
            response[i] = id; response[i+3] = normalized; response[i+4] = normalized;
            for (int j = 0; j < 6; j++) response[i+5+j] = (byte)(raw >> (8*j));
        }
        Attr(0, 5, 100, 0x123); Attr(1, 197, 100, 3); Attr(2,198,100,4);
        // These IDs/units are vendor-specific on SATA SSD, not generic endurance or host IO.
        Attr(3, 202, 99, 7); Attr(4, 241, 100, 0x123456);
        response[^1]=(byte)(-response.AsSpan(4,511).ToArray().Sum(x => (int)x));
        return response;
    }

    [Fact]
    public void Ata_hdd_raw_sector_fields_and_prediction_are_genuine_not_health_scores()
    {
        var b = PredictionData(); var result = DiskHealthParser.Prediction(HddDisk,b,true)!;
        Assert.True(result.PredictFailure); Assert.Equal(0x123UL, result.ReallocatedRaw);
        Assert.Equal(3UL,result.PendingRaw); Assert.Equal(4UL,result.OfflineUncorrectableRaw);
        Assert.Null(result.RemainingEndurance); Assert.Null(result.WearPercent); Assert.Null(result.HostWrittenBytes);
        Assert.Null(result.HostReadBytes);
        b[^1]++; var corrupt = DiskHealthParser.Prediction(HddDisk,b,true)!;
        Assert.True(corrupt.PredictFailure); Assert.Null(corrupt.ReallocatedRaw);
        Assert.Null(DiskHealthParser.Prediction(HddDisk,b.AsSpan(0,515),true));
    }

    [Fact]
    public void Unknown_sata_ssd_vendor_attribute_and_unsupported_wear_do_not_become_fake_health()
    {
        var disk = HddDisk with { Medium = DiskMedium.Ssd };
        var read = DiskHealthParser.Prediction(disk,PredictionData(),true)!;
        Assert.Null(read.ReallocatedRaw); Assert.Null(read.RemainingEndurance); Assert.Null(read.HostWrittenBytes);
        Assert.Null(DiskHealthParser.AddReliability(disk,40,0,0,null,null).RemainingEndurance);
        Assert.Null(DiskHealthParser.AddReliability(HddDisk,40,20,200,null,null).RemainingEndurance);
        var known = DiskHealthParser.AddReliability(disk,40,7,200,3,4);
        Assert.Equal(93,known.RemainingEndurance); Assert.Equal(7,known.WearPercent);
        Assert.Equal(new BigInteger(200), known.PowerOnHours); Assert.Equal(3UL,known.ReadErrorsUncorrected); Assert.Equal(4UL,known.WriteErrorsUncorrected);
        Assert.Null(known.MediaErrors); Assert.Null(known.HostReadBytes);
    }

    [Fact]
    public void No_cross_disk_model_guess_or_virtual_disk_type()
    {
        Assert.True(DiskHealthService.ModelMatches("Samsung SSD 980 PRO 1TB", "Samsung SSD 980 PRO"));
        Assert.False(DiskHealthService.ModelMatches("Samsung SSD 980 PRO", "Lexar NM620"));
        Assert.True(DiskHealthParser.VirtualBus(16)); Assert.True(DiskHealthParser.VirtualBus(15));
        Assert.False(DiskHealthParser.VirtualBus(17));
        Assert.Equal(DiskMedium.Nvme, DiskHealthParser.Medium(17,null));
        Assert.Equal(DiskMedium.Hdd, DiskHealthParser.Medium(11,true)); Assert.Equal(DiskMedium.Ssd, DiskHealthParser.Medium(11,false));
        Assert.Equal(DiskMedium.Unknown, DiskHealthParser.Medium(11,null));
        Assert.Equal(DiskMedium.Unknown, DiskHealthParser.Medium(7,false));
    }

    [Fact]
    public void Visible_cards_hide_only_unknowns_and_retain_valid_zeroes()
    {
        var data = NvmeDisk with { TemperatureC = 0, RemainingEndurance = 0, WearPercent = 100,
            SparePercent = 0, MediaErrors = BigInteger.Zero, UnsafeShutdowns = BigInteger.Zero,
            PowerCycles = BigInteger.Zero, ReadErrorsUncorrected = 0 };
        var rows = DiskHealthPresentation.Metrics(data);
        Assert.Equal(8, rows.Count);
        Assert.Contains(rows, m => m.Id == DiskHealthPresentation.Kind.MediaErrors && m.Value == 0 && !m.Caution);
        Assert.Contains(rows, m => m.Id == DiskHealthPresentation.Kind.Endurance && m.Value == 0 && m.Caution);
        Assert.Contains(rows, m => m.Id == DiskHealthPresentation.Kind.Temperature && m.Value == 0);
        Assert.DoesNotContain(rows, m => m.Id == DiskHealthPresentation.Kind.Writes || m.Id == DiskHealthPresentation.Kind.Hours);
        Assert.Empty(DiskHealthPresentation.Metrics(NvmeDisk));
        Assert.Empty(DiskHealthPresentation.Metrics(data with { IdentityChanged = true }));
    }

    [Fact]
    public void Screenshot_counter_1074_warns_even_with_94_percent_endurance_and_no_current_warning()
    {
        var log = ValidNvme();
        BinaryPrimitives.WriteUInt32LittleEndian(log.AsSpan(160), 1074);
        BinaryPrimitives.WriteUInt32LittleEndian(log.AsSpan(176), 1201);
        var data = DiskHealthParser.Nvme(NvmeDisk, log)!;
        Assert.Equal(94, data.RemainingEndurance);
        Assert.Equal((byte)0, data.NvmeWarningFlags);
        Assert.True(DiskHealthPresentation.MediaErrorWarning(data));
        var rows = DiskHealthPresentation.Metrics(data);
        Assert.Contains(rows, m => m.Id == DiskHealthPresentation.Kind.MediaErrors && m.Value == 1074 && m.Caution);
        Assert.Contains(rows, m => m.Id == DiskHealthPresentation.Kind.ErrorLogEntries && m.Value == 1201 && !m.Caution);
        Assert.False(DiskHealthPresentation.MediaErrorWarning(data with { IdentityChanged = true }));
    }

    [Fact]
    public void General_error_log_count_is_distinct_and_not_evidence_of_damaged_files()
    {
        var log = ValidNvme();
        log.AsSpan(160, 16).Clear();
        log.AsSpan(176, 16).Clear(); log[191] = 0x80;
        var data = DiskHealthParser.Nvme(NvmeDisk, log)!;
        Assert.Equal(BigInteger.One << 127, data.ErrorInfoLogEntries);
        Assert.False(DiskHealthPresentation.MediaErrorWarning(data));
        Assert.False(DiskHealthPresentation.OtherDataErrorWarning(data));
        log.AsSpan(176, 16).Fill(255);
        data = DiskHealthParser.Nvme(NvmeDisk, log)!;
        Assert.Null(data.ErrorInfoLogEntries);
        Assert.DoesNotContain(DiskHealthPresentation.Metrics(data), m => m.Id == DiskHealthPresentation.Kind.ErrorLogEntries);
    }

    [Fact]
    public void Other_errors_have_clear_caution_without_misclassifying_unknown_or_unrelated_counters()
    {
        var data = HddDisk with { ReallocatedRaw = 0, PendingRaw = 1, OfflineUncorrectableRaw = null };
        Assert.True(DiskHealthPresentation.OtherDataErrorWarning(data));
        var rows = DiskHealthPresentation.Metrics(data);
        Assert.Contains(rows, m => m.Id == DiskHealthPresentation.Kind.Reallocated && m.Value == 0 && !m.Caution);
        Assert.Contains(rows, m => m.Id == DiskHealthPresentation.Kind.Pending && m.Value == 1 && m.Caution);
        Assert.DoesNotContain(rows, m => m.Id == DiskHealthPresentation.Kind.Uncorrectable);
        Assert.True(DiskHealthPresentation.OtherDataErrorWarning(NvmeDisk with { ReadErrorsUncorrected = 2 }));
        Assert.False(DiskHealthPresentation.OtherDataErrorWarning(NvmeDisk with { UnsafeShutdowns = 100, ErrorInfoLogEntries = 20 }));
    }
}
