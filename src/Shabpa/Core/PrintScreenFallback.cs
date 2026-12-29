namespace Shabpa.Core;

/// <summary>Only repair a bare Print Screen release delivered to the focused, elevated Shabpa HWND.
/// Windows' normal user shortcut (including classic clipboard capture and modified shortcuts) owns every other case.</summary>
internal static class PrintScreenFallback
{
    internal const int KeyUp = 0x0101, KeyDown = 0x0100, SysKeyDown = 0x0104, SysKeyUp = 0x0105;
    internal const int Snapshot = 0x2C;

    internal static bool ShouldOpenSnip(int message, int virtualKey, bool elevated, bool foreground,
        bool snippingEnabled, bool modifierHeld, bool altContext, bool modifiedPress)
        => message == KeyUp && virtualKey == Snapshot && elevated && foreground && snippingEnabled
           && !modifierHeld && !altContext && !modifiedPress;

    // Respect the user's explicit choice on every supported Windows version. Microsoft made Snipping Tool
    // the default in the May 2023 Windows 11 configuration update; only infer it from an absent value on
    // 23H2 and later (unambiguously after that change). On older builds with no known preference, do nothing.
    // https://support.microsoft.com/en-us/servicing/os/configuration-updates/2023/05/may-24-2023-windows-configuration-update
    internal static bool SnippingEnabled(object? preference, int build)
        => preference is int value ? value == 1 : preference is null && build >= 22631;
}
