using Microsoft.Win32;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Shabpa.Core;

namespace Shabpa;

public partial class MainWindow
{
    private bool _snipQueued, _snapshotPressedWithModifiers;

    // Print Screen may reach the active admin window when the normal-user Windows screen-snipping handler
    // cannot see its shortcut. Do not register a global hotkey, synthesize input, or change the OS preference.
    // Leave the original HWND message unhandled, and only ask Explorer to open Windows' own UI when appropriate.
    private void InitPrintScreenFallback()
    {
        if (Hub.I.Demo || Hub.I.DryRun || !Elevation.IsElevated) return;
        var source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
        if (source is null) return;
        source.AddHook(PrintScreenMessage);
        Deactivated += (_, _) => _snapshotPressedWithModifiers = false;
        Closed += (_, _) =>
        {
            if (!source.IsDisposed) source.RemoveHook(PrintScreenMessage);
        };
    }

    private bool SnippingEnabled()
    {
        try
        {
            using var keyboard = Registry.CurrentUser.OpenSubKey(@"Control Panel\Keyboard", writable: false);
            return PrintScreenFallback.SnippingEnabled(keyboard?.GetValue("PrintScreenKeyForSnippingEnabled"), Environment.OSVersion.Version.Build);
        }
        catch { return false; } // unknown preference: never override the normal Windows behavior
    }

    private IntPtr PrintScreenMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (wParam != new IntPtr(PrintScreenFallback.Snapshot) ||
            message is not (PrintScreenFallback.KeyDown or PrintScreenFallback.KeyUp or PrintScreenFallback.SysKeyDown or PrintScreenFallback.SysKeyUp))
            return IntPtr.Zero;

        bool modifierHeld = Keyboard.Modifiers != ModifierKeys.None;
        bool altContext = (lParam.ToInt64() & (1L << 29)) != 0;
        if (message is PrintScreenFallback.KeyDown or PrintScreenFallback.SysKeyDown)
        {
            _snapshotPressedWithModifiers |= modifierHeld || altContext || message == PrintScreenFallback.SysKeyDown;
            return IntPtr.Zero;
        }

        bool modifiedPress = _snapshotPressedWithModifiers;
        _snapshotPressedWithModifiers = false;
        if (handled || _snipQueued || message != PrintScreenFallback.KeyUp || !SnipWindowIsForeground(hwnd) ||
            !PrintScreenFallback.ShouldOpenSnip(message, PrintScreenFallback.Snapshot, Elevation.IsElevated,
                true, SnippingEnabled(), modifierHeld, altContext, modifiedPress))
            return IntPtr.Zero;

        _snipQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            _snipQueued = false;
            // If Windows already opened its capture UI or the user switched apps, leave it alone.
            if (!SnipWindowIsForeground(hwnd) || !SnippingEnabled()) return;
            LauncherDetector.TryOpenScreenSnipAsUser();
        }));
        return IntPtr.Zero; // never swallow the physical keyboard event
    }

    private bool SnipWindowIsForeground(IntPtr hwnd)
        => IsActive && IsVisible && WindowState != WindowState.Minimized && Native.GetForegroundWindow() == hwnd;
}
