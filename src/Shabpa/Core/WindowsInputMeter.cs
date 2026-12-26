using System.Management;

namespace Shabpa.Core;

internal static class WindowsInputMeter
{
    // https://learn.microsoft.com/en-us/previous-versions/windows/desktop/powermeterprov/win32-powermeter
    // A system hosting a device is not necessarily measured by it. Require the monitored
    // entity relationship, not SystemName, a marketing name or generic system membership.
    internal static SystemInput Read(long at)
    {
        if (!OperatingSystem.IsWindows()) return new(at, null, "Windows only");
        try
        {
            using var query = new ManagementObjectSearcher(@"root\cimv2\power", "SELECT * FROM Win32_PowerMeter")
                { Options = { Timeout = TimeSpan.FromSeconds(1), Rewindable = false } };
            using var meters = query.Get();
            var rows = new List<MeterRow>();
            foreach (ManagementObject meter in meters)
            {
                using (meter)
                {
                    if (meter["MeterType"] is not uint type) return new(at, null, "unknown meter type");
                    if (type != 0 || !MeasuresLocalSystem(meter))
                    {
                        rows.Add(new(false, type, 0, 0, 0, -1, 0, null));
                        continue;
                    }
                    if (meter["SupportCapabilities"] is not uint caps || meter["BaseUnits"] is not ushort units ||
                        meter["UnitModifier"] is not int scale || meter["SamplingPeriod"] is not uint period)
                        return new(at, null, "missing meter attributes");
                    long raw = meter["CurrentReading"] switch { int v => v, uint v => v, _ => -1L };
                    rows.Add(new(true, type, caps, units, scale, raw, period, meter["AveragingInterval"] as uint?,
                        meter["RateUnits"] as ushort?));
                }
            }
            return SystemInput.Select(rows, at);
        }
        catch (ManagementException e) { return new(at, null, e.ErrorCode.ToString()); }
    }

    private static bool MeasuresLocalSystem(ManagementObject meter)
    {
        using var targets = meter.GetRelated(null, "CIM_AssociatedSensor", null, null, null, null, false,
            new System.Management.EnumerationOptions { Timeout = TimeSpan.FromSeconds(1), Rewindable = false });
        int count = 0;
        foreach (ManagementObject target in targets)
        {
            using (target)
            {
                if (++count != 1 || !string.Equals(target.ClassPath.ClassName, "Win32_ComputerSystem", StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(target["Name"] as string, Environment.MachineName, StringComparison.OrdinalIgnoreCase))
                    return false;
            }
        }
        return count == 1;
    }
}
