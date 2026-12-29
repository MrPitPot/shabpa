using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Shabpa.Core;

public static partial class ConnectionDiagnostics
{
    private static IPAddress? SystemResolver()
    {
        try
        {
            return (from n in NetworkInterface.GetAllNetworkInterfaces()
                where n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                select n.GetIPProperties() into p
                orderby p.GatewayAddresses.Any((GatewayIPAddressInformation g) => !g.Address.Equals(IPAddress.Any) && !g.Address.Equals(IPAddress.IPv6Any)) descending
                select p).SelectMany((IPInterfaceProperties p) => p.DnsAddresses).FirstOrDefault((IPAddress a) => !IPAddress.IsLoopback(a) && !a.Equals(IPAddress.Any) && !a.Equals(IPAddress.IPv6Any));
        }
        catch (NetworkInformationException)
        {
            return null;
        }
    }

    private static async Task<ConnectionProbe> Udp(string host, IPAddress? resolver, CancellationToken outer)
    {
        if (resolver == null)
        {
            return new ConnectionProbe(ProbeOutcome.Unavailable, null, "resolver");
        }
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(outer);
        deadline.CancelAfter(2200);
        try
        {
            using UdpClient client = new UdpClient(resolver.AddressFamily);
            client.Connect(resolver, 53);
            ushort id = (ushort)RandomNumberGenerator.GetInt32(65536);
            byte[] q = Question(host, id);
            Stopwatch watch = Stopwatch.StartNew();
            await client.SendAsync(q.AsMemory(), deadline.Token).ConfigureAwait(continueOnCapturedContext: false);
            while (!deadline.IsCancellationRequested)
            {
                int? num = ResponseCode((await client.ReceiveAsync(deadline.Token).ConfigureAwait(continueOnCapturedContext: false)).Buffer, id);
                if (num.HasValue)
                {
                    int code = num.GetValueOrDefault();
                    return new ConnectionProbe(ProbeOutcome.Success, watch.Elapsed.TotalMilliseconds, code.ToString(CultureInfo.InvariantCulture));
                }
            }
        }
        catch (OperationCanceledException) when (!outer.IsCancellationRequested)
        {
        }
        catch (SocketException)
        {
            return new ConnectionProbe(ProbeOutcome.NoResponse);
        }
        outer.ThrowIfCancellationRequested();
        return new ConnectionProbe(ProbeOutcome.NoResponse);
    }

    private static async Task<(ConnectionProbe Probe, IPAddress? Address)> SystemDns(string host, CancellationToken outer)
    {
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(outer);
        deadline.CancelAfter(2200);
        Stopwatch watch = Stopwatch.StartNew();
        try
        {
            IPAddress[] addresses = await Dns.GetHostAddressesAsync(host, deadline.Token).ConfigureAwait(continueOnCapturedContext: false);
            IPAddress? ip = addresses.FirstOrDefault((IPAddress a) => a.AddressFamily == AddressFamily.InterNetwork) ?? addresses.FirstOrDefault();
            return (ip == null) ? (Probe: new ConnectionProbe(ProbeOutcome.NoResponse), Address: null) : (Probe: new ConnectionProbe(ProbeOutcome.Success, watch.Elapsed.TotalMilliseconds), Address: ip);
        }
        catch (OperationCanceledException) when (!outer.IsCancellationRequested)
        {
            return (Probe: new ConnectionProbe(ProbeOutcome.NoResponse), Address: null);
        }
        catch (SocketException)
        {
            return (Probe: new ConnectionProbe(ProbeOutcome.NoResponse), Address: null);
        }
    }

    private static async Task<ConnectionProbe> Tcp(IPAddress? address, CancellationToken outer)
    {
        if (address == null)
        {
            return new ConnectionProbe(ProbeOutcome.Unavailable);
        }
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(outer);
        deadline.CancelAfter(2000);
        Stopwatch watch = Stopwatch.StartNew();
        try
        {
            using TcpClient client = new TcpClient(address.AddressFamily);
            await client.ConnectAsync(address, 443, deadline.Token).ConfigureAwait(continueOnCapturedContext: false);
            return new ConnectionProbe(ProbeOutcome.Success, watch.Elapsed.TotalMilliseconds);
        }
        catch (OperationCanceledException) when (!outer.IsCancellationRequested)
        {
            return new ConnectionProbe(ProbeOutcome.NoResponse);
        }
        catch (SocketException)
        {
            return new ConnectionProbe(ProbeOutcome.NoResponse);
        }
    }

    private static async Task<(PingStats? Stats, int Replies)> Icmp(IPAddress? address, CancellationToken token)
    {
        if (address == null)
        {
            return (Stats: null, Replies: 0);
        }
        List<double?> results = new List<double?>();
        using Ping p = new Ping();
        for (int i = 0; i < 4; i++)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                PingReply reply = await p.SendPingAsync(address, 800).WaitAsync(token).ConfigureAwait(continueOnCapturedContext: false);
                results.Add((reply.Status == IPStatus.Success) ? new double?(reply.RoundtripTime) : ((double?)null));
            }
            catch (PingException)
            {
                results.Add(null);
            }
            catch (SocketException)
            {
                results.Add(null);
            }
            if (i < 3)
            {
                await Task.Delay(150, token).ConfigureAwait(continueOnCapturedContext: false);
            }
        }
        return (Stats: PingStats.From(results), Replies: results.Count((double? x) => x.HasValue));
    }

    public static async Task<ConnectionResult> Run(string host, CancellationToken ct)
    {
        host = Host(host) ?? throw new ArgumentException("DNS hostname required.", "host");
        IPAddress? resolver = SystemResolver();
        Task<ConnectionProbe> udpTask = Udp(host, resolver, ct);
        try
        {
            var (dns, address) = await SystemDns(host, ct).ConfigureAwait(false);
            var tcpTask = Tcp(address, ct);
            var pingTask = Icmp(address, ct);
            await Task.WhenAll(udpTask, tcpTask, pingTask).ConfigureAwait(false);
            var (stats, replies) = await pingTask.ConfigureAwait(false);
            return new ConnectionResult(host, address?.ToString(), resolver?.ToString(), dns,
                await udpTask.ConfigureAwait(false), await tcpTask.ConfigureAwait(false), stats, replies);
        }
        catch
        {
            // Observe the bounded UDP probe even if DNS canceled before other probes were started.
            try { await udpTask.ConfigureAwait(false); } catch { }
            throw;
        }
    }

}
