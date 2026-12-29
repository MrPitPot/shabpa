namespace Shabpa.Core;

public sealed record ConnectionResult(string Host, string? Address, string? Resolver, ConnectionProbe SystemDns, ConnectionProbe UdpDns, ConnectionProbe Tcp443, PingStats? Icmp, int IcmpReplies);
