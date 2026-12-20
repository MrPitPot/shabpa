using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Shabpa.Core;

internal readonly record struct Pci(int Bus, int Device, int Function)
{
    internal bool Valid => Bus is >= 0 and <= 255 && Device is >= 0 and <= 31 && Function is >= 0 and <= 7 && (Bus | Device | Function) != 0;
    public override string ToString() => $"{Bus:X2}:{Device:X2}.{Function}";
}

internal static class PowerIdentity
{
    // D3DKMT_OPENADAPTERFROMLUID, D3DKMT_QUERYADAPTERINFO, D3DKMT_ADAPTERADDRESS (d3dkmthk.h).
    [StructLayout(LayoutKind.Sequential)] private struct Open { public uint Low, High, Handle; }
    [StructLayout(LayoutKind.Sequential)] private struct Query { public uint Handle, Type; public IntPtr Address; public uint Size; }
    [DllImport("gdi32.dll")] private static extern int D3DKMTOpenAdapterFromLuid(ref Open open);
    [DllImport("gdi32.dll")] private static extern int D3DKMTQueryAdapterInfo(ref Query query);
    [DllImport("gdi32.dll")] private static extern int D3DKMTCloseAdapter(ref uint handle);

    internal static Pci? Resolve(string? key)
    {
        if (key == null || !OperatingSystem.IsWindows()) return null;
        var match = Regex.Match(key, @"^luid_0x([0-9a-f]{8})_0x([0-9a-f]{8})_phys_0$", RegexOptions.IgnoreCase);
        if (!match.Success) return null;
        var open = new Open { High = Convert.ToUInt32(match.Groups[1].Value, 16), Low = Convert.ToUInt32(match.Groups[2].Value, 16) };
        try
        {
            if (D3DKMTOpenAdapterFromLuid(ref open) != 0) return null;
            var ptr = IntPtr.Zero;
            try
            {
                ptr = Marshal.AllocHGlobal(12);
                var query = new Query { Handle = open.Handle, Type = 6, Address = ptr, Size = 12 };
                if (D3DKMTQueryAdapterInfo(ref query) != 0) return null;
                var pci = new Pci(Marshal.ReadInt32(ptr), Marshal.ReadInt32(ptr,4), Marshal.ReadInt32(ptr,8));
                return pci.Valid ? pci : null;
            }
            finally { Marshal.FreeHGlobal(ptr); D3DKMTCloseAdapter(ref open.Handle); }
        }
        catch (Exception) { return null; }
    }

    internal static Pci? ResolveMain(IEnumerable<(string Key,long Bytes)> instances, Func<string,Pci?> lookup)
    {
        var rows = instances.GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => (Key:g.Key, Bytes:g.Max(x=>x.Bytes))).OrderByDescending(x=>x.Bytes).ToArray();
        if (rows.Length == 0 || (rows.Length > 1 && rows[0].Bytes == rows[1].Bytes)) return null;
        var target = lookup(rows[0].Key);
        if (target is not { Valid:true } || rows.Skip(1).Any(x => lookup(x.Key) == target)) return null;
        return target;
    }

    internal static EnergyPower? Select(EnergyPower? candidate, int count, Pci? main, long now)
    {
        if (count < 1 || candidate == null || now - candidate.At is < 0 or > 3000 ||
            !(candidate.Watts is >= 0 and < 2000) || candidate.Source is not (EnergySource.Board or EnergySource.Asic or EnergySource.Driver)) return null;
        if (candidate.Pci is { } card) return card.Valid && card == main ? candidate : null;
        return count == 1 && !candidate.Origin.StartsWith("ADL", StringComparison.Ordinal) ? candidate : null;
    }
}
