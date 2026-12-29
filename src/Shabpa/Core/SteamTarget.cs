using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
namespace Shabpa.Core;

internal static class SteamTarget
{
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(nint h, StringBuilder text, int size);
    [DllImport("user32.dll")] static extern bool ScreenToClient(nint h, ref MacroNative.Pt point);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern nint SendMessageTimeout(nint h, uint msg, nint keys, nint point, uint flags, uint ms, out nint result);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern bool QueryFullProcessImageName(nint process, uint flags, StringBuilder name, ref uint length);

    internal static bool Recordable(nint previous, nint root, uint flags, bool main) =>
        main && root != 0 && (previous == 0 || previous == root) && (flags & 3) == 0;

    // Only the exact selected client and a CEF helper in its own versioned CEF directory are trusted.
    // Do not match on process name alone, a prefix of a path or an arbitrary descendant of the install.
    internal static string? ProcessIdentity(string client, string? exe)
    {
        if (!DownloadPlan.SteamPath(client) || string.IsNullOrWhiteSpace(exe) || !Path.IsPathFullyQualified(exe)) return null;
        try
        {
            var trusted = Path.GetFullPath(client);
            var actual = Path.GetFullPath(exe);
            if (string.Equals(trusted, actual, StringComparison.OrdinalIgnoreCase)) return "steam";
            if (!string.Equals(Path.GetFileName(actual), "steamwebhelper.exe", StringComparison.OrdinalIgnoreCase)) return null;
            var cef = Path.Combine(Path.GetDirectoryName(trusted)!, "bin", "cef");
            var dir = Path.GetDirectoryName(actual)!;
            if (!string.Equals(Path.GetDirectoryName(dir), cef, StringComparison.OrdinalIgnoreCase)) return null;
            return Regex.IsMatch(Path.GetFileName(dir), @"\Acef\.win[0-9]+(?:x64|x86)?\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
                ? "steamwebhelper" : null;
        }
        catch { return null; }
    }

    // Steam's main client can include the current section in its caption. Do not admit login,
    // purchase, friends, browser or other separately owned dialogs by prefix matching.
    internal static bool MainTitle(string title) => title.Trim() is "Steam" or "Steam - Downloads" or "Steam - Library"
        or "Steam – Downloads" or "Steam – Library" or "Steam - [Downloads]" or "Steam - [Library]";

    internal static bool Identity(string client, string? exe, string title) => MainTitle(title) && ProcessIdentity(client, exe) != null;

    private static string? ImagePath(int pid)
    {
        if (pid <= 0) return null;
        // MainModule enumeration can fail for a different bitness or integrity level. This API
        // only requires QUERY_LIMITED_INFORMATION and returns the executable without reading memory.
        var handle = MacroNative.OpenProcess(0x1000, false, pid);
        if (handle == 0) return null;
        try
        {
            var full = new StringBuilder(32768);
            uint length = (uint)full.Capacity;
            return QueryFullProcessImageName(handle, 0, full, ref length) ? full.ToString() : null;
        }
        finally { MacroNative.CloseHandle(handle); }
    }

    internal static string? MainProcess(nint root, int pid, string client)
    {
        try
        {
            if (root == 0 || !MacroNative.IsWindow(root) || !MacroNative.IsWindowVisible(root) || Root(root) != root
                || WindowPid(root) != pid) return null;
            var title = new StringBuilder(256);
            if (GetWindowText(root, title, title.Capacity) == 0 || !MainTitle(title.ToString())) return null;
            return ProcessIdentity(client, ImagePath(pid));
        }
        catch { return null; }
    }

    internal static bool IsMain(nint root, int pid, string client) => MainProcess(root, pid, client) != null;
    internal static int WindowPid(nint hwnd) { MacroNative.GetWindowThreadProcessId(hwnd, out var pid); return (int)pid; }
    internal static nint Root(nint hwnd)
    {
        if (hwnd == 0) return 0;
        var root = MacroNative.GetAncestor(hwnd, 2);
        return root == 0 ? hwnd : root;
    }

    // The real hit must descend from the admitted main window. Chromium can use a separate helper process for
    // the render surface. It still must be the same selected Steam installation, never an arbitrary child.
    internal static bool ChildIdentity(nint expectedRoot, nint hitRoot, int rootPid, int hitPid, bool trustedHit) =>
        expectedRoot != 0 && expectedRoot == hitRoot && rootPid > 0 && hitPid > 0 && (rootPid == hitPid || trustedHit);

    private static bool OwnsChild(nint root, nint child, int rootPid, string client)
    {
        if (child == 0 || WindowPid(root) != rootPid) return false;
        var hitPid = WindowPid(child);
        return ChildIdentity(root, Root(child), rootPid, hitPid,
            hitPid > 0 && hitPid != rootPid && ProcessIdentity(client, ImagePath(hitPid)) != null);
    }

    internal static bool RecordHit(nint previous, nint root, nint child, int rootPid, uint flags, string client, out string process)
    {
        process = "";
        if (!Recordable(previous, root, flags, main: true)) return false;
        var name = MainProcess(root, rootPid, client);
        if (name == null || !OwnsChild(root, child, rootPid, client)) return false;
        process = name;
        return true;
    }

    internal static bool Dispatch(MacroStep step, Func<bool> valid, Func<uint,int,bool> send)
    {
        if (!valid()) return false;
        if (step.Button == "wheel") return step.Wheel is >= -100 and <= 100 && send(0x20A, (step.Wheel * 120) << 16);
        if (step.Button is not ("left" or "right")) return false;
        uint down = step.Button == "left" ? 0x201u : 0x204u;
        return send(down, down == 0x201 ? 1 : 2) && send(down + 1, 0);
    }

    // Deliver only to this exact verified child. Never fall back to a global mouse event.
    internal static bool Send(nint root, int pid, string client, int x, int y, MacroStep step, Func<bool> stopped)
    {
        var screen = new MacroNative.Pt { X=x, Y=y };
        var child = MacroNative.WindowFromPoint(screen);
        var point = screen;
        if (child == 0 || (step.Button != "wheel" && !ScreenToClient(child, ref point))) return false;
        bool Owns() => IsMain(root, pid, client) && OwnsChild(root, child, pid, client);
        bool Ready() => !stopped() && MacroNative.GetForegroundWindow() == root && MacroNative.WindowFromPoint(screen) == child && Owns();
        return Dispatch(step, Ready, (msg, keys) => Owns() &&
            SendMessageTimeout(child,msg,keys,(point.X & 65535) | (point.Y << 16),0x22,500,out _) != 0);
    }
}
