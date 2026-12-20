using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
namespace Shabpa.Core;

internal static class SteamTarget
{
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(nint h, StringBuilder text, int size);
    [DllImport("user32.dll")] static extern bool ScreenToClient(nint h, ref MacroNative.Pt point);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern nint SendMessageTimeout(nint h, uint msg, nint keys, nint point, uint flags, uint ms, out nint result);

    internal static bool Recordable(nint previous, nint root, uint flags, bool main) =>
        main && root != 0 && (previous == 0 || previous == root) && (flags & 1) == 0;

    internal static bool Identity(string client, string? exe, string title)
    {
        if (title != "Steam" || !DownloadPlan.SteamPath(client) || string.IsNullOrWhiteSpace(exe)) return false;
        var folder = Path.GetDirectoryName(client)!;
        return new[] { client, Path.Combine(folder,"bin","cef","cef.win7x64","steamwebhelper.exe"),
            Path.Combine(folder,"bin","cef","cef.win7","steamwebhelper.exe") }
            .Contains(exe, StringComparer.OrdinalIgnoreCase);
    }

    internal static bool IsMain(nint root, int pid, string client)
    {
        try
        {
            var title = new StringBuilder(256);
            if (GetWindowText(root,title,title.Capacity) == 0) return false;
            using var p = Process.GetProcessById(pid);
            return Identity(client, p.MainModule?.FileName, title.ToString());
        }
        catch { return false; }
    }

    internal static bool Dispatch(MacroStep step, Func<bool> valid, Func<uint,int,bool> send)
    {
        if (!valid()) return false;
        if (step.Button == "wheel") return step.Wheel is >= -100 and <= 100 && send(0x20A, (step.Wheel * 120) << 16);
        if (step.Button is not ("left" or "right")) return false;
        uint down = step.Button == "left" ? 0x201u : 0x204u;
        return send(down, down == 0x201 ? 1 : 2) && send(down + 1, 0);
    }

    // Deliver only to this exact child. Never fall back to a global mouse event.
    internal static bool Send(nint root, int pid, int x, int y, MacroStep step, Func<bool> stopped)
    {
        var screen = new MacroNative.Pt { X=x, Y=y };
        var child = MacroNative.WindowFromPoint(screen);
        var point = screen;
        if (child == 0 || (step.Button != "wheel" && !ScreenToClient(child, ref point))) return false;
        bool Owns() => MacroNative.GetAncestor(child,2) == root && MacroNative.ProcessOf(child).pid == pid && MacroNative.ProcessOf(root).pid == pid;
        bool Ready() => !stopped() && MacroNative.GetForegroundWindow() == root && MacroNative.WindowFromPoint(screen) == child && Owns();
        return Dispatch(step, Ready, (msg, keys) => Owns() &&
            SendMessageTimeout(child,msg,keys,(point.X & 65535) | (point.Y << 16),0x22,500,out _) != 0);
    }
}
