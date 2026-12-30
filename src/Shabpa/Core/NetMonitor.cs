using System.Net;
using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Session;

namespace Shabpa.Core;

/// <summary>Per-process network traffic from the Windows kernel's own trace events (ETW). This is the
/// only driverless way to attribute bytes to a process, and Windows only allows it for admins.</summary>
public sealed class NetMonitor : IDisposable
{
    // The private QA build must never replace the live application's trace session.
    // Kernel logger/provider restrictions can still require closing the public app before an elevated QA capture.
    internal static string SessionNameFor(bool privateQa) => privateQa ? "Shabpa-Net-DiagnosticsQA2" : "Shabpa-Net";
    internal static string SessionName => SessionNameFor(PrivateQa.Enabled);

    private readonly TraceEventSession _session;

    private NetMonitor(TraceEventSession session) => _session = session;

    /// <summary>Returns null and an error when the session cannot be started (typically: not elevated).</summary>
    public static NetMonitor? TryStart(TrafficMeter meter, out string? error)
    {
        error = null;
        if (!Elevation.IsElevated)
        {
            error = "needs-admin";
            return null;
        }

        try
        {
            // A session left behind by a crashed run is replaced rather than joined.
            var session = new TraceEventSession(SessionName) { StopOnDispose = true };
            session.EnableKernelProvider(KernelTraceEventParser.Keywords.NetworkTCPIP);

            var kernel = session.Source.Kernel;
            kernel.TcpIpRecv += d => Add(meter, d.ProcessID, d.size, false, d.saddr, d.daddr, d.TimeStamp);
            kernel.TcpIpSend += d => Add(meter, d.ProcessID, d.size, true, d.saddr, d.daddr, d.TimeStamp);
            kernel.TcpIpRecvIPV6 += d => Add(meter, d.ProcessID, d.size, false, d.saddr, d.daddr, d.TimeStamp);
            kernel.TcpIpSendIPV6 += d => Add(meter, d.ProcessID, d.size, true, d.saddr, d.daddr, d.TimeStamp);
            kernel.UdpIpRecv += d => Add(meter, d.ProcessID, d.size, false, d.saddr, d.daddr, d.TimeStamp);
            kernel.UdpIpSend += d => Add(meter, d.ProcessID, d.size, true, d.saddr, d.daddr, d.TimeStamp);
            kernel.UdpIpRecvIPV6 += d => Add(meter, d.ProcessID, d.size, false, d.saddr, d.daddr, d.TimeStamp);
            kernel.UdpIpSendIPV6 += d => Add(meter, d.ProcessID, d.size, true, d.saddr, d.daddr, d.TimeStamp);

            var monitor = new NetMonitor(session);
            new Thread(() =>
            {
                try { session.Source.Process(); }
                catch (Exception ex) { Log.Write($"net trace stopped: {ex.Message}"); }
            }) { IsBackground = true, Name = "net-trace", Priority = ThreadPriority.BelowNormal }.Start();
            return monitor;
        }
        catch (Exception ex)
        {
            Log.Write($"net trace failed: {ex}");
            error = ex.Message;
            return null;
        }
    }

    private static void Add(TrafficMeter meter, int pid, int size, bool upload, IPAddress source, IPAddress destination, DateTime eventTime) =>
        meter.Record(pid, size, upload, NeverLeavesThisPc(upload ? destination : source), eventTime);

    /// <summary>True for the far end of a connection that stays inside this PC: loopback, link-local, and 198.18.0.0/15, the
    /// range VPN/proxy clients (Clash, Mihomo, sing-box tunnels) use. Behind such a client an app talks to the client, and the
    /// client's own connection then carries the same bytes to the internet; that second leg is the real use of the line.</summary>
    internal static bool NeverLeavesThisPc(IPAddress remote)
    {
        if (remote.IsIPv4MappedToIPv6) remote = remote.MapToIPv4();
        if (IPAddress.IsLoopback(remote) || remote.IsIPv6LinkLocal) return true;
        if (remote.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) return false;
        var b = remote.GetAddressBytes();
        return (b[0] == 169 && b[1] == 254) || (b[0] == 198 && (b[1] == 18 || b[1] == 19));
    }

    public void Dispose()
    {
        // Stopping a Windows trace session can take several seconds (the logs show 3 to 5 s frozen windows on quit and on a language change), so it is stopped on another thread and the
        // window waits for it only a moment. A session still running when the program ends is replaced by the next start (see TryStart).
        var stop = Task.Run(() =>
        {
            try { _session.Dispose(); }
            catch { /* already stopped */ }
        });
        stop.Wait(1500);
    }
}
